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

let require condition message = if not condition then failwith message
let ok = function Ok value -> value | Error error -> failwithf "%A" error
let fixture = File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "fixtures/c10-storage.battle"))

let scenario units =
    let reserves =
        [for n in 3 .. units -> $"(fighter reserve-{n} responder red)"]
        |> String.concat " "
    fixture.Replace("(fighter b responder red)", $"(fighter b responder red) {reserves}")
    |> Dsl.load "c10-storage.battle" |> ok

// Each row represents a checkpoint reached by the real engine. A parent is selected
// by the previous checkpoint of the same leaf, including repeated Exact prefixes.
let rows (report: ExactReport) =
    [| for leaf in report.Leaves do
           match leaf.History with
           | None -> ()
           | Some history ->
               yield history.Checkpoints |> List.map (fun point -> point.State, point.Events) |> List.toArray |]

let measure iterations run =
    for _ in 1 .. 10 do run () |> GC.KeepAlive
    Array.init 7 (fun _ ->
        let start = Stopwatch.GetTimestamp()
        let before = GC.GetAllocatedBytesForCurrentThread()
        for _ in 1 .. iterations do run () |> GC.KeepAlive
        {| milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds
           allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |})

let runCase units cap =
    let input = scenario units
    let request =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single (fun view -> Seq.tryHead view.Choices)
          Limits = { MaxDepth = 3; MaxNodes = Some 512 }
          Budget = { MaxAttempts = Some 128; MaxSplits = Some cap }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
          Constraints = []; Metric = (fun p -> decimal p.State.Units["a"].ActionPoints)
          RetainLeaves = true }
    let run () = ExactAnalysis.run request input |> ok
    let report = run ()
    let data = rows report
    let summary = report.Summary.Value
    require (summary.Total = Rational.ofInt 1 && report.ErrorMessages.IsEmpty) "Invalid Exact workload"
    require ((summary.Unexplored.Numerator > 0I) = (cap = 1)) "Unexpected cutoff"
    let initial = (Scenario.prepare input |> ok).State
    let keys = initial.Units |> Map.keys |> Seq.toArray
    let deltas = data |> Array.map (fun path ->
        let mutable prior = initial
        path |> Array.map (fun (state, events) ->
            let changes = keys |> Array.indexed |> Array.choose (fun (index, key) ->
                let next = state.Units[key]
                if next = prior.Units[key] then None else Some(index, next))
            prior <- state
            changes, events))
    let replay start update =
        deltas |> Array.map (Array.scan (fun (prior, _) (changes, events) -> update prior changes, events) (start, [])
                                >> Array.tail)
    let mapReplay () =
        replay initial.Units (fun prior changes ->
            (prior, changes) ||> Array.fold (fun state (index, unit) -> Map.add keys[index] unit state))
    let initialArray = keys |> Array.map (fun key -> initial.Units[key])
    let arrayReplay () =
        replay initialArray (fun prior changes ->
            if Array.isEmpty changes then prior
            else
                let next = Array.copy prior
                for index, unit in changes do next[index] <- unit
                next)
    let mapFrames, arrayFrames = mapReplay (), arrayReplay ()
    let originals = data |> Array.map (Array.map (fun (state, events) -> state.Units, events))
    let restore frames =
        frames |> Array.map (Array.map (fun (state, events) -> Array.zip keys state |> Map.ofArray, events))
    require (mapFrames = originals && restore arrayFrames = originals) "Snapshot or event mismatch"
    require (initialArray = (keys |> Array.map (fun key -> initial.Units[key]))) "Shared parent mutated"
    let mapRead () = mapFrames |> Array.sumBy (Array.sumBy (fun (state, _) -> keys |> Array.sumBy (fun key -> state[key].Hp)))
    let arrayRead () = arrayFrames |> Array.sumBy (Array.sumBy (fun (state, _) -> state |> Array.sumBy _.Hp))
    require (mapRead () = arrayRead ()) "Lookup mismatch"
    let countFrames = data |> Array.sumBy Array.length
    let countEvents = data |> Array.sumBy (Array.sumBy (snd >> List.length))
    let listEvents () = data |> Array.map (Array.toList >> List.collect snd)
    let arrayEvents () = data |> Array.map (Array.collect (snd >> List.toArray))
    let lists = listEvents ()
    require (lists = (arrayEvents () |> Array.map Array.toList)) "Event archive reordered events"
    let events = lists |> Array.toList |> List.concat
    let applications = events |> List.sumBy (function StatusApplied _ | StatusRefreshed _ | StatusStacksChanged _ -> 1 | _ -> 0)
    let removals = events |> List.sumBy (function StatusRemoved _ -> 1 | _ -> 0)
    let reactions = events |> List.sumBy (function ActionStarted action when action.Kind = Counter -> 1 | _ -> 0)
    let followUps = events |> List.sumBy (function ActionStarted action when action.Kind = FollowUp -> 1 | _ -> 0)
    if cap > 1 then require (applications > 0 && removals > 0 && reactions > 0 && followUps > 0) "Workload coverage changed"
    let writes = deltas |> Array.sumBy (Array.sumBy (fst >> Array.length))
    {| units = units; maxSplits = cap; attempts = report.Attempts; splits = report.Splits
       leaves = report.Leaves.Length; frames = countFrames; events = countEvents; unitReplacements = writes
       statusApplications = applications; statusRemovals = removals; counterActions = reactions; followUps = followUps
       lookupCount = countFrames * units; unexplored = string summary.Unexplored
       indeterminate = string summary.Indeterminate; unquantified = string summary.UnquantifiedDamageMass
       mapReplay = measure 100 mapReplay; arrayReplay = measure 100 arrayReplay
       mapRead = measure 100 mapRead; arrayRead = measure 100 arrayRead
       listEvents = measure 100 listEvents; arrayEvents = measure 100 arrayEvents
       restoreArray = measure 100 (fun () -> restore arrayFrames)
       exact = measure 10 run |}

let cases = [|runCase 2 1; runCase 2 32; runCase 8 32|]
let result =
    {| referenceMain = "fd895761a561cf6999809663cab58a8521669391"
       runtime = RuntimeInformation.FrameworkDescription; os = RuntimeInformation.OSDescription
       seed = 19; warmup = 10; samples = 7; replayIterations = 100; exactIterations = 10
       cases = cases |}
let path = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c10-engine-storage.json"
File.WriteAllText(path, JsonSerializer.Serialize(result, JsonSerializerOptions(WriteIndented = true)))
printfn "C10: %d scenarios matched at every retained checkpoint" cases.Length
