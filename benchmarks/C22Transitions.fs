module BattleLab.Research.C22Transitions

open System
open System.Diagnostics
open BattleLab.Content
open BattleLab.Engine

type Transition<'State, 'Stop> = 'State -> Result<'State,'Stop>

let nonTail (steps: Transition<'State,'Stop> array) state =
    let rec apply index state =
        if index = steps.Length then Ok(state, 0)
        else
            steps[index] state |> Result.bind (fun next ->
                apply (index + 1) next |> Result.map (fun (last, count) -> last, count + 1))
    apply 0 state

let tail (steps: Transition<'State,'Stop> array) state =
    let rec apply index state =
        if index = steps.Length then Ok(state, index)
        else
            match steps[index] state with
            | Error stop -> Error stop
            | Ok next -> apply (index + 1) next
    apply 0 state

let fold steps state =
    (Ok(state, 0), steps)
    ||> Array.fold (fun progress step ->
        progress |> Result.bind (fun (state, count) ->
            step state |> Result.map (fun next -> next, count + 1)))

let compose (steps: Transition<'State,'Stop> array) =
    steps
    |> Array.fold (fun earlier step -> earlier >> Result.bind step) Ok
    >> Result.map (fun state -> state, steps.Length)

type ResultBuilder() =
    member _.Bind(value, next) = Result.bind next value
    member _.Return value = Ok value
    member _.ReturnFrom value = value

let result = ResultBuilder()
let computation (steps: Transition<'State,'Stop> array) state =
    let rec apply index state =
        result {
            if index = steps.Length then return state, index
            else
                let! next = steps[index] state
                return! apply (index + 1) next
        }
    apply 0 state

let loop (steps: Transition<'State,'Stop> array) state =
    let mutable progress = Ok state
    let mutable index = 0
    while index < steps.Length && Result.isOk progress do
        progress <- Result.bind steps[index] progress
        index <- index + 1
    Result.map (fun last -> last, index) progress

let approaches steps =
    [| "non-tail", nonTail steps; "tail", tail steps; "fold", fold steps
       "composition", compose steps; "computation-expression", computation steps; "loop", loop steps |]

let require actual expected label =
    if actual <> expected then failwithf "Unexpected %s: %A instead of %A" label actual expected
let ok = function Ok value -> value | Error error -> failwithf "%A" error

type Frame =
    { Sim: Simulation
      Commands: (string * ActionChoice) list
      ReverseEvents: BattleEvent list list }

type Completion =
    | Finished of BattleState * BattleOutcome * BattleEvent list
    | Interrupted of ScenarioRunError

let advance frame =
    let finish (simulation: Simulation) outcome =
        match frame.Commands with
        | [] -> Finished(simulation.State, outcome, List.rev frame.ReverseEvents |> List.concat)
        | (actor, choice) :: _ ->
            let reason = if outcome = Ongoing then "turn limit" else "battle ended"
            Interrupted(ScenarioRunError.UnconsumedAction(actor, choice.SkillId, reason))
    let settle commands = function
        | Ok(TurnAdvanced(simulation, events)) -> Ok { Sim = simulation; Commands = commands; ReverseEvents = events :: frame.ReverseEvents }
        | Ok(SimulationEnded(simulation, outcome)) -> Error(finish simulation outcome)
        | Ok(TurnLimitReached simulation) -> Error(finish simulation simulation.Result)
        | Ok(InputRequired _) -> failwith "Submitting a decision requested another decision"
        | Error error -> Error(Interrupted(ScenarioRunError.Engine error))
    match Scenario.advance frame.Sim with
    | Ok(InputRequired pending) ->
        let actor = pending.Action.Turn.ActorId
        match frame.Commands with
        | [] -> Error(Interrupted(ScenarioRunError.MissingAction actor))
        | (expected, choice) :: rest when expected = actor -> Scenario.submit choice pending |> settle rest
        | (expected, _) :: _ -> Error(Interrupted(ScenarioRunError.ActionOrderMismatch(actor, expected)))
    | step -> settle frame.Commands step

let measure iterations run =
    for _ in 1 .. 10 do run () |> GC.KeepAlive
    Array.init 7 (fun _ ->
        let start = Stopwatch.GetTimestamp()
        let before = GC.GetAllocatedBytesForCurrentThread()
        for _ in 1 .. iterations do run () |> GC.KeepAlive
        {| milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds
           allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |})
