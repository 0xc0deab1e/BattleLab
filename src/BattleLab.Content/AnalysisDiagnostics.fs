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
      SuccessPaths: int
      FailurePaths: int
      IndeterminatePaths: int
      ConstraintExcludedPaths: int
      NoValidActionPaths: int
      StagePaths: Map<StageResult option, int>
      Counterexamples: AnalysisCounterexample list }

[<RequireQualifiedAccess>]
module AnalysisDiagnostics =
    let private condition name requiresQuantifiedDamage related assess : DiagnosticCondition =
        { Name = name; Related = fun event -> related event || (requiresQuantifiedDamage && DamageCoverage.isUnquantified event)
          Assess = fun history ->
            if requiresQuantifiedDamage && history.Path.DamageCoverage.UnquantifiedContacts > 0 then Verdict.Unknown
            else assess history }

    let fromConstraint name requiresQuantifiedDamage related constraint' =
        condition name requiresQuantifiedDamage related (Analysis.assessConstraint constraint' >> fst)

    let fromExpression name requiresQuantifiedDamage related scope inWindow expression =
        let rec readsHp = function
            | ConditionExpr.Compare(MetricExpr.State(StateValue.Hp _), _)
            | ConditionExpr.CompareValues(MetricExpr.State(StateValue.Hp _), _, _) -> true
            | ConditionExpr.And items | ConditionExpr.Or items -> List.exists readsHp items
            | ConditionExpr.Not item -> readsHp item
            | _ -> false
        let tracksHp = readsHp expression
        let relatedEvidence event = related event || (tracksHp && DamageCoverage.isUnquantified event)
        condition name requiresQuantifiedDamage relatedEvidence (AnalysisAst.assessHistory scope inWindow expression >> fst)

    let assess conditions history =
        conditions |> List.fold (fun result item ->
            if result = Verdict.No then result
            else
                match result, item.Assess history with
                | _, Verdict.No -> Verdict.No
                | Verdict.Unknown, _ | _, Verdict.Unknown -> Verdict.Unknown
                | _ -> Verdict.Yes) Verdict.Yes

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
        match history.Path.End with
        | PathEnd.PolicyRejected -> Some DiagnosticReason.NoValidAction
        | _ when checks.IsEmpty -> None
        | _ when noSkill -> Some DiagnosticReason.NoValidAction
        | _ when failed -> Some DiagnosticReason.ConditionFailed
        | _ when checks |> List.exists (fun check ->
            check.Verdict = Verdict.Unknown && List.exists (snd >> DamageCoverage.isUnquantified) check.Events) ->
            Some DiagnosticReason.UnquantifiedDamage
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
            | ExactDisposition.ConstraintExcluded, _ -> Some DiagnosticReason.ConstraintExcluded
            | ExactDisposition.Failed _, Some history -> reason checks history |> Option.orElse (Some DiagnosticReason.ConditionFailed)
            | _, Some history -> reason checks history |> Option.orElse (Some DiagnosticReason.Indeterminate)
            | _ -> Some DiagnosticReason.Indeterminate
        issue |> Option.map (fun item ->
            counterexample scenario (DiagnosticReplay.Exact(leaf.Weight, leaf.Route)) item checks leaf.History)

    let private stageResult limit (history: SearchHistory) =
        match history.Path.End with
        | PathEnd.BattleFinished outcome -> StageTurnLimit.result limit outcome
        | _ -> None

    let stageMasses limit leaves =
        leaves |> Seq.fold (fun totals (leaf: ExactLeaf) ->
            let result = leaf.History |> Option.bind (stageResult limit)
            match result, leaf.Disposition with
            | None, (ExactDisposition.PolicyRejected | ExactDisposition.ExecutionError _) -> totals
            | _ ->
                Map.change result (fun weight ->
                    Some(Rational.add leaf.Weight (defaultArg weight (Rational.ofInt 0)))) totals) Map.empty

    let searchWithConstraints settings limits constraints conditions (scenario: Scenario) =
        Scenario.prepare scenario
        |> Result.bind (fun simulation ->
            let examples = ResizeArray<AnalysisCounterexample>()
            let mutable success, failure, indeterminate, excluded, noAction = 0, 0, 0, 0, 0
            let mutable stagePaths = Map.empty
            let retain representative =
                if not (examples |> Seq.exists (fun previous -> previous.Reason = representative.Reason)) then
                    examples.Add representative
            let visit (history: SearchHistory) =
                scenario.StageTurnLimit |> Option.iter (fun limit ->
                    let result = stageResult limit history
                    stagePaths <- Map.change result (fun count -> Some(defaultArg count 0 + 1)) stagePaths)
                let eligibility = evidence constraints history
                let replay = DiagnosticReplay.Seed scenario.Seed
                let assessment, checks =
                    if eligibility |> List.exists (fun check -> check.Verdict = Verdict.No) then
                        Some DiagnosticReason.ConstraintExcluded, eligibility
                    elif not eligibility.IsEmpty then reason eligibility history, eligibility
                    else
                        let goals = evidence conditions history
                        reason goals history, goals
                match assessment with
                | None -> success <- success + 1
                | Some cause ->
                    match cause with
                    | DiagnosticReason.ConstraintExcluded -> excluded <- excluded + 1
                    | DiagnosticReason.UnquantifiedDamage | DiagnosticReason.Indeterminate -> indeterminate <- indeterminate + 1
                    | DiagnosticReason.NoValidAction -> noAction <- noAction + 1
                    | _ -> failure <- failure + 1
                    retain (counterexample scenario replay cause checks (Some history))
            let rejected history = inspect scenario conditions history |> Option.iter retain
            Search.visitSelecting None settings visit rejected limits (SearchStart.Simulation simulation)
            |> Result.mapError (sprintf "%A")
            |> Result.map (fun stats ->
                if stats.NodeLimitReached then
                    retain (counterexample scenario (DiagnosticReplay.Seed scenario.Seed) (DiagnosticReason.LimitReached "nodes") [] None)
                if stats.IncompletePaths > 0 then
                    retain (counterexample scenario (DiagnosticReplay.Seed scenario.Seed) (DiagnosticReason.LimitReached "before_window") [] None)
                { Statistics = stats; Counterexamples = List.ofSeq examples
                  SuccessPaths = success; FailurePaths = failure; IndeterminatePaths = indeterminate
                  ConstraintExcludedPaths = excluded; NoValidActionPaths = noAction; StagePaths = stagePaths }))

    let search settings limits conditions scenario =
        searchWithConstraints settings limits [] conditions scenario
