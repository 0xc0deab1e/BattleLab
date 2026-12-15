namespace BattleLab.Runtime

open System
open System.Collections.Generic
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine

module internal BoundaryProtocol =
    open Projection

    let private invalid message = raise (AnalysisProtocolError message)

    type private Trace =
        { Events: BattleEvent array
          State: BattleState
          End: PathEnd
          Actions: SearchAction list
          Damage: DamageCoverage
          Options: (string * (string * int * bool) list) list }

    type private Point =
        { Index: int
          Lower: Rational
          Upper: Rational
          Complete: bool
          Samples: (uint64 * Verdict * Trace option) list }

    let private trace options (history: SearchHistory) =
        { Events = history.Checkpoints |> Seq.collect _.Events |> Seq.toArray
          State = history.Path.FinalState; End = history.Path.End
          Actions = history.Path.Actions; Damage = history.Path.DamageCoverage; Options = options }

    let private actionSignature (item: SearchAction) =
        item.ActorId, item.Choice

    // Path changes use action identity and resource, settlement and survival results.
    // Event payloads are compared separately for the replay difference.
    let private signature (row: Point) =
        row.Samples |> List.map (fun (_, verdict, sample) ->
            let details = sample |> Option.map (fun value ->
                let units =
                    value.State.Order |> List.map (fun id ->
                        let unit = value.State.Units[id]
                        id, unit.Hp, unit.IsDead, unit.ActionPoints, unit.Cooldowns)
                let kinds = value.Events |> Array.map (fun item -> ((event item)["kind"]).GetValue<string>())
                value.End, List.map actionSignature value.Actions, value.Damage, value.State.TeamChainPoints, units, kinds, value.Options)
            verdict, details)

    let private delta (before: Rational) (after: Rational) =
        Rational.tryCreate (after.Numerator * before.Denominator - before.Numerator * after.Denominator)
            (after.Denominator * before.Denominator) |> Option.get

    let run engine (scenario: Scenario) (request: JsonObject) =
        let additional field row =
            match field with
            | "equipment" -> InputField.Equipment(AnalysisProtocol.text "equipmentId" row)
            | "initial_hp" -> InputField.InitialHp
            | "max_hp" -> InputField.MaxHp
            | "growth" -> InputField.Growth
            | _ -> invalid "Unsupported boundary input field."
        let axis = AnalysisProtocol.variableWith additional request["variable"]
        if not (scenario.Units |> List.exists (fun unit -> unit.Input.Participant.Combatant.Id = axis.ActorId)) then
            invalid "Unknown boundary participant."
        let values =
            match axis.Values with
            | InputValues.Discrete values -> values |> List.distinct |> List.sort |> List.toArray
            | _ -> invalidOp "The protocol resolves finite values."
        if values.Length < 2 then invalid "Provide at least two distinct grid values."
        let cap =
            if request["budget"] = null then JsonObject()
            else AnalysisProtocol.objectValue request["budget"]
        let count = min values.Length (AnalysisProtocol.optional "maxCombinations" (AnalysisProtocol.integer 2 256) cap |> Option.defaultValue 16)
        let strategy =
            match AnalysisProtocol.optional "strategy" AnalysisProtocol.text request with
            | None | Some "uniform" -> "uniform"
            | Some "adaptive" -> "adaptive"
            | _ -> invalid "Unknown boundary strategy."
        let threshold, goals, eligible, requestEvaluation, _ = AnalysisProtocol.readEvaluation scenario request count
        let experiment =
            match requestEvaluation with
            | AnalysisProtocol.SeedEvaluation(experiment, _) -> experiment
            | _ -> invalid "Battle boundaries currently require Seed mode."
        let seeds =
            match experiment.Seeds with
            | SeedSet.Explicit values -> values
            | _ -> invalidOp "The protocol requests explicit seeds."
        if int64 seeds.Length * int64 count * int64 experiment.Limits.MaxDepth > 8192L then
            invalid "Boundary replay budget exceeds 8,192 candidate-Seed turns."
        let selected = List.truncate (defaultArg experiment.MaxSeeds seeds.Length) seeds
        let ratio (value: int) = Rational.tryCreate (bigint value) (bigint seeds.Length) |> Option.get
        let evaluate index =
            let battle =
                Sweep.configureScenario [axis] [values[index]] scenario
                |> function Ok value -> value | Error message -> invalid message
            let samples =
                selected |> List.map (fun seed ->
                    let mutable witness = None
                    let decisions = ResizeArray<_>()
                    let mode =
                        match experiment.Mode with
                        | SeedMode.Single select ->
                            SeedMode.Single(fun context ->
                                decisions.Add(context.Turn.ActorId, context.Options |> List.map (fun option ->
                                    option.SkillId, option.BurstLevel, option.Available))
                                select context)
                        | _ -> invalidOp "Boundary tracing requires one policy."
                    let eligibility history =
                        witness <- Some(trace (List.ofSeq decisions) history)
                        eligible history
                    let run = AnalysisProtocol.SeedEvaluation({ experiment with Seeds = SeedSet.Explicit [seed]; MaxSeeds = Some 1; Mode = mode }, false)
                    let answer =
                        AnalysisProtocol.evaluate battle threshold goals eligibility run
                        |> function
                            | Ok(_, InverseEvidence.SeedResults sample, _) ->
                                match sample.Samples with
                                | [_, InverseSampleOutcome.Success] when sample.Complete -> Verdict.Yes
                                | [_, InverseSampleOutcome.Failure] when sample.Complete -> Verdict.No
                                | _ -> Verdict.Unknown
                            | _ -> Verdict.Unknown
                    seed, answer, witness)
            let successes = samples |> List.sumBy (fun (_, answer, _) -> if answer = Verdict.Yes then 1 else 0)
            let failures = samples |> List.sumBy (fun (_, answer, _) -> if answer = Verdict.No then 1 else 0)
            { Index = index; Lower = ratio successes; Upper = ratio (seeds.Length - failures)
              Complete = successes + failures = seeds.Length; Samples = samples }

        let points = SortedDictionary<int, Point * _>()
        let add index =
            let point = evaluate index
            points.Add(index, (point, signature point))
        if strategy = "uniform" then
            for slot in 0 .. count - 1 do add (slot * (values.Length - 1) / (count - 1))
        else
            add 0
            add (values.Length - 1)
            while points.Count < count do
                let left, right =
                    points.Values |> Seq.pairwise
                    |> Seq.filter (fun ((left, _), (right, _)) -> right.Index - left.Index > 1)
                    |> Seq.maxBy (fun ((left, a), (right, b)) ->
                        (if a <> b then 1 else 0), right.Index - left.Index, -left.Index)
                add ((fst left).Index + ((fst right).Index - (fst left).Index) / 2)

        let definitions = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit.DefinitionId) |> Map.ofList
        let decimalNode (value: decimal) = str (value.ToString(Globalization.CultureInfo.InvariantCulture))
        let difference (before: Trace) (after: Trace) =
            let a = Array.map event before.Events
            let b = Array.map event after.Events
            let different =
                seq { 0 .. max a.Length b.Length - 1 }
                |> Seq.tryFind (fun index ->
                    index >= a.Length || index >= b.Length || not (JsonNode.DeepEquals(a[index], b[index])))
            different |> Option.map (fun index ->
                obj ["index", intNode index
                     "before", (if index < a.Length then a[index] else null)
                     "after", (if index < b.Length then b[index] else null)])
        let sampleTrace seed (row: Trace) =
            obj ["events", array event row.Events
                 "state", state definitions seed scenario.MaxTurns row.State
                 "damageCoverage", damageCoverage row.Damage; "end", str (sprintf "%A" row.End)
                 "decisions", row.Options |> array (fun (actor, options) ->
                     obj ["actorId", str actor; "options", options |> array (fun (skill, burst, available) ->
                         obj ["skillId", str skill; "burstLevel", intNode burst; "available", flag available])])]
        let point (row: Point) =
            obj ["index", intNode row.Index; "value", decimalNode values[row.Index]
                 "successLowerBound", rational row.Lower; "successUpperBound", rational row.Upper; "complete", flag row.Complete
                 "samples", row.Samples |> array (fun (seed, status, replay) ->
                     obj ["seed", str (string seed); "goal", verdict status; "replay", optional (sampleTrace seed) replay])]
        let pairs = points.Values |> Seq.pairwise |> Seq.toList
        let boundaries =
            pairs |> List.choose (fun ((left, before), (right, after)) ->
                if before = after then None
                else
                    let complete = left.Complete && right.Complete
                    Some(obj ["beforeIndex", intNode left.Index; "afterIndex", intNode right.Index
                              "provenOnGrid", flag (complete && right.Index = left.Index + 1)
                              "successDelta", (if complete then rational (delta left.Lower right.Lower) else null)
                              "firstEventDifferences", List.zip left.Samples right.Samples |> array (fun ((seed, _, a), (_, _, b)) ->
                                  let diff = Option.map2 difference a b |> Option.flatten
                                  obj ["seed", str (string seed); "event", optional id diff])]))
        obj ["kind", str "battle_boundaries"; "engine", str engine; "strategy", str strategy
             "grid", array decimalNode values; "evaluatedCount", intNode points.Count; "candidates", points.Values |> array (fst >> point)
             "boundaries", array id boundaries
             "unresolved", pairs |> Seq.choose (fun ((left, _), (right, _)) ->
                 if not left.Complete || not right.Complete || right.Index > left.Index + 1 then
                     Some(obj ["beforeIndex", intNode left.Index; "afterIndex", intNode right.Index])
                 else None) |> array id
             "untested", [0 .. values.Length - 1] |> List.filter (points.ContainsKey >> not) |> array intNode
             "complete", flag (points.Count = values.Length && (points.Values |> Seq.forall (fst >> _.Complete)))]
