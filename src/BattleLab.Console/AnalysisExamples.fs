module BattleLab.ConsoleAnalysisExamples

open BattleLab.Content
open BattleLab.Engine

let private printActions (actions: SearchAction list) =
    for step in actions do
        printfn "  %s %s burst=%d targets=%A" step.ActorId step.Choice.SkillId step.Choice.BurstLevel step.Choice.Targets

let private printStatistics (statistics: SearchStatistics) =
    printfn "Nodes=%d Paths=%d IncompletePaths=%d MaxDepth=%d ElapsedMs=%.3f Complete=%b"
        statistics.VisitedNodes statistics.CompletedPaths statistics.IncompletePaths statistics.MaxDepthReached
        statistics.Elapsed.TotalMilliseconds statistics.IsComplete
    if statistics.IsComplete then 0 else 3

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

let private synergy window actor limits simulation =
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
            let measure = window |> Option.map Analysis.measureWindow |> Option.defaultValue Analysis.measure
            measure false [] metric limits simulation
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
    | "synergy" when state.Units.ContainsKey subject -> synergy None subject limits simulation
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

let runWindow subject window (seed: uint64) limits (simulation: Simulation) =
    printfn "Fixed seed=%d MaxDepth=%d MaxNodes=%A; bounded synergy for %s." seed limits.MaxDepth limits.MaxNodes subject
    if simulation.State.Units.ContainsKey subject then synergy (Some window) subject limits simulation
    else eprintfn "Unknown actor %s." subject; 2

let private orderSweep strategy limits maxInputs (scenario: Scenario) =
    let variable actor field values = { ActorId = actor; Field = field; Values = values }
    let speed actor = variable actor (InputField.Stat SpeedStat) (InputValues.Discrete [80m; 120m])
    let gauge actor low high = variable actor InputField.InitialGauge (InputValues.Range(low, high, 20m))
    let combo (context: EvaluationContext) =
        match context.Actions with
        | [first; second; third] ->
            first.ActorId = "ame" && first.Choice.SkillId = "sacred-paw"
            && second.ActorId = "ame" && second.Choice.SkillId = "time-of-enlightenment"
            && second.Choice.BurstLevel = 2 && third.ActorId = "ally"
        | _ -> false
    let consumeBurst (context: EvaluationContext) =
        let beforeOther = context.Actions |> List.takeWhile (fun action -> action.ActorId = "ame")
        let next = context.Actions |> List.tryItem beforeOther.Length
        next |> Option.exists (fun action -> action.ActorId = "ally")
        && (beforeOther |> List.exists (fun action ->
            action.Choice.SkillId = "time-of-enlightenment" && action.Choice.BurstLevel = 2))
    let scope = PolicyScope.Actor "ame"
    let s3 = { SkillId = "sacred-paw"; BurstLevel = 0; Targets = [] }
    let burst = { SkillId = "time-of-enlightenment"; BurstLevel = 2; Targets = [] }
    let fixedPrefix steps =
        [{ Scope = scope; Policy = ActionPolicy.sequence scope steps ActionPolicy.Exhaustive UnavailableAction.Reject }]
    let policies, conditions =
        match strategy with
        | Some "combo" -> fixedPrefix [s3; burst], consumeBurst
        | Some "s2-first" -> fixedPrefix [burst], consumeBurst
        | Some _ -> [], consumeBurst
        | None -> [], combo
    let request =
        { Variables = [speed "ally"; gauge "ally" 20m 60m; speed "enemy"; gauge "enemy" 0m 20m]
          MaxCombinations = maxInputs; Limits = limits
          Window = Some { ThroughTime = None; StopAt = [WindowBoundary.TotalTurns 3L; WindowBoundary.BattleEnd] }
          Constraints = []; Goal = Some { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = conditions }
          Objective = { Direction = OptimizationDirection.Maximize
                        Metric = fun context -> if conditions context then 1m else 0m } }
    match Sweep.runWith policies request scenario with
    | Error error -> eprintfn "%s" error; 2
    | Ok report ->
        printfn "Fixed seed=%d Policy=%s; ally speed/gauge, enemy speed/gauge." scenario.Seed (defaultArg strategy "exhaustive exact combo")
        for variable, values in report.Candidates do printfn "%s %A: %A" variable.ActorId variable.Field values
        for row in report.Combinations do
            match row.Evaluation with
            | Error message -> printfn "%A invalid: %s" row.Values message
            | Ok item ->
                printfn "%A Exists=%A All=%A Min=%A Max=%A Nodes=%d Paths=%d Rejected=%d IncompletePaths=%d MaxDepth=%d ElapsedMs=%.3f Complete=%b"
                    row.Values item.Exists item.All (item.Minimum |> Option.map _.Value) (item.Maximum |> Option.map _.Value)
                    item.Statistics.VisitedNodes item.Statistics.CompletedPaths item.Statistics.PolicyRejectedPaths item.Statistics.IncompletePaths
                    item.Statistics.MaxDepthReached item.Statistics.Elapsed.TotalMilliseconds item.Statistics.IsComplete
                item.Witness |> Option.iter (fun witness -> printActions witness.At.Actions)
        printfn "Matching=%d Untested=%A Nodes=%A ElapsedMs=%.3f InputsComplete=%b PathsComplete=%b ProvenOptimal=%b"
            (Sweep.matching false report).Length report.UntestedCount report.VisitedNodes
            report.Elapsed.TotalMilliseconds report.InputsComplete report.PathsComplete report.IsProvenOptimal
        printfn "Best=%A" (report.Best |> Option.map (fun (values, measurement) -> values, measurement.Value))
        for variable, low, high in Sweep.extrema false report do
            printfn "Observed matching extrema %s %A: %M..%M" variable.ActorId variable.Field low high
        if report.InputsComplete && report.PathsComplete then 0 else 3

let runOrderSweep limits maxInputs scenario = orderSweep None limits maxInputs scenario

let runPolicySweep strategy limits maxInputs scenario = orderSweep (Some strategy) limits maxInputs scenario

let runIntervalSweep limits (scenario: Scenario) =
    let field = { ActorId = "a"; Field = InputField.InitialAp; Values = InputValues.Range(0m, 6m, 1m) }
    let goal (view: EvaluationContext) = view.State.Units["a"].ActionPoints = 0
    let request =
        { Variables = [field]; MaxCombinations = None; Limits = limits
          Window = Some { ThroughTime = None; StopAt = [WindowBoundary.TotalTurns 1L] }
          Constraints = []; Goal = Some { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = goal }
          Objective = { Direction = OptimizationDirection.Minimize; Metric = fun view -> decimal view.State.Units["a"].ActionPoints } }
    match Sweep.run request scenario with
    | Error error -> eprintfn "%s" error; 2
    | Ok report ->
        for row in report.Combinations do
            match row.Evaluation with
            | Error message -> printfn "%A invalid: %s" row.Values message
            | Ok item -> printfn "%A Exists=%A All=%A Nodes=%d" row.Values item.Exists item.All item.Statistics.VisitedNodes
        printfn "Intervals=%A Nodes=%A ElapsedMs=%.3f InputsComplete=%b PathsComplete=%b"
            (Sweep.intervals false report) report.VisitedNodes report.Elapsed.TotalMilliseconds report.InputsComplete report.PathsComplete
        if report.InputsComplete && report.PathsComplete then 0 else 3
