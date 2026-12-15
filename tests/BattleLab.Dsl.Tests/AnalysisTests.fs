module BattleLab.Dsl.AnalysisTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private scenario =
    load """
    (unit blue (stats (speed 100) (max_hp 100))
      (skill delay (input_targets none))
      (skill now (input_targets none) (effect gain (targets self (ap 2)))))
    (unit red (stats (speed 1) (max_hp 100))
      (skill wait (input_targets none) (effect gain (targets self (ap 1)))))
    (scenario (seed 12) (max_turns 2)
      (fighter a blue blue (gauge 101))
      (fighter b red red (gauge 100)))
    """ |> ok

let private limits = { MaxDepth = 2; MaxNodes = None }
let private initial () = Scenario.prepare scenario |> ok
let private ap id (context: EvaluationContext) = context.State.Units[id].ActionPoints
let private hasAp context = ap "a" context + ap "b" context > 0
let private metric context = decimal (ap "a" context + ap "b" context)
let private condition scope predicate = { Scope = scope; InWindow = (fun _ -> true); Predicate = predicate }
let private objective direction = { Metric = metric; Direction = direction }
let private named (matched: ConditionMatch) = matched.At.Actions |> List.map (fun item -> item.Choice.SkillId)

[<Test>]
let damageBeforeFirstRequiresAnObservedBoundary () =
    let simulation = initial ()
    let point : EvaluationContext =
        { State = simulation.State; Time = simulation.State.Time; Actions = []; Events = simulation.InitialEvents
          PriorHistory = SearchSettings.Default.PriorHistory; Depth = 0; TurnsConsumed = 0L
          Outcome = simulation.Result; End = None }
    let boundary = EventPattern.SkillUsed("a", Some "now", Some Selected)
    eq None (AnalysisAst.tryValue (MetricExpr.Damage(None, None, EventRange.BeforeFirst boundary)) point)

[<Test>]
let damageBeforeFirstFollowsTheBoundaryAcrossSearchEndings () =
    let battle =
        load """
        (unit attacker (stats (speed 100) (max_hp 100))
          (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 7)))))
        (unit defender (stats (speed 1) (max_hp 100))
          (skill finish (input_targets enemies 1) (effect hit (targets chosen (damage 200)))))
        (scenario (seed 12) (max_turns 3)
          (fighter a attacker blue (gauge 101)) (fighter b defender red (gauge 100)))
        """ |> ok |> Scenario.prepare |> ok
    let start = SearchStart.Simulation battle
    let boundary = EventPattern.SkillUsed("b", Some "finish", Some Selected)
    let neverObserved = EventPattern.SkillUsed("b", None, Some Reaction)
    let damage range = MetricExpr.Damage(None, None, range)
    let before = damage (EventRange.BeforeFirst boundary)
    let equalTo amount metric = ConditionExpr.CompareValues(metric, NumericComparison.Equal, Rational.ofInt amount)
    let find limit goal =
        AnalysisAst.findUsing SearchSettings.Default true EvaluationScope.Final (fun _ -> true) goal limit start |> ok

    let observed = find limits (equalTo 7 before)
    eq (Verdict.Yes, 1, 0) (observed.Exists, observed.MatchCount, observed.IndeterminatePaths)
    let final = observed.Matches.Head.At
    match final.End with
    | Some (PathEnd.BattleFinished _) -> ()
    | other -> failwithf "Expected a finished battle, got %A" other
    eq (Some(Rational.ofInt 107)) (AnalysisAst.tryValue (damage EventRange.ThroughCheckpoint) final)
    let missing = find limits (equalTo 107 (damage (EventRange.BeforeFirst neverObserved)))
    eq (Verdict.Unknown, 0, 1, true)
       (missing.Exists, missing.MatchCount, missing.IndeterminatePaths, missing.Statistics.IsComplete)

    let depthLimited = { limits with MaxDepth = 1 }
    let partial = find depthLimited (equalTo 7 before)
    eq (Verdict.Unknown, 0, 1) (partial.Exists, partial.MatchCount, partial.IndeterminatePaths)
    let prefix = (find depthLimited (equalTo 7 (damage EventRange.ThroughCheckpoint))).Matches.Head.At
    eq (Some PathEnd.DepthLimit) prefix.End
    eq None (AnalysisAst.tryValue before prefix)
    let nodeLimited = find { limits with MaxNodes = Some 1 } (equalTo 7 before)
    eq (Verdict.Unknown, true) (nodeLimited.Exists, nodeLimited.Statistics.NodeLimitReached)

[<Test>]
let firstDiscoveredPathAndShallowestWitnessAreDifferent () =
    let report = Analysis.find true (condition EvaluationScope.Ever hasAp) limits (initial ()) |> ok
    eq 2 report.MatchCount
    eq 5L report.Statistics.VisitedNodes
    eq ["delay"; "wait"] (named report.FirstFound.Value)
    eq ["now"] (named report.MinimumDepth.Value)
    eq 1 report.MinimumDepth.Value.At.Depth
    eq 1L report.MinimumDepth.Value.At.TurnsConsumed
    eq None report.MinimumDepth.Value.At.End
    eq (Some PathEnd.ScenarioTurnLimit) report.FirstFound.Value.At.End

[<Test>]
let finalEverAndAlwaysUseSettlementsWithinTheirWindow () =
    let find scope window predicate =
        Analysis.find true { Scope = scope; InWindow = window; Predicate = predicate } limits (initial ()) |> ok
    eq 2 (find EvaluationScope.Final (fun _ -> true) hasAp).MatchCount
    eq 0 (find EvaluationScope.Always (fun _ -> true) hasAp).MatchCount
    eq 1 (find EvaluationScope.Always (fun view -> view.Depth >= 1) hasAp).MatchCount
    eq 0 (find EvaluationScope.Always (fun view -> view.Depth > 10) hasAp).MatchCount
    eq 1 (find EvaluationScope.Ever (fun view -> view.Depth = 1) hasAp).MatchCount

[<Test>]
let streamingAggregatesMatchOfflinePathsAndExactEventReplay () =
    let histories = ResizeArray<SearchHistory>()
    let simulation = initial ()
    Search.visitHistories histories.Add limits simulation |> ok |> ignore
    let full = Search.run limits simulation |> ok
    eq full.Paths (histories |> Seq.map _.Path |> Seq.toList)
    let offline =
        histories |> Seq.map (fun history ->
            let actions = history.Path.Actions |> List.map (fun step -> step.ActorId, step.Choice)
            let replay = Scenario.run { scenario with Actions = actions } |> ok
            eq replay.Events (history.Checkpoints |> List.collect _.Events)
            eq replay.State history.Path.FinalState
            Analysis.measurePath metric history) |> Seq.toList
    let retained = Analysis.measure true [] metric limits simulation |> ok
    eq offline retained.Measurements
    eq (Some offline[0]) retained.Minimum
    eq (Some offline[1]) retained.Maximum
    let aggregate = Analysis.measure false [] metric limits simulation |> ok
    eq [] aggregate.Measurements
    eq retained.Maximum aggregate.Maximum
    eq retained.Minimum aggregate.Minimum

[<Test>]
let composedConstraintsAndBothObjectiveDirectionsSelectEligiblePaths () =
    let gained id context = ap id context > 0
    let eligible = Predicate.either (Predicate.negate (gained "a")) (gained "b")
    let constraints =
        [condition EvaluationScope.Final (Predicate.both eligible (gained "b"))
         condition EvaluationScope.Ever (fun context -> context.Depth = 0)]
    let run direction = Analysis.optimize constraints (objective direction) limits (initial ()) |> ok
    let low = run OptimizationDirection.Minimize
    let high = run OptimizationDirection.Maximize
    eq 1m low.Best.Value.Value
    eq 3m high.Best.Value.Value
    eq 2 high.EligiblePaths
    eq true high.IsProvenOptimal

[<Test>]
let cappedReportsDistinguishCandidatesFromProvenResults () =
    let cap = { limits with MaxNodes = Some 3 }
    let result = Analysis.optimize [] (objective OptimizationDirection.Maximize) cap (initial ()) |> ok
    eq 1m result.Best.Value.Value
    eq false result.IsProvenOptimal
    let found = Analysis.find false (condition EvaluationScope.Ever (fun context -> ap "a" context > 0)) cap (initial ()) |> ok
    eq false found.Satisfied
    eq true found.Statistics.NodeLimitReached
    eq 1 found.Statistics.CompletedPaths

[<Test>]
let transientStateIsVisibleInEventsAndAutomaticEffectsAreNotSelections () =
    let transient =
        load """
        (status flash (category buff))
        (unit blue (stats (speed 100) (max_hp 100))
          (skill cast (input_targets none)
            (effect flash (each self (apply flash) (remove flash))))
          (passive (trigger record skill_used owner unlimited (targets self (ap 1)))))
        (unit red (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 1) (max_turns 1)
          (fighter a blue blue (gauge 100))
          (fighter b red red))
        """ |> ok |> Scenario.prepare |> ok
    let hasFlash (view: EvaluationContext) = view.State.Units["a"].Statuses.ContainsKey "flash"
    let sawFlash (view: EvaluationContext) =
        view.Events |> List.exists (function StatusApplied("a", "flash", _) -> true | _ -> false)
    let find predicate = Analysis.find true (condition EvaluationScope.Ever predicate) limits transient |> ok
    eq 0 (find hasFlash).MatchCount
    let witness = (find sawFlash).FirstFound.Value.At
    eq 1 witness.Actions.Length
    eq 1 witness.State.Units["a"].ActionPoints
    eq true (witness.Events |> List.exists (function EffectActivated trace -> trace.Action.Kind = Reaction | _ -> false))

// Synthetic fixture: a selects at times 0, 1 and 2, and b first selects between 1 and 2.
let private orderedScenario =
    load """
    (status flash (category buff))
    (unit caster (stats (speed 100) (max_hp 100))
      (skill mark (input_targets none)
        (effect flash (each self (apply flash) (remove flash))))
      (skill wait (input_targets none)))
    (unit observer (stats (speed 60) (max_hp 100)) (skill watch (input_targets none)))
    (scenario (seed 12) (max_turns 4)
      (fighter a caster blue (gauge 100)) (fighter b observer red))
    """ |> ok

let private orderedLimits = { MaxDepth = 4; MaxNodes = None }
let private firstB = EventPattern.SkillUsed("b", None, Some Selected)
let private mark = EventPattern.SkillUsed("a", Some "mark", None)
let private marksBeforeB = MetricExpr.Count(mark, EventRange.BeforeFirst firstB)
let private occurred pattern = ConditionExpr.Occurs pattern
let private flashApplied = EventPattern.StatusApplied("a", "flash")
let private orderedGoal =
    ConditionExpr.And
        [ occurred firstB
          ConditionExpr.Compare(marksBeforeB, CountComparison.Exactly 2)
          ConditionExpr.Or
              [ occurred (EventPattern.StatusRemoved("a", "flash"))
                occurred (EventPattern.StatusRemoved("b", "flash")) ]
          ConditionExpr.Not(occurred (EventPattern.StatusApplied("b", "flash"))) ]
    |> AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true)

let private orderedWindow =
    { ThroughTime = None; StopAt = [WindowBoundary.Event(AnalysisAst.matchesEvent firstB)] }

let private orderedObjective =
    ObjectiveExpr.Optimize(OptimizationDirection.Maximize, marksBeforeB) |> AnalysisAst.toObjective

[<Test>]
let declarativeConditionCountsOnlySkillsBeforeFirstAction () =
    let initial = Scenario.prepare orderedScenario |> ok
    let matches = Analysis.find true orderedGoal orderedLimits initial |> ok
    eq Verdict.Yes matches.Exists
    eq 2 matches.MatchCount
    eq (set [["mark"; "mark"; "watch"; "mark"]; ["mark"; "mark"; "watch"; "wait"]])
       (matches.Matches |> List.map named |> set)
    let applied = MetricExpr.Count(flashApplied, EventRange.ThroughCheckpoint) |> AnalysisAst.toMetric
    eq (set [2m; 3m]) (matches.Matches |> List.map (fun witness -> applied witness.At) |> set)

    let optimum = Analysis.optimize [orderedGoal] orderedObjective orderedLimits initial |> ok
    eq 2m optimum.Best.Value.Value
    eq true optimum.IsProvenOptimal

    let early = Analysis.findWindow orderedWindow true orderedGoal orderedLimits initial |> ok
    let witness = early.FirstFound.Value
    eq ["mark"; "mark"; "watch"] (named witness)
    eq PathEnd.EventBoundary witness.Path.End
    eq true (witness.At.Events |> List.last |> AnalysisAst.matchesEvent firstB)
    let anchorsBeforeThemselves = MetricExpr.Count(firstB, EventRange.BeforeFirst firstB) |> AnalysisAst.toMetric
    eq 0m (anchorsBeforeThemselves witness.At)

[<Test>]
let declarativePredicatesUseOnlyEventsThroughTheCurrentCheckpoint () =
    let initial = Scenario.prepare orderedScenario |> ok
    let atLeastTwo = ConditionExpr.Compare(marksBeforeB, CountComparison.AtLeast 2)
    let result =
        Analysis.find true (AnalysisAst.toConstraint EvaluationScope.Ever (fun _ -> true) atLeastTwo) orderedLimits initial |> ok
    let beforeB = result.MinimumDepth.Value.At
    eq ["mark"; "mark"] (beforeB.Actions |> List.map (fun action -> action.Choice.SkillId))
    eq false (orderedGoal.Predicate beforeB)
    eq 2m (orderedObjective.Metric beforeB)
    let onlyWaits = { beforeB with Events = []; PriorHistory = { Actions = beforeB.Actions; Events = beforeB.Events } }
    eq false (AnalysisAst.toPredicate atLeastTwo onlyWaits)
    eq true (AnalysisAst.toPredicate (ConditionExpr.Compare(marksBeforeB, CountComparison.AtMost 0)) onlyWaits)

[<Test>]
let declarativeNthBoundsAndStateMetricsUseObservedCheckpoints () =
    let nth pattern number = { Pattern = pattern; Number = number }
    let first, second, third = nth mark 1, nth mark 2, nth mark 3
    let atLeastOne range = ConditionExpr.Compare(MetricExpr.Count(mark, range), CountComparison.Exactly 1)
    let state field value =
        ConditionExpr.CompareValues(MetricExpr.State field, NumericComparison.Equal, Rational.ofInt value)
    let condition =
        ConditionExpr.And
            [ ConditionExpr.Precedes(second, nth firstB 1)
              atLeastOne (EventRange.Before second)
              atLeastOne (EventRange.After second)
              atLeastOne (EventRange.Between(first, third))
              state (StateValue.Hp "a") 100
              state (StateValue.Ap "a") 0
              state (StateValue.Cp "blue") 0
              state (StateValue.Cooldown("a", "mark")) 0
              state (StateValue.StatusCount("a", "flash")) 0
              state (StateValue.Stat("a", SpeedStat)) 100 ]
    let initial = Scenario.prepare orderedScenario |> ok
    let start = SearchStart.Simulation initial
    let report = AnalysisAst.findUsing SearchSettings.Default true EvaluationScope.Final (fun _ -> true) condition orderedLimits start |> ok
    eq [["mark"; "mark"; "watch"; "mark"]] (report.Matches |> List.map named)
    eq 0 report.IndeterminatePaths
    let partial =
        AnalysisAst.findUsing SearchSettings.Default false EvaluationScope.Final (fun _ -> true)
            (atLeastOne (EventRange.Between(first, third))) orderedLimits start |> ok
    eq (1, 7) (partial.MatchCount, partial.IndeterminatePaths)
    let gauge = MetricExpr.State(StateValue.Gauge "a")
    let objective = ObjectiveExpr.Optimize(OptimizationDirection.Minimize, gauge) |> AnalysisAst.toObjective
    let minimum = Analysis.optimize [AnalysisAst.metricAvailable gauge] objective orderedLimits initial |> ok
    eq 0m minimum.Best.Value.Value
    let history = ResizeArray<SearchHistory>()
    Search.visitWith SearchSettings.Default history.Add orderedLimits start |> ok |> ignore
    let full = history |> Seq.find (fun path -> path.Path = report.Matches.Head.Path)
    let afterSecond = AnalysisAst.checkpointAfter second full |> Option.get
    eq 2 afterSecond.Depth
    eq (Some(Rational.ofInt 0)) (AnalysisAst.tryValue gauge afterSecond)

[<Test>]
let declarativeAdaptersShareSweepSeedAndExactCompletionRules () =
    let bounded = MetricExpr.Count(mark, EventRange.Before { Pattern = firstB; Number = 1 })
    let expression = ConditionExpr.Compare(bounded, CountComparison.Exactly 2)
    let assess = AnalysisAst.assessHistory EvaluationScope.Final (fun _ -> true) expression
    let orderedGoal = AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true) expression
    let orderedObjective = AnalysisAst.toObjective (ObjectiveExpr.Optimize(OptimizationDirection.Maximize, bounded))
    let constraints = [AnalysisAst.metricAvailable bounded]
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.InitialGauge; Values = InputValues.Discrete [100m] }]
          MaxCombinations = None; Limits = orderedLimits; Window = Some orderedWindow
          Constraints = constraints; Goal = Some orderedGoal; Objective = orderedObjective }
    let seed =
        { Seeds = SeedSet.Explicit [12UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = []
          Window = Some orderedWindow; Limits = orderedLimits; Goal = orderedGoal; Constraints = constraints
          Objective = orderedObjective; Quantiles = [] }
    let choose (view: PolicyContext) =
        let skill = if view.Turn.ActorId = "a" then "mark" else "watch"
        view.Choices |> Seq.tryFind (fun choice -> choice.SkillId = skill)
    let exact =
        { Settings = { SearchSettings.Default with Window = Some orderedWindow }
          Mode = ExactMode.Single choose; Limits = orderedLimits; Budget = { MaxAttempts = None; MaxSplits = None }
          Goal = orderedGoal; Constraints = constraints; Metric = orderedObjective.Metric; RetainLeaves = true }
    let sweepAt limits = (Sweep.runAssessing [] assess { sweep with Limits = limits } orderedScenario |> ok).Combinations.Head.Evaluation |> ok
    let seedAt limits = (SeedAnalysis.runAssessing assess { seed with Limits = limits } orderedScenario |> ok).Samples.Head.Evaluation |> ok
    let exactAt limits = (ExactAnalysis.runAssessing assess { exact with Limits = limits } orderedScenario |> ok).Summary.Value
    eq (Verdict.Yes, Verdict.No) ((sweepAt orderedLimits).Exists, (seedAt orderedLimits).All)
    let complete = exactAt orderedLimits
    eq (Rational.ofInt 1) complete.Success
    eq [(2m, Rational.ofInt 1)] complete.Distribution

    let short = { orderedLimits with MaxDepth = 2 }
    let report = Analysis.findWindow orderedWindow true orderedGoal short (Scenario.prepare orderedScenario |> ok) |> ok
    eq 4 report.Statistics.IncompletePaths
    eq Verdict.Unknown report.Exists
    eq Verdict.Unknown (sweepAt short).Exists
    eq Verdict.Unknown (seedAt short).Exists
    let partial = exactAt short
    eq (Rational.ofInt 1) partial.Unexplored
    eq (Rational.ofInt 0) partial.Evaluated

    let never = ConditionExpr.Not(occurred firstB) |> AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true)
    let completed = Analysis.findWindow orderedWindow false never orderedLimits (Scenario.prepare orderedScenario |> ok) |> ok
    eq Verdict.No completed.Exists
    let limited = { orderedLimits with MaxNodes = Some 1 }
    let capped = Analysis.findWindow orderedWindow false never limited (Scenario.prepare orderedScenario |> ok) |> ok
    eq true capped.Statistics.NodeLimitReached
    eq Verdict.Unknown capped.Exists

[<Test>]
let declarativeContactCountLeavesDamageUnquantified () =
    let scenario =
        load """
        (unit actor (stats (speed 100) (max_hp 100))
          (skill hit (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
        (unit dummy (stats (speed 50) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 0) (max_turns 1)
          (fighter a actor blue (gauge 100)) (fighter b dummy red))
        """ |> ok
    let contact = EventPattern.UnquantifiedContact
    let measured = MetricExpr.Count(contact, EventRange.ThroughCheckpoint) |> AnalysisAst.toMetric
    let goal = occurred contact |> AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true)
    let report = Analysis.find true goal { MaxDepth = 1; MaxNodes = None } (Scenario.prepare scenario |> ok) |> ok
    eq Verdict.Yes report.Exists
    eq 1 report.Statistics.PathsWithUnquantifiedDamage
    let witness = report.FirstFound.Value.At
    eq 1m (measured witness)
    eq None witness.DamageCoverage.TotalHpLost
    let hp = MetricExpr.State(StateValue.Hp "b")
    let hpGoal = ConditionExpr.CompareValues(hp, NumericComparison.Equal, Rational.ofInt 100)
    let negated = ConditionExpr.Not hpGoal
    eq Verdict.Unknown (AnalysisAst.assess negated witness)
    eq Verdict.Yes (AnalysisAst.assess (ConditionExpr.Or [negated; occurred contact]) witness)
    let initial = Scenario.prepare scenario |> ok |> SearchStart.Simulation
    let limits = { MaxDepth = 1; MaxNodes = None }
    let assessed =
        AnalysisAst.findUsing SearchSettings.Default true EvaluationScope.Final (fun _ -> true) negated limits initial |> ok
    eq (Verdict.Unknown, 1, true) (assessed.Exists, assessed.IndeterminatePaths, assessed.Statistics.IsComplete)
    let assess = AnalysisAst.assessHistory EvaluationScope.Final (fun _ -> true) negated
    let objective = { Metric = measured; Direction = OptimizationDirection.Maximize }
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.InitialGauge; Values = InputValues.Discrete [100m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    let seed =
        { Seeds = SeedSet.Explicit [0UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = []
          Window = None; Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun view -> Seq.tryHead view.Choices)
          Limits = limits; Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal
          Constraints = []; Metric = measured; RetainLeaves = true }
    let candidate = (Sweep.runAssessing [] assess sweep scenario |> ok).Combinations.Head.Evaluation |> ok
    let sample = (SeedAnalysis.runAssessing assess seed scenario |> ok).Samples.Head.Evaluation |> ok
    let probability = (ExactAnalysis.runAssessing assess exact scenario |> ok).Summary.Value
    eq (Verdict.Unknown, Verdict.Unknown, 1) (candidate.Exists, candidate.All, candidate.IndeterminatePaths)
    eq (Verdict.Unknown, Verdict.Unknown, 1, 0) (sample.Exists, sample.All, sample.IndeterminatePaths, sample.FailurePaths)
    eq (Rational.ofInt 0, Rational.ofInt 1, Rational.ofInt 1) (probability.Failure, probability.Indeterminate, probability.UnquantifiedDamageMass)
    eq (true, false, None) (probability.IsComplete, probability.IsDeterminate, probability.ConditionalSuccess)

[<Test>]
let recordedPlanBatchSharesCommonTurnsAndKeepsBranchRng () =
    let source = """
(unit probe (stats (speed 100) (max_hp 100))
  (skill wait (input_targets none))
  (skill spin (input_targets none) (effect roll (each self (chance 50% (ap 1) (ap 0))))))
(unit other (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 77) (max_turns 4) (fighter a probe blue (gauge 100)) (fighter b other red))
"""
    let scenario = load source |> ok
    let action skill = "a", { SkillId = skill; BurstLevel = 0; Targets = [] }
    let shared = [action "spin"; action "wait"; action "wait"]
    let plans = [| shared @ [action "spin"]; shared @ [action "wait"]; [] |]
    let reference = plans |> Array.map (fun actions -> Scenario.runDetailed { scenario with Actions = actions })
    let result = Scenario.runPlans scenario plans
    eq reference result.Results
    eq (5, 5, 3L) (result.Submissions, result.SettledTurns, result.ReusedSubmissions)
    eq 2I (result.Results[0] |> ok).State.Random.DrawCount
    eq 1I (result.Results[1] |> ok).State.Random.DrawCount
