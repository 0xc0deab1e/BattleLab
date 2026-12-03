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
