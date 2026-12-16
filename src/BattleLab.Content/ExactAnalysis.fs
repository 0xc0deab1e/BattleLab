namespace BattleLab.Content

open System
open System.Collections.Generic
open System.Diagnostics
open BattleLab.Engine

[<RequireQualifiedAccess>]
type ExactMode =
    | Single of (PolicyContext -> ActionChoice option)
    | AllChoices

[<RequireQualifiedAccess>]
type ExactStart =
    | Scenario of Scenario
    | Decision of SimulationDecision

type ExactLimits =
    { MaxAttempts: int option
      MaxSplits: int option }

[<RequireQualifiedAccess>]
type ExactStep =
    | Action of SearchAction
    | Random of answer: ProbabilityAnswer * conditionalWeight: Rational

[<RequireQualifiedAccess>]
type ExactCutoff =
    | Attempts | Splits | Nodes | Depth | ScenarioTurns | BattleBeforeWindow

[<RequireQualifiedAccess>]
type ExactDisposition =
    | Succeeded of metric: decimal
    | Failed of metric: decimal
    | Indeterminate
    | ConstraintExcluded
    | PolicyRejected
    | Unexplored of ExactCutoff
    | ExecutionError of string

type ExactLeaf =
    { Route: ExactStep list
      Weight: Rational
      Disposition: ExactDisposition
      History: SearchHistory option }

type ExactSummary =
    { Success: Rational
      Failure: Rational
      Indeterminate: Rational
      ConstraintExcluded: Rational
      PolicyRejected: Rational
      Unexplored: Rational
      Error: Rational
      Evaluated: Rational
      UnquantifiedDamageMass: Rational
      Total: Rational
      SuccessUpperBound: Rational
      ObservedConditionalSuccess: Rational option
      Distribution: (decimal * Rational) list
      ObservedWeightedSum: Rational
      ObservedConditionalMean: Rational option
      ObservedConditionalVariance: Rational option
      ExpectedValue: Rational option
      Variance: Rational option
      Minimum: decimal option
      Maximum: decimal option }
    member summary.SuccessLowerBound = summary.Success
    member summary.IsComplete = summary.Unexplored.Numerator = 0I && summary.Error.Numerator = 0I
    member summary.IsDeterminate = summary.IsComplete && summary.Indeterminate.Numerator = 0I
    member summary.ConditionalSuccess = if summary.IsDeterminate then summary.ObservedConditionalSuccess else None
    member summary.ConditionalMean = if summary.IsDeterminate then summary.ObservedConditionalMean else None
    member summary.ConditionalVariance = if summary.IsDeterminate then summary.ObservedConditionalVariance else None

type ExactRequest =
    { Settings: SearchSettings
      Mode: ExactMode
      Limits: SearchLimits
      Budget: ExactLimits
      Goal: Constraint
      Constraints: Constraint list
      Metric: Metric
      RetainLeaves: bool }

type ExactReport =
    { Summary: ExactSummary option
      Leaves: ExactLeaf list
      Attempts: int64
      ChoiceNodes: int64
      Splits: int64
      MaxDepthReached: int
      AttemptLimitReached: bool
      NodeLimitReached: bool
      SplitLimitReached: bool
      ErrorMessages: string list
      Elapsed: TimeSpan }

type ExactSweep =
    { Candidates: (InputVariable * decimal list) list
      TotalCombinations: bigint
      Combinations: (decimal list * Result<ExactReport, string>) list
      Untested: seq<decimal list> }

type internal ExactObserver =
    { SelectFor: PolicyContext -> (PolicyContext -> ActionChoice option) option
      Decision: ExactStep list -> PolicyContext -> ActionChoice list -> unit
      Chance: ExactStep list -> ProbabilityRequest -> unit
      Leaf: ExactLeaf -> unit }

[<RequireQualifiedAccess>]
module ExactAnalysis =
    type private Branch =
        { Weight: Rational
          Route: ExactStep list }

    type private Work =
        { Branch: Branch
          Execute: unit -> unit }

    let private zero = Rational.ofInt 0
    let private one = Rational.ofInt 1
    let private add = Rational.add
    let private mul = Rational.multiply

    let private traverseCore
#if C05
            (research: C05Counter option)
#endif
            (observer: ExactObserver option) (decide: (SearchPriorHistory -> SearchCheckpoint list -> (Verdict * Verdict) option) option) trackWork eligibility assess (request: ExactRequest) start =
        let invalidCap minimum = Option.exists (fun cap -> cap < minimum)
        if request.Limits.MaxDepth < 0 || invalidCap 1 request.Limits.MaxNodes
           || invalidCap 1 request.Budget.MaxAttempts || invalidCap 0 request.Budget.MaxSplits then
            Error "Invalid exact search limits."
        else
            let initial =
                match start with
                | ExactStart.Scenario scenario -> Scenario.build { scenario with Seed = 0UL }
                | ExactStart.Decision decision -> Ok decision.SettledSimulation
            let window = request.Settings.Window
            let valid =
                match start with
                | ExactStart.Decision decision -> Ok(SearchSemantics.validWindow decision.Action.State window)
                | _ -> initial |> Result.map (fun simulation -> SearchSemantics.validWindow simulation.State window)
            if valid = Ok false then Error "Invalid analysis window."
            else
                let timer = Stopwatch.StartNew()
                let single =
                    match request.Mode with ExactMode.Single choose -> Some choose | ExactMode.AllChoices -> None
                let pending = Stack<IEnumerator<Work>>()
                let leaves = ResizeArray<ExactLeaf>()
                let mutable errorMessages = Set.empty<string>
                let mutable attempts = 0L
                let mutable splits = 0L
                let mutable depthReached = 0
                let mutable choiceNodes = 0L
                let mutable attemptCap = false
                let mutable nodeCap = false
                let mutable splitCap = false
                let mutable running = true
                let mutable success, failure, excluded, rejected, unexplored, errors = zero, zero, zero, zero, zero, zero
                let mutable unknownDamage = zero
                let mutable stopped = zero
                let mutable settledTurns, settledEvents = 0L, 0L
                let mutable indeterminate = zero
                let mutable distribution = Map.empty<decimal, Rational>
                let latest = window |> Option.bind _.ThroughTime
                let boundaries = SearchSemantics.boundaries window
                let predicates = boundaries |> List.choose (function WindowBoundary.Event predicate -> Some predicate | _ -> None)
                let stopEvent =
                    if predicates.IsEmpty then None
                    else Some(fun (event: obj) -> predicates |> List.exists (fun predicate -> predicate (unbox<BattleEvent> event)))

                let record branch disposition history =
                    let weight = branch.Weight
                    match disposition with
                    | ExactDisposition.Succeeded measured when single.IsSome ->
                        success <- add success weight
                        distribution <- distribution |> Map.change measured (fun prior -> Some(add (defaultArg prior zero) weight))
                    | ExactDisposition.Failed measured when single.IsSome ->
                        failure <- add failure weight
                        distribution <- distribution |> Map.change measured (fun prior -> Some(add (defaultArg prior zero) weight))
                    | ExactDisposition.ConstraintExcluded when single.IsSome -> excluded <- add excluded weight
                    | ExactDisposition.Indeterminate when single.IsSome -> indeterminate <- add indeterminate weight
                    | ExactDisposition.PolicyRejected when single.IsSome -> rejected <- add rejected weight
                    | ExactDisposition.Unexplored _ when single.IsSome -> unexplored <- add unexplored weight
                    | ExactDisposition.ExecutionError message ->
                        if single.IsSome then errors <- add errors weight
                        errorMessages <- Set.add message errorMessages
                    | _ -> ()
                    match observer with
                    | Some capture -> capture.Leaf { Route = List.rev branch.Route; Weight = weight; Disposition = disposition; History = history }
                    | None when request.RetainLeaves || single.IsNone ->
                        leaves.Add { Route = List.rev branch.Route; Weight = weight; Disposition = disposition; History = history }
                    | None -> ()

                let history state depth path (checkpoints: SearchCheckpoint list) reason =
                    { Path = { Actions = List.rev path; FinalState = state; ChoicesConsumed = depth; End = reason
                               DamageCoverage = checkpoints |> Seq.collect _.Events |> DamageCoverage.ofEvents }
                      Prior = request.Settings.PriorHistory
                      Checkpoints = List.rev checkpoints }

                let finish branch state depth path checkpoints reason =
                    let result = history state depth path checkpoints reason
                    let disposition =
                        let eligible = if Analysis.qualifies request.Constraints result then eligibility result else Verdict.No
                        match eligible with
                        | Verdict.No -> ExactDisposition.ConstraintExcluded
                        | Verdict.Unknown -> ExactDisposition.Indeterminate
                        | Verdict.Yes ->
                            if single.IsSome && result.Path.DamageCoverage.UnquantifiedContacts > 0 then
                                unknownDamage <- add unknownDamage branch.Weight
                            match assess result |> fst with
                            | Verdict.Yes -> ExactDisposition.Succeeded (Analysis.measurePath request.Metric result).Value
                            | Verdict.No -> ExactDisposition.Failed (Analysis.measurePath request.Metric result).Value
                            | Verdict.Unknown -> ExactDisposition.Indeterminate
                    record branch disposition (Some result)

                let cut branch (state: BattleState) time depth path checkpoint choice events =
                    let turns = events |> List.sumBy (function TurnConsumed _ -> 1L | _ -> 0L)
                    let point =
                        { State = state; Time = time; TurnsConsumed = state.TurnsConsumed + turns
                          Choice = choice; Depth = depth; Events = events }
                    finish branch state depth path (point :: checkpoint) PathEnd.EventBoundary

                let settle (simulation: Simulation) depth action events checkpoints =
                    if trackWork then
                        if simulation.TurnsCompleted > 0 then settledTurns <- settledTurns + 1L
                        settledEvents <- settledEvents + int64 (List.length events)
                    let state = simulation.State
                    { State = state; Time = state.Time; TurnsConsumed = state.TurnsConsumed
                      Choice = action; Depth = depth; Events = events } :: checkpoints

                let push (work: seq<Work>) = pending.Push(work.GetEnumerator())

                let split branch point continueChild =
                    if request.Budget.MaxSplits |> Option.exists (fun limit -> splits >= int64 limit) then
                        splitCap <- true
                        record branch (ExactDisposition.Unexplored ExactCutoff.Splits) None
                    else
                        splits <- splits + 1L
                        observer |> Option.iter (fun capture -> capture.Chance (List.rev branch.Route) point)
                        ProbabilityRequest.outcomes point
                        |> Seq.map (fun (result, weight) ->
                            let answer = { Request = point; Outcome = result }
                            let child = { Route = ExactStep.Random(answer, weight) :: branch.Route; Weight = mul branch.Weight weight }
                            continueChild child answer)
                        |> push

                // Retry only this entry, advance, or submit, starting from its immutable boundary.
                let segment
#if C05
                        resumeSubmit
#endif
                        branch run complete cut =
#if C05
                    let rec work branch answers currentRun currentAnswers resumed =
#else
                    let rec work branch answers =
#endif
                        { Branch = branch
                          Execute = fun () ->
#if C05
                            let cursor = ReplayCursor(currentAnswers, stopEvent)
                            cursor.Research <- research
                            if resumed then
                                research |> Option.iter (fun counter -> counter.Resumes <- counter.Resumes + 1L)
#else
                            let cursor = ReplayCursor(List.rev answers, stopEvent)
#endif
                            try
#if C05
                                let result = currentRun cursor
#else
                                let result = run cursor
#endif
                                if not cursor.IsConsumed then
                                    record branch (ExactDisposition.ExecutionError "Unused probability replay answers.") None
                                else
                                    match result with
                                    | Ok value -> complete branch value
                                    | Error error -> record branch (ExactDisposition.ExecutionError error) None
                            with
#if C05
                            | Scenario.C05SubmitPaused(point, prefix, resume) ->
                                match resumeSubmit with
                                | Some resumeSubmit ->
                                    split branch point (fun child answer ->
                                        work child (answer :: answers) (resumeSubmit resume) (prefix @ [answer]) true)
                                | None -> invalidOp "Unexpected action suspension outside submit."
#endif
                            | ProbabilityRequired point ->
#if C05
                                if resumed then
                                    research |> Option.iter (fun counter -> counter.Fallbacks <- counter.Fallbacks + 1L)
                                split branch point (fun child answer ->
                                    let full = answer :: answers
                                    work child full run (List.rev full) false)
#else
                                split branch point (fun child answer -> work child (answer :: answers))
#endif
                            | ProbabilityReplayMismatch message ->
                                record branch (ExactDisposition.ExecutionError message) None
                            | ProbabilityEventBoundary(time, events) ->
                                if cursor.IsConsumed then cut branch time events
                                else record branch (ExactDisposition.ExecutionError "Unused replay answers at event boundary.") None }
#if C05
                    push (Seq.singleton (work branch [] run [] false))
#else
                    push (Seq.singleton (work branch []))
#endif


                let finishBattle branch (simulation: Simulation) depth path checkpoints outcome =
                    if window.IsNone || boundaries |> List.exists (function WindowBoundary.BattleEnd -> true | _ -> false) then
                        finish branch simulation.State depth path checkpoints (PathEnd.BattleFinished outcome)
                    else record branch (ExactDisposition.Unexplored ExactCutoff.BattleBeforeWindow) None

                let rec proceed branch (simulation: Simulation) depth path checkpoints =
                    let state = simulation.State
                    if boundaries |> List.exists (SearchSemantics.stateBoundary state) then
                        finish branch state depth path checkpoints PathEnd.StateBoundary
                    else
                        match simulation.Result with
                        | Ongoing when simulation.TurnsCompleted >= simulation.TurnLimit ->
                            if window.IsNone then finish branch state depth path checkpoints PathEnd.ScenarioTurnLimit
                            else record branch (ExactDisposition.Unexplored ExactCutoff.ScenarioTurns) None
                        | Ongoing when window.IsNone && depth = request.Limits.MaxDepth ->
                            finish branch state depth path checkpoints PathEnd.DepthLimit
                        | Ongoing ->
                            let proof = decide |> Option.bind (fun probe ->
                                probe request.Settings.PriorHistory (List.rev checkpoints))
                            match proof with
                            | Some(eligibility, goal) ->
                                stopped <- add stopped branch.Weight
                                let disposition =
                                    match eligibility, goal with
                                    | Verdict.No, _ -> ExactDisposition.ConstraintExcluded
                                    | Verdict.Unknown, _ | _, Verdict.Unknown -> ExactDisposition.Indeterminate
                                    | Verdict.Yes, Verdict.Yes -> ExactDisposition.Succeeded 0m
                                    | Verdict.Yes, Verdict.No -> ExactDisposition.Failed 0m
                                record branch disposition None
                            | None -> advance branch simulation depth path checkpoints
                        | outcome -> finishBattle branch simulation depth path checkpoints outcome

                and advance branch (simulation: Simulation) depth path checkpoints =
                    let state = simulation.State
                    segment
#if C05
                        None
#endif
                        branch (fun cursor -> Scenario.advanceReplay cursor latest simulation |> Result.mapError (sprintf "%A"))
                        (fun child step ->
                            match step with
                            | None -> finish child state depth path checkpoints (PathEnd.TimeBoundary latest.Value)
                            | Some(TurnAdvanced(next, events)) -> proceed child next depth path (settle next depth None events checkpoints)
                            | Some(InputRequired decision) -> select false child simulation decision depth path checkpoints
                            | Some(SimulationEnded(final, outcome)) -> finishBattle child final depth path checkpoints outcome
                            | Some(TurnLimitReached _) -> record child (ExactDisposition.Unexplored ExactCutoff.ScenarioTurns) None)
                        (fun child time events -> cut child state time depth path checkpoints None events)

                and select anchored branch prior (decision: SimulationDecision) depth path checkpoints =
                    let action = decision.Action
                    let decisionEvents = if anchored then [] else action.Events
                    let newEvents events = if anchored then List.skip action.Events.Length events else events
                    let choices =
                        match observer with
                        | None ->
                            SearchSemantics.choices single request.Settings.Policies request.Settings.PriorHistory decision depth path checkpoints decisionEvents
                            |> Seq.cache
                        | Some capture ->
                            let context = SearchSemantics.policyContext request.Settings.PriorHistory decision depth path checkpoints decisionEvents
                            let choices = SearchSemantics.restrict (capture.SelectFor context) request.Settings.Policies context |> Seq.toList
                            if not choices.IsEmpty && depth < request.Limits.MaxDepth then
                                capture.Decision (List.rev branch.Route) context choices
                            List.toSeq choices
                    if Seq.isEmpty choices then
                        let point =
                            { State = action.State; Time = action.State.Time; TurnsConsumed = action.State.TurnsConsumed
                              Choice = None; Depth = depth; Events = decisionEvents }
                        record branch ExactDisposition.PolicyRejected (Some(history action.State depth path (point :: checkpoints) PathEnd.PolicyRejected))
                    elif depth = request.Limits.MaxDepth then record branch (ExactDisposition.Unexplored ExactCutoff.Depth) None
                    else
                        choices |> Seq.map (fun choice ->
                            let selected = { ActorId = action.Turn.ActorId; Choice = choice }
                            let child = { branch with Route = ExactStep.Action selected :: branch.Route }
                            { Branch = child
                              Execute = fun () ->
                                if request.Limits.MaxNodes |> Option.exists (fun limit -> choiceNodes >= int64 limit) then
                                    nodeCap <- true
                                    record child (ExactDisposition.Unexplored ExactCutoff.Nodes) None
                                    if single.IsNone then running <- false
                                else
                                    choiceNodes <- choiceNodes + 1L
                                    depthReached <- max depthReached (depth + 1)
                                    let nextDepth, path = depth + 1, selected :: path
                                    segment
#if C05
                                        (Some(fun resume cursor -> resume cursor |> Result.mapError (sprintf "%A")))
#endif
                                        child (fun cursor -> Scenario.submitReplay cursor choice decision |> Result.mapError (sprintf "%A"))
                                        (fun result step ->
                                            match step with
                                            | TurnAdvanced(next, events) ->
                                                proceed result next nextDepth path (settle next nextDepth (Some selected) (newEvents events) checkpoints)
                                            | _ -> record result (ExactDisposition.ExecutionError "Submit did not settle a turn.") None)
                                        (fun result time events ->
                                            let before = if anchored then action.State else prior.State
                                            cut result before time nextDepth path checkpoints (Some selected) (newEvents events)) })
                        |> push

                let root = { Weight = one; Route = [] }
                try
                    match start, initial with
                    | _, Error message -> record root (ExactDisposition.ExecutionError message) None
                    | ExactStart.Decision decision, Ok simulation ->
                        choiceNodes <- 1L
                        push (Seq.singleton {
                            Branch = root
                            Execute = fun () ->
                                let state = decision.Action.State
                                let checkpoint =
                                    { State = state; Time = state.Time; TurnsConsumed = state.TurnsConsumed
                                      Choice = None; Depth = 0; Events = [] }
                                if boundaries |> List.exists (SearchSemantics.stateBoundary state) then
                                    finish root state 0 [] [checkpoint] PathEnd.StateBoundary
                                elif request.Limits.MaxDepth = 0 && window.IsNone then
                                    finish root state 0 [] [checkpoint] PathEnd.DepthLimit
                                else
                                    match latest with
                                    | Some time when Rational.compare state.Time time > 0 ->
                                        finish root state 0 [] [checkpoint] (PathEnd.TimeBoundary time)
                                    | _ -> select true root simulation decision 0 [] [checkpoint] })
                    | ExactStart.Scenario _, Ok entry ->
                        choiceNodes <- 1L
                        segment
#if C05
                            None
#endif
                            root (fun cursor -> Scenario.enterReplay cursor entry)
                            (fun child prepared -> proceed child prepared 0 [] (settle prepared 0 None prepared.InitialEvents []))
                            (fun child time events -> cut child entry.State time 0 [] [] None events)

                    while pending.Count > 0 && running do
                        let frame = pending.Peek()
                        if not (frame.MoveNext()) then
                            pending.Pop() |> ignore
                            frame.Dispose()
                        else
                            let current = frame.Current
                            if request.Budget.MaxAttempts |> Option.exists (fun limit -> attempts >= int64 limit) then
                                attemptCap <- true
                                record current.Branch (ExactDisposition.Unexplored ExactCutoff.Attempts) None
                                // Single-policy frontiers are disjoint probability mass. Choice alternatives have no common mass.
                                if single.IsNone then running <- false
                            else
                                attempts <- attempts + 1L
                                current.Execute()
                finally
                    for frame in pending do frame.Dispose()

                let summary =
                    single |> Option.map (fun _ ->
                        let evaluated = add success failure
                        let values = Map.toList distribution
                        let moment power =
                            values |> List.fold (fun total (value, weight) -> add total (mul weight (power (Rational.ofDecimal value)))) zero
                        let weighted = moment id
                        let mean = Rational.tryDivide weighted evaluated
                        let variance =
                            mean |> Option.bind (fun mean ->
                                Rational.tryDivide (moment (fun x -> mul x x)) evaluated
                                |> Option.map (fun second -> Rational.subtract second (mul mean mean)))
                        let allDefined = evaluated = one
                        { Success = success; Failure = failure; Indeterminate = indeterminate; ConstraintExcluded = excluded; PolicyRejected = rejected
                          Unexplored = unexplored; Error = errors; Evaluated = evaluated; UnquantifiedDamageMass = unknownDamage
                          Total = [success; failure; indeterminate; excluded; rejected; unexplored; errors] |> List.fold add zero
                          SuccessUpperBound = [success; indeterminate; unexplored; errors] |> List.fold add zero
                          ObservedConditionalSuccess = Rational.tryDivide success evaluated
                          Distribution = values; ObservedWeightedSum = weighted
                          ObservedConditionalMean = mean; ObservedConditionalVariance = variance
                          ExpectedValue = if allDefined then mean else None
                          Variance = if allDefined then variance else None
                          Minimum = values |> List.tryHead |> Option.map fst
                          Maximum = values |> List.tryLast |> Option.map fst })
                timer.Stop()
                let report =
                    { Summary = summary; Leaves = List.ofSeq leaves; Attempts = attempts; ChoiceNodes = choiceNodes; Splits = splits
                      MaxDepthReached = depthReached; AttemptLimitReached = attemptCap; NodeLimitReached = nodeCap
                      SplitLimitReached = splitCap; ErrorMessages = Set.toList errorMessages; Elapsed = timer.Elapsed }
                Ok(report, stopped, settledTurns, settledEvents)

#if C05
    let private traverse = traverseCore None

    let runC05Baseline proof (request: ExactRequest) scenario =
        traverseCore None None proof false (fun _ -> Verdict.Yes) (Analysis.assessConstraint request.Goal) request (ExactStart.Scenario scenario)
        |> Result.map (fun (report, stopped, _, _) -> report, stopped)

    let runC05 mode proof (request: ExactRequest) scenario =
        let counter = C05Counter mode
        traverseCore (Some counter) None proof false (fun _ -> Verdict.Yes) (Analysis.assessConstraint request.Goal) request (ExactStart.Scenario scenario)
        |> Result.map (fun (report, stopped, _, _) ->
            report, stopped,
            {| ProgramEvaluations = counter.ProgramEvaluations; Operations = counter.Operations
               Captures = counter.Captures; Resumes = counter.Resumes; Fallbacks = counter.Fallbacks
               MaximumPending = counter.MaximumPending |})
#else
    let private traverse = traverseCore
#endif

    let runFrom eligibility assess request start =
        traverse None None false eligibility assess request start |> Result.map (fun (report, _, _, _) -> report)

    let runWithEligibility eligibility assess request scenario = runFrom eligibility assess request (ExactStart.Scenario scenario)

    let runAssessing assess request scenario = runWithEligibility (fun _ -> Verdict.Yes) assess request scenario

    let run (request: ExactRequest) scenario = runAssessing (Analysis.assessConstraint request.Goal) request scenario

    /// Opt-in probability of an AST goal. A stopped branch is not a validated suffix.
    let runGoalOnly decide eligibility assess settings select limits budget scenario =
        let request =
            { Settings = { settings with Window = None }; Mode = ExactMode.Single select; Limits = limits; Budget = budget
              Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
              Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = false }
        traverse None decide true eligibility assess request (ExactStart.Scenario scenario)
        |> Result.map (fun (report, stopped, turns, events) ->
            let result = report.Summary.Value
            {| Complete = result.IsComplete; Determinate = result.IsDeterminate
               Success = result.Success; Failure = result.Failure; Indeterminate = result.Indeterminate
               Total = result.Total; Unexplored = result.Unexplored; Error = result.Error
               PolicyRejected = result.PolicyRejected; ConstraintExcluded = result.ConstraintExcluded
               Lower = result.SuccessLowerBound; Upper = result.SuccessUpperBound; StoppedMass = stopped
               Attempts = report.Attempts; Splits = report.Splits; ChoiceNodes = report.ChoiceNodes
               SettledTurns = turns; SettledEvents = events |})

    let internal observe observer eligibility assess request start =
        traverse (Some observer) None false eligibility assess { request with Mode = ExactMode.AllChoices } start
        |> Result.map (fun (report, _, _, _) -> report)

    let internal sweepWithEligibility eligibility assess variables maxInputs request scenario =
        Sweep.inputSpace variables maxInputs scenario
        |> Result.map (fun (candidates, total, all, selected) ->
            let rows =
                selected |> Seq.map (fun values ->
                    values, (Sweep.configureScenario variables values scenario |> Result.bind (runWithEligibility eligibility assess request))) |> Seq.toList
            { Candidates = candidates; TotalCombinations = total; Combinations = rows
              Untested = Seq.skip rows.Length all })

    let sweepAssessing assess variables maxInputs request scenario =
        sweepWithEligibility (fun _ -> Verdict.Yes) assess variables maxInputs request scenario

    let sweep variables maxInputs (request: ExactRequest) scenario =
        sweepAssessing (Analysis.assessConstraint request.Goal) variables maxInputs request scenario
