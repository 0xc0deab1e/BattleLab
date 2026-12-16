module BattleLab.Research.C22Probe

open System
open System.Diagnostics
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Research.C22Transitions

let timed iterations run =
    run () |> GC.KeepAlive
    Array.init 5 (fun _ ->
        let start = Stopwatch.GetTimestamp()
        let before = GC.GetAllocatedBytesForCurrentThread()
        for _ in 1 .. iterations do run () |> GC.KeepAlive
        {| ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
           allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |})

let select variant steps =
    match variant with
    | "non-tail" -> nonTail steps
    | "tail" -> tail steps
    | "fold" -> fold steps
    | "composition" -> compose steps
    | "computation-expression" -> computation steps
    | "loop" -> loop steps
    | _ -> invalidArg (nameof variant) variant

let depthProbe variant length =
    let steps = Array.create length (fun value -> Ok(value + 1): Result<int, string>)
    let iterations = max 1 (32768 / length)
    let construction = timed iterations (fun () -> select variant steps)
    let prepared = select variant steps
    require (prepared 0) (Ok(length, length)) "complete execution"
    let stopIndex = length / 4
    let failing =
        steps |> Array.mapi (fun index step ->
            if index = stopIndex then fun _ -> Error "stop"
            elif index > stopIndex then fun _ -> failwith "A transition ran after the error."
            else step)
    let stop = select variant failing
    require (stop 0) (Error "stop") "error propagation"
    {| variant = variant; depth = length; errorIndex = stopIndex; iterations = iterations
       runtime = RuntimeInformation.FrameworkDescription
       architecture = string RuntimeInformation.ProcessArchitecture
       construction = construction; success = timed iterations (fun () -> prepared 0)
       interrupted = timed iterations (fun () -> stop 0)
       heapBytesAfter = GC.GetTotalMemory false |}

let battleProbe name documents =
    let scenario = Dsl.loadMany documents |> ok
    let scenario =
        if name = "missing-action" then { scenario with Actions = scenario.Actions |> List.take 1 }
        elif name = "unquantified" then { scenario with Seed = 0UL }
        else scenario
    let expected =
        match Scenario.runDetailed scenario with
        | Ok result -> Finished(result.State, result.Outcome, result.Events)
        | Error error -> Interrupted error
    let sim = Scenario.prepare scenario |> ok
    let frame = { Sim = sim; Commands = scenario.Actions; ReverseEvents = [sim.InitialEvents] }
    let runs = Array.create (scenario.MaxTurns + 1) advance |> approaches
    for variant, execute in runs do
        match execute frame with
        | Error actual -> require actual expected variant
        | Ok _ -> failwith "Expected battle completion or interruption."
    let observation =
        match expected with
        | Interrupted error -> {| ending = sprintf "%A" error; events = [||]; state = "" |}
        | Finished(state, outcome, events) ->
            if name = "unquantified" && (DamageCoverage.ofEvents events).UnquantifiedContacts = 0 then
                failwith "The replay no longer exercises unquantified damage."
            {| ending = string outcome; events = events |> List.map (sprintf "%A") |> List.toArray
               state = sprintf "%A" state |}
    {| name = name; observation = observation; iterations = 10
       heapBytesAfter = GC.GetTotalMemory false
       product = timed 10 (fun () -> Scenario.runDetailed scenario)
       variants = runs |> Array.map (fun (variant, execute) ->
           {| variant = variant; samples = timed 10 (fun () -> execute frame) |}) |}

[<CLIMutable>]
type Document = { File: string; Source: string }

let run kind argument (payload: string) =
    match kind with
    | "depth" -> JsonSerializer.Serialize(depthProbe argument (int payload))
    | "battle" ->
        let documents = JsonSerializer.Deserialize<Document array>(payload) |> Array.toList |> List.map (fun row -> row.File, row.Source)
        JsonSerializer.Serialize(battleProbe argument documents)
    | _ -> invalidArg (nameof kind) kind
