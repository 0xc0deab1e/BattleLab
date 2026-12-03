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
type PathEnd =
    | BattleFinished of BattleOutcome
    | ScenarioTurnLimit
    | DepthLimit

type SearchPath =
    { Actions: SearchAction list
      FinalState: BattleState
      ChoicesConsumed: int
      End: PathEnd }

type SearchCheckpoint =
    { State: BattleState
      Choice: SearchAction option
      Depth: int
      Events: BattleEvent list }

type SearchHistory =
    { Path: SearchPath
      Checkpoints: SearchCheckpoint list }

type SearchStatistics =
    { VisitedNodes: int64
      CompletedPaths: int
      MaxDepthReached: int
      Elapsed: TimeSpan
      NodeLimitReached: bool }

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
    | Engine of BattleError

[<RequireQualifiedAccess>]
module Search =
    let private traverse captureHistory onPath (limits: SearchLimits) (initial: Simulation) =
        if limits.MaxDepth < 0 || Option.exists (fun count -> count < 1) limits.MaxNodes then
            Error(SearchError.InvalidLimits limits)
        else
            let timer = Stopwatch.StartNew()
            let pending = Stack<SimulationDecision * int * SearchAction list * SearchCheckpoint list * IEnumerator<ActionChoice>>()
            let mutable visited = 0L
            let mutable completed = 0
            let mutable deepest = 0
            let mutable truncated = false
            let mutable failure = None

            let finish (simulation: Simulation) depth path history reason =
                completed <- completed + 1
                onPath
                    { Checkpoints = List.rev history
                      Path =
                        { Actions = List.rev path; FinalState = simulation.State
                          ChoicesConsumed = depth; End = reason } }

            let checkpoint (simulation: Simulation) depth choice events history =
                if captureHistory then
                    { State = simulation.State; Choice = choice; Depth = depth; Events = events } :: history
                else history

            let visit (simulation: Simulation) depth path history =
                visited <- visited + 1L
                deepest <- max deepest depth
                match simulation.Result with
                | Ongoing when simulation.TurnsCompleted >= simulation.TurnLimit ->
                    finish simulation depth path history PathEnd.ScenarioTurnLimit
                | Ongoing when depth = limits.MaxDepth ->
                    finish simulation depth path history PathEnd.DepthLimit
                | Ongoing ->
                    let rec advance current history =
                        match Scenario.advance current with
                        | Ok(TurnAdvanced(next, events)) -> advance next (checkpoint next depth None events history)
                        | Ok(InputRequired decision) ->
                            pending.Push(decision, depth, path, history, (Battle.enumerateChoices decision.Action).GetEnumerator())
                        | Ok(SimulationEnded(final, outcome)) ->
                            finish final depth path history (PathEnd.BattleFinished outcome)
                        | Ok(TurnLimitReached final) ->
                            finish final depth path history PathEnd.ScenarioTurnLimit
                        | Error error -> failure <- Some(SearchError.Engine error)
                    advance simulation history
                | outcome -> finish simulation depth path history (PathEnd.BattleFinished outcome)

            try
                let entry = if initial.TurnsCompleted = 0 then initial.InitialEvents else []
                visit initial 0 [] (checkpoint initial 0 None entry [])
                while pending.Count > 0 && not truncated && failure.IsNone do
                    let decision, depth, path, history, choices = pending.Peek()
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
                            visit next (depth + 1) (action :: path) (checkpoint next (depth + 1) (Some action) events history)
                        | Error error -> failure <- Some(SearchError.Engine error)
                        | Ok _ -> invalidOp "submit did not return a completed turn"
            finally
                for _, _, _, _, choices in pending do choices.Dispose()

            match failure with
            | Some error -> Error error
            | None ->
                timer.Stop()
                Ok { CompletedPaths = completed; VisitedNodes = visited; MaxDepthReached = deepest
                     Elapsed = timer.Elapsed; NodeLimitReached = truncated }

    let visitHistories onPath limits initial = traverse true onPath limits initial

    let run limits initial =
        let paths = ResizeArray<SearchPath>()
        traverse false (fun history -> paths.Add history.Path) limits initial
        |> Result.map (fun stats ->
            { Paths = List.ofSeq paths; VisitedNodes = stats.VisitedNodes; MaxDepthReached = stats.MaxDepthReached
              Elapsed = stats.Elapsed; NodeLimitReached = stats.NodeLimitReached })
