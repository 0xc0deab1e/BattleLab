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

[<RequireQualifiedAccess>]
type PathEnd =
    | BattleFinished of BattleOutcome
    | ScenarioTurnLimit
    | DepthLimit
    | TimeBoundary of Rational
    | StateBoundary
    | EventBoundary

type SearchPath =
    { Actions: SearchAction list
      FinalState: BattleState
      ChoicesConsumed: int
      End: PathEnd }

type SearchCheckpoint =
    { State: BattleState
      Time: Rational
      TurnsConsumed: int64
      Choice: SearchAction option
      Depth: int
      Events: BattleEvent list }

type SearchHistory =
    { Path: SearchPath
      Checkpoints: SearchCheckpoint list }

type SearchStatistics =
    { VisitedNodes: int64
      CompletedPaths: int
      IncompletePaths: int
      MaxDepthReached: int
      Elapsed: TimeSpan
      NodeLimitReached: bool }
    member stats.IsComplete = not stats.NodeLimitReached && stats.IncompletePaths = 0

type SearchReport =
    { Paths: SearchPath list
      VisitedNodes: int64
      MaxDepthReached: int
      Elapsed: TimeSpan
      NodeLimitReached: bool }
    member report.CompletedPaths = report.Paths.Length

[<RequireQualifiedAccess>]
type SearchError =
    | InvalidLimits of SearchLimits
    | InvalidWindow
    | Engine of BattleError

[<RequireQualifiedAccess>]
module Search =
    let private traverse captureHistory window onPath (limits: SearchLimits) (initial: Simulation) =
        let boundaries = window |> Option.map _.StopAt |> Option.defaultValue []
        let latest = window |> Option.bind _.ThroughTime
        let validBoundary = function
            | WindowBoundary.TotalTurns count -> count >= 0L
            | WindowBoundary.UnitTurns(id, count) -> count >= 0L && initial.State.Units.ContainsKey id
            | WindowBoundary.TeamTurns(team, count) ->
                count >= 0L && (initial.State.Units |> Map.exists (fun _ unit -> unit.Team = team))
            | _ -> true

        let stateBoundary (state: BattleState) = function
            | WindowBoundary.TotalTurns count -> state.TurnsConsumed >= count
            | WindowBoundary.UnitTurns(id, count) -> state.Units[id].TurnsConsumed >= count
            | WindowBoundary.TeamTurns(team, count) ->
                state.Units |> Map.toSeq |> Seq.sumBy (fun (_, unit) -> if unit.Team = team then unit.TurnsConsumed else 0L) >= count
            | WindowBoundary.State predicate -> predicate state
            | _ -> false

        let eventBoundaries = boundaries |> List.choose (function WindowBoundary.Event predicate -> Some predicate | _ -> None)
        let rec eventPrefix reversed = function
            | [] -> None
            | event :: rest ->
                if eventBoundaries |> List.exists (fun matches -> matches event) then Some(List.rev (event :: reversed))
                else eventPrefix (event :: reversed) rest

        if limits.MaxDepth < 0 || Option.exists (fun count -> count < 1) limits.MaxNodes then
            Error(SearchError.InvalidLimits limits)
        elif window.IsSome && (List.isEmpty boundaries && latest.IsNone
                               || not (List.forall validBoundary boundaries)
                               || Option.exists (fun (time: Rational) -> time.Numerator < 0I) latest) then
            Error SearchError.InvalidWindow
        else
            let timer = Stopwatch.StartNew()
            let pending = Stack<Simulation * SimulationDecision * int * SearchAction list * SearchCheckpoint list * IEnumerator<ActionChoice>>()
            let mutable visited = 0L
            let mutable completed = 0
            let mutable incomplete = 0
            let mutable deepest = 0
            let mutable truncated = false
            let mutable failure = None

            let finish state depth path history reason =
                completed <- completed + 1
                onPath
                    { Checkpoints = List.rev history
                      Path =
                        { Actions = List.rev path; FinalState = state
                          ChoicesConsumed = depth; End = reason } }

            let checkpoint state time turns depth choice events history =
                if captureHistory then
                    { State = state; Time = time; TurnsConsumed = turns; Choice = choice; Depth = depth; Events = events } :: history
                else history

            let settled (state: BattleState) depth choice events history =
                checkpoint state state.Time state.TurnsConsumed depth choice events history

            let advanceCounters depth =
                visited <- visited + 1L
                deepest <- max deepest depth

            let cutAtEvent (state: BattleState) time depth path history choice events =
                if List.isEmpty eventBoundaries then false
                else
                    match eventPrefix [] events with
                    | None -> false
                    | Some prefix ->
                        let turns = prefix |> List.sumBy (function TurnConsumed _ -> 1L | _ -> 0L)
                        let history = checkpoint state time (state.TurnsConsumed + turns) depth choice prefix history
                        finish state depth path history PathEnd.EventBoundary
                        true

            let rec continueFrom (simulation: Simulation) depth path history =
                let state = simulation.State
                if boundaries |> List.exists (stateBoundary state) then finish state depth path history PathEnd.StateBoundary
                else
                    match simulation.Result with
                    | Ongoing when simulation.TurnsCompleted >= simulation.TurnLimit ->
                        if window.IsSome then incomplete <- incomplete + 1
                        else finish state depth path history PathEnd.ScenarioTurnLimit
                    | Ongoing when window.IsNone && depth = limits.MaxDepth ->
                        finish state depth path history PathEnd.DepthLimit
                    | Ongoing ->
                        match Scenario.advanceThrough latest simulation with
                        | Ok None -> finish state depth path history (PathEnd.TimeBoundary latest.Value)
                        | Ok(Some(TurnAdvanced(next, events))) ->
                            if not (cutAtEvent state next.State.Time depth path history None events) then
                                continueFrom next depth path (settled next.State depth None events history)
                        | Ok(Some(InputRequired decision)) ->
                            if not (cutAtEvent state decision.Action.State.Time depth path history None decision.Action.Events) then
                                if depth = limits.MaxDepth then incomplete <- incomplete + 1
                                else pending.Push(simulation, decision, depth, path, history, (Battle.enumerateChoices decision.Action).GetEnumerator())
                        | Ok(Some(SimulationEnded(final, outcome))) ->
                            finishBattle final.State depth path history outcome
                        | Ok(Some(TurnLimitReached _)) -> invalidOp "Scenario turn limit should already be checked"
                        | Error error -> failure <- Some(SearchError.Engine error)
                    | outcome -> finishBattle state depth path history outcome
            and finishBattle state depth path history outcome =
                if window.IsNone || boundaries |> List.exists (function WindowBoundary.BattleEnd -> true | _ -> false) then
                    finish state depth path history (PathEnd.BattleFinished outcome)
                else incomplete <- incomplete + 1

            try
                let entry = if initial.TurnsCompleted = 0 then initial.InitialEvents else []
                advanceCounters 0
                if not (cutAtEvent initial.EntryState initial.State.Time 0 [] [] None entry) then
                    continueFrom initial 0 [] (settled initial.State 0 None entry [])
                while pending.Count > 0 && not truncated && failure.IsNone do
                    let prior, decision, depth, path, history, choices = pending.Peek()
                    if not (choices.MoveNext()) then
                        pending.Pop() |> ignore
                        choices.Dispose()
                    elif limits.MaxNodes |> Option.exists (fun limit -> visited >= int64 limit) then
                        truncated <- true
                    else
                        let choice = choices.Current
                        match Scenario.submit choice decision with
                        | Ok(TurnAdvanced(next, events)) ->
                            let action = { ActorId = decision.Action.Turn.ActorId; Choice = choice }
                            let depth = depth + 1
                            let path = action :: path
                            advanceCounters depth
                            if not (cutAtEvent prior.State next.State.Time depth path history (Some action) events) then
                                continueFrom next depth path (settled next.State depth (Some action) events history)
                        | Error error -> failure <- Some(SearchError.Engine error)
                        | Ok _ -> invalidOp "submit did not return a completed turn"
            finally
                for _, _, _, _, _, choices in pending do choices.Dispose()

            match failure with
            | Some error -> Error error
            | None ->
                timer.Stop()
                Ok { CompletedPaths = completed; IncompletePaths = incomplete
                     VisitedNodes = visited; MaxDepthReached = deepest
                     Elapsed = timer.Elapsed; NodeLimitReached = truncated }

    let visitHistories onPath limits initial = traverse true None onPath limits initial

    let visitWindow window onPath limits initial = traverse true (Some window) onPath limits initial

    let run limits initial =
        let paths = ResizeArray<SearchPath>()
        traverse false None (fun history -> paths.Add history.Path) limits initial
        |> Result.map (fun stats ->
            { Paths = List.ofSeq paths; VisitedNodes = stats.VisitedNodes; MaxDepthReached = stats.MaxDepthReached
              Elapsed = stats.Elapsed; NodeLimitReached = stats.NodeLimitReached })
