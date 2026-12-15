#load "db01-generate.fsx"

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open ``Db01-generate``

let directory, repeats =
    match fsi.CommandLineArgs with
    | [| _; directory; repeats |] -> directory, repeats
    | _ -> invalidArg "arguments" "usage: db06-fsharp.fsx DIRECTORY REPEATS"
let count = Int32.Parse repeats
if count < 2 || count > 20 then invalidArg "repeats" "expected 2..20"
let file name = Path.Combine(directory, name)
let expected = File.ReadAllLines(file "expected.jsonl") |> Array.map JsonNode.Parse
let parsing = Stopwatch.StartNew()
let records =
    File.ReadAllLines(file "battles.jsonl")
    |> Array.map (fun line ->
        let row = JsonNode.Parse line
        row["id"].GetValue<int>(), row["won"].GetValue<bool>(), row["frames"].AsArray() |> Seq.toArray)
parsing.Stop()
let execute () =
    let started = Stopwatch.StartNew()
    let allocated = GC.GetAllocatedBytesForCurrentThread()
    let observed = records |> Array.map (fun (id, won, frames) -> facts id won frames)
    let times = {| ms = started.Elapsed.TotalMilliseconds
                   managedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated |}
    if observed.Length <> expected.Length ||
       not (Array.forall2 (fun actual evidence -> JsonNode.DeepEquals(JsonSerializer.SerializeToNode actual, evidence)) observed expected)
    then failwith "DB01 reference mismatch"
    times
execute () |> ignore // Untimed warm-up.
let result =
    {| available = true
       runtime = Environment.Version.ToString()
       parseMs = parsing.Elapsed.TotalMilliseconds
       trials = Array.init count (fun _ -> execute ()) |}
printfn "%s" (JsonSerializer.Serialize result)
