module BattleLab.ConsoleAnalysisExamples

open BattleLab.Content
open BattleLab.Engine

let private printActions (actions: SearchAction list) =
    for step in actions do
        printfn "  %s %s burst=%d targets=%A" step.ActorId step.Choice.SkillId step.Choice.BurstLevel step.Choice.Targets

let private printStatistics (statistics: SearchStatistics) =
    printfn "Nodes=%d Paths=%d MaxDepth=%d ElapsedMs=%.3f Complete=%b"
        statistics.VisitedNodes statistics.CompletedPaths statistics.MaxDepthReached
        statistics.Elapsed.TotalMilliseconds (not statistics.NodeLimitReached)
    if statistics.NodeLimitReached then 3 else 0

let private result show = function
    | Ok report -> show report
    | Error error -> eprintfn "Analysis error: %A" error; 1

let private contact = function
    | UnquantifiedAttackHit(trace, target, _) -> Some(trace, target)
    | AttackHit hit when hit.Result.Context.Profile.Kind = AttackDamageKind ->
        hit.Result.Context.Origin |> Option.map (fun trace -> trace, hit.TargetId)
    | _ -> None

let private attacks accepts events =
    events |> List.choose contact
    |> List.choose (fun (trace, _) -> if accepts trace.Action.ActorId then Some trace.Id else None)
    |> Set.ofList |> Set.count |> decimal

let private beforeSelection accepts =
    List.takeWhile (function
        | SkillUsed trace -> not (trace.Action.Kind = Selected && accepts trace.Action.ActorId)
        | _ -> true)

let private printMeasurement label = function
    | None -> printfn "%s: no eligible completed path observed" label
    | Some (measurement: Measurement) ->
        printfn "%s=%M (%A)" label measurement.Value measurement.Path.End
        printActions measurement.Path.Actions
        printfn "%A" measurement.Path.FinalState

let private gimmick target (state: BattleState) limits simulation =
    let team = state.Units[target].Team
    let opponent actor = state.Units[actor].Team <> team
    let predicate (context: EvaluationContext) =
        context.Events
        |> beforeSelection ((=) target)
        |> List.skipWhile (function
            | StatusRemoved(id, "outerplane-immortality", _, Dispelled) when id = target -> false
            | _ -> true)
        |> List.exists (fun event ->
            contact event |> Option.exists (fun (trace, hit) -> hit = target && opponent trace.Action.ActorId))
    Analysis.find false { Scope = EvaluationScope.Ever; InWindow = (fun _ -> true); Predicate = predicate } limits simulation
    |> result (fun report ->
        printfn "Satisfied=%b MatchingPaths=%d" report.Satisfied report.MatchCount
        for label, matched in ["First found", report.FirstFound; "Minimum observed depth", report.MinimumDepth] do
            match matched with
            | Some found ->
                printfn "%s: depth=%d turn=%d (path end %A)" label found.At.Depth found.At.TurnsConsumed found.Path.End
                printActions found.At.Actions
                printfn "%A" found.At.State
            | None -> printfn "%s: no match observed" label
        printStatistics report.Statistics)

let private synergy actor limits simulation =
    let skillUses accepts (context: EvaluationContext) =
        context.Events |> List.sumBy (function
            | SkillUsed trace when trace.Action.ActorId = actor && accepts trace.Action.Choice -> 1m
            | _ -> 0m)
    let metrics =
        [ "Attacks", fun (context: EvaluationContext) -> attacks ((=) actor) context.Events
          "S3 uses", skillUses (fun choice -> choice.SkillId = "moonlight-heralding-dawn")
          "Burst uses", skillUses (fun choice -> choice.BurstLevel > 0) ]
    let mutable code = 0
    for label, metric in metrics do
        printfn "%s" label
        let exitCode =
            Analysis.measure false [] metric limits simulation
            |> result (fun report ->
                printMeasurement "Observed minimum" report.Minimum
                printMeasurement "Observed maximum" report.Maximum
                printStatistics report.Statistics)
        if exitCode = 1 || code = 0 then code <- exitCode
    code

let run name subject (seed: uint64) limits (simulation: Simulation) =
    let state = simulation.State
    printfn "Fixed seed=%d MaxDepth=%d MaxNodes=%A ScenarioTurnLimit=%d; results apply to these inputs and this battle model."
        seed limits.MaxDepth limits.MaxNodes simulation.TurnLimit
    match name with
    | "gimmick" when state.Units.ContainsKey subject -> gimmick subject state limits simulation
    | "synergy" when state.Units.ContainsKey subject -> synergy subject limits simulation
    | "potential" when state.Units |> Map.exists (fun _ unit -> unit.Team = subject) ->
        let ally actor = state.Units[actor].Team = subject
        let metric (context: EvaluationContext) = context.Events |> beforeSelection (ally >> not) |> attacks ally
        Analysis.optimize [] { Metric = metric; Direction = OptimizationDirection.Maximize } limits simulation
        |> result (fun report ->
            printfn "ProvenOptimal=%b" report.IsProvenOptimal
            printMeasurement "Best observed attacks before opponent selection" report.Best
            printStatistics report.Statistics)
    | _ ->
        eprintfn "Expected gimmick TARGET, synergy LUNA_ACTOR or potential TEAM."
        2
