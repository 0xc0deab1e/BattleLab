#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"
#r "BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.Reflection
open System.Text.Json.Nodes
open BattleLab.Engine
open BattleLab.Runtime
open Microsoft.FSharp.Reflection

let projection = typeof<RuntimeSession>.Assembly.GetType("BattleLab.Runtime.Projection", true)
let flags = BindingFlags.Public ||| BindingFlags.NonPublic ||| BindingFlags.Static
let methodByName (name: string) = projection.GetMethod(name, flags)
let closedLabels =
    [ "actionKind"; "turnSource"; "durationTick"; "statusEndEvent"; "skillClassification"
      "damageBasis"; "damageKind"; "statusRemoval"; "verdict" ]

for name in closedLabels do
    let method = methodByName name
    let union = (method.GetParameters()).[0].ParameterType
    for case in FSharpType.GetUnionCases union do
        let input = FSharpValue.MakeUnion(case, [||])
        let output = method.Invoke(null, [| input |])
        let expected = if name = "durationTick" || name = "statusEndEvent" then string input else sprintf "%A" input
        let actual = match output with :? JsonNode as node -> node.GetValue<string>() | _ -> string output
        if expected <> actual then failwithf "%s: %s <> %s" name expected actual
printfn "All production closed-case labels match legacy formatting"

let values = [| Selected; Invoked; FollowUp; Counter; Revenge; SwiftResponse; Reaction; DeathReaction; Assist; ChainMember |]
let formatted value = sprintf "%A" value
let precomputed = values |> Array.map (fun value -> value, formatted value) |> dict
let direct = (methodByName "actionKind").CreateDelegate<Func<ActionKind, string>>()
let candidates =
    [| "sprintf", formatted
       "precomputed dictionary", (fun value -> precomputed[value])
       "direct mapping", direct.Invoke |]

let measure (render: ActionKind -> string) =
    let before = GC.GetAllocatedBytesForCurrentThread()
    let start = Stopwatch.GetTimestamp()
    for _ in 1 .. 2000 do
        for value in values do JsonValue.Create(render value) |> GC.KeepAlive
    Stopwatch.GetElapsedTime(start).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before

for _, render in candidates do measure render |> ignore
let readings = Array.init candidates.Length (fun _ -> ResizeArray<float * int64>())
for sample in 0 .. 10 do
    for offset in 0 .. candidates.Length - 1 do
        let index = (sample + offset) % candidates.Length
        readings[index].Add(measure (snd candidates[index]))
for index in 0 .. candidates.Length - 1 do
    let values = readings[index].ToArray()
    let times = values |> Array.map fst |> Array.sort
    let mean = Array.average times
    let deviation = sqrt ((times |> Array.sumBy (fun value -> (value - mean) ** 2.0)) / 10.0)
    printfn "%s %.4f ms ± %.4f, %d B per 20,000 labels" (fst candidates[index]) times[5] deviation
        ((values |> Array.map snd |> Array.sort)[5])
