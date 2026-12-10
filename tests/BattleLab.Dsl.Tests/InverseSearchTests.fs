module BattleLab.Dsl.InverseSearchTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private final expression = AnalysisAst.assessHistory EvaluationScope.Final (fun _ -> true) expression
let private zeroMetric : Objective = { Metric = (fun _ -> 0m); Direction = OptimizationDirection.Minimize }
let private limits = { MaxDepth = 1; MaxNodes = None }
let private scenario =
    let source = """
    (unit lead (stats (speed 100) (max_hp 100)) (skill wait))
    (unit slow (stats (speed 1) (max_hp 100)) (skill wait))
    (scenario (seed 1) (max_turns 1) (fighter a lead blue (gauge 100)) (fighter e slow red))
    """
    load source |> ok

let private compare field op number =
    ConditionExpr.CompareValues(MetricExpr.State field, op, Rational.ofInt number)
let private exposure values = { ActorId = "a"; Field = InputField.InitialAp; Values = values }
let private speed values = { ActorId = "a"; Field = InputField.Stat SpeedStat; Values = values }
let private goal =
    ConditionExpr.And [
        ConditionExpr.Or [ compare (StateValue.Stat("a", SpeedStat)) NumericComparison.Equal 100
                           compare (StateValue.Stat("a", SpeedStat)) NumericComparison.Equal 120 ]
        compare (StateValue.Ap "a") NumericComparison.Equal 10
    ]

[<Test>]
let inverseFindsNonMonotoneRegionsOnEachAxisWithoutCrossingUntestedInputs () =
    let request =
        { Variables = [speed (InputValues.Range(100m, 120m, 10m)); exposure (InputValues.Discrete [0m;10m])]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = None; Objective = zeroMetric }
    let result = InverseSearch.paths false [] (final goal) request scenario |> ok
    eq [100m;10m] result.MinimumObserved.Value.Values
    eq true result.IsProvenMinimumOnGrid
    eq [[100m;10m]; [120m;10m]] (result.Candidates |> List.filter (fun c -> c.Verdict = Verdict.Yes) |> List.map _.Values)
    eq 4 result.Boundaries.Length
    let capped =
        { request with Variables = [speed (InputValues.Discrete [110m;120m;100m]); exposure (InputValues.Discrete [10m])]
                       MaxCombinations = Some 2 }
    let partial = InverseSearch.paths false [] (final goal) capped scenario |> ok
    eq [120m;10m] partial.MinimumObserved.Value.Values
    eq false partial.IsProvenMinimumOnGrid
    eq 1I partial.UntestedCount
    eq [[100m;10m]] (List.ofSeq partial.Untested)
    eq [[110m;10m]] (partial.Boundaries |> List.map _.Failing)

[<Test>]
let exactAndSampleInversionDistinguishObservedRateAndProvenProbability () =
    let coin =
        File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "../../examples/analysis/seed-coin.battle")) |> load |> ok
    let expression = compare (StateValue.Ap "a") NumericComparison.GreaterOrEqual 1
    let goal = AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true) expression
    let choose (view: PolicyContext) = Seq.tryHead view.Choices
    let variable = exposure (InputValues.Discrete [0m;1m])
    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single choose; Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = (fun _ -> 0m)
          RetainLeaves = false }
    let runExact request = InverseSearch.exact (Rational.ofDecimal 0.75m) (final expression) [variable] None request coin |> ok
    let probabilities = runExact exact
    eq [Verdict.No;Verdict.Yes] (probabilities.Candidates |> List.map _.Verdict)
    eq [1m] probabilities.MinimumObserved.Value.Values
    eq true probabilities.IsProvenMinimumOnGrid
    let limited = runExact { exact with Budget = { exact.Budget with MaxSplits = Some 0 } }
    eq [Verdict.Unknown;Verdict.Unknown] (limited.Candidates |> List.map _.Verdict)
    let seed =
        { Seeds = SeedSet.Explicit [0UL;2UL]; MaxSeeds = None; Mode = SeedMode.Single choose; Policies = []
          Window = None; Limits = limits; Goal = goal; Constraints = []; Objective = zeroMetric; Quantiles = [] }
    let request =
        { Variables = [variable]; MaxCombinations = None; Experiment = seed; Threshold = 0.75
          Score = (fun row -> row.OverallSuccess.Value); Direction = OptimizationDirection.Minimize }
    let samples = InverseSearch.seeds (final expression) request coin |> ok
    eq [Verdict.No;Verdict.Yes] (samples.Candidates |> List.map _.Verdict)
    eq (InverseEvidence.SeedSample(2,1,1,2)) samples.Candidates.Head.Evidence
    let partial = InverseSearch.seeds (final expression) { request with Experiment = { seed with MaxSeeds = Some 1 } } coin |> ok
    eq Verdict.Unknown partial.Candidates[1].Verdict
    eq (InverseEvidence.SeedSample(1,1,0,2)) partial.Candidates[1].Evidence
