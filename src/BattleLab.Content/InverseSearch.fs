namespace BattleLab.Content

open BattleLab.Engine

[<RequireQualifiedAccess>]
type InverseEvidence =
    | Paths of CombinationEvaluation
    | SeedSample of tested: int * successful: int * failed: int * requested: int
    | ExactProbability of ExactSummary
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
    let private classifyInterval threshold lower upper =
        if Rational.compare lower threshold >= 0 then Verdict.Yes
        elif Rational.compare upper threshold < 0 then Verdict.No
        else Verdict.Unknown

    let private boundaries grid (tested: InverseCandidate list) =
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

    let seeds assess request scenario =
        SeedAnalysis.sweepAssessing assess request scenario |> Result.map (fun report ->
            let threshold = Rational.ofDecimal (decimal request.Threshold)
            let rows =
                report.Combinations |> List.map (fun row ->
                    match row.Report with
                    | Error message ->
                        { Values = row.Values; Verdict = Verdict.Unknown; Evidence = InverseEvidence.Error message }
                    | Ok measured ->
                        let outcomes = measured.Samples |> List.choose (fun sample -> Result.toOption sample.Evaluation |> Option.map _.Exists)
                        let successes = outcomes |> List.filter ((=) Verdict.Yes) |> List.length
                        let failures = outcomes |> List.filter ((=) Verdict.No) |> List.length
                        let requested = measured.Seeds.Length
                        let ratio n = Rational.tryCreate (bigint (n: int)) (bigint requested) |> Option.get
                        { Values = row.Values; Verdict = classifyInterval threshold (ratio successes) (ratio (requested - failures))
                          Evidence = InverseEvidence.SeedSample(measured.Samples.Length, successes, failures, requested) })
            finish report.Candidates report.TotalCombinations report.Untested rows)

    let exact threshold assess variables maxCombinations (request: ExactRequest) scenario =
        match request.Mode with
        | ExactMode.AllChoices -> Error "An exact probability threshold requires one action policy."
        | _ when Rational.compare threshold (Rational.ofInt 0) < 0 || Rational.compare threshold (Rational.ofInt 1) > 0 ->
            Error "The probability threshold must be between zero and one."
        | _ ->
            ExactAnalysis.sweepAssessing assess variables maxCombinations request scenario |> Result.map (fun report ->
                let rows =
                    report.Combinations |> List.map (fun (values, result) ->
                        match result with
                        | Error message ->
                            { Values = values; Verdict = Verdict.Unknown; Evidence = InverseEvidence.Error message }
                        | Ok exact ->
                            let summary = exact.Summary.Value
                            { Values = values
                              Verdict = classifyInterval threshold summary.SuccessLowerBound summary.SuccessUpperBound
                              Evidence = InverseEvidence.ExactProbability summary })
                finish report.Candidates report.TotalCombinations report.Untested rows)
