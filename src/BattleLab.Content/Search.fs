namespace BattleLab.Content

open System
open System.Collections.Generic
open System.Diagnostics
open BattleLab.Engine

type SearchLimits =
    { MaxDepth: int
      MaxNodes: int option }

type SearchAction =
    { ActorId: string
      Choice: ActionChoice }

type SearchPriorHistory =
    { Actions: SearchAction list
      Events: BattleEvent list }

type PolicyContext =
    { State: BattleState
      Turn: BattleTurn
      LegalChoices: seq<ActionChoice>
      Choices: seq<ActionChoice>
      Options: SkillOption list
      Prior: SearchPriorHistory
      SinceStart: SearchPriorHistory
      Depth: int }

[<RequireQualifiedAccess>]
type ActionPolicy =
    | Exhaustive
    | Fixed of ActionChoice
    | Filtered of (ActionChoice -> bool)
    | Dynamic of (PolicyContext -> ActionPolicy)

[<RequireQualifiedAccess>]
type PolicyScope = Battle | Team of TeamId | Actor of string

type PolicyBinding = { Scope: PolicyScope; Policy: ActionPolicy }

[<RequireQualifiedAccess>]
type UnavailableAction = Reject | Fallback of ActionPolicy

[<RequireQualifiedAccess>]
module ActionPolicy =
    let internal inScope scope (state: BattleState) actor =
        match scope with
        | PolicyScope.Battle -> true
        | PolicyScope.Team team -> state.Units[actor].Team = team
        | PolicyScope.Actor id -> actor = id

    let sequence scope (steps: ActionChoice list) afterward unavailable =
        ActionPolicy.Dynamic(fun context ->
            let consumed =
                Seq.append context.Prior.Actions context.SinceStart.Actions
                |> Seq.filter (fun action -> inScope scope context.State action.ActorId)
                |> Seq.length
            match List.tryItem consumed steps with
            | None -> afterward
            | Some action when Seq.contains action context.Choices -> ActionPolicy.Fixed action
            | Some _ ->
                match unavailable with
                | UnavailableAction.Reject -> ActionPolicy.Filtered(fun _ -> false)
                | UnavailableAction.Fallback policy -> policy)

    let internal apply bindings (context: PolicyContext) =
        let priority binding =
            match binding.Scope with PolicyScope.Battle -> 0 | PolicyScope.Team _ -> 1 | PolicyScope.Actor _ -> 2
        let rec restrict context = function
            | ActionPolicy.Exhaustive -> context.Choices
            | ActionPolicy.Fixed choice -> context.Choices |> Seq.filter ((=) choice)
            | ActionPolicy.Filtered predicate -> context.Choices |> Seq.filter predicate
            | ActionPolicy.Dynamic select -> restrict context (select context)
        bindings
        |> List.indexed
        |> List.filter (fun (_, binding) -> inScope binding.Scope context.State context.Turn.ActorId)
        |> List.sortBy (fun (index, binding) -> priority binding, index)
        |> List.fold (fun choices (_, binding) -> restrict { context with Choices = choices } binding.Policy) context.LegalChoices

[<RequireQualifiedAccess>]
type WindowBoundary =
    | TotalTurns of int64
    | UnitTurns of string * int64
    | TeamTurns of TeamId * int64
    | State of (BattleState -> bool)
    | Event of (BattleEvent -> bool)
    | BattleEnd

type SearchWindow =
    { ThroughTime: Rational option
      StopAt: WindowBoundary list }

type SearchSettings =
    { Window: SearchWindow option
      Policies: PolicyBinding list
      PriorHistory: SearchPriorHistory }
    static member Default =
        { Window = None; Policies = []; PriorHistory = { Actions = []; Events = [] } }

[<RequireQualifiedAccess>]
type SearchStart =
    | Simulation of Simulation
    | Decision of SimulationDecision

[<RequireQualifiedAccess>]
type PathEnd =
    | BattleFinished of BattleOutcome
    | ScenarioTurnLimit
    | DepthLimit
    | TimeBoundary of Rational
    | StateBoundary
    | EventBoundary
    | PolicyRejected

type SearchPath =
    { Actions: SearchAction list
      FinalState: BattleState
      ChoicesConsumed: int
      End: PathEnd
      DamageCoverage: DamageCoverage }

type SearchCheckpoint =
    { State: BattleState
      Time: Rational
      TurnsConsumed: int64
      Choice: SearchAction option
      Depth: int
      Events: BattleEvent list }

type SearchHistory =
    { Path: SearchPath
      Prior: SearchPriorHistory
      Checkpoints: SearchCheckpoint list }

type SearchStatistics =
    { VisitedNodes: int64
      CompletedPaths: int
      PathsWithUnquantifiedDamage: int
      IncompletePaths: int
      PolicyRejectedPaths: int
      MaxDepthReached: int
      Elapsed: TimeSpan
      NodeLimitReached: bool }
    member stats.IsComplete = not stats.NodeLimitReached && stats.IncompletePaths = 0

type SearchReport =
    { Paths: SearchPath list
      RejectedPaths: SearchPath list
      VisitedNodes: int64
      IncompletePaths: int
      MaxDepthReached: int
      Elapsed: TimeSpan
      NodeLimitReached: bool }
    member report.CompletedPaths = report.Paths.Length
    member report.PathsWithUnquantifiedDamage =
        report.Paths |> List.sumBy (fun path -> if path.DamageCoverage.UnquantifiedContacts > 0 then 1 else 0)
    member report.IsComplete = not report.NodeLimitReached && report.IncompletePaths = 0

[<RequireQualifiedAccess>]
type SearchError =
    | InvalidLimits of SearchLimits
    | InvalidWindow
    | Engine of BattleError

module internal SearchSemantics =
    let boundaries window = window |> Option.map _.StopAt |> Option.defaultValue []

    let validWindow (state: BattleState) window =
        let validBoundary = function
            | WindowBoundary.TotalTurns count -> count >= 0L
            | WindowBoundary.UnitTurns(id, count) -> count >= 0L && state.Units.ContainsKey id
            | WindowBoundary.TeamTurns(team, count) ->
                count >= 0L && (state.Units |> Map.exists (fun _ unit -> unit.Team = team))
            | _ -> true

        match window with
        | None -> true
        | Some window ->
            (not window.StopAt.IsEmpty || window.ThroughTime.IsSome)
            && List.forall validBoundary window.StopAt
            && not (Option.exists (fun (time: Rational) -> time.Numerator < 0I) window.ThroughTime)

    let stateBoundary (state: BattleState) = function
        | WindowBoundary.TotalTurns count -> state.TurnsConsumed >= count
        | WindowBoundary.UnitTurns(id, count) -> state.Units[id].TurnsConsumed >= count
        | WindowBoundary.TeamTurns(team, count) ->
            state.Units |> Map.toSeq |> Seq.sumBy (fun (_, unit) -> if unit.Team = team then unit.TurnsConsumed else 0L) >= count
        | WindowBoundary.State predicate -> predicate state
        | _ -> false

    let rec eventPrefix eventBoundaries reversed = function
        | [] -> None
        | event :: rest ->
            if eventBoundaries |> List.exists (fun matches -> matches event) then Some(List.rev (event :: reversed))
            else eventPrefix eventBoundaries (event :: reversed) rest

    let policyContext priorHistory (decision: SimulationDecision) depth path (history: SearchCheckpoint list) events =
        let action = decision.Action
        let legal = Battle.enumerateChoices action
        let current =
            { Actions = List.rev path
              Events = (history |> List.rev |> List.collect _.Events) @ events }
        { State = action.State; Turn = action.Turn; LegalChoices = legal; Choices = legal
          Options = decision.Options; Prior = priorHistory; SinceStart = current; Depth = depth }

    let restrict selectOne policies (context: PolicyContext) =
        let filtered = ActionPolicy.apply policies context |> Seq.cache
        match selectOne with
        | None -> filtered
        | Some select ->
            select { context with Choices = filtered }
            |> Option.filter (fun choice -> Seq.contains choice filtered)
            |> Option.toList |> List.toSeq

    let choices selectOne (policies: PolicyBinding list) (priorHistory: SearchPriorHistory) (decision: SimulationDecision) depth path history events =
        if Option.isNone selectOne && policies.IsEmpty then Battle.enumerateChoices decision.Action
        else policyContext priorHistory decision depth path history events |> restrict selectOne policies

[<RequireQualifiedAccess>]
module Search =
    exception private EventReached of Rational * BattleEvent list

    let private traverse captureHistory (selectOne: (PolicyContext -> ActionChoice option) option) (settings: SearchSettings) onPath onRejected (limits: SearchLimits) start =
        let initial, startingDecision =
            match start with
            | SearchStart.Simulation simulation -> simulation, None
            | SearchStart.Decision decision -> decision.SettledSimulation, Some decision
        let window = settings.Window
        let priorHistory =
            match startingDecision with
            | Some decision -> { settings.PriorHistory with Events = settings.PriorHistory.Events @ decision.Action.Events }
            | None -> settings.PriorHistory
        let constrained = selectOne.IsSome || not settings.Policies.IsEmpty
        let collectHistory = captureHistory || constrained
        let boundaries = SearchSemantics.boundaries window
        let latest = window |> Option.bind _.ThroughTime
        let eventBoundaries = boundaries |> List.choose (function WindowBoundary.Event predicate -> Some predicate | _ -> None)

        if limits.MaxDepth < 0 || Option.exists (fun count -> count < 1) limits.MaxNodes then
            Error(SearchError.InvalidLimits limits)
        elif not (SearchSemantics.validWindow initial.State window) then
            Error SearchError.InvalidWindow
        else
            let timer = Stopwatch.StartNew()
            let pending = Stack<Simulation * SimulationDecision * int * SearchAction list * (SearchCheckpoint list * DamageCoverage) * IEnumerator<ActionChoice>>()
            let startHistory = [], DamageCoverage.empty
            let mutable visited = 0L
            let mutable completed = 0
            let mutable pathsWithUnquantifiedDamage = 0
            let mutable incomplete = 0
            let mutable rejected = 0
            let mutable deepest = 0
            let mutable truncated = false
            let mutable failure = None

            let result state depth path (history, coverage) reason =
                    { Checkpoints = if captureHistory then List.rev history else []
                      Prior = priorHistory
                      Path =
                        { Actions = List.rev path; FinalState = state
                          ChoicesConsumed = depth; End = reason
                          DamageCoverage = coverage } }

            let finish state depth path history reason =
                completed <- completed + 1
                if (snd history).UnquantifiedContacts > 0 then
                    pathsWithUnquantifiedDamage <- pathsWithUnquantifiedDamage + 1
                onPath (result state depth path history reason)

            let checkpoint state time turns depth choice events (history, coverage) =
                let next =
                    if collectHistory then
                        { State = state; Time = time; TurnsConsumed = turns; Choice = choice; Depth = depth; Events = events } :: history
                    else history
                next, List.fold DamageCoverage.record coverage events

            let settled (state: BattleState) depth choice events history =
                checkpoint state state.Time state.TurnsConsumed depth choice events history

            let advanceCounters depth =
                visited <- visited + 1L
                deepest <- max deepest depth

            let finishAtEvent (state: BattleState) time depth path history choice events =
                let turns = events |> List.sumBy (function TurnConsumed _ -> 1L | _ -> 0L)
                let history = checkpoint state time (state.TurnsConsumed + turns) depth choice events history
                finish state depth path history PathEnd.EventBoundary

            let observeUntil prefix run =
                if List.isEmpty eventBoundaries then Choice1Of2(run None)
                else
                    let mutable events = List.rev prefix
                    let observe event (state: BattleState) =
                        events <- event :: events
                        if eventBoundaries |> List.exists (fun matches -> matches event) then
                            raise (EventReached(state.Time, List.rev events))
                    try Choice1Of2(run (Some observe))
                    with EventReached(time, events) -> Choice2Of2(time, events)

            let queueDecision (simulation: Simulation) (decision: SimulationDecision) depth path history anchored =
                let action = decision.Action
                let events = if anchored then [] else action.Events
                let allowed = SearchSemantics.choices selectOne settings.Policies priorHistory decision depth path (fst history) events
                if constrained && Seq.isEmpty allowed then
                    rejected <- rejected + 1
                    let history = settled action.State depth None events history
                    onRejected (result action.State depth path history PathEnd.PolicyRejected)
                elif depth = limits.MaxDepth then incomplete <- incomplete + 1
                else pending.Push(simulation, decision, depth, path, history, allowed.GetEnumerator())

            let rec continueFrom (simulation: Simulation) depth path history =
                let state = simulation.State
                if boundaries |> List.exists (SearchSemantics.stateBoundary state) then finish state depth path history PathEnd.StateBoundary
                else
                    match simulation.Result with
                    | Ongoing when simulation.TurnsCompleted >= simulation.TurnLimit ->
                        if window.IsSome then incomplete <- incomplete + 1
                        else finish state depth path history PathEnd.ScenarioTurnLimit
                    | Ongoing when window.IsNone && depth = limits.MaxDepth ->
                        finish state depth path history PathEnd.DepthLimit
                    | Ongoing ->
                        match observeUntil [] (fun observe -> Scenario.advanceThroughObserved observe latest simulation) with
                        | Choice2Of2(time, events) -> finishAtEvent state time depth path history None events
                        | Choice1Of2(Ok None) -> finish state depth path history (PathEnd.TimeBoundary latest.Value)
                        | Choice1Of2(Ok(Some(TurnAdvanced(next, events)))) ->
                            continueFrom next depth path (settled next.State depth None events history)
                        | Choice1Of2(Ok(Some(InputRequired decision))) ->
                            queueDecision simulation decision depth path history false
                        | Choice1Of2(Ok(Some(SimulationEnded(final, outcome)))) ->
                            finishBattle final.State depth path history outcome
                        | Choice1Of2(Ok(Some(TurnLimitReached _))) -> invalidOp "Scenario turn limit should already be checked"
                        | Choice1Of2(Error error) -> failure <- Some(SearchError.Engine error)
                    | outcome -> finishBattle state depth path history outcome
            and finishBattle state depth path history outcome =
                if window.IsNone || boundaries |> List.exists (function WindowBoundary.BattleEnd -> true | _ -> false) then
                    finish state depth path history (PathEnd.BattleFinished outcome)
                else incomplete <- incomplete + 1

            try
                advanceCounters 0
                match startingDecision with
                | None ->
                    let entry = if initial.TurnsCompleted = 0 then initial.InitialEvents else []
                    match SearchSemantics.eventPrefix eventBoundaries [] entry with
                    | Some events -> finishAtEvent initial.EntryState initial.State.Time 0 [] startHistory None events
                    | None -> continueFrom initial 0 [] (settled initial.State 0 None entry startHistory)
                | Some decision ->
                    let state = decision.Action.State
                    let history = settled state 0 None [] startHistory
                    if boundaries |> List.exists (SearchSemantics.stateBoundary state) then
                        finish state 0 [] history PathEnd.StateBoundary
                    elif window.IsNone && limits.MaxDepth = 0 then
                        finish state 0 [] history PathEnd.DepthLimit
                    else
                        match latest with
                        | Some time when state.Time.Numerator * time.Denominator > time.Numerator * state.Time.Denominator ->
                            finish state 0 [] history (PathEnd.TimeBoundary time)
                        | _ -> queueDecision initial decision 0 [] history true
                while pending.Count > 0 && not truncated && failure.IsNone do
                    let prior, decision, depth, path, history, choices = pending.Peek()
                    if not (choices.MoveNext()) then
                        pending.Pop() |> ignore
                        choices.Dispose()
                    elif limits.MaxNodes |> Option.exists (fun limit -> visited >= int64 limit) then
                        truncated <- true
                    else
                        let choice = choices.Current
                        let action = { ActorId = decision.Action.Turn.ActorId; Choice = choice }
                        let anchored = depth = 0 && startingDecision.IsSome
                        let prefix = if anchored then [] else decision.Action.Events
                        let depth = depth + 1
                        let path = action :: path
                        match observeUntil prefix (fun observe -> Scenario.submitObserved observe choice decision) with
                        | Choice2Of2(time, events) ->
                            let before = if anchored then decision.Action.State else prior.State
                            advanceCounters depth
                            finishAtEvent before time depth path history (Some action) events
                        | Choice1Of2(Ok(TurnAdvanced(next, events))) ->
                            let events = if anchored then List.skip decision.Action.Events.Length events else events
                            advanceCounters depth
                            continueFrom next depth path (settled next.State depth (Some action) events history)
                        | Choice1Of2(Error error) -> failure <- Some(SearchError.Engine error)
                        | Choice1Of2(Ok _) -> invalidOp "submit did not return a completed turn"
            finally
                for _, _, _, _, _, choices in pending do choices.Dispose()

            match failure with
            | Some error -> Error error
            | None ->
                timer.Stop()
                Ok { CompletedPaths = completed; PathsWithUnquantifiedDamage = pathsWithUnquantifiedDamage
                     IncompletePaths = incomplete; PolicyRejectedPaths = rejected
                     VisitedNodes = visited; MaxDepthReached = deepest
                     Elapsed = timer.Elapsed; NodeLimitReached = truncated }

    let internal visitSelecting select settings onPath onRejected limits start =
        traverse true select settings onPath onRejected limits start

    let visitWith settings onPath limits start = traverse true None settings onPath ignore limits start

    let visitHistories onPath limits initial =
        visitWith SearchSettings.Default onPath limits (SearchStart.Simulation initial)

    let visitWindow window onPath limits initial =
        visitWith { SearchSettings.Default with Window = Some window } onPath limits (SearchStart.Simulation initial)

    let runWith settings limits start =
        let paths = ResizeArray<SearchPath>()
        let rejected = ResizeArray<SearchPath>()
        traverse false None settings (fun history -> paths.Add history.Path) (fun history -> rejected.Add history.Path) limits start
        |> Result.map (fun stats ->
            { Paths = List.ofSeq paths; RejectedPaths = List.ofSeq rejected
              VisitedNodes = stats.VisitedNodes; IncompletePaths = stats.IncompletePaths; MaxDepthReached = stats.MaxDepthReached
              Elapsed = stats.Elapsed; NodeLimitReached = stats.NodeLimitReached })

    let run limits initial = runWith SearchSettings.Default limits (SearchStart.Simulation initial)
