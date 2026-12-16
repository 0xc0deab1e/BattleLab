namespace BattleLab.Runtime

open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine

module internal MultiPartyProtocol =
    open Projection
    open AnalysisProtocol

    type private Candidate =
        { Index: int
          Characters: Set<string>
          Equipment: Set<string>
          Row: JsonNode }

    type private Battle =
        { Name: string
          Weight: Rational
          Candidates: Candidate list
          IndependentBest: int option
          Evaluations: int }

    type private Result =
        { Status: string
          Score: Rational option
          Successes: int
          Determinate: bool }

    let private invalid message = raise (AnalysisProtocolError message)
    let private elements (node: JsonNode) = node.AsArray() |> Seq.toList
    let private value (node: JsonNode) = node.GetValue<string>()
    let private addWeighted (weight: Rational) (score: Rational) (total: Rational) =
        let denominator = weight.Denominator * score.Denominator
        Rational.tryCreate
            (total.Numerator * denominator + weight.Numerator * score.Numerator * total.Denominator)
            (total.Denominator * denominator)
    let private reuse key config =
        match text key config with
        | "allow" -> true
        | "forbid" -> false
        | _ -> invalid $"Expected {key} to be allow or forbid."

    let private readBattle (evaluate: JsonObject -> JsonNode) node =
        let row = objectValue node
        let name = text "id" row
        let weight = if isNull row["weight"] then Rational.ofInt 1 else AnalysisProtocol.rational row["weight"]
        let request = objectValue row["request"] |> _.DeepClone() |> _.AsObject()
        let team = text "teamId" (objectValue request["party"])
        request["strategy"] <- str "joint"
        let joint = evaluate request
        let candidates =
            elements joint["candidates"] @ elements joint["untested"]
            |> List.map (fun candidate ->
                let owned =
                    elements candidate["party"] |> List.choose (fun unit ->
                        if value unit["teamId"] = team then Some(value unit["instanceId"]) else None)
                { Index = candidate["index"].GetValue<int>(); Characters = Set.ofList owned
                  Equipment = elements candidate["equippedItemIds"] |> List.map value |> Set.ofList
                  Row = candidate })
            |> List.sortBy _.Index
        { Name = name; Weight = weight; Candidates = candidates
          IndependentBest = if isNull joint["bestIndex"] then None else Some(joint["bestIndex"].GetValue<int>())
          Evaluations = joint["evaluatedCount"].GetValue<int>() }

    let private conflict allowCharacters allowEquipment candidates =
        let repeated key =
            let sets = List.map key candidates
            (sets |> List.sumBy Set.count) > (Set.unionMany sets |> Set.count)
        if not allowCharacters && repeated _.Characters then Some "character_reuse"
        elif not allowEquipment && repeated _.Equipment then Some "equipment_reuse"
        else None

    let private assess goal (battles: Battle list) candidates =
        let hasStatus label (candidate: Candidate) =
            not (isNull candidate.Row["loadoutStatus"]) && value candidate.Row["loadoutStatus"] = label
        let outcomes = candidates |> List.map (fun candidate -> candidate.Row["result"])
        let verdicts = outcomes |> List.map (fun row -> if isNull row then "unknown" else value row["verdict"])
        let successes = verdicts |> List.filter ((=) "success") |> List.length
        let allSuccess = successes = battles.Length
        let determinate = candidates |> List.forall (fun candidate ->
            not (isNull candidate.Row["determinate"]) && candidate.Row["determinate"].GetValue<bool>())
        let result status score = { Status = status; Score = score; Successes = successes; Determinate = determinate }
        let reject reason = { result reason None with Determinate = true }
        if List.exists (hasStatus "rejected") candidates then reject "loadout_rejected"
        elif goal <> "success_count" && List.contains "failure" verdicts then
            let knownFailure = List.zip verdicts candidates |> List.exists (fun (verdict, candidate) ->
                verdict = "failure" && not (isNull candidate.Row["determinate"]) && candidate.Row["determinate"].GetValue<bool>())
            { result "goal_failed" None with Determinate = knownFailure }
        elif candidates |> List.exists (fun candidate -> isNull candidate.Row["loadoutStatus"]) then result "unexplored_battle" None
        elif verdicts |> List.exists (fun verdict -> verdict <> "success" && verdict <> "failure") then result "indeterminate" None
        else
            let score =
                match goal with
                | "all_success" when allSuccess -> Some(Rational.ofInt 1)
                | "success_count" -> Some(Rational.ofInt successes)
                | "sum" ->
                    (Some(Rational.ofInt 0), List.zip battles outcomes)
                    ||> List.fold (fun total (battle, row) ->
                        if isNull row["objective"] then None
                        else total |> Option.bind (addWeighted battle.Weight (AnalysisProtocol.rational row["objective"])))
                | _ -> None
            result (if score.IsSome then "scored" else "indeterminate") score

    let run engine evaluate (request: JsonObject) =
        let goal = text "goal" request
        if not (List.contains goal ["all_success"; "success_count"; "sum"]) then invalid "Unknown multi-party goal."
        let allowCharacters = reuse "characterReuse" request
        let allowEquipment = reuse "equipmentReuse" request
        let maximum = optional "maxAssignments" (integer 1 4096) request |> Option.defaultValue 4096
        let input = rows "battles" 2 8 request
        let ids = input |> List.map (objectValue >> text "id")
        if (Set.ofList ids).Count <> ids.Length then invalid "Use distinct battle IDs."
        let battles = input |> List.map (readBattle evaluate)
        let product = battles |> List.fold (fun count battle -> count * bigint battle.Candidates.Length) 1I
        if product > 4096I then invalid "The multi-party assignment product exceeds 4,096 combinations."
        let rec combinations = function
            | [] -> [ [] ]
            | battle :: remaining ->
                let suffixes = combinations remaining
                [ for candidate in battle.Candidates do for suffix in suffixes do yield candidate :: suffix ]
        let mutable visited = 0
        let result candidates =
            match conflict allowCharacters allowEquipment candidates with
            | Some reason -> { Status = reason; Score = None; Successes = 0; Determinate = true }
            | None -> assess goal battles candidates
        let limited candidates =
            match conflict allowCharacters allowEquipment candidates with
            | Some _ -> result candidates
            | None when visited < maximum ->
                visited <- visited + 1
                result candidates
            | None -> { Status = "unexplored_assignment"; Score = None; Successes = 0; Determinate = false }
        let legalSpace = if product = 0I then [] else combinations battles
        let plans = legalSpace |> List.mapi (fun index candidates -> index, candidates, limited candidates)
        let project (index, candidates, outcome) =
            obj ["index", intNode index; "status", str outcome.Status; "successfulBattles", intNode outcome.Successes
                 "score", Projection.optional Projection.rational outcome.Score; "determinate", flag outcome.Determinate
                 "choices", List.zip battles candidates |> array (fun (battle, candidate) ->
                     obj ["battleId", str battle.Name; "candidateIndex", intNode candidate.Index])]
        let independent =
            battles |> List.choose (fun battle ->
                battle.IndependentBest |> Option.map (fun index -> battle.Candidates |> List.find (fun candidate -> candidate.Index = index)))
        let best =
            plans |> List.fold (fun best (index, _, outcome) ->
                match outcome.Score, best with
                | Some score, None -> Some(index, score)
                | Some score, Some(_, prior) when AnalysisProtocol.improves OptimizationDirection.Maximize score prior -> Some(index, score)
                | _ -> best) None
        obj ["kind", str "multi_party_optimization"; "engine", str engine; "goal", str goal
             "candidateAssignments", intNode (int product); "visitedAssignments", intNode visited
             "assignments", array project plans; "bestIndex", Projection.optional (fst >> intNode) best
             "isProvenOptimal", flag (best.IsSome && List.forall (fun (_, _, row) -> row.Determinate) plans)
             "independentBest", (if independent.Length = battles.Length then project (-1, independent, result independent) else null)
             "battles", battles |> array (fun battle ->
                 obj ["id", str battle.Name; "evaluations", intNode battle.Evaluations
                      "candidates", array (fun candidate -> candidate.Row.DeepClone()) battle.Candidates])]
