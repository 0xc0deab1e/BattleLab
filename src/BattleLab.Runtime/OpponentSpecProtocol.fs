namespace BattleLab.Runtime

open System
open System.Collections.Generic
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Outerplane

module internal OpponentSpecProtocol =
    open AnalysisProtocol
    open Projection

    let private invalid message = raise (AnalysisProtocolError message)
    let private integerOrNone low high key row = AnalysisProtocol.optional key (integer low high) row
    let private nullable = function Some value -> Nullable value | None -> Nullable()

    let private fields allowed (row: JsonObject) =
        if row |> Seq.exists (fun field -> not (List.contains field.Key allowed) || isNull field.Value) then
            invalid "Unexpected or null field in teamSpec."
        row

    type private SlotProfile =
        { Id: string
          Level: int option
          Transcendence: int option
          SkillLevels: int option list }

    type private AccountProfile =
        { Id: string
          ArchiveLevel: int option
          Gifts: IReadOnlyDictionary<int, int> option }

    let private distinctIds ids =
        if List.distinct ids <> ids then invalid "Profile IDs must be distinct on each axis."

    let private accountProfile node =
        let row = objectValue node |> fields ["id"; "archiveLevel"; "gifts"]
        let gifts =
            AnalysisProtocol.optional "gifts" (fun key row ->
                let map = objectValue row[key]
                if map.Count > 128 then invalid "A shared account profile supports up to 128 gift nodes."
                let entries = Dictionary<int, int>()
                for field in map do
                    match Int32.TryParse(field.Key, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
                    | true, id when id > 0 && not (entries.ContainsKey id) ->
                        entries.Add(id, integer 1 100 field.Key map)
                    | _ -> invalid "Expected distinct positive gift node IDs."
                entries :> IReadOnlyDictionary<int, int>) row
        { Id = text "id" row; ArchiveLevel = integerOrNone 0 10000 "archiveLevel" row; Gifts = gifts }

    let private slotProfile node =
        let row = objectValue node |> fields ["id"; "effectiveLevel"; "transcendence"; "skills"]
        let keys = ["first"; "second"; "ultimate"]
        let skills = AnalysisProtocol.optional "skills" (fun key row -> objectValue row[key] |> fields keys) row
        { Id = text "id" row; Level = integerOrNone 1 120 "effectiveLevel" row
          Transcendence = integerOrNone 0 100 "transcendence" row
          SkillLevels = keys |> List.map (fun key -> skills |> Option.bind (integerOrNone 1 5 key)) }

    let private actorId (unit: ConfiguredUnit) = unit.Input.Participant.Combatant.Id

    let private compose (scenario: Scenario) (tables: StaticData) (account: AccountState) (shared: AccountProfile)
            (observedLevel, (character: CharacterInstance), (unit: ConfiguredUnit), profile: SlotProfile) =
        let observedSkills = [character.Skills.First; character.Skills.Second; character.Skills.Ultimate] |> List.map Option.ofNullable
        let observedRank = Option.ofNullable character.Transcendence
        let merge observed proposed = Option.orElse proposed observed
        let conflicts observed proposed = Option.isSome observed && Option.isSome proposed && observed <> proposed
        let skills = List.map2 merge observedSkills profile.SkillLevels
        let rank = merge observedRank profile.Transcendence
        let level = merge observedLevel profile.Level
        let slots = [1; 2; 3] |> List.map (fun slot -> Map.tryFind slot unit.Definition.SkillSlots)
        let configuredLevels = List.map2 (fun slot level ->
            Option.map2 (fun id value -> id, value) slot level) slots skills |> List.choose id
        if conflicts observedRank profile.Transcendence || conflicts observedLevel profile.Level
           || List.exists2 conflicts observedSkills profile.SkillLevels then
            Error "profile-conflicts-with-observed-input"
        elif rank.IsNone || List.exists Option.isNone skills then Error "missing-transcendence-or-skill-profile"
        elif configuredLevels.Length <> 3 then Error "missing-combat-skill-slot"
        else
            let assumedSkills =
                List.zip3 [1; 2; 3] observedSkills skills
                |> List.choose (fun (slot, observed, resolved) ->
                    if observed.IsNone && resolved.IsSome then Some $"skill-{slot}: profile" else None)
            let assumptions =
                [ if profile.Level.IsSome && observedLevel.IsNone then "effective-level: profile"
                  if profile.Transcendence.IsSome && observedRank.IsNone then "transcendence: profile"
                  yield! assumedSkills ]
            let levels = configuredLevels |> List.fold (fun levels (id, value) -> Map.add id value levels) unit.Input.Levels
            let updatedSkills = Skills(nullable skills[0], nullable skills[1], nullable skills[2], character.Skills.ChainPassive)
            let characters = Dictionary<_, _>(account.Characters)
            characters[character.Id] <- CharacterInstance(character.Id, character.DefinitionId, character.FusionDefinitionId,
                character.FusionLevel, character.Experience, nullable rank, character.LimitBreak, updatedSkills,
                character.TrustExperience, character.TrustResetLevel)
            let snapshot = AccountState(characters, account.Items, account.GiftLevels, account.Archive, account.Synchro,
                account.Diagnostics, account.CharacterRows, account.ItemRows, account.EquippedRows)
            let effective = level |> Option.map (fun value -> LevelOverride(value, "opponent team spec")) |> Option.toObj
            let built = StatAssembly.Compose(tables, snapshot, character.Id, AssemblyOptions(nullable shared.ArchiveLevel, Nullable(), effective))
            let diagnostics = built.Diagnostics |> Seq.map _.Code |> Seq.distinct |> Seq.toList
            let stats = BattleStatInput.FromAssembly(built, true)
            if isNull stats || List.contains "invalid-effective-level-override" diagnostics
               || List.contains "invalid-archive-input" diagnostics || (built.Diagnostics |> Seq.exists (fun item -> item.Impact = Impact.Invalid)) then
                Error (if diagnostics.IsEmpty then "missing-assembled-stats" else String.concat ", " diagnostics)
            else
                let items = account.Items.Values |> Seq.filter (fun item -> item.EquippedTo = Nullable character.Id)
                let exclusive, sharedGear, normal, ranks = OuterplaneImport.equippedGear tables items |> OuterplaneImport.equippedEffects character
                match sharedGear |> List.tryFind (fun id -> not (Map.containsKey id unit.EquipmentDefinitions)) with
                | Some id -> Error $"missing-combat-equipment: {id}"
                | None ->
                    GearProtocol.reconfigure stats built.Progress.DisplayStars (exclusive @ sharedGear @ normal) ranks levels unit
                    |> Result.mapError (sprintf "%A")
                    |> Result.map (fun configured ->
                        let unsupported = built.CombatDeferredEffects((scenario.Mode = PvP), (scenario.Mode = MonadGate), scenario.DailyGiftActor.IsSome) |> Seq.map _.Key |> Seq.distinct |> Seq.toList
                        let uncertain = not (List.isEmpty (assumptions @ diagnostics @ unsupported))
                        let details =
                            obj ["actorId",str (actorId unit); "profileId",str profile.Id
                                 "effectiveLevel",intNode built.Progress.EffectiveLevel; "transcendence",intNode built.Progress.Transcendence
                                 "skillLevels",array (optional intNode) skills
                                 "levels",obj (configuredLevels |> List.map (fun (id, level) -> id,intNode level))
                                 "confirmed",obj ["effectiveLevel",optional intNode observedLevel
                                                  "transcendence",optional intNode observedRank; "skillLevels",array (optional intNode) observedSkills]
                                 "assumptions",array str (assumptions @ List.ofSeq built.Assumptions)
                                 "diagnostics",array str diagnostics; "unsupported",array str unsupported
                                 "stats",obj (stats.ToDslFields() |> Seq.map (fun pair -> pair.Key, str pair.Value))]
                        configured, uncertain, details)

    let run engine validateDepth (baseline: Scenario) assemble (request: JsonObject) =
        if request.ContainsKey "hypotheses" then invalid "Provide teamSpec or hypotheses."
        let row = objectValue request["teamSpec"] |> fields ["inventory"; "actors"; "legalPolicy"; "firstLegal"; "slots"; "accountProfiles"; "budget"]
        let _, tables, account, overrides = GearProtocol.readInventory row
        let team = text "teamId" request
        let allies, opponents = baseline.Units |> List.partition (fun unit -> unit.Input.Participant.Team = team)
        if allies.IsEmpty || opponents.Length <> 4 || (opponents |> List.map _.Input.Participant.Team |> List.distinct).Length <> 1 then
            invalid "Team spec evaluation requires one opposing team with four participants."
        let opposing = opponents |> List.map (fun unit -> actorId unit, unit) |> Map.ofList
        let characters = account.Characters.Values |> Seq.toArray
        let choices =
            rows "slots" 4 4 row |> List.map (fun node ->
                let slot = objectValue node |> fields ["actorId"; "position"; "profiles"]
                let actor = text "actorId" slot
                let unit = opposing |> Map.tryFind actor |> Option.defaultWith (fun () -> invalid "Unknown opposing participant.")
                let position = integer 1 characters.Length "position" slot
                let character = characters[position - 1]
                if OuterplaneImport.contentId character <> Some unit.DefinitionId then
                    invalid "Each input character must match the definition in its opposing slot."
                let profiles = rows "profiles" 1 12 slot |> List.map slotProfile
                distinctIds (profiles |> List.map _.Id)
                actor, position, (profiles |> List.map (fun profile -> Map.tryFind position overrides, character, unit, profile)))
        if (choices |> List.distinctBy (fun (actor, _, _) -> actor)).Length <> 4
           || (choices |> List.distinctBy (fun (_, position, _) -> position)).Length <> 4 then
            invalid "Each opponent and input position must be used once."
        let profiles = rows "accountProfiles" 1 12 row |> List.map accountProfile
        distinctIds (profiles |> List.map _.Id)
        let budget = integer 1 12 "budget" row
        let policy = HypothesisProtocol.readPolicy (opposing |> Map.keys |> Set.ofSeq) row
        let total = choices |> List.fold (fun count (_, _, axis) -> count * axis.Length) profiles.Length
        let rec product = function
            | [] -> Seq.singleton []
            | axis :: suffix -> seq {
                for choice in axis do
                    for tail in product suffix do yield choice :: tail }
        let candidates = seq {
            for profile in profiles do
                for team in product (choices |> List.map (fun (_, _, axis) -> axis)) do yield profile, team }
        let attempted =
            candidates |> Seq.truncate budget |> Seq.mapi (fun index (shared, slots) ->
                let id = $"team-spec-{index + 1}"
                let conflict =
                    (not (isNull account.Archive) && account.Archive.CharacterCompletionCount.HasValue && shared.ArchiveLevel.IsSome)
                    || (not (isNull account.GiftLevels) && shared.Gifts.IsSome)
                let snapshot =
                    AccountState(account.Characters, account.Items, shared.Gifts |> Option.defaultValue account.GiftLevels, account.Archive,
                        account.Synchro, account.Diagnostics, account.CharacterRows, account.ItemRows, account.EquippedRows)
                let assembled =
                    if conflict then []
                    else slots |> List.map (compose baseline tables snapshot shared)
                let errors =
                    List.zip slots (if conflict then List.replicate 4 (Error "profile-conflicts-with-observed-account") else assembled)
                    |> List.choose (fun ((_, _, unit, _), result) ->
                        match result with
                        | Error reason -> Some(obj ["actorId",str (actorId unit); "reason",str reason])
                        | Ok _ -> None)
                let sharedUncertainty =
                    [ if shared.ArchiveLevel.IsSome then "archive: profile"
                      elif isNull account.Archive || not account.Archive.CharacterCompletionCount.HasValue then "archive: unresolved"
                      if shared.Gifts.IsSome then "geas: profile"
                      elif isNull account.GiftLevels then "geas: unresolved" ]
                let details =
                    ["id",str id; "accountProfileId",str shared.Id; "accountUncertainty",array str sharedUncertainty
                     "slotProfiles",array (fun (_, _, unit, profile: SlotProfile) ->
                         obj ["actorId",str (actorId unit); "profileId",str profile.Id]) slots]
                if not errors.IsEmpty then
                    None, obj (details @ ["status",str "unassemblable"; "errors",array (fun error -> error) errors])
                else
                    let successful = assembled |> List.choose (function Ok value -> Some value | Error _ -> None)
                    let replacements = successful |> List.map (fun (unit, _, _) -> actorId unit, unit) |> Map.ofList
                    let world = { baseline with Units = baseline.Units |> List.map (fun unit -> replacements |> Map.tryFind (actorId unit) |> Option.defaultValue unit) }
                    let uncertain = not sharedUncertainty.IsEmpty || (successful |> List.exists (fun (_, uncertain, _) -> uncertain))
                    let status = if uncertain then "evaluated_unconfirmed" else "evaluated"
                    Some(id, world), obj (details @ ["status",str status; "slots",array (fun (_, _, details) -> details) successful]))
            |> Seq.toList
        let worlds = attempted |> List.choose fst |> Map.ofList
        let evaluation =
            if worlds.IsEmpty then null
            else
                let input = request.DeepClone().AsObject()
                input.Remove "teamSpec" |> ignore
                input["hypotheses"] <- attempted |> List.choose fst |> array (fun (id, _) ->
                    obj ["id",str id; HypothesisProtocol.policyField policy; "fighters",JsonArray()])
                HypothesisProtocol.runPrepared engine validateDepth baseline worlds assemble input
        obj ["kind",str "opponent_team_spec_evaluation"; "evaluation",evaluation
             "coverage",obj ["total",intNode total; "attempted",intNode attempted.Length
                             "unexplored",intNode (total - attempted.Length); "unassemblable",intNode (attempted.Length - worlds.Count)]
             "candidates",array snd attempted]
