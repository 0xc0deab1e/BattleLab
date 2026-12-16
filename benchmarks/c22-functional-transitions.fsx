#r "FParsecCS.dll"
#r "FParsec.dll"
#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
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

let load paths =
    paths |> List.map (fun path -> path, File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "..", path)))
    |> Dsl.loadMany |> ok

let benchmark (scenario: Scenario) name =
    let initial = Scenario.prepare scenario |> ok
    let frame = { Sim = initial; Commands = scenario.Actions; ReverseEvents = [initial.InitialEvents] }
    let expect =
        match Scenario.runDetailed scenario with
        | Ok run -> Error(Finished(run.State, run.Outcome, run.Events))
        | Error error -> Error(Interrupted error)
    let runs = Array.create (scenario.MaxTurns + 1) advance |> approaches
    for variant, run in runs do
        match run frame, expect with
        | Error actual, Error expected -> require actual expected variant
        | _ -> failwith "Transition failed to report completion"
    let events, unknown =
        match expect with
        | Error(Finished(_, _, events)) -> events.Length, (DamageCoverage.ofEvents events).UnquantifiedContacts
        | _ -> 0, 0
    {| name = name; scenarioSeed = string scenario.Seed; events = events; unquantifiedContacts = unknown
       baseline = measure 20 (fun () -> Scenario.runDetailed scenario)
       variants = runs |> Array.map (fun (variant, run) -> {| variant = variant; samples = measure 20 (fun () -> run frame) |}) |}

let relay = load ["examples/content/relay.battle"; "examples/scenarios/relay.battle"]
let synthetic = load ["benchmarks/fixtures/c09-effect-ir.battle"]
let contact =
    { synthetic with Seed =
                        [0UL .. 31UL] |> List.find (fun seed ->
                            let outcome = Scenario.run { synthetic with Seed = seed } |> ok
                            (DamageCoverage.ofEvents outcome.Events).UnquantifiedContacts > 0) }
let missing = { relay with Actions = relay.Actions |> List.take 1 }
let verifiesInterrupt run =
    let steps = [| (fun value -> Ok(value + 1)); (fun _ -> Error "interrupted");
                   (fun _ -> failwith "Called transition after interruption") |]
    require (run steps 0) (Error "interrupted") "interrupt"
for variant in [nonTail; tail; fold; (fun steps value -> compose steps value); computation; loop] do
    verifiesInterrupt variant
match Scenario.runDetailed missing with
| Error(ScenarioRunError.MissingAction "c") -> ()
| actual -> failwithf "Expected missing c action, got %A" actual

let depthCase length =
    let steps = Array.create length (fun value -> Ok(value + 1): Result<int,string>)
    let runs =
        if length <= 512 then approaches steps
        else [|"tail", tail steps; "fold", fold steps; "loop", loop steps|]
    runs |> Array.map (fun (variant, run) ->
        require (run 0) (Ok(length, length)) variant
        {| depth = length; variant = variant; samples = measure 10 (fun () -> run 0) |})

let output =
    {| referenceMain = "fd895761a561cf6999809663cab58a8521669391"
       runtime = RuntimeInformation.FrameworkDescription; os = RuntimeInformation.OSDescription
       samples = 7; warmup = 10; battleIterations = 20; syntheticIterations = 10
       battles = [|benchmark relay "relay"; benchmark contact "unquantified"; benchmark missing "missing-action"|]
       depth = [|512; 100000|] |> Array.collect depthCase |}
let destination = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c22-functional-transitions.json"
File.WriteAllText(destination, JsonSerializer.Serialize(output, JsonSerializerOptions(WriteIndented = true)))
printfn "C22: six transition drivers matched the product result and stopped after errors"
