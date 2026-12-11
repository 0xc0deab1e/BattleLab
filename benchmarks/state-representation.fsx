#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Collections.Generic
open System.Diagnostics
open System.Numerics
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let files =
    ["content/relay.battle"; "scenarios/relay.battle"]
    |> List.map (fun file ->
        let path = IO.Path.Combine(__SOURCE_DIRECTORY__, "../examples", file)
        file, IO.File.ReadAllText path)
let scenario = Dsl.loadMany files |> ok
let state = (Scenario.prepare scenario |> ok).State
let events = (Scenario.run scenario |> ok).Events |> List.toArray
let ids = List.toArray state.Order
let initial = ids |> Array.map (fun id -> state.Units[id])
let requests = Array.init 64 (fun i -> i % ids.Length, i % 7 - 3)

let nextHp (unit: BattleUnit) amount = min unit.MaxHp (max 0 (unit.Hp + amount))
let recordMap () =
    let next, history =
        requests |> Array.fold (fun (current: BattleState, history) (index, amount) ->
            let id = ids[index]
            let unit = current.Units[id]
            let hp = nextHp unit amount
            { current with Units = Map.add id { unit with Hp = hp } current.Units }, (id, unit.Hp, hp) :: history)
            (state, [])
    next, Array.ofList (List.rev history)

[<Struct>]
type HpView = { Original: BattleUnit; Hp: int }
let indexed () =
    let view = initial |> Array.map (fun unit -> { Original = unit; Hp = unit.Hp })
    let history = Array.zeroCreate requests.Length
    for step = 0 to requests.Length - 1 do
        let i, amount = requests[step]
        let unit = view[i]
        let hp = min unit.Original.MaxHp (max 0 (unit.Hp + amount))
        view[i] <- { unit with Hp = hp }
        history[step] <- ids[i], unit.Hp, hp
    { state with Units = view |> Array.mapi (fun i unit -> ids[i], { unit.Original with Hp = unit.Hp }) |> Map.ofArray }, history

let listQueue () =
    // Reverse once to drain in enqueue order.
    let back = events |> Array.fold (fun tail event -> event :: tail) []
    List.rev back |> Array.ofList
let ringQueue () =
    let buffer = Array.zeroCreate<BattleEvent> events.Length
    let output = Array.zeroCreate<BattleEvent> events.Length
    let mutable head = 0
    let mutable tail = 0
    let mutable count = 0
    let enqueue event =
        buffer[tail] <- event
        tail <- (tail + 1) % buffer.Length
        count <- count + 1
    let dequeue () =
        let event = buffer[head]
        head <- (head + 1) % buffer.Length
        count <- count - 1
        event
    for i = 0 to events.Length - 1 do
        enqueue events[i]
        if i % 2 = 1 then output[i / 2] <- dequeue ()
    for i = events.Length / 2 to events.Length - 1 do output[i] <- dequeue ()
    assert (count = 0)
    output

let linkedDeque () =
    let queue = LinkedList<BattleEvent>()
    let output = Array.zeroCreate<BattleEvent> events.Length
    let dequeue () =
        let event = queue.First.Value
        queue.RemoveFirst()
        event
    for i = 0 to events.Length - 1 do
        queue.AddLast events[i] |> ignore
        if i % 2 = 1 then output[i / 2] <- dequeue ()
    for i = events.Length / 2 to events.Length - 1 do output[i] <- dequeue ()
    assert (queue.Count = 0)
    output

let reads = Array.init 64 (fun i -> initial[i % initial.Length].Hp)
let activeBits () =
    (0UL, reads) ||> Array.fold (fun mask hp -> (mask <<< 1) ||| (if hp > 0 then 1UL else 0UL))
let countArray () = reads |> Array.sumBy (fun hp -> if hp > 0 then 1 else 0)
let vectorHp () =
    let mutable result = Vector<int>.Zero
    let mutable i = 0
    while i + Vector<int>.Count <= reads.Length do
        result <- result + Vector<int>(reads, i)
        i <- i + Vector<int>.Count
    let mutable sum = Vector.Sum result
    while i < reads.Length do
        sum <- sum + reads[i]
        i <- i + 1
    sum

let snapshotJobs = Array.create 32 ()
let sequentialBatch () = snapshotJobs |> Array.map (fun () -> indexed ())
let parallelBatch () = snapshotJobs |> Array.Parallel.map (fun () -> indexed ())

assert (recordMap () = indexed ())
assert (listQueue () = events && ringQueue () = events && linkedDeque () = events)
assert (BitOperations.PopCount(activeBits ()) = countArray ())
assert (vectorHp () = Array.sum reads)
assert (sequentialBatch () = parallelBatch ())

let measure label action =
    for _ in 1 .. 500 do action () |> GC.KeepAlive
    let mutable sink = null
    let samples = Array.init 9 (fun _ ->
        let bytes = GC.GetAllocatedBytesForCurrentThread()
        let start = Stopwatch.GetTimestamp()
        for _ in 1 .. 1000 do System.Threading.Volatile.Write(&sink, box (action ()))
        Stopwatch.GetElapsedTime(start).TotalMicroseconds / 1000.0,
        (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1000L)
    let times = samples |> Array.map fst |> Array.sort
    let bytes = samples |> Array.map snd |> Array.sort
    printfn "%s median=%.3fus range=%.3f–%.3fus bytes=%d" label times[4] times[0] times[8] bytes[4]

printfn "actors=%d operations=%d trace=%d SIMD=%b" ids.Length requests.Length events.Length Vector.IsHardwareAccelerated
measure "Record/Map" recordMap
measure "Indexed mutable Array/Struct, immutable output" indexed
measure "List FIFO workload" listQueue
measure "Array Ring FIFO workload" ringQueue
measure "Linked Deque FIFO workload" linkedDeque
measure "Scalar HP sum" (fun () -> Array.sum reads)
measure "SIMD HP sum" vectorHp
measure "Scalar live count" countArray
measure "Bitmask construction and live count" (activeBits >> BitOperations.PopCount)
measure "Sequential independent state jobs" sequentialBatch
measure "Parallel independent state jobs" parallelBatch
