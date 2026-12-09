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
    if statistics.PathsWithUnquantifiedDamage > 0 then
        printfn "PathsWithUnquantifiedDamage=%d" statistics.PathsWithUnquantifiedDamage
    if statistics.IsComplete then 0 else 3

let private result show = function
    | Ok report -> show report
    | Error error -> eprintfn "Analysis error: %A" error; 1

let private contact = function
    | UnquantifiedAttackHit(trace, target, _)
    | CriticalAttackContact(trace, target, _, _)
    | PolicyAttackContact(trace, target, _, _, _) -> Some(trace, target)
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

let private orderRequest strategy limits maxInputs =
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
    policies, request

let private orderSweep strategy limits maxInputs (scenario: Scenario) =
    let policies, request = orderRequest strategy limits maxInputs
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

let runExpectimax mode actor attemptCap splitCap limits scenario =
    let first (context: PolicyContext) = Seq.tryHead context.Choices
    let ap (context: EvaluationContext) = decimal context.State.Units[actor].ActionPoints
    let order = mode = "ame"
    let window, goal =
        if order then
            let _, request = orderRequest (Some "exhaustive") limits None
            request.Window, request.Goal.Value
        else None, { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun context -> ap context >= 100m }
    let purpose =
        if mode = "score" then
            ExpectimaxPurpose.Metric({ Metric = ap; Direction = OptimizationDirection.Maximize }, 0m, 0m, None)
        else ExpectimaxPurpose.GoalProbability
    let request =
        { Settings = { SearchSettings.Default with Window = window }; Optimize = PolicyScope.Actor actor
          Other = first; Limits = limits; Budget = { MaxAttempts = attemptCap; MaxSplits = splitCap }
          Goal = goal; Constraints = []; Purpose = purpose }
    let fraction (value: Rational) = $"{value.Numerator}/{value.Denominator}"
    let show = Option.map fraction >> Option.defaultValue "unknown"
    match Expectimax.run request scenario with
    | Error message -> eprintfn "%s" message; 2
    | Ok report ->
        for decision in report.FirstDecisions do
            printfn "First actor=%s observed-prefix=%A selected=%A ties=%A proven=%b"
                decision.Turn.ActorId decision.Route decision.Selected decision.Tied decision.IsChoiceProven
            for choice, node in decision.Candidates do
                printfn "  %s burst=%d targets=%A value=%s bounds=[%s,%s]"
                    choice.SkillId choice.BurstLevel choice.Targets (show node.SelectedValue)
                    (show node.Bounds.Lower) (show node.Bounds.Upper)
        let selected = report.Selected
        if selected.UnquantifiedDamageMass.Numerator > 0I then
            printfn "UnquantifiedDamageMass=%s" (fraction selected.UnquantifiedDamageMass)
        printfn "Value=%s Bounds=[%s,%s] ProvenOptimal=%b ExplorationComplete=%b"
            (show selected.Expectation) (show report.Root.Bounds.Lower) (show report.Root.Bounds.Upper)
            report.IsProvenOptimal report.ExplorationComplete
        printfn "Success=%s Failure=%s Rejected=%s Excluded=%s Unexplored=%s Error=%s Scores=%A"
            (fraction selected.Success) (fraction selected.Failure) (fraction selected.Rejected) (fraction selected.Excluded)
            (fraction selected.Unexplored) (fraction selected.Error)
            (selected.Scores |> List.map (fun (score, weight) -> score, fraction weight))
        printfn "Attempts=%d ChoiceNodes=%d Splits=%d ElapsedMs=%.3f"
            report.Statistics.Attempts report.Statistics.ChoiceNodes report.Statistics.Splits report.Statistics.Elapsed.TotalMilliseconds
        for message in report.Statistics.ErrorMessages do eprintfn "Execution error: %s" message
        for leaf in selected.Leaves |> List.truncate 4 do
            printfn "Representative %s %A" (fraction leaf.Weight) leaf.Disposition
            leaf.History |> Option.iter (fun history -> printActions history.Path.Actions)
        if order then
            for strategy in ["combo"; "s2-first"] do
                let policies, _ = orderRequest (Some strategy) limits None
                let fixedRequest =
                    { Settings = { request.Settings with Policies = policies }; Mode = ExactMode.Single first
                      Limits = limits; Budget = request.Budget; Goal = goal; Constraints = []
                      Metric = (fun _ -> 0m); RetainLeaves = false }
                match ExactAnalysis.run fixedRequest scenario with
                | Ok fixedReport -> printfn "%s Success=%s" strategy (fraction fixedReport.Summary.Value.Success)
                | Error error -> eprintfn "%s: %s" strategy error
        if report.IsProvenOptimal then 0 else 3

let runExpectiminimax actor attack defense attemptCap splitCap limits (scenario: Scenario) =
    let exists predicate = scenario.Units |> List.exists (fun unit -> predicate unit.Input.Participant)
    if attack = defense || not (exists (fun participant -> participant.Combatant.Id = actor))
       || not (exists (fun participant -> participant.Team = attack))
       || not (exists (fun participant -> participant.Team = defense)) then
        eprintfn "Provide a known score actor and two distinct scenario teams."
        2
    else
        let ap (context: EvaluationContext) = decimal context.State.Units[actor].ActionPoints
        let maxTeam = { Scope = PolicyScope.Team attack; Role = RolePolicy.Max }
        let minTeam = { Scope = PolicyScope.Team defense; Role = RolePolicy.Min }
        let baseRequest: ExpectiminimaxRequest =
            { Settings = SearchSettings.Default; Roles = []; Other = fun context -> Seq.tryHead context.Choices
              Limits = limits; Budget = { MaxAttempts = attemptCap; MaxSplits = splitCap }
              Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun view -> ap view >= 100m }
              Constraints = []
              Purpose = ExpectimaxPurpose.Metric({ Metric = ap; Direction = OptimizationDirection.Maximize }, 0m, 0m, None) }
        let fraction (value: Rational) = $"{value.Numerator}/{value.Denominator}"
        let show = Option.map fraction >> Option.defaultValue "unknown"
        let configurations =
            ["Fixed/Fixed", []; "MAX/Fixed", [maxTeam]; "Fixed/MIN", [minTeam]; "MAX/MIN", [maxTeam; minTeam]]
        configurations |> List.fold (fun code (label, roles) ->
            match Expectiminimax.run { baseRequest with Roles = roles } scenario with
            | Error message -> eprintfn "%s %s" label message; 2
            | Ok report ->
                let bounds (node: ExpectimaxNode) = $"[{show node.Bounds.Lower},{show node.Bounds.Upper}]"
                printfn "%s AP=%s Bounds=%s Proven=%b Complete=%b Attempts=%d Nodes=%d Splits=%d ElapsedMs=%.3f"
                    label (show report.Selected.Expectation) (bounds report.Root) report.IsProvenOptimal report.ExplorationComplete
                    report.Statistics.Attempts report.Statistics.ChoiceNodes report.Statistics.Splits report.Statistics.Elapsed.TotalMilliseconds
                for point in report.FirstDecisions do
                    printfn "  %A %s selected=%A ties=%A observed-prefix=%A" point.Role point.Turn.ActorId point.Selected point.Tied point.Route
                    for choice, child in point.Candidates do
                        printfn "    %s burst=%d targets=%A value=%s bounds=%s" choice.SkillId choice.BurstLevel choice.Targets (show child.SelectedValue) (bounds child)
                let selected = report.Selected
                if selected.UnquantifiedDamageMass.Numerator > 0I then
                    printfn "  UnquantifiedDamageMass=%s" (fraction selected.UnquantifiedDamageMass)
                printfn "  Success=%s Failure=%s Rejected=%s Excluded=%s Unexplored=%s Error=%s Distribution=%A"
                    (fraction selected.Success) (fraction selected.Failure) (fraction selected.Rejected) (fraction selected.Excluded)
                    (fraction selected.Unexplored) (fraction selected.Error)
                    (selected.Scores |> List.map (fun (score, weight) -> score, fraction weight))
                for leaf in selected.Leaves |> List.distinctBy _.Disposition |> List.truncate 4 do
                    printfn "  Representative %s %A" (fraction leaf.Weight) leaf.Disposition
                    leaf.History |> Option.iter (fun history -> printActions history.Path.Actions)
                for message in report.Statistics.ErrorMessages do eprintfn "Execution error: %s" message
                if code <> 0 then code elif report.IsProvenOptimal then 0 else 3) 0

let runRecordedPlan mode scope count depth (scenario: Scenario) =
    let prefix = defaultArg count scenario.Actions.Length
    if prefix > scenario.Actions.Length || (mode = "decision" && scope <> "all")
       || (scope <> "all" && not (scenario.Units |> List.exists (fun unit -> unit.Input.Participant.Combatant.Id = scope))) then
        eprintfn "Check the plan prefix length and actor scope. Restored decisions require the global prefix."
        2
    else
        let scope = if scope = "all" then PolicyScope.Battle else PolicyScope.Actor scope
        let fixedPlan = count.IsNone && scope = PolicyScope.Battle
        let afterward = if fixedPlan then ActionPolicy.Filtered(fun _ -> false) else ActionPolicy.Exhaustive
        let policy = RecordedPlan.binding scope (List.take prefix scenario.Actions) afterward
        let limits = { MaxDepth = depth; MaxNodes = Some 50000 }
        let settings = { SearchSettings.Default with Policies = [policy] }
        let select (context: PolicyContext) = Seq.tryHead context.Choices
        let goal =
            { Scope = EvaluationScope.Final; InWindow = fun _ -> true
              Predicate = fun context -> context.End <> Some PathEnd.PolicyRejected && (not fixedPlan || context.Actions.Length = prefix) }
        let metric (context: EvaluationContext) = decimal context.Depth
        let print result =
            match result with
            | Error error -> eprintfn "%s" error; 2
            | Ok (report: SearchReport) ->
                printfn "Paths=%d Rejected=%d Nodes=%d Complete=%b" report.CompletedPaths report.RejectedPaths.Length report.VisitedNodes report.IsComplete
                if report.IsComplete then 0 else 3
        match mode with
        | "decision" ->
            RecordedPlan.restoreDecision prefix scenario
            |> Result.bind (fun (decision, prior) ->
                Search.runWith { SearchSettings.Default with PriorHistory = prior } limits (SearchStart.Decision decision)
                |> Result.mapError (sprintf "%A"))
            |> print
        | "exact" ->
            let request =
                { Settings = settings; Mode = (if fixedPlan then ExactMode.Single select else ExactMode.AllChoices); Limits = limits
                  Budget = { MaxAttempts = Some 50000; MaxSplits = Some 5000 }; Goal = goal
                  Constraints = []; Metric = metric; RetainLeaves = true }
            match ExactAnalysis.run request scenario with
            | Error error -> eprintfn "%s" error; 2
            | Ok report ->
                for leaf in report.Leaves do printfn "Weight=%A %A %A" leaf.Weight leaf.Disposition leaf.Route
                report.Summary |> Option.iter (fun summary ->
                    printfn "Success=%A Rejected=%A Failure=%A" summary.Success summary.PolicyRejected summary.Failure)
                printfn "Attempts=%d Splits=%d" report.Attempts report.Splits
                if report.Leaves |> List.exists (fun leaf -> match leaf.Disposition with ExactDisposition.Unexplored _ | ExactDisposition.ExecutionError _ -> true | _ -> false) then 3 else 0
        | "seeds" ->
            let request =
                { Seeds = SeedSet.Generated(scenario.Seed, 16); MaxSeeds = None
                  Mode = (if fixedPlan then SeedMode.Single select else SeedMode.Paths)
                  Policies = settings.Policies; Window = None; Limits = limits; Goal = goal; Constraints = []
                  Objective = { Metric = metric; Direction = OptimizationDirection.Maximize }; Quantiles = [] }
            match SeedAnalysis.run request scenario with
            | Error error -> eprintfn "%s" error; 2
            | Ok report ->
                printfn "Seeds=%A Executable=%A Exists=%A Complete=%b" report.Seeds report.Executable report.Exists report.Complete
                if report.Complete then 0 else 3
        | _ ->
            Scenario.prepare scenario |> Result.bind (fun state ->
                Search.runWith settings limits (SearchStart.Simulation state) |> Result.mapError (sprintf "%A")) |> print

let private orderSeeds strategy mode seeds maxSeeds limits =
    let policies, request = orderRequest (Some strategy) limits None
    { Seeds = seeds; MaxSeeds = maxSeeds; Mode = mode; Policies = policies; Window = request.Window
      Limits = limits; Goal = request.Goal.Value; Constraints = request.Constraints
      Objective = request.Objective; Quantiles = [0.05; 0.5; 0.95] }

let private printSeedReport label (report: SeedReport) =
    printfn "%s Seeds=%A Unrun=%A" label report.Seeds report.UnrunSeeds
    printfn "Executable=%d/%d Exists=%d/%d All=%d/%d ConditionalSuccess=%d/%d OverallSuccess=%d/%d"
        report.Executable.Numerator report.Executable.Denominator report.Exists.Numerator report.Exists.Denominator
        report.All.Numerator report.All.Denominator report.ConditionalSuccess.Numerator report.ConditionalSuccess.Denominator
        report.OverallSuccess.Numerator report.OverallSuccess.Denominator
    printfn "SingleWilson95=%A Completed=%d Incomplete=%d Errors=%d PolicyUnavailable=%d NoEligibleMetric=%d Nodes=%A ElapsedMs=%.3f"
        report.SingleWilson95 report.Completed report.Incomplete report.Errors report.PolicyUnavailable
        report.NoEligibleMetric report.VisitedNodes report.Elapsed.TotalMilliseconds
    printfn "Seed minima: %A\nSeed maxima: %A" report.Minima report.Maxima
    for sample in report.Samples do
        match sample.Evaluation with
        | Error error -> printfn "Seed %d error=%A" sample.Seed error
        | Ok item ->
            printfn "Seed %d Exists=%A All=%A Executable=%A success=%d failure=%d rejected=%d min=%A max=%A complete=%b nodes=%d"
                sample.Seed item.Exists item.All item.Executable item.SuccessPaths item.FailurePaths
                item.Statistics.PolicyRejectedPaths (item.Minimum |> Option.map _.Value)
                (item.Maximum |> Option.map _.Value) item.Statistics.IsComplete item.Statistics.VisitedNodes
    let representative label pick =
        report.Samples |> List.tryPick (fun sample ->
            Result.toOption sample.Evaluation |> Option.bind pick |> Option.map (fun path -> sample.Seed, path))
        |> Option.iter (fun (seed, path) ->
            printfn "%s Seed=%d End=%A" label seed path.End
            printActions path.Actions)
    representative "Success" (fun item -> item.Success |> Option.map _.Path)
    representative "Failure" (fun item -> item.Failure)
    representative "Policy rejection" (fun item -> item.Rejection)

let private single = SeedMode.Single(fun context -> Seq.tryHead context.Choices)

let runExact mode subject attemptCap splitCap limits (scenario: Scenario) =
    let units = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id)
    if not (List.contains subject units) then eprintfn "Unknown actor %s." subject; 2
    else
        let metric (context: EvaluationContext) = decimal context.State.Units[subject].ActionPoints
        let request =
            { Settings = SearchSettings.Default; Limits = limits
              Mode = if mode = "single" then ExactMode.Single(fun context -> Seq.tryHead context.Choices) else ExactMode.AllChoices
              Budget = { MaxAttempts = attemptCap; MaxSplits = splitCap }
              Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun context -> metric context > 0m }
              Constraints = []; Metric = metric; RetainLeaves = mode = "all" }
        let fraction (value: Rational) = $"{value.Numerator}/{value.Denominator}"
        match ExactAnalysis.run request scenario with
        | Error message -> eprintfn "%s" message; 2
        | Ok report ->
            printfn "Attempts=%d ChoiceNodes=%d Splits=%d MaxDepth=%d ElapsedMs=%.3f"
                report.Attempts report.ChoiceNodes report.Splits report.MaxDepthReached report.Elapsed.TotalMilliseconds
            for message in report.ErrorMessages do eprintfn "Execution error: %s" message
            match report.Summary with
            | Some summary ->
                if summary.UnquantifiedDamageMass.Numerator > 0I then
                    printfn "UnquantifiedDamageMass=%s" (fraction summary.UnquantifiedDamageMass)
                printfn "Success=%s Failure=%s Excluded=%s PolicyRejected=%s Unexplored=%s Error=%s Total=%s Complete=%b"
                    (fraction summary.Success) (fraction summary.Failure) (fraction summary.ConstraintExcluded)
                    (fraction summary.PolicyRejected) (fraction summary.Unexplored) (fraction summary.Error)
                    (fraction summary.Total) summary.IsComplete
                printfn "SuccessBounds=%s..%s APDistribution=%A ExpectedValue=%A Variance=%A"
                    (fraction summary.SuccessLowerBound) (fraction summary.SuccessUpperBound)
                    (summary.Distribution |> List.map (fun (value, mass) -> value, fraction mass))
                    (summary.ExpectedValue |> Option.map fraction) (summary.Variance |> Option.map fraction)
                printfn "ObservedConditionalSuccess=%A ObservedConditionalMean=%A ObservedConditionalVariance=%A"
                    (summary.ObservedConditionalSuccess |> Option.map fraction)
                    (summary.ObservedConditionalMean |> Option.map fraction) (summary.ObservedConditionalVariance |> Option.map fraction)
                if summary.IsComplete then 0 else 3
            | None ->
                for leaf in report.Leaves do printfn "Weight=%s %A %A" (fraction leaf.Weight) leaf.Disposition leaf.Route
                if report.Leaves |> List.exists (fun leaf ->
                    match leaf.Disposition with ExactDisposition.Unexplored _ | ExactDisposition.ExecutionError _ -> true | _ -> false) then 3
                else 0

let runSeedStudy name seeds maxSeeds limits (scenario: Scenario) =
    printfn "Mode=%s ScenarioTurnLimit=%d SearchLimits=%A" name scenario.MaxTurns limits
    for unit in scenario.Units do printfn "%s initial=%A" unit.DefinitionId unit.Input
    let experiments =
        match name with
        | "coin" ->
            let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
                         Predicate = fun ctx -> ctx.State.Units["a"].ActionPoints > 0 }
            let objective =
                { Direction = OptimizationDirection.Maximize
                  Metric = fun ctx -> decimal ctx.State.Units["a"].ActionPoints }
            ["coin", { Seeds = seeds; MaxSeeds = maxSeeds; Mode = single; Policies = []; Window = None; Limits = limits
                       Goal = goal; Constraints = []; Objective = objective; Quantiles = [0.25; 0.5; 0.75] }]
        | _ ->
            let plan mode strategy = strategy, orderSeeds strategy mode seeds maxSeeds limits
            if name = "single" then ["combo"; "s2-first"] |> List.map (plan single)
            else ["combo"; "s2-first"; "exhaustive"] |> List.map (plan SeedMode.Paths)
    let reports =
        experiments |> List.map (fun (label, request) -> label, SeedAnalysis.run request scenario)
    let valid =
        reports |> List.choose (fun (label, result) ->
            match result with
            | Error error -> eprintfn "%s: %s" label error; None
            | Ok report -> printSeedReport label report; Some(label, report))
    for i, (leftName, left) in List.indexed valid do
        for rightName, right in List.skip (i + 1) valid do
            match SeedAnalysis.compare left right with
            | Error error -> eprintfn "%s" error
            | Ok paired ->
                printfn "%s vs %s: %A" leftName rightName (paired |> List.countBy _.Outcome)
                for pair in paired do
                    printfn "Seed %d %A left-minus-right min=%A max=%A"
                        pair.Seed pair.Outcome pair.MinimumDifference pair.MaximumDifference
    if valid.Length <> reports.Length then 2
    elif valid |> List.forall (fun (_, report) -> report.Complete) then 0 else 3

let runSeedSweep seeds maxSeeds maxInputs threshold limits scenario =
    let _, orders = orderRequest (Some "combo") limits maxInputs
    let reports =
        ["combo"; "s2-first"] |> List.map (fun name ->
            let experiment = orderSeeds name single seeds maxSeeds limits
            let request =
                { Variables = orders.Variables; MaxCombinations = maxInputs; Experiment = experiment
                  Threshold = threshold; Score = (fun report -> report.OverallSuccess.Value)
                  Direction = OptimizationDirection.Maximize }
            name, SeedAnalysis.sweep request scenario)
    reports |> List.fold (fun code (label, outcome) ->
        match outcome with
        | Error error -> eprintfn "%s: %s" label error; 2
        | Ok report ->
            printfn "%s Seeds=%A Candidate space=%A" label report.Seeds report.Candidates
            for row in report.Combinations do
                match row.Report with
                | Error error -> printfn "%A input error: %s" row.Values error
                | Ok value ->
                    printfn "%A success=%d/%d executable=%d/%d minima=%A maxima=%A seeds-complete=%b paths-complete=%b"
                        row.Values value.OverallSuccess.Numerator value.OverallSuccess.Denominator
                        value.Executable.Numerator value.Executable.Denominator value.Minima value.Maxima
                        value.SeedsComplete value.PathsComplete
            printfn "Passing=%d/%A Best=%A BestOnSampleGrid=%b UnrunInputs=%A Nodes=%A ElapsedMs=%.3f"
                report.Passing.Length report.TotalCombinations report.BestObserved report.IsBestOnSampleGrid
                report.UntestedCount report.VisitedNodes report.Elapsed.TotalMilliseconds
            if code <> 0 then code
            elif report.InputsComplete && report.SeedsComplete && report.PathsComplete then 0 else 3) 0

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
