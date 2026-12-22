namespace BattleLab.Content

open BattleLab.Engine

[<RequireQualifiedAccess>]
type InverseSampleOutcome =
    | Success | Failure | Undetermined | ConstraintExcluded | PolicyRejected | Error of string

type InverseSeedResults =
    { Samples: (uint64 * InverseSampleOutcome) list
      UnrunSeeds: uint64 list
      Complete: bool
      MeanNonnegativeMetric: Rational option
      SuccessLowerBound: Rational
      SuccessUpperBound: Rational }

[<RequireQualifiedAccess>]
type InverseEvidence =
    | Paths of CombinationEvaluation
    | SeedSample of tested: int * successful: int * failed: int * requested: int
    | ExactProbability of ExactSummary
    | SeedResults of InverseSeedResults
    | ExactResult of ExactReport
    | Error of string

type InverseCandidate =
    { Values: decimal list
      Verdict: Verdict
      Evidence: InverseEvidence }

type InverseBoundary =
    { Variable: InputVariable
      Passing: decimal list
      Failing: decimal list }

type InverseReport =
    { Grid: (InputVariable * decimal list) list
      Candidates: InverseCandidate list
      MinimumObserved: InverseCandidate option
      IsProvenMinimumOnGrid: bool
      PassingIntervals: (decimal * decimal) list option
      Boundaries: InverseBoundary list
      UntestedCount: bigint
      Untested: seq<decimal list> }

[<RequireQualifiedAccess>]
module InverseSearch =
    let private excluded evidence =
        match evidence with
        | InverseEvidence.SeedResults report ->
            report.Complete && report.Samples |> List.forall (snd >> (=) InverseSampleOutcome.ConstraintExcluded)
        | InverseEvidence.ExactResult report -> report.Summary.Value.ConstraintExcluded = Rational.ofInt 1
        | _ -> false

    let private classifyInterval threshold lower upper =
        if Rational.compare lower threshold >= 0 then Verdict.Yes
        elif Rational.compare upper threshold < 0 then Verdict.No
        else Verdict.Unknown

    let private boundaries grid (tested: InverseCandidate list) =
        let tested = tested |> List.filter (fun row -> not (excluded row.Evidence))
        let results = tested |> List.map (fun row -> row.Values, row.Verdict) |> Map.ofList
        grid |> List.mapi (fun axis (variable, values) ->
            let next = values |> List.sort |> List.pairwise |> Map.ofList
            tested |> List.choose (fun row ->
                Map.tryFind row.Values[axis] next |> Option.bind (fun adjacent ->
                    let other = row.Values |> List.updateAt axis adjacent
                    match row.Verdict, Map.tryFind other results with
                    | Verdict.Yes, Some Verdict.No -> Some { Variable = variable; Passing = row.Values; Failing = other }
                    | Verdict.No, Some Verdict.Yes -> Some { Variable = variable; Passing = other; Failing = row.Values }
                    | _ -> None)))
        |> List.concat

    let private preceding grid minimum =
        let axes = List.zip (List.map snd grid) minimum
        let step (axis, value) (count, suffix) =
            let lower = axis |> List.sumBy (fun candidate -> if candidate < value then 1 else 0)
            count + bigint lower * suffix, bigint axis.Length * suffix
        List.foldBack step axes (0I, 1I) |> fst

    let private finish grid total untested tested =
        let accepted = tested |> List.filter (fun row -> row.Verdict = Verdict.Yes)
        let minimum = if accepted.IsEmpty then None else Some(List.minBy _.Values accepted)
        let proven =
            minimum |> Option.exists (fun candidate ->
                let knownLower =
                    tested |> List.sumBy (fun row ->
                        if row.Verdict = Verdict.No && row.Values < candidate.Values then 1 else 0)
                bigint knownLower = preceding grid candidate.Values)
        let passing = accepted |> List.map (fun row -> row.Values.Head) |> Set.ofList
        { Grid = grid; Candidates = tested; MinimumObserved = minimum; IsProvenMinimumOnGrid = proven
          PassingIntervals = Sweep.candidateIntervals grid passing
          Boundaries = boundaries grid tested; UntestedCount = total - bigint tested.Length; Untested = untested }

    let paths requireAll policies assess request scenario =
        Sweep.runAssessing policies assess request scenario |> Result.map (fun report ->
            let rows =
                report.Combinations |> List.map (fun row ->
                    match row.Evaluation with
                    | Ok evaluation ->
                        { Values = row.Values; Verdict = (if requireAll then evaluation.All else evaluation.Exists)
                          Evidence = InverseEvidence.Paths evaluation }
                    | Error message ->
                        { Values = row.Values; Verdict = Verdict.Unknown; Evidence = InverseEvidence.Error message })
            finish report.Candidates report.TotalCombinations report.Untested rows)

    let private sampleOutcome (row: SeedResult) =
        match row.Evaluation with
        | Error error -> InverseSampleOutcome.Error(sprintf "%A" error)
        | Ok sample when sample.Statistics.IsComplete && sample.IneligiblePaths > 0 &&
                         sample.SuccessPaths = 0 && sample.FailurePaths = 0 && sample.IndeterminatePaths = 0 &&
                         sample.Statistics.PolicyRejectedPaths = 0 -> InverseSampleOutcome.ConstraintExcluded
        | Ok sample when sample.Statistics.IsComplete && sample.Executable = Verdict.No &&
                         sample.Statistics.PolicyRejectedPaths > 0 -> InverseSampleOutcome.PolicyRejected
        | Ok sample ->
            match sample.Exists with
            | Verdict.Yes -> InverseSampleOutcome.Success
            | Verdict.No -> InverseSampleOutcome.Failure
            | Verdict.Unknown -> InverseSampleOutcome.Undetermined

    let private seedEvidence detailed measure threshold (measured: SeedReport) =
        let outcomes = measured.Samples |> List.choose (fun sample -> Result.toOption sample.Evaluation |> Option.map _.Exists)
        let successes = outcomes |> List.filter ((=) Verdict.Yes) |> List.length
        let failures = outcomes |> List.filter ((=) Verdict.No) |> List.length
        let requested = measured.Seeds.Length
        let ratio n = Rational.tryCreate (bigint (n: int)) (bigint requested) |> Option.get
        let lower, upper = ratio successes, ratio (requested - failures)
        let evidence =
            if detailed then
                let mean =
                    if measure && measured.Complete then
                        let scores =
                            measured.Samples |> List.choose (fun row ->
                                Result.toOption row.Evaluation
                                |> Option.bind _.Maximum
                                |> Option.bind (fun row -> if row.Value >= 0m then Some(Rational.ofDecimal row.Value) else None))
                        if scores.Length = requested then
                            Rational.tryDivide (List.fold Rational.add (Rational.ofInt 0) scores) (Rational.ofInt requested)
                        else None
                    else None
                InverseEvidence.SeedResults
                    { Samples = measured.Samples |> List.map (fun sample -> sample.Seed, sampleOutcome sample)
                      UnrunSeeds = measured.UnrunSeeds; Complete = measured.Complete; MeanNonnegativeMetric = mean
                      SuccessLowerBound = lower; SuccessUpperBound = upper }
            else InverseEvidence.SeedSample(measured.Samples.Length, successes, failures, requested)
        classifyInterval threshold lower upper, evidence

    let private candidate values evaluate result =
        let verdict, evidence =
            match result with
            | Ok measured -> evaluate measured
            | Error message -> Verdict.Unknown, InverseEvidence.Error message
        { Values = values; Verdict = verdict; Evidence = evidence }

    let private seedReport detailed measure threshold eligibility assess request scenario =
        SeedAnalysis.sweepWithEligibility eligibility assess request scenario |> Result.map (fun report ->
            let rows = report.Combinations |> List.map (fun row -> candidate row.Values (seedEvidence detailed measure threshold) row.Report)
            finish report.Candidates report.TotalCombinations report.Untested rows)

    let seeds assess (request: SeedSweepRequest) scenario =
        let threshold = if System.Double.IsFinite request.Threshold && request.Threshold >= 0.0 && request.Threshold <= 1.0 then
                            Rational.ofDecimal (decimal request.Threshold)
                        else Rational.ofInt 0
        seedReport false false threshold (fun _ -> Verdict.Yes) assess request scenario

    let seedsWithEligibility threshold eligibility assess request scenario =
        seedReport true false threshold eligibility assess request scenario

    let seedsWithMetric threshold eligibility assess request scenario =
        seedReport true true threshold eligibility assess request scenario

    let private exactEvidence detailed threshold (exact: ExactReport) =
        let summary = exact.Summary.Value
        classifyInterval threshold summary.SuccessLowerBound summary.SuccessUpperBound,
        (if detailed then InverseEvidence.ExactResult exact else InverseEvidence.ExactProbability summary)

    let private exactReport detailed threshold eligibility assess variables maxCombinations (request: ExactRequest) scenario =
        match request.Mode with
        | ExactMode.AllChoices -> Error "An exact probability threshold requires one action policy."
        | _ when Rational.compare threshold (Rational.ofInt 0) < 0 || Rational.compare threshold (Rational.ofInt 1) > 0 ->
            Error "The probability threshold must be between zero and one."
        | _ ->
            ExactAnalysis.sweepWithEligibility eligibility assess variables maxCombinations request scenario |> Result.map (fun report ->
                let rows =
                    report.Combinations |> List.map (fun (values, result) -> candidate values (exactEvidence detailed threshold) result)
                finish report.Candidates report.TotalCombinations report.Untested rows)

    let exact threshold assess variables maxCombinations request scenario =
        exactReport false threshold (fun _ -> Verdict.Yes) assess variables maxCombinations request scenario

    let exactWithEligibility threshold eligibility assess variables maxCombinations request scenario =
        exactReport true threshold eligibility assess variables maxCombinations request scenario

    let private evaluateSeedEvidence measure threshold eligibility assess request scenario =
        SeedAnalysis.runAssessingSeed eligibility assess request scenario
        |> Result.map (seedEvidence true measure threshold)

    let evaluateSeeds threshold eligibility assess request scenario =
        evaluateSeedEvidence false threshold eligibility (fun _ -> assess) request scenario

    let evaluateSeedsWithMetric threshold eligibility assess request scenario =
        evaluateSeedEvidence true threshold eligibility (fun _ -> assess) request scenario

    let evaluateSeedsObserving observe measure threshold eligibility assess request scenario =
        let inspect seed history =
            let ((verdict, _) as assessment) = assess history
            observe seed verdict history
            assessment
        evaluateSeedEvidence measure threshold eligibility inspect request scenario

    let evaluateExact threshold eligibility assess (request: ExactRequest) scenario =
        match request.Mode with
        | ExactMode.AllChoices -> Error "An exact probability threshold requires one action policy."
        | ExactMode.Single _ ->
            ExactAnalysis.runWithEligibility eligibility assess request scenario
            |> Result.map (exactEvidence true threshold)

    let isConstraintExcluded candidate = excluded candidate.Evidence
