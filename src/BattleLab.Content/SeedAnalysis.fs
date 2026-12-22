namespace BattleLab.Content

open System
open System.Diagnostics
open BattleLab.Engine

[<RequireQualifiedAccess>]
type SeedSet =
    | Explicit of uint64 list
    | Consecutive of start: uint64 * count: int
    | Generated of reference: uint64 * count: int

[<RequireQualifiedAccess>]
type SeedMode =
    | Paths
    | Single of (PolicyContext -> ActionChoice option)

type SeedRequest =
    { Seeds: SeedSet
      MaxSeeds: int option
      Mode: SeedMode
      Policies: PolicyBinding list
      Window: SearchWindow option
      Limits: SearchLimits
      Goal: Constraint
      Constraints: Constraint list
      Objective: Objective
      Quantiles: float list }

[<RequireQualifiedAccess>]
type SeedFailure =
    | Input of string
    | Search of SearchError

type SeedEvaluation =
    { Executable: Verdict
      Exists: Verdict
      All: Verdict
      SuccessPaths: int
      FailurePaths: int
      IneligiblePaths: int
      IndeterminatePaths: int
      Success: ConditionMatch option
      Failure: SearchPath option
      Rejection: SearchPath option
      Minimum: Measurement option
      Maximum: Measurement option
      Best: Measurement option
      Statistics: SearchStatistics }
    member sample.IsProvenOptimal = sample.Best.IsSome && sample.Statistics.IsComplete

type SeedResult =
    { Seed: uint64
      Evaluation: Result<SeedEvaluation, SeedFailure> }

type SeedRate =
    { Numerator: int
      Denominator: int }
    member rate.Value =
        if rate.Denominator = 0 then None else Some(float rate.Numerator / float rate.Denominator)

type SeedDistribution =
    { Count: int
      Mean: float option
      SampleVariance: float option
      StandardDeviation: float option
      Minimum: decimal option
      Maximum: decimal option
      Median: float option
      Quantiles: (float * float) list }

type SeedReport =
    { Scenario: Scenario
      Request: SeedRequest
      Seeds: uint64 list
      Samples: SeedResult list
      UnrunSeeds: uint64 list
      Executable: SeedRate
      Exists: SeedRate
      All: SeedRate
      ConditionalSuccess: SeedRate
      OverallSuccess: SeedRate
      SingleSuccess: SeedRate option
      SingleWilson95: (float * float) option
      Minima: SeedDistribution
      Maxima: SeedDistribution
      Completed: int
      Incomplete: int
      Errors: int
      PolicyUnavailable: int
      NoEligibleMetric: int
      VisitedNodes: bigint
      Elapsed: TimeSpan }
    member report.SeedsComplete = report.UnrunSeeds.IsEmpty
    member report.PathsComplete = report.Incomplete = 0 && report.Errors = 0
    member report.Complete = report.SeedsComplete && report.PathsComplete

[<RequireQualifiedAccess>]
type SeedComparisonOutcome =
    | BothSucceeded | LeftOnly | RightOnly | BothFailed
    | StrategyUnavailable | Undetermined

type SeedComparison =
    { Seed: uint64
      Outcome: SeedComparisonOutcome
      MinimumDifference: decimal option
      MaximumDifference: decimal option }

type SeedSweepRequest =
    { Variables: InputVariable list
      MaxCombinations: int option
      Experiment: SeedRequest
      Threshold: float
      Score: SeedReport -> float option
      Direction: OptimizationDirection }

type SeedCombination =
    { Values: decimal list
      Report: Result<SeedReport, string> }

type SeedSweepReport =
    { Seeds: uint64 list
      Candidates: (InputVariable * decimal list) list
      Combinations: SeedCombination list
      TotalCombinations: bigint
      Untested: seq<decimal list>
      Passing: SeedCombination list
      Intervals: (decimal * decimal) list option
      BestObserved: (decimal list * float) option
      VisitedNodes: bigint
      Elapsed: TimeSpan }
    member report.UntestedCount = report.TotalCombinations - bigint report.Combinations.Length
    member report.InputsComplete = report.UntestedCount = 0I
    member report.SeedsComplete =
        report.Combinations |> List.forall (fun row -> match row.Report with Ok report -> report.SeedsComplete | Error _ -> false)
    member report.PathsComplete =
        report.Combinations |> List.forall (fun row -> match row.Report with Ok report -> report.PathsComplete | Error _ -> false)
    member report.IsBestOnSampleGrid =
        report.BestObserved.IsSome && report.InputsComplete && report.SeedsComplete && report.PathsComplete

[<RequireQualifiedAccess>]
module SeedAnalysis =
    let resolve = function
        | SeedSet.Explicit seeds when not seeds.IsEmpty && List.distinct seeds = seeds -> Ok seeds
        | SeedSet.Consecutive(first, count) when count > 0 && bigint first + bigint (count - 1) <= bigint UInt64.MaxValue ->
            Ok(List.init count (fun index -> first + uint64 index))
        | SeedSet.Generated(reference, count) when count > 0 ->
            (count, BattleRandom.initialize reference)
            |> List.unfold (fun (remaining, state) ->
                if remaining = 0 then None
                else let seed, next = BattleRandom.next state in Some(seed, (remaining - 1, next)))
            |> Ok
        | _ -> Error "Expected distinct explicit seeds, or a positive count with no consecutive range overflow."

    let private validQuantile value = Double.IsFinite value && value >= 0.0 && value <= 1.0

    let private distribution quantiles values =
        let sorted = values |> List.sort |> List.toArray
        let count = sorted.Length
        let quantile p =
            let position = p * float (count - 1)
            let index = int position
            let fraction = position - float index
            float sorted[index] * (1.0 - fraction) + float sorted[min (index + 1) (count - 1)] * fraction
        let _, mean, sumSquares =
            sorted |> Array.fold (fun (n, mean, square) value ->
                let n = n + 1
                let delta = float value - mean
                let updated = mean + delta / float n
                n, updated, square + delta * (float value - updated)) (0, 0.0, 0.0)
        let variance = if count > 1 then Some(max 0.0 (sumSquares / float (count - 1))) else None
        { Count = count; Mean = if count = 0 then None else Some mean
          SampleVariance = variance; StandardDeviation = Option.map sqrt variance
          Minimum = Array.tryHead sorted; Maximum = Array.tryLast sorted
          Median = if count = 0 then None else Some(quantile 0.5)
          Quantiles = if count = 0 then [] else quantiles |> List.map (fun p -> p, quantile p) }

    let private rate verdicts =
        let yes = verdicts |> List.filter ((=) Verdict.Yes) |> List.length
        let no = verdicts |> List.filter ((=) Verdict.No) |> List.length
        { Numerator = yes; Denominator = yes + no }

    let private wilson (rate: SeedRate) =
        rate.Value |> Option.map (fun p ->
            let n, z = float rate.Denominator, 1.959963984540054
            let scale = 1.0 + z * z / n
            let center = (p + z * z / (2.0 * n)) / scale
            let radius = z * sqrt (p * (1.0 - p) / n + z * z / (4.0 * n * n)) / scale
            max 0.0 (center - radius), min 1.0 (center + radius))

    let private evaluate eligibility assess (request: SeedRequest) prepared =
        prepared |> Result.mapError SeedFailure.Input
        |> Result.bind (fun simulation ->
            let mutable success = None
            let mutable failure = None
            let mutable rejection = None
            let mutable successes = 0
            let mutable failures = 0
            let mutable ineligible = 0
            let mutable indeterminate = 0
            let mutable minimum: Measurement option = None
            let mutable maximum: Measurement option = None
            let inspect (history: SearchHistory) =
                let eligible =
                    if Analysis.qualifies request.Constraints history then eligibility history else Verdict.No
                match eligible with
                | Verdict.Yes ->
                    match assess history with
                    | Verdict.Yes, evidence ->
                        successes <- successes + 1
                        if success.IsNone then success <- evidence
                    | Verdict.No, _ ->
                        failures <- failures + 1
                        if failure.IsNone then failure <- Some history.Path
                    | Verdict.Unknown, _ -> indeterminate <- indeterminate + 1
                    let measured = Analysis.measurePath request.Objective.Metric history
                    if minimum |> Option.forall (fun item -> measured.Value < item.Value) then minimum <- Some measured
                    if maximum |> Option.forall (fun item -> measured.Value > item.Value) then maximum <- Some measured
                | Verdict.Unknown -> indeterminate <- indeterminate + 1
                | Verdict.No ->
                    ineligible <- ineligible + 1
                    if failure.IsNone then failure <- Some history.Path
            let rejected (history: SearchHistory) =
                if rejection.IsNone then rejection <- Some history.Path
            let select = match request.Mode with SeedMode.Paths -> None | SeedMode.Single selector -> Some selector
            let settings = { SearchSettings.Default with Window = request.Window; Policies = request.Policies }
            Search.visitSelecting select settings inspect rejected request.Limits (SearchStart.Simulation simulation)
            |> Result.mapError SeedFailure.Search
            |> Result.map (fun stats ->
                let complete = stats.IsComplete
                let observed = complete && indeterminate = 0
                { Executable = if stats.CompletedPaths > 0 then Verdict.Yes elif complete then Verdict.No else Verdict.Unknown
                  Exists = if successes > 0 then Verdict.Yes elif observed then Verdict.No else Verdict.Unknown
                  All = if failures > 0 then Verdict.No elif not observed then Verdict.Unknown elif successes > 0 then Verdict.Yes else Verdict.No
                  SuccessPaths = successes; FailurePaths = failures; IneligiblePaths = ineligible; IndeterminatePaths = indeterminate
                  Success = success; Failure = failure; Rejection = rejection
                  Minimum = minimum; Maximum = maximum
                  Best = if request.Objective.Direction = OptimizationDirection.Maximize then maximum else minimum
                  Statistics = stats }))

    let private validate (request: SeedRequest) =
        if Option.exists (fun cap -> cap < 1) request.MaxSeeds then Error "Seed limit must be positive."
        elif not (List.forall validQuantile request.Quantiles) then Error "Quantiles must be between 0 and 1."
        else resolve request.Seeds

    let private runResolved eligibility assess seeds request scenario =
        let clock = Stopwatch.StartNew()
        let selected = request.MaxSeeds |> Option.map (fun cap -> List.truncate cap seeds) |> Option.defaultValue seeds
        let samples =
            match selected with
            | [] -> []
            | [seed] ->
                [{ Seed = seed; Evaluation = evaluate eligibility (assess seed) request (Scenario.prepare { scenario with Seed = seed }) }]
            | first :: _ ->
                let prepare = Scenario.prepareSeedBatch first scenario
                selected |> List.map (fun seed ->
                    { Seed = seed; Evaluation = evaluate eligibility (assess seed) request (prepare |> Result.bind (fun run -> run seed)) })
        let evaluations = samples |> List.choose (fun row -> Result.toOption row.Evaluation)
        let completed = evaluations |> List.filter (fun item -> item.Statistics.IsComplete)
        let exists = evaluations |> List.map _.Exists |> rate
        let executable = evaluations |> List.map _.Executable |> rate
        let witnessRate = evaluations |> List.filter (fun item -> item.Executable = Verdict.Yes) |> List.map _.Exists |> rate
        let single = match request.Mode with SeedMode.Single _ -> Some exists | SeedMode.Paths -> None
        let metric pick = completed |> List.choose (pick >> Option.map (fun (measurement: Measurement) -> measurement.Value))
        let minima = metric _.Minimum |> distribution request.Quantiles
        let maxima = metric _.Maximum |> distribution request.Quantiles
        clock.Stop()
        { Scenario = scenario; Request = request; Seeds = seeds; Samples = samples
          UnrunSeeds = List.skip selected.Length seeds; Executable = executable; Exists = exists
          All = evaluations |> List.map _.All |> rate; ConditionalSuccess = witnessRate; OverallSuccess = exists
          SingleSuccess = single; SingleWilson95 = single |> Option.bind wilson
          Minima = minima; Maxima = maxima; Completed = completed.Length
          Incomplete = evaluations.Length - completed.Length
          Errors = samples.Length - evaluations.Length; NoEligibleMetric = completed.Length - maxima.Count
          PolicyUnavailable = completed |> List.filter (fun item -> item.Executable = Verdict.No && item.Rejection.IsSome) |> List.length
          VisitedNodes = evaluations |> List.sumBy (fun item -> bigint item.Statistics.VisitedNodes)
          Elapsed = clock.Elapsed }

    let internal runAssessingSeed eligibility assess request scenario =
        validate request |> Result.map (fun seeds -> runResolved eligibility assess seeds request scenario)

    let runWithEligibility eligibility assess request scenario =
        runAssessingSeed eligibility (fun _ -> assess) request scenario

    let runAssessing assess request scenario =
        runWithEligibility (fun _ -> Verdict.Yes) assess request scenario

    let run (request: SeedRequest) scenario = runAssessing (Analysis.assessConstraint request.Goal) request scenario

    let compare (left: SeedReport) (right: SeedReport) =
        if Set.ofList left.Seeds <> Set.ofList right.Seeds || left.Scenario <> right.Scenario then
            Error "Paired reports require the same inputs and seed set."
        else
            let bySeed report = report.Samples |> List.map (fun row -> row.Seed, row.Evaluation) |> Map.ofList
            let a, b = bySeed left, bySeed right
            left.Seeds |> List.map (fun seed ->
                let outcome, minimum, maximum =
                    match Map.tryFind seed a, Map.tryFind seed b with
                    | Some(Ok l), Some(Ok r) ->
                        let result =
                            match l.Executable, r.Executable, l.Exists, r.Exists with
                            | Verdict.Unknown, _, _, _ | _, Verdict.Unknown, _, _ -> SeedComparisonOutcome.Undetermined
                            | Verdict.No, _, _, _ | _, Verdict.No, _, _ -> SeedComparisonOutcome.StrategyUnavailable
                            | _, _, Verdict.Yes, Verdict.Yes -> SeedComparisonOutcome.BothSucceeded
                            | _, _, Verdict.Yes, Verdict.No -> SeedComparisonOutcome.LeftOnly
                            | _, _, Verdict.No, Verdict.Yes -> SeedComparisonOutcome.RightOnly
                            | _, _, Verdict.No, Verdict.No -> SeedComparisonOutcome.BothFailed
                            | _ -> SeedComparisonOutcome.Undetermined
                        let difference pick =
                            match pick l, pick r with
                            | Some (lhs: Measurement), Some (rhs: Measurement) when l.Statistics.IsComplete && r.Statistics.IsComplete ->
                                Some(lhs.Value - rhs.Value)
                            | _ -> None
                        result, difference _.Minimum, difference _.Maximum
                    | _ -> SeedComparisonOutcome.Undetermined, None, None
                { Seed = seed; Outcome = outcome; MinimumDifference = minimum; MaximumDifference = maximum })
            |> Ok

    let internal sweepWithEligibility eligibility assess (request: SeedSweepRequest) scenario =
        let timer = Stopwatch.StartNew()
        if not (validQuantile request.Threshold) then Error "Threshold must be between 0 and 1."
        else
            validate request.Experiment
            |> Result.bind (fun seeds ->
                Sweep.inputSpace request.Variables request.MaxCombinations scenario
                |> Result.map (fun (candidates, total, space, selected) ->
                    let rows =
                        selected |> Seq.map (fun values ->
                            { Values = values
                              Report = Sweep.configureScenario request.Variables values scenario
                                       |> Result.map (runResolved eligibility (fun _ -> assess) seeds request.Experiment) }) |> Seq.toList
                    let passes row =
                        match row.Report with
                        | Ok report when report.Complete ->
                            report.OverallSuccess.Value |> Option.exists (fun value -> value >= request.Threshold)
                        | _ -> false
                    let passing = List.filter passes rows
                    let accepted = passing |> List.map (fun row -> row.Values.Head) |> Set.ofList
                    let better left right =
                        match request.Direction with
                        | OptimizationDirection.Maximize -> left > right
                        | OptimizationDirection.Minimize -> left < right
                    let best, nodes =
                        rows |> List.fold (fun (best, nodes) row ->
                            match row.Report with
                            | Error _ -> best, nodes
                            | Ok report ->
                                let score = request.Score report |> Option.filter Double.IsFinite
                                let best =
                                    match score, best with
                                    | Some score, None -> Some(row.Values, score)
                                    | Some score, Some(_, value) when better score value -> Some(row.Values, score)
                                    | _ -> best
                                best, nodes + report.VisitedNodes) (None, 0I)
                    timer.Stop()
                    { Seeds = seeds; Candidates = candidates; Combinations = rows; TotalCombinations = total
                      Untested = Seq.skip rows.Length space; Passing = passing
                      Intervals = Sweep.candidateIntervals candidates accepted; BestObserved = best
                      VisitedNodes = nodes; Elapsed = timer.Elapsed }))

    let sweepAssessing assess request scenario =
        sweepWithEligibility (fun _ -> Verdict.Yes) assess request scenario

    let sweep (request: SeedSweepRequest) scenario =
        sweepAssessing (Analysis.assessConstraint request.Experiment.Goal) request scenario
