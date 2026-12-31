namespace BattleLab.Runtime

open System
open System.Collections.Generic
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Outerplane

module internal GearProtocol =
    open Projection

    let private invalid message = raise (AnalysisProtocolError message)

    let private asObject (node: JsonNode) =
        match node with
        | :? JsonObject as row -> row
        | _ -> invalid "Expected a gear assignment object."

    let private asText (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, data when not (String.IsNullOrWhiteSpace data) -> data
            | _ -> invalid "Expected gear assignment text."
        | _ -> invalid "Expected gear assignment text."

    let private uid node =
        match UInt64.TryParse(asText node, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
        | true, id when id > 0UL -> id
        | _ -> invalid "Expected a positive account instance ID as a string."

    let private readList low high (node: JsonNode) =
        match node with
        | :? JsonArray as rows when rows.Count >= low && rows.Count <= high -> Seq.toList rows
        | _ -> invalid $"Expected a gear assignment array with {low}–{high} entries."

    let private slotKey = function "ooparts" -> "talisman" | slot -> slot

    let reconfigure (stats: BattleStatInput) growth equipment ranks levels (unit: ConfiguredUnit) =
        let input = unit.Input
        let participant = input.Participant
        let ratio = Rational.ofDecimal
        let maxHp = stats.MaxHp
        let initialHp = if input.InitialHp = participant.MaxHp then maxHp else min input.InitialHp maxHp
        Content.reconfigure unit
            { input with
                Participant = { participant with MaxHp = maxHp
                                                 Combatant = { participant.Combatant with Speed = decimal stats.Speed } }
                InitialHp = initialHp; Attack = stats.Attack; Defense = stats.Defense
                Damage = { input.Damage with CriticalRate = ratio stats.CriticalChance
                                             CriticalDamage = ratio stats.CriticalDamage
                                             Penetration = ratio stats.Penetration; DamageIncrease = ratio stats.DamageIncrease
                                             DamageReduction = ratio stats.DamageReduction
                                             CriticalDamageReduction = ratio stats.CriticalDamageReduction }
                Application = { input.Application with Effectiveness = Rational.ofInt stats.Effectiveness
                                                       Resilience = Rational.ofInt stats.Resistance }
                RevengeSetTier = stats.RevengeSetTier
                PatienceSetTier = stats.PatienceSetTier
                SwiftnessSetTier = stats.SwiftnessSetTier
                FortificationCharges = stats.FortificationCharges
                WeaknessDamageBonusPermille = stats.WeaknessDamageBonusPermille
                AugmentationDamageBonusPermille = stats.AugmentationDamageBonusPermille
                BreakDamageBonusPermille = stats.BreakDamageBonusPermille
                ArmorEntryAp = stats.ArmorEntryAp
                ExclusiveKillAp = stats.ExclusiveKillAp
                ExclusiveHitAp = stats.ExclusiveHitAp
                ArmorEntryImmunity = stats.ArmorEntryImmunity
                LifestealPermille = stats.LifestealPermille
                CounterRatePermille = stats.CounterRatePermille
                ArmorDamageReductionPermille = stats.ArmorDamageReductionPermille
                TeamStatOptions = stats.TeamTalismanOptions |> Seq.choose (fun option ->
                    TeamTalisman.statEffect option.Stat |> Option.map (fun effect ->
                        { SourceId = option.OptionId; Effect = effect; Permille = option.Permille })) |> Seq.toList
                Affinity = Some { AttackDelta = stats.AffinityAttackDelta; DefenseDelta = stats.AffinityDefenseDelta
                                  HpDelta = stats.AffinityHpDelta; DailyGiftEligibility = stats.DailyGiftEligibilityPermille }
                Growth = growth; AssembledStats = true; Equipment = Set.ofList equipment; EquipmentRanks = Map.ofList ranks
                Levels = levels }

    // Capture the configuration actually passed to joint evaluation, not the score or import snapshot.
    let private evaluationInput (unit: ConfiguredUnit) =
        let input = unit.Input
        obj ["growth",intNode input.Growth; "hp",intNode input.InitialHp; "ap",intNode input.InitialAp
             "gauge",str (input.Participant.Combatant.InitialGauge.ToString(Globalization.CultureInfo.InvariantCulture))
             "levels",obj (input.Levels |> Map.toList |> List.map (fun (id, level) -> id,intNode level))
             "equipment",obj (input.Equipment |> Set.toList |> List.map (fun id ->
                 let rank = Map.tryFind id input.EquipmentRanks
                 id,obj ["stars",optional intNode (rank |> Option.bind _.Stars)
                         "enhancement",optional intNode (rank |> Option.bind _.Enhancement)
                         if rank |> Option.exists (fun value -> value.Breakthrough.IsSome) then
                            "breakthrough",intNode rank.Value.Breakthrough.Value]))]

    let private score mode objective (units: Map<string, BattleStatInput>) evidence =
        match objective with
        | "attack", Some actor ->
            units |> Map.tryFind actor |> Option.map (fun stats ->
                let affinity = if BattleMode.appliesAffinity mode then stats.AffinityAttackDelta else 0
                Rational.ofInt (stats.Attack + affinity))
        | "speed", Some actor -> units |> Map.tryFind actor |> Option.map (fun stats -> Rational.ofInt stats.Speed)
        | _ ->
            match evidence with
            | InverseEvidence.SeedResults seed -> Some seed.SuccessLowerBound
            | InverseEvidence.ExactResult exact -> Some exact.Summary.Value.SuccessLowerBound
            | _ -> None

    type LoadoutFit = Rejected | Unconfirmed | Evaluatable

    let readInventory (request: JsonObject) = OuterplaneImport.read (asObject request["inventory"])

    let prepare joint (version, tables: StaticData, account: AccountState, overrides) (scenario: Scenario) actorRows (request: JsonObject) =
        if account.Diagnostics |> Seq.exists (fun diagnostic -> diagnostic.Impact = Impact.Invalid) then
            invalid "Resolve invalid inventory rows before optimizing."
        let units = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit) |> Map.ofList
        let characterPositions =
            account.Characters.Values |> Seq.mapi (fun index character -> character.Id, index + 1) |> Map.ofSeq
        let actors =
            readList 1 8 actorRows |> List.map (fun node ->
                let row = asObject node
                let actor, characterId = asText row["actorId"], uid row["characterId"]
                match Map.tryFind actor units, account.Characters.TryGetValue characterId with
                | Some unit, (true, character) when OuterplaneImport.contentId character = Some unit.DefinitionId ->
                    actor, character
                | _ -> invalid "Each participant must match the owned character's content definition.")
        let byActor = Map.ofList actors
        if byActor.Count <> actors.Length || (actors |> List.distinctBy (snd >> _.Id)).Length <> actors.Length then
            invalid "Use distinct participants and character instances."
        let item id =
            match account.Items.TryGetValue id with
            | true, row when row.Kind = ItemKind.Equipment ->
                match tables.FindEquipment row.DefinitionId with
                | null -> invalid "Missing static definition for candidate equipment."
                | definition -> row, definition
            | _ -> invalid "Unknown candidate equipment instance."
        let slots =
            readList (if joint then 0 else 1) 12 request["slots"] |> List.map (fun node ->
                let row = asObject node
                let actor, slot = asText row["actorId"], asText row["slot"] |> slotKey
                let character = Map.tryFind actor byActor |> Option.defaultWith (fun () -> invalid "Unknown assignment actor.")
                let choices = readList 1 32 row["candidates"] |> List.map (fun node -> if node = null then None else Some(uid node))
                if List.distinct choices <> choices then invalid "Duplicate choice in a gear slot."
                let fits = function
                    | None -> true
                    | Some id ->
                        let equipment, definition = item id
                        if slotKey definition.Slot <> slot then invalid "A candidate must match its destination slot."
                        let compatible =
                            slot <> "exclusive" || equipment.DefinitionId = character.EffectiveDefinitionId
                            || (OuterplaneImport.contentId character = Some "core-fusion-lisha" && equipment.DefinitionId = 2000005)
                        if not compatible && not joint then invalid "Exclusive equipment is incompatible with the destination character."
                        compatible
                (actor, character.Id, slot), List.filter fits choices)
        let keys = slots |> List.map (fun ((_, owner, slot), _) -> owner, slot)
        let movable = Set.ofList keys
        if movable.Count <> slots.Length then invalid "Use distinct character and slot pairs."
        let initial =
            account.Items.Values |> Seq.choose (fun row ->
                match Option.ofNullable row.EquippedTo, tables.FindEquipment row.DefinitionId with
                | Some owner, definition when not (isNull definition) && movable.Contains(owner, slotKey definition.Slot) ->
                    Some(row.Id, (owner, slotKey definition.Slot))
                | _ -> None) |> Map.ofSeq
        if (initial |> Map.values |> Set.ofSeq).Count <> initial.Count then invalid "A replaceable slot has multiple equipped items."
        let before = initial |> Map.toList |> List.map (fun (id, key) -> key, id) |> Map.ofList
        let baseline = keys |> List.map (fun key -> Map.tryFind key before)
        let objective =
            let row = asObject request["objective"]
            match asText row["kind"] with
            | "success_probability" -> "success_probability", None
            | "min_changes" when not joint -> "min_changes", None
            | ("attack" | "speed") as field ->
                let actor = asText row["actorId"]
                if not (byActor.ContainsKey actor) then invalid "Objective actor must be imported."
                field, Some actor
            | "damage" -> "damage", None
            | _ -> invalid "Unknown gear objective."
        let countChanges choices = List.zip baseline choices |> List.sumBy (fun (old, next) -> if old = next then 0 else 1)
        let movableSlots =
            slots |> List.map (fun ((_, owner, slot) as key, choices) ->
                let available = function
                    | None -> true
                    | Some id ->
                        let row, _ = item id
                        let allowed = not row.EquippedTo.HasValue || initial.ContainsKey id
                        if not allowed && not joint then invalid "A candidate equipped in a fixed slot cannot be moved."
                        allowed
                let availableChoices = List.filter available choices
                let current = Map.tryFind (owner, slot) before
                let choices =
                    if fst objective = "min_changes" then List.distinct (current :: availableChoices)
                    else availableChoices
                key, choices)
        let space = if fst objective = "min_changes" then movableSlots else slots
        let total = space |> List.fold (fun count (_, choices) -> count * bigint choices.Length) 1I
        if total > 4096I then invalid "The gear slot product exceeds 4,096 combinations."
        let mutable visited = 0
        let rec enumerate used remaining = seq {
            visited <- visited + 1
            match remaining with
            | [] -> yield []
            | (_, choices) :: suffix ->
                for choice in choices do
                    match choice with
                    | Some id when Set.contains id used -> ()
                    | _ ->
                        let next = choice |> Option.fold (fun ids id -> Set.add id ids) used
                        for tail in enumerate next suffix do yield choice :: tail
        }
        let assignments = enumerate Set.empty movableSlots |> Seq.toList
        let assignments =
            if fst objective = "min_changes" then List.sortBy countChanges assignments else assignments
        let placement choices =
            List.zip slots choices |> List.map (fun (((actor, _, slot), _), itemId) -> (actor, slot), itemId)
            |> Map.ofList
        let projectAssignment choices =
            List.zip slots choices |> array (fun (((actor, owner, slot), _), choice) ->
                obj ["characterId",str (string owner); "slot",str slot; "itemId",optional (string >> str) choice
                     if joint then "actorId",str actor])
        let equipmentIds choices =
            let activeOwners = actors |> List.map (snd >> _.Id) |> Set.ofList
            seq {
                for row in account.Items.Values do
                    if row.Kind = ItemKind.Equipment && row.EquippedTo.HasValue
                       && activeOwners.Contains row.EquippedTo.Value && not (initial.ContainsKey row.Id) then yield row.Id
                yield! List.choose id choices
            } |> Set.ofSeq
        let compose account =
            actors |> List.fold (fun result (actor, character) ->
                result |> Result.bind (fun (configured, statInputs, unsupported) ->
                    let effective =
                        Map.tryFind characterPositions[character.Id] overrides
                        |> Option.map (fun level -> LevelOverride(level, "manual")) |> Option.defaultValue null
                    let built = StatAssembly.Compose(tables, account, character.Id, AssemblyOptions(Nullable(), Nullable(), effective))
                    match BattleStatInput.FromAssembly built with
                    | null -> Error (built.Diagnostics |> Seq.map _.Code |> Seq.distinct |> String.concat ", ")
                    | stats ->
                        let items = account.Items.Values |> Seq.filter (fun row -> row.EquippedTo = Nullable character.Id)
                        let exclusive, shared, normal, ranks = OuterplaneImport.equippedGear tables items |> OuterplaneImport.equippedEffects character
                        let original = units[actor]
                        match shared |> List.tryFind (fun id -> not (Map.containsKey id original.EquipmentDefinitions)) with
                        | Some id -> Error $"Include the combat equipment definition {id} in the documents."
                        | None ->
                            reconfigure stats built.Progress.DisplayStars (exclusive @ shared @ normal) ranks original.Input.Levels original
                            |> Result.map (fun unit ->
                                Map.add actor unit configured, Map.add actor stats statInputs,
                                Map.add actor (built.CombatDeferredEffects((scenario.Mode = PvP), (scenario.Mode = MonadGate), scenario.DailyGiftActor.IsSome) |> Seq.map _.Key |> Seq.distinct |> Seq.toList) unsupported)))
                (Ok (units, Map.empty, Map.empty))
        let evaluate summary (threshold, goals, eligible, evaluation, direction: OptimizationDirection option) choices =
            let owners =
                List.zip keys choices |> List.choose (fun ((owner, _), choice) -> choice |> Option.map (fun id -> id, owner))
                |> Map.ofList
            let items = Dictionary<uint64, ItemInstance>()
            for KeyValue(id, row) in account.Items do
                let owner =
                    match Map.tryFind id owners with
                    | Some owner -> Nullable owner
                    | None when initial.ContainsKey id -> Nullable()
                    | _ -> row.EquippedTo
                items.Add(id, if owner = row.EquippedTo then row else row.WithOwner owner)
            let updated = AccountState(account.Characters, items, account.GiftLevels, account.Archive, account.Synchro,
                                       account.Diagnostics, account.CharacterRows, account.ItemRows,
                                       items.Values |> Seq.sumBy (fun item -> if item.EquippedTo.HasValue then 1 else 0))
            let assessments =
                actors |> List.map (fun (actor, character) ->
                    let equipped = updated.Items.Values |> Seq.filter (fun row -> row.EquippedTo = Nullable character.Id)
                    actor, SpecLoadout.Assess(tables, character, equipped, account, null, null, false))
            let diagnostics (check: SpecLoadoutAssessment) =
                check.Validation.Diagnostics |> Seq.filter (fun row -> row.Code <> "spec-acquisition-and-growth-not-proven")
            let specEvidence =
                assessments |> List.map (fun (actor, check) ->
                    actor, obj ["status",str (string check.Status)
                                "diagnostics",diagnostics check |> Seq.map _.Code |> Seq.distinct |> array str])
                |> obj
            let fit =
                if assessments |> List.exists (fun (_, check) -> check.Status = SpecLoadoutStatus.RejectedByCheckedRules) then Rejected
                elif assessments |> List.exists (fun (_, check) ->
                    check.Status = SpecLoadoutStatus.Undetermined || (diagnostics check |> Seq.isEmpty |> not)) then Unconfirmed
                else Evaluatable
            let battleResult =
                if joint && fit = Rejected then None
                else
                    let result =
                        compose updated |> Result.bind (fun (configured, stats, unsupported) ->
                            let battle = { scenario with Units = scenario.Units |> List.map (fun unit -> configured[unit.Input.Participant.Combatant.Id]) }
                            AnalysisProtocol.evaluate battle threshold goals eligible evaluation
                            |> Result.map (fun (verdict, evidence, observed) ->
                                let inputs =
                                    if joint then actors |> List.map (fun (actor, _) -> actor, evaluationInput configured[actor]) |> obj
                                    else null
                                verdict, evidence, observed, stats, unsupported, inputs))
                    let verdict, evidence, observed, stats, unsupported, inputs =
                        match result with
                        | Ok data -> data
                        | Error message -> Verdict.Unknown, InverseEvidence.Error message, array id [], Map.empty, Map.empty, null
                    let objectiveValue =
                        if fst objective = "min_changes" then Some(Rational.ofInt (countChanges choices))
                        elif direction.IsSome then AnalysisProtocol.damageScore evidence
                        else score scenario.Mode objective stats evidence
                    let statsJson = stats |> Map.toList |> List.map (fun (actor, stats) ->
                        actor, obj (stats.ToDslFields() |> Seq.map (fun pair -> pair.Key,str pair.Value))) |> obj
                    let changed =
                        List.zip3 keys baseline choices |> List.choose (fun ((owner, slot), old, next) ->
                            if old = next then None
                            else Some(obj ["characterId",str (string owner); "slot",str slot
                                           "before",optional (string >> str) old; "after",optional (string >> str) next]))
                    Some((verdict, objectiveValue, evidence),
                    obj ["assignment",projectAssignment choices; "changes",array id changed; "stats",statsJson
                         "verdict",str (AnalysisProtocol.verdictLabel verdict evidence); "goalObservations",observed
                         "objective",optional rational objectiveValue; "evidence",AnalysisProtocol.inverseEvidence summary evidence
                         "specEvidence",specEvidence
                         if joint then "evaluationInputs", inputs
                         "deferred",obj (unsupported |> Map.toList |> List.map (fun (actor, keys) -> actor,array str keys))])
            fit, battleResult, specEvidence
        let determinate (result: Verdict * Rational option * InverseEvidence) =
            let verdict, score, evidence = result
            verdict = Verdict.No ||
            (verdict = Verdict.Yes &&
                  match objective, evidence with
                  | ("damage", _), _ -> score.IsSome
                  | ("success_probability", _), InverseEvidence.ExactResult result ->
                      result.Summary.Value.SuccessLowerBound = result.Summary.Value.SuccessUpperBound
                  | ("success_probability", _), InverseEvidence.SeedResults result ->
                      result.SuccessLowerBound = result.SuccessUpperBound
                  | ("success_probability", _), _ -> false
                  | _ -> true)
        version, total, visited, assignments, baseline, projectAssignment, placement, equipmentIds, evaluate, determinate

    let run engine (scenario: Scenario) (request: JsonObject) =
        let version, total, visited, assignments, baseline, projectAssignment, _, _, evaluate, determinate = prepare false (readInventory request) scenario request["actors"] request
        let minimizeChanges = asText ((asObject request["objective"])["kind"]) = "min_changes"
        let summary = AnalysisProtocol.summarizeEvidence request
        let maxCombinations =
            match request["budget"] with
            | null -> 32
            | node ->
                let row = asObject node
                match row["maxCombinations"] with
                | null -> 32
                | :? JsonValue as value ->
                    match value.TryGetValue<int>() with
                    | true, count when count >= 1 && count <= 128 -> count
                    | _ -> invalid "Gear maxCombinations must be between 1 and 128."
                | _ -> invalid "Expected an integer gear combination limit."
        let selected = List.truncate maxCombinations assignments
        let threshold, goals, eligible, evaluation, direction = AnalysisProtocol.readEvaluation scenario request (selected.Length + 1)
        let evaluate choices =
            let _, result, _ = evaluate summary (threshold, goals, eligible, evaluation, direction) choices
            result.Value
        let baselineResult, original = evaluate baseline
        let candidates = selected |> List.map (fun choices ->
            if choices = baseline then (baselineResult, original.DeepClone()) else evaluate choices)
        let order = if minimizeChanges then OptimizationDirection.Minimize else defaultArg direction OptimizationDirection.Maximize
        let best =
            candidates |> List.indexed |> List.fold (fun best (index, ((verdict, score, _), _)) ->
                match verdict, score, best with
                | Verdict.Yes, Some value, None -> Some(index, value)
                | Verdict.Yes, Some value, Some(_, previous) when AnalysisProtocol.improves order value previous -> Some(index, value)
                | _ -> best) None
        let complete = selected.Length = assignments.Length
        let proven =
            if minimizeChanges then
                // Cost-ordered traversal guarantees every strictly cheaper assignment was visited.
                best |> Option.exists (fun (_, cost) ->
                    candidates |> List.forall (fun (((_, value, _) as candidate), _) ->
                        not (value |> Option.exists (fun value -> AnalysisProtocol.improves order value cost)) || determinate candidate))
            else complete && best.IsSome && List.forall (fst >> determinate) candidates
        let analysisInput = request.DeepClone().AsObject()
        analysisInput.Remove("inventory") |> ignore
        obj ["kind",str "gear_optimization"; "engine",str engine; "input",analysisInput
             "inventoryVersion",obj ["schema",intNode version.Schema; "resource",str version.Resource; "hash",str version.Hash]
             "baseline",original; "candidates",array snd candidates
             "slotProduct",str (string total); "legalAssignments",intNode assignments.Length; "assignmentNodes",intNode visited
             "duplicateAssignmentsExcluded",intNode (int total - assignments.Length)
             "untested",assignments |> List.skip selected.Length |> array projectAssignment
             "bestIndex",optional (fst >> intNode) best; "isProvenOptimal",flag proven]
