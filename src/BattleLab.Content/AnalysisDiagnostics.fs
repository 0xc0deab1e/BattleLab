namespace BattleLab.Content

open BattleLab.Engine

type DiagnosticCondition =
    { Name: string
      Assess: SearchHistory -> Verdict
      Related: BattleEvent -> bool }

type ConditionEvidence =
    { Name: string
      Verdict: Verdict
      Events: (int * BattleEvent) list }

[<RequireQualifiedAccess>]
type DiagnosticReason =
    | ConditionFailed
    | NoValidAction
    | LimitReached of string
    | UnquantifiedDamage
    | Indeterminate
    | ConstraintExcluded
    | ExecutionError of string

[<RequireQualifiedAccess>]
type DiagnosticReplay =
    | Seed of uint64
    | Exact of weight: Rational * route: ExactStep list

type AnalysisCounterexample =
    { Input: Scenario
      Replay: DiagnosticReplay
      Actions: SearchAction list
      End: PathEnd option
      Reason: DiagnosticReason
      Conditions: ConditionEvidence list
      DamageCoverage: DamageCoverage option }

type DiagnosticSearchReport =
    { Statistics: SearchStatistics
      Counterexamples: AnalysisCounterexample list }

[<RequireQualifiedAccess>]
module AnalysisDiagnostics =
    let fromConstraint name requiresQuantifiedDamage related constraint' : DiagnosticCondition =
        { Name = name; Related = related
          Assess = fun history ->
            if requiresQuantifiedDamage && history.Path.DamageCoverage.UnquantifiedContacts > 0 then Verdict.Unknown
            elif (Analysis.evaluate constraint' history).IsSome then Verdict.Yes
            else Verdict.No }

    let private events (history: SearchHistory) = history.Checkpoints |> List.collect _.Events

    let private evidence conditions history =
        let indexed = events history |> List.indexed
        conditions |> List.choose (fun (condition: DiagnosticCondition) ->
            match condition.Assess history with
            | Verdict.Yes -> None
            | answer ->
                Some { Name = condition.Name; Verdict = answer
                       Events = indexed |> List.filter (snd >> condition.Related) })

    let private reason checks history =
        let noSkill = events history |> List.exists (function ActionSkipped(_, NoAvailableSkill) -> true | _ -> false)
        let failed = checks |> List.exists (fun check -> check.Verdict = Verdict.No)
        let unknown = checks |> List.exists (fun check -> check.Verdict = Verdict.Unknown)
        match history.Path.End with
        | PathEnd.PolicyRejected -> Some DiagnosticReason.NoValidAction
        | _ when checks.IsEmpty -> None
        | _ when noSkill -> Some DiagnosticReason.NoValidAction
        | _ when failed -> Some DiagnosticReason.ConditionFailed
        | _ when unknown && history.Path.DamageCoverage.UnquantifiedContacts > 0 -> Some DiagnosticReason.UnquantifiedDamage
        | _ -> Some DiagnosticReason.Indeterminate

    let private counterexample scenario replay reason checks (history: SearchHistory option) =
        let actions =
            match replay with
            | DiagnosticReplay.Seed _ -> history |> Option.map (fun h -> h.Path.Actions) |> Option.defaultValue []
            | DiagnosticReplay.Exact(_, route) -> route |> List.choose (function ExactStep.Action action -> Some action | _ -> None)
        { Input = scenario; Replay = replay; Actions = actions; Reason = reason; Conditions = checks
          End = history |> Option.map (fun h -> h.Path.End)
          DamageCoverage = history |> Option.map (fun h -> h.Path.DamageCoverage) }

    let inspect scenario conditions history =
        let checks = evidence conditions history
        reason checks history
        |> Option.map (fun issue -> counterexample scenario (DiagnosticReplay.Seed scenario.Seed) issue checks (Some history))

    let fromExactLeaf scenario conditions (leaf: ExactLeaf) =
        let checks = leaf.History |> Option.map (evidence conditions) |> Option.defaultValue []
        let issue =
            match leaf.Disposition, leaf.History with
            | ExactDisposition.Succeeded _, _ when checks.IsEmpty -> None
            | ExactDisposition.Unexplored limit, _ ->
                let label =
                    match limit with
                    | ExactCutoff.Attempts -> "attempts" | ExactCutoff.Splits -> "splits" | ExactCutoff.Nodes -> "nodes"
                    | ExactCutoff.Depth -> "depth" | ExactCutoff.ScenarioTurns -> "scenario_turns"
                    | ExactCutoff.BattleBeforeWindow -> "battle_before_window"
                Some(DiagnosticReason.LimitReached label)
            | ExactDisposition.ExecutionError message, _ -> Some(DiagnosticReason.ExecutionError message)
            | ExactDisposition.PolicyRejected, _ -> Some DiagnosticReason.NoValidAction
            | ExactDisposition.ConstraintExcluded, Some history when
                (checks |> List.exists (fun check -> check.Verdict = Verdict.Unknown))
                && history.Path.DamageCoverage.UnquantifiedContacts > 0 -> Some DiagnosticReason.UnquantifiedDamage
            | ExactDisposition.ConstraintExcluded, _ -> Some DiagnosticReason.ConstraintExcluded
            | ExactDisposition.Failed _, Some history -> reason checks history |> Option.orElse (Some DiagnosticReason.ConditionFailed)
            | _, Some history -> reason checks history |> Option.orElse (Some DiagnosticReason.Indeterminate)
            | _ -> Some DiagnosticReason.Indeterminate
        issue |> Option.map (fun item ->
            counterexample scenario (DiagnosticReplay.Exact(leaf.Weight, leaf.Route)) item checks leaf.History)

    let search settings limits conditions (scenario: Scenario) =
        Scenario.prepare scenario
        |> Result.bind (fun simulation ->
            let examples = ResizeArray<AnalysisCounterexample>()
            let retain representative =
                if not (examples |> Seq.exists (fun previous -> previous.Reason = representative.Reason)) then
                    examples.Add representative
            let visit history = inspect scenario conditions history |> Option.iter retain
            Search.visitSelecting None settings visit visit limits (SearchStart.Simulation simulation)
            |> Result.mapError (sprintf "%A")
            |> Result.map (fun stats ->
                if stats.NodeLimitReached then
                    retain (counterexample scenario (DiagnosticReplay.Seed scenario.Seed) (DiagnosticReason.LimitReached "nodes") [] None)
                if stats.IncompletePaths > 0 then
                    retain (counterexample scenario (DiagnosticReplay.Seed scenario.Seed) (DiagnosticReason.LimitReached "before_window") [] None)
                { Statistics = stats; Counterexamples = List.ofSeq examples }))
