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
    let run (limits: SearchLimits) (initial: Simulation) =
        if limits.MaxDepth < 0 || Option.exists (fun count -> count < 1) limits.MaxNodes then
            Error(SearchError.InvalidLimits limits)
        else
            let timer = Stopwatch.StartNew()
            let paths = ResizeArray<SearchPath>()
            let pending = Stack<SimulationDecision * int * SearchAction list * IEnumerator<ActionChoice>>()
            let mutable visited = 0L
            let mutable deepest = 0
            let mutable truncated = false
            let mutable failure = None

            let finish (simulation: Simulation) depth path reason =
                paths.Add
                    { Actions = List.rev path; FinalState = simulation.State
                      ChoicesConsumed = depth; End = reason }

            let visit (simulation: Simulation) depth path =
                visited <- visited + 1L
                deepest <- max deepest depth
                match simulation.Result with
                | Ongoing when simulation.TurnsCompleted >= simulation.TurnLimit ->
                    finish simulation depth path PathEnd.ScenarioTurnLimit
                | Ongoing when depth = limits.MaxDepth ->
                    finish simulation depth path PathEnd.DepthLimit
                | Ongoing ->
                    match Scenario.advanceUntilInput simulation with
                    | Ok(InputRequired decision, _) ->
                        pending.Push(decision, depth, path, (Battle.enumerateChoices decision.Action).GetEnumerator())
                    | Ok(SimulationEnded(final, outcome), _) ->
                        finish final depth path (PathEnd.BattleFinished outcome)
                    | Ok(TurnLimitReached final, _) ->
                        finish final depth path PathEnd.ScenarioTurnLimit
                    | Error error -> failure <- Some(SearchError.Engine error)
                    | Ok(TurnAdvanced _, _) -> invalidOp "advanceUntilInput returned an intermediate turn"
                | outcome -> finish simulation depth path (PathEnd.BattleFinished outcome)

            try
                visit initial 0 []
                while pending.Count > 0 && not truncated && failure.IsNone do
                    let decision, depth, path, choices = pending.Peek()
                    if not (choices.MoveNext()) then
                        pending.Pop() |> ignore
                        choices.Dispose()
                    elif limits.MaxNodes |> Option.exists (fun limit -> visited >= int64 limit) then
                        truncated <- true
                    else
                        let choice = choices.Current
                        match Scenario.submit choice decision with
                        | Ok(TurnAdvanced(next, _)) ->
                            visit next (depth + 1) ({ ActorId = decision.Action.Turn.ActorId; Choice = choice } :: path)
                        | Error error -> failure <- Some(SearchError.Engine error)
                        | Ok _ -> invalidOp "submit did not return a completed turn"
            finally
                for _, _, _, choices in pending do choices.Dispose()

            match failure with
            | Some error -> Error error
            | None ->
                let completed = List.ofSeq paths
                timer.Stop()
                Ok { Paths = completed; VisitedNodes = visited; MaxDepthReached = deepest
                     Elapsed = timer.Elapsed; NodeLimitReached = truncated }
