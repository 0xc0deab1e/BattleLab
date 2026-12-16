namespace BattleLab.Runtime

open System.Collections.Generic
open System.Text.Json.Nodes
open BattleLab.Engine
open BattleLab.Content

module internal JointProtocol =
    open Projection

    let private invalid message = raise (AnalysisProtocolError message)

    let private runCore includeResources engine validateDepth baseline assemble (request: JsonObject) =
        let party =
            match request["party"] with
            | :? JsonObject as row -> row
            | _ -> invalid "Expected a party configuration."
        let _, parties, assignment, configure, instance, _ = PartyProtocol.prepare validateDepth baseline assemble party
        let strategy =
            match request["strategy"] with
            | null -> "joint"
            | :? JsonValue as value ->
                match value.TryGetValue<string>() with
                | true, ("joint" | "party_first" | "gear_first" | "alternating" as name) -> name
                | _ -> invalid "Unknown joint search strategy."
            | _ -> invalid "Expected a joint search strategy."
        let cap =
            match request["budget"] with
            | null -> JsonObject()
            | :? JsonObject as row -> row
            | _ -> invalid "Expected a joint search budget."
        let maximum =
            match cap["maxCombinations"] with
            | null -> 32
            | :? JsonValue as node ->
                match node.TryGetValue<int>() with
                | true, count when count > 0 && count <= 128 -> count
                | _ -> invalid "Joint maxCombinations must be between 1 and 128."
            | _ -> invalid "Expected a joint combination limit."

        // Enumerate structurally valid assignments before inspecting full loadouts.
        let inventory = GearProtocol.readInventory request
        let mutable product = 0I
        let team = party["teamId"].GetValue<string>()
        let candidates =
            parties |> List.indexed |> List.collect (fun (partyIndex, partyChoices) ->
                let scenario = configure partyChoices |> function Ok battle -> battle | Error error -> invalid error
                let actors =
                    scenario.Units
                    |> List.filter (fun unit -> unit.Input.Participant.Team = team)
                    |> array (fun unit ->
                        let actor = unit.Input.Participant.Combatant.Id
                        let owner = instance partyChoices actor |> Option.defaultWith (fun () -> invalid "Each allied participant requires an owned instance ID.")
                        obj ["actorId", str actor; "characterId", str owner])
                let _, total, _, choices, _, project, placement, equipmentIds, evaluate, determinate = GearProtocol.prepare true inventory scenario actors request
                product <- product + total
                if product > 4096I then invalid "The joint slot product exceeds 4,096 combinations."
                let assigned = assignment partyChoices
                choices |> List.map (fun choice ->
                    let resources = if includeResources then equipmentIds choice else Set.empty
                    partyIndex, choice, placement choice, assigned, project choice, resources, evaluate, determinate))
            |> List.toArray

        let threshold, goals, eligible, evaluation, direction =
            AnalysisProtocol.readEvaluation baseline request (min maximum candidates.Length)
        let summary = AnalysisProtocol.summarizeEvidence request
        let order = defaultArg direction OptimizationDirection.Maximize
        let results = Dictionary<int, GearProtocol.LoadoutFit * ((Verdict * Rational option * InverseEvidence) * JsonNode) option * JsonNode>()
        let evaluate index =
            match results.TryGetValue index with
            | true, (_, row, _) -> Option.map fst row
            | false, _ when results.Count < maximum ->
                let _, gear, _, _, _, _, run, _ = candidates[index]
                let fit, result, spec = run summary (threshold, goals, eligible, evaluation, direction) gear
                results.Add(index, (fit, result, spec))
                Option.map fst result
            | _ -> None

        let better left right =
            match left, right with
            | Some(Verdict.Yes, Some value, _), Some(Verdict.Yes, Some previous, _) -> AnalysisProtocol.improves order value previous
            | Some(Verdict.Yes, Some _, _), _ -> true
            | _ -> false

        let searchBetter left right =
            match left, right with
            | Some(Verdict.No, Some value, _), Some(Verdict.No, Some previous, _) -> AnalysisProtocol.improves order value previous
            | Some(Verdict.No, Some _, _), None -> true
            | _ -> better left right

        let indices = [| 0 .. candidates.Length - 1 |]
        let axis same anchor =
            indices |> Array.fold (fun best index ->
                if same candidates[anchor] candidates[index] && searchBetter (evaluate index) (evaluate best) then index else best) anchor
        let sameParty (party, _, _, _, _, _, _, _) (other, _, _, _, _, _, _, _) = party = other
        let sameGear (_, _, gear, _, _, _, _, _) (_, _, other, _, _, _, _, _) = gear = other
        let rec alternate anchor =
            let next = axis sameParty (axis sameGear anchor)
            if next <> anchor && searchBetter (evaluate next) (evaluate anchor) then alternate next
        if candidates.Length > 0 then
            match strategy with
            | "party_first" -> axis sameParty (axis sameGear 0) |> ignore
            | "gear_first" -> axis sameGear (axis sameParty 0) |> ignore
            | "alternating" -> alternate 0
            | _ -> indices |> Array.iter (evaluate >> ignore)

        let best =
            indices |> Array.fold (fun best index ->
                match results.TryGetValue index, best with
                | (true, (_, Some(result, _), _)), None when better (Some result) None -> Some index
                | (true, (_, Some(result, _), _)), Some prior when better (Some result) (evaluate prior) -> Some index
                | _ -> best) None
        let project index =
            let partyIndex, _, _, partyAssignment, gearAssignment, resources, _, _ = candidates[index]
            obj ["index", intNode index; "partyIndex", intNode partyIndex
                 "party", partyAssignment.DeepClone(); "gear", gearAssignment.DeepClone()
                 if includeResources then "equippedItemIds", array (string >> str) resources]
        let evaluated = indices |> Array.filter results.ContainsKey
        let untested = indices |> Array.filter (results.ContainsKey >> not)
        let proven =
            untested.Length = 0 && best.IsSome &&
            (evaluated |> Array.forall (fun index ->
                let _, _, _, _, _, _, _, determinate = candidates[index]
                match results[index] with
                | GearProtocol.Rejected, _, _ -> true
                | GearProtocol.Evaluatable, Some(result, _), _ -> determinate result
                | _ -> false))
        obj ["kind", str "joint_optimization"; "engine", str engine; "strategy", str strategy
             "candidateAssignments", intNode candidates.Length; "evaluatedCount", intNode evaluated.Length
             "maxCombinations", intNode maximum; "budgetExhausted", flag (untested.Length > 0 && evaluated.Length = maximum)
             "untested", array project untested; "bestIndex", optional intNode best; "isProvenOptimal", flag proven
             "candidates", evaluated |> array (fun index ->
                 let row = project index
                 let fit, result, spec = results[index]
                 if includeResources then
                     let _, _, _, _, _, _, _, determinate = candidates[index]
                     let known = fit = GearProtocol.Evaluatable && (result |> Option.exists (fst >> determinate))
                     row["determinate"] <- flag known
                 let label =
                     match fit with
                     | GearProtocol.Rejected -> "rejected"
                     | GearProtocol.Unconfirmed -> "unconfirmed"
                     | GearProtocol.Evaluatable -> "evaluatable"
                 row["loadoutStatus"] <- str label
                 row["result"] <- result |> Option.map snd |> Option.defaultValue null
                 if result.IsNone then row["specEvidence"] <- spec
                 row)]

    let run engine = runCore false engine
    let runWithResources engine = runCore true engine
