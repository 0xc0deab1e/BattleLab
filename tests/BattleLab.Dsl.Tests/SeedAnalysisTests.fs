module BattleLab.Dsl.SeedAnalysisTests

open System
open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private coin =
    File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "../../examples/analysis/seed-coin.battle")) |> load |> ok
let private first = SeedMode.Single(fun context -> Seq.tryHead context.Choices)
let private goal predicate = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = predicate }
let private ap (context: EvaluationContext) = decimal context.State.Units["a"].ActionPoints
let private request mode =
    { Seeds = SeedSet.Explicit [0UL; 2UL]; MaxSeeds = None; Mode = mode; Policies = []
      Window = None; Limits = { MaxDepth = 1; MaxNodes = None }; Goal = goal (fun view -> ap view > 0m)
      Constraints = []; Objective = { Metric = ap; Direction = OptimizationDirection.Maximize }
      Quantiles = [0.25; 0.75] }

[<Test>]
let seedListsAreReproducibleAndDuplicatesAndOverflowAreRejected () =
    eq [UInt64.MaxValue - 1UL; UInt64.MaxValue]
       (SeedAnalysis.resolve (SeedSet.Consecutive(UInt64.MaxValue - 1UL, 2)) |> ok)
    eq true (SeedAnalysis.resolve (SeedSet.Consecutive(UInt64.MaxValue, 2)) |> Result.isError)
    eq true (SeedAnalysis.resolve (SeedSet.Explicit [1UL; 1UL]) |> Result.isError)
    let generated = SeedSet.Generated(42UL, 12)
    let first = SeedAnalysis.resolve generated |> ok
    eq 12 (first |> List.distinct |> List.length)
    eq first (SeedAnalysis.resolve generated |> ok)

[<Test>]
let coinMatchesIndividualRunsAndIsInvariantUnderSeedOrder () =
    let input = request first
    let sampled = SeedAnalysis.run input coin |> ok
    let reversed = SeedAnalysis.run { input with Seeds = SeedSet.Explicit [2UL; 0UL] } coin |> ok
    let again = SeedAnalysis.run input coin |> ok
    let facts (report: SeedReport) =
        report.Samples |> List.map (fun row ->
            let item = row.Evaluation |> ok
            row.Seed, (item.Minimum, item.Exists, item.SuccessPaths, item.FailurePaths)) |> Map.ofList
    eq (facts sampled) (facts reversed)
    eq (facts sampled) (facts again)
    eq sampled.Minima reversed.Minima
    eq (Some 0.5) sampled.SingleSuccess.Value.Value
    eq (Some 0.5) sampled.Minima.SampleVariance
    eq (Some 0.5) sampled.Minima.Median
    eq [0.25, 0.25; 0.75, 0.75] sampled.Minima.Quantiles
    let low, high = sampled.SingleWilson95.Value
    eq true (low < 0.1 && high > 0.9)
    for row in sampled.Samples do
        let item = row.Evaluation |> ok
        let direct = Scenario.run { coin with Seed = row.Seed; Actions = item.Minimum.Value.Path.Actions |> List.map (fun step -> step.ActorId, step.Choice) } |> ok
        eq direct.State item.Minimum.Value.Path.FinalState

[<Test>]
let seedsWithDifferentNumbersOfPathsHaveEqualWeight () =
    let source = """
(unit coin (stats (speed 100) (max_hp 100))
 (skill wait (input_targets none) (burst 1 1 0))
 (passive (trigger entry entered_battle owner unlimited
    (each self (chance 50% (ap 1) (ap 0))))))
(unit observer (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a coin blue (gauge 100)) (fighter b observer red))
"""
    let result = SeedAnalysis.run (request SeedMode.Paths) (load source |> ok) |> ok
    eq [1; 2] (result.Samples |> List.map (fun row -> (row.Evaluation |> ok).Statistics.CompletedPaths))
    eq (Some 0.5) result.Exists.Value
    eq (Some 0.) result.All.Value
    eq 2 result.Maxima.Count
    eq (Some 0.5) result.Maxima.Mean
    eq (Some 0.) result.Minima.Mean
    eq None result.SingleWilson95

[<Test>]
let mixedSuccessFailureAndPolicyRejectionArePreserved () =
    let source = """
(unit picker (stats (speed 100) (max_hp 100))
 (skill pass (input_targets none) (effect pass (targets self (ap 1))))
 (skill fail (input_targets none))
 (skill reject (input_targets none) (effect extra (targets self (extra_turn)))))
(unit observer (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 2)
 (fighter a picker blue (gauge 101)) (fighter b observer red (gauge 100)))
"""
    let policy = ActionPolicy.Dynamic(fun view ->
        if view.SinceStart.Actions |> List.exists (fun action -> action.Choice.SkillId = "reject") then
            ActionPolicy.Fixed { SkillId = "missing"; Targets = []; BurstLevel = 0 }
        else ActionPolicy.Exhaustive)
    let input =
        { request SeedMode.Paths with
            Limits = { MaxDepth = 2; MaxNodes = None }
            Policies = [{ Scope = PolicyScope.Actor "a"; Policy = policy }] }
    let report = SeedAnalysis.run input (load source |> ok) |> ok
    let row = report.Samples.Head.Evaluation |> ok
    eq (1, 1, 1) (row.SuccessPaths, row.FailurePaths, row.Statistics.PolicyRejectedPaths)
    eq PathEnd.PolicyRejected row.Rejection.Value.End
    eq (Some 1.0) report.Executable.Value
    eq (Some 1.0) report.Exists.Value
    eq (Some 0.0) report.All.Value

[<Test>]
let incompleteInputErrorsAndPolicyFailuresUseDifferentDenominators () =
    let input = request first
    let capped = SeedAnalysis.run { input with MaxSeeds = Some 1; Limits = { input.Limits with MaxNodes = Some 1 } } coin |> ok
    eq (1, 0, [2UL]) (capped.Incomplete, capped.Errors, capped.UnrunSeeds)
    eq None capped.OverallSuccess.Value
    eq 0 capped.Maxima.Count
    let error = SeedAnalysis.run input { coin with MaxTurns = -1 } |> ok
    eq (2, 0) (error.Errors, error.OverallSuccess.Denominator)
    eq true (error.Samples |> List.forall (fun row -> match row.Evaluation with Error(SeedFailure.Input _) -> true | _ -> false))
    let engineError = SeedAnalysis.run { input with Limits = { input.Limits with MaxDepth = -1 } } coin |> ok
    eq true (engineError.Samples |> List.forall (fun row -> match row.Evaluation with Error(SeedFailure.Search _) -> true | _ -> false))
    let scope = PolicyScope.Actor "a"
    let missing = { SkillId = "missing"; BurstLevel = 0; Targets = [] }
    let policy unavailable = [{ Scope = scope; Policy = ActionPolicy.sequence scope [missing] ActionPolicy.Exhaustive unavailable }]
    let unavailable = SeedAnalysis.run { input with Policies = policy UnavailableAction.Reject } coin |> ok
    eq (Some 0.0) unavailable.Executable.Value
    eq (Some 0.0) unavailable.OverallSuccess.Value
    eq None unavailable.ConditionalSuccess.Value
    let fallback = SeedAnalysis.run { input with Policies = policy (UnavailableAction.Fallback ActionPolicy.Exhaustive) } coin |> ok
    eq (Some 0.5) fallback.OverallSuccess.Value
    let pair = SeedAnalysis.compare fallback unavailable |> ok
    eq [SeedComparisonOutcome.StrategyUnavailable; SeedComparisonOutcome.StrategyUnavailable] (pair |> List.map _.Outcome)
    let direct = SeedAnalysis.run input coin |> ok
    let pair = SeedAnalysis.compare direct fallback |> ok
    eq [SeedComparisonOutcome.BothFailed; SeedComparisonOutcome.BothSucceeded] (pair |> List.map _.Outcome)
    eq [Some 0m; Some 0m] (pair |> List.map _.MaximumDifference)

[<Test>]
let sweepUsesSameSeedsAndKeepsAllThreeCompletionLimitsSeparate () =
    let input =
        { Variables = [{ ActorId = "a"; Field = InputField.InitialAp; Values = InputValues.Range(0m, 2m, 1m) }]
          MaxCombinations = None; Experiment = request first; Threshold = 1.
          Score = (fun report -> report.OverallSuccess.Value); Direction = OptimizationDirection.Maximize }
    let full = SeedAnalysis.sweep input coin |> ok
    eq (Some [1m, 2m]) full.Intervals
    eq (Some([1m], 1.0)) full.BestObserved
    eq true full.IsBestOnSampleGrid
    for row in full.Combinations do eq [0UL; 2UL] (row.Report |> ok).Seeds
    let cut =
        SeedAnalysis.sweep
            { input with
                MaxCombinations = Some 1
                Experiment = { input.Experiment with MaxSeeds = Some 1 } } coin |> ok
    eq false cut.InputsComplete
    eq false cut.SeedsComplete
    eq true cut.PathsComplete
    eq false cut.IsBestOnSampleGrid

[<TestCase(false)>]
[<TestCase(true)>]
let batchPreparationPreservesEntryHistoryAndIndividualRandomStreams stochasticEntry =
    let entry = if stochasticEntry then "(each self (chance 50% (apply marked) (ap 4)))" else "(targets self (apply marked))"
    let source = $"""
(status marked)
(unit coin (stats (speed 100) (max_hp 100))
  (passive (trigger entry entered_battle owner 1 {entry}))
  (skill marked-choice (input_targets none) (effect roll (each self (chance 50%% (ap 2) (ap 0)))))
  (skill plain-choice (input_targets none) (effect roll (each self (chance 50%% (ap 3) (ap 1))))))
(unit observer (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 77) (max_turns 2) (fighter a coin blue (gauge 101)) (fighter b observer red))
"""
    let world = load source |> ok
    let mode = SeedMode.Single(fun view ->
        let marked = view.SinceStart.Events |> List.exists (function StatusApplied("a", "marked", _) -> true | _ -> false)
        let id = if marked then "marked-choice" else "plain-choice"
        view.Choices |> Seq.find (fun choice -> choice.SkillId = id) |> Some)
    let input = { request mode with Seeds = SeedSet.Explicit [7UL; 0UL; 2UL; UInt64.MaxValue]; Limits = { MaxDepth = 2; MaxNodes = Some 10 } }
    let observable (sample: SeedResult) =
        sample.Evaluation |> Result.map (fun value -> { value with Statistics = { value.Statistics with Elapsed = TimeSpan.Zero } })
    let many = SeedAnalysis.run input world |> ok
    for row in many.Samples do
        let reference = SeedAnalysis.run { input with Seeds = SeedSet.Explicit [row.Seed] } world |> ok
        eq (observable reference.Samples.Head) (observable row)
        let evaluation = row.Evaluation |> ok
        eq (if stochasticEntry then 3I else 2I) evaluation.Maximum.Value.Path.FinalState.Random.DrawCount
