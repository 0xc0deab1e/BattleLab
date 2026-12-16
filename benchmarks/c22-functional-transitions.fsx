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

#load "C22Transitions.fs"

open BattleLab.Research.C22Transitions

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
