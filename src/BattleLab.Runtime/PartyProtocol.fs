namespace BattleLab.Runtime

open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

module internal PartyProtocol =
    open Projection

    let private invalid message = raise (AnalysisProtocolError message)

    let private record (node: JsonNode) =
        match node with :? JsonObject as row -> row | _ -> invalid "Expected a party request object."

    let private stringValue (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, text when not (System.String.IsNullOrWhiteSpace text) -> text
            | _ -> invalid "Expected a nonempty party request string."
        | _ -> invalid "Expected a nonempty party request string."

    let private identifier node =
        let value = stringValue node
        if value.Length > 128 then invalid "Party identifiers may contain up to 128 characters."
        value

    let private rows minimum maximum (node: JsonNode) =
        match node with
        | :? JsonArray as data when data.Count >= minimum && data.Count <= maximum -> Seq.toList data
        | _ -> invalid $"Expected {minimum}–{maximum} party entries."

    type Candidate = { Id: string; Definition: string; Instance: string option; Fighter: string }
    type private Slot = { Actor: string; Choices: Candidate list }

    let private probabilityBounds = function
        | InverseEvidence.SeedResults seed -> Some(seed.SuccessLowerBound, seed.SuccessUpperBound)
        | InverseEvidence.ExactResult exact -> Some(exact.Summary.Value.SuccessLowerBound, exact.Summary.Value.SuccessUpperBound)
        | _ -> None

    let private executionError = function
        | InverseEvidence.Error _ -> true
        | InverseEvidence.SeedResults seed ->
            seed.Samples |> List.exists (fun (_, outcome) -> match outcome with InverseSampleOutcome.Error _ -> true | _ -> false)
        | InverseEvidence.ExactResult exact -> exact.Summary.Value.Error.Numerator <> 0I
        | _ -> false

    let private actorId (unit: ConfiguredUnit) = unit.Input.Participant.Combatant.Id

    let prepare validateDepth (baseline: Scenario)
            (assemble: (string * string * string * string) list -> Result<Scenario, Diagnostic>) (request: JsonObject) =
        let team = identifier request["teamId"]
        let allies = baseline.Units |> List.filter (fun unit -> unit.Input.Participant.Team = team)
        let allyIds = allies |> List.map actorId |> Set.ofList
        let knownActors = baseline.Units |> List.map actorId |> Set.ofList
        let instances =
            match request["baselineInstances"] with
            | null -> Map.empty
            | node ->
                record node |> Seq.map (fun pair ->
                    if not (allyIds.Contains pair.Key) then invalid "Baseline instances must belong to the selected team."
                    pair.Key, identifier pair.Value) |> Map.ofSeq
        let slots =
            rows 1 6 request["slots"] |> List.map (fun node ->
                let slot = record node
                let actor = identifier slot["actorId"]
                if not (allyIds.Contains actor) then invalid "Each slot must identify an existing participant on teamId."
                let choices =
                    rows 1 16 slot["candidates"] |> List.map (fun node ->
                        let row = record node
                        let fighter = stringValue row["fighter"]
                        if fighter.Length > 8192 then invalid "A fighter form may contain up to 8,192 characters."
                        validateDepth fighter
                        { Id = identifier row["id"]; Definition = identifier row["definitionId"]
                          Instance = if row["instanceId"] = null then None else Some(identifier row["instanceId"])
                          Fighter = fighter })
                if (List.distinctBy _.Id choices).Length <> choices.Length then invalid "Candidate IDs must be unique within a slot."
                { Actor = actor; Choices = choices })
        let replaceable = slots |> List.map _.Actor |> Set.ofList
        if replaceable.Count <> slots.Length then invalid "Each participant slot can appear only once."
        let fixedUnits = allies |> List.filter (fun unit -> not (replaceable.Contains(actorId unit)))
        let duplicateMode = identifier request["duplicates"]
        match duplicateMode with
        | "definition" | "allow" -> ()
        | "instance" ->
            if instances.Count <> allies.Length ||
               slots |> List.exists (fun slot -> slot.Choices |> List.exists (fun candidate -> candidate.Instance.IsNone)) then
                invalid "Instance uniqueness requires baseline IDs for the team and an instanceId for every candidate."
        | _ -> invalid "duplicates must be definition, instance, or allow."
        let key definition instance =
            match duplicateMode with
            | "definition" -> Some definition
            | "instance" -> instance
            | _ -> None
        let fixedKeys = fixedUnits |> List.choose (fun unit -> key unit.DefinitionId (Map.tryFind (actorId unit) instances))
        let total = slots |> List.fold (fun count slot -> count * int64 slot.Choices.Length) 1L
        if total > 256L then invalid "Party candidate space supports at most 256 combinations."
        let rec enumerate seen remaining = seq {
            match remaining with
            | [] -> yield []
            | slot :: rest ->
                for candidate in slot.Choices do
                    match key candidate.Definition candidate.Instance with
                    | Some id when Set.contains id seen -> ()
                    | id ->
                        let next = id |> Option.fold (fun used value -> Set.add value used) seen
                        for tail in enumerate next rest do yield (slot.Actor, candidate) :: tail
        }
        let legal =
            if (List.distinct fixedKeys).Length <> fixedKeys.Length then []
            else enumerate (Set.ofList fixedKeys) slots |> Seq.toList
        let assignment choices =
            let byActor = Map.ofList choices
            baseline.Units |> array (fun unit ->
                let actor = actorId unit
                let candidate = Map.tryFind actor byActor
                let definition = candidate |> Option.map _.Definition |> Option.defaultValue unit.DefinitionId
                let instance = match candidate with Some row -> row.Instance | None -> Map.tryFind actor instances
                obj ["actorId",str actor; "teamId",str unit.Input.Participant.Team; "definitionId",str definition
                     "instanceId",optional str instance; "candidateId",optional (fun row -> str row.Id) candidate])
        let scenario choices =
            choices |> List.map (fun (actor, candidate) -> actor, team, candidate.Definition, candidate.Fighter)
            |> assemble |> Result.mapError (fun error -> $"{error.Code}: {error.Message}")
        let instance choices actor =
            choices |> List.tryFind (fun (id, _) -> id = actor)
            |> function Some(_, candidate) -> candidate.Instance | None -> Map.tryFind actor instances
        total, legal, assignment, scenario, instance, knownActors

    let run engine validateDepth baseline assemble (request: JsonObject) =
        let summary = AnalysisProtocol.summarizeEvidence request
        let total, legal, assignment, scenario, instance, knownActors = prepare validateDepth baseline assemble request
        let maxCombinations =
            let cap = if request["budget"] = null then JsonObject() else record request["budget"]
            match cap["maxCombinations"] with
            | null -> 32
            | :? JsonValue as value ->
                match value.TryGetValue<int>() with
                | true, count when count >= 1 && count <= 128 -> count
                | _ -> invalid "Party maxCombinations must be between 1 and 128."
            | _ -> invalid "Expected a party combination limit."
        let selected = List.truncate maxCombinations legal
        let threshold, goals, eligible, evaluation, direction = AnalysisProtocol.readEvaluation baseline request (selected.Length + 1)
        let objective = record request["objective"]
        let stat =
            match stringValue objective["kind"] with
            | "success_probability" | "damage" -> None
            | ("attack" | "speed") as field ->
                let actor = identifier objective["actorId"]
                if not (knownActors.Contains actor) then invalid "Unknown objective actor."
                Some(actor, field)
            | _ -> invalid "Unknown party objective."
        let baselineDefinitions = baseline.Units |> List.map (fun unit -> actorId unit, unit.DefinitionId) |> Map.ofList
        let evaluate choices scenario =
            let assessed =
                scenario |> Result.bind (fun battle ->
                    AnalysisProtocol.evaluate battle threshold goals eligible evaluation
                    |> Result.map (fun (verdict, evidence, observed) -> battle, verdict, evidence, observed))
            let verdict, score, definite, evidence, observed =
                match assessed with
                | Error message -> Verdict.Unknown, None, false, InverseEvidence.Error message, array id []
                | Ok (battle, verdict, evidence, observed) ->
                    let score, definite =
                        match stat with
                        | Some(actor, field) ->
                            let unit = battle.Units |> List.find (fun unit -> actorId unit = actor)
                            let value =
                                if field = "attack" then Rational.ofInt unit.Input.Attack
                                else Rational.ofDecimal unit.Input.Participant.Combatant.Speed
                            Some value, true
                        | None when direction.IsSome ->
                            let score = AnalysisProtocol.damageScore evidence
                            score, score.IsSome
                        | None ->
                            match probabilityBounds evidence with
                            | Some(lower, upper) -> Some lower, lower = upper
                            | None -> None, false
                    verdict, score, definite, evidence, observed
            let label =
                if verdict = Verdict.Unknown && executionError evidence then "execution_error"
                else AnalysisProtocol.verdictLabel verdict evidence
            let changes = choices |> array (fun (actor, candidate) ->
                obj ["actorId",str actor; "beforeDefinitionId",str baselineDefinitions[actor]
                     "afterDefinitionId",str candidate.Definition; "candidateId",str candidate.Id
                     "beforeInstanceId",optional str (instance [] actor); "afterInstanceId",optional str candidate.Instance])
            let evidenceJson = AnalysisProtocol.inverseEvidence summary evidence
            let completed = evidenceJson["complete"].GetValue<bool>()
            (verdict, score, definite, completed),
            obj ["assignment",assignment choices; "changes",changes; "verdict",str label
                 "objective",optional rational score; "evidence",evidenceJson; "goalObservations",observed]
        let candidates = selected |> List.map (fun choices -> scenario choices |> evaluate choices)
        let best =
            candidates |> List.indexed |> List.fold (fun best (index, ((verdict, score, _, _), _)) ->
                match verdict, score, best with
                | Verdict.Yes, Some value, None -> Some(index, value)
                | Verdict.Yes, Some value, Some(_, old) when AnalysisProtocol.improves (defaultArg direction OptimizationDirection.Maximize) value old -> Some(index, value)
                | _ -> best) None
        let untested = List.skip selected.Length legal
        let proven =
            untested.IsEmpty && best.IsSome &&
            (candidates |> List.forall (fun ((verdict, _, definite, _), _) ->
                verdict = Verdict.No || (verdict = Verdict.Yes && definite)))
        let completed = candidates |> List.sumBy (fun ((_, _, _, done'), _) -> if done' then 1 else 0)
        obj ["kind",str "party_optimization"; "engine",str engine; "input",request.DeepClone()
             "baseline",evaluate [] (Ok baseline) |> snd; "candidates",array snd candidates
             "slotProduct",intNode (int total); "legalAssignments",intNode legal.Length
             "evaluatedCount",intNode candidates.Length; "completedCount",intNode completed
             "untestedCount",intNode untested.Length; "untested",array assignment untested
             "budgetExhausted",flag (not untested.IsEmpty)
             "bestIndex",optional (fst >> intNode) best; "isProvenOptimal",flag proven]
