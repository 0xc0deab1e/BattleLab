#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"
#r "BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Runtime

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let fixtures =
    use document = JsonDocument.Parse(File.ReadAllText fsi.CommandLineArgs[1])
    document.RootElement.EnumerateArray()
    |> Seq.map (fun row -> row.GetProperty("id").GetString(), row.GetProperty("request").Clone())
    |> Map.ofSeq

let load id =
    [ for row in fixtures[id].GetProperty("documents").EnumerateArray() ->
        row.GetProperty("file").GetString(), row.GetProperty("source").GetString() ]
    |> Dsl.loadMany |> ok

let entryChance =
    Dsl.load "entry-chance.battle" """
(status mark)
(unit probe (stats (speed 100) (max_hp 100))
  (passive (trigger entry entered_battle owner 1 (each self (chance 50% (apply mark) (ap 2)))))
  (skill hit (input_targets none) (effect roll (each self (chance 50% (ap 1) (ap 0))))))
(unit other (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a probe blue (gauge 100)) (fighter b other red))
""" |> ok

let profile run =
    for _ in 1..4 do run () |> GC.KeepAlive
    let gc = [| for generation in 0..2 -> GC.CollectionCount generation |]
    let samples =
        [| for _ in 1..7 ->
            let before = GC.GetAllocatedBytesForCurrentThread()
            let start = Stopwatch.GetTimestamp()
            let measured = run ()
            let elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds
            GC.KeepAlive measured
            elapsed, GC.GetAllocatedBytesForCurrentThread() - before |]
    {| Ms = samples |> Array.map fst |> Array.sort; Bytes = samples |> Array.map snd |> Array.sort
       Collections = gc |> Array.mapi (fun generation before -> GC.CollectionCount generation - before) |}

let measure id actor (world: Scenario) count depth =
    let metric (point: EvaluationContext) = decimal point.State.Units[actor].ActionPoints
    let request =
        { Seeds = SeedSet.Consecutive(0UL, count); MaxSeeds = None
          Mode = SeedMode.Single(fun context -> Seq.tryHead context.Choices)
          Policies = [RecordedPlan.binding PolicyScope.Battle world.Actions ActionPolicy.Exhaustive]
          Window = None; Limits = { MaxDepth = depth; MaxNodes = Some 128 }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun point -> metric point > 0m) }
          Constraints = []; Objective = { Direction = OptimizationDirection.Maximize; Metric = metric }; Quantiles = [] }
    let run () = SeedAnalysis.run request world |> ok
    let facts (row: SeedResult) =
        row.Evaluation |> Result.map (fun value ->
            { value with Statistics = { value.Statistics with Elapsed = TimeSpan.Zero } })
    let once = run ()
    for row in once.Samples do
        let independent = SeedAnalysis.run { request with Seeds = SeedSet.Explicit [row.Seed] } world |> ok
        if facts row <> facts independent.Samples.Head then failwithf "Seed %A differs" row.Seed
    let costs = profile run
    let observations =
        once.Samples |> List.map (fun sample ->
            let evaluation = sample.Evaluation |> ok
            let path = evaluation.Maximum.Value.Path
            {| Seed = string sample.Seed; Goal = string evaluation.Exists; Nodes = evaluation.Statistics.VisitedNodes
               State = sprintf "%A" path.FinalState.Random; Choices = path.Actions.Length
               Coverage = path.DamageCoverage.UnquantifiedContacts; Metric = evaluation.Maximum.Value.Value |})
    {| Id = id; Count = count; Depth = depth; Observations = observations
       Cost = costs |}

let coin, d16 = load "seed-1", load "battle-7"
let cases =
    [ measure "coin-1" "a" coin 1 1
      measure "coin-32" "a" coin 32 1
      measure "entry-chance-32" "a" entryChance 32 1
      measure "d16-opening-8" "luna" d16 8 1
      measure "d16-32" "luna" d16 32 7 ]
let runtimeCase id seedCount =
    let request = JsonNode.Parse(fixtures[id].GetRawText()).AsObject()
    request["seeds"] <- JsonArray([| for seed in 0..seedCount-1 -> JsonValue.Create(string seed) :> JsonNode |])
    let payload = request.ToJsonString()
    let session = RuntimeSession()
    let run () = session.Handle payload
    use response = JsonDocument.Parse(run ())
    if not (response.RootElement.GetProperty("ok").GetBoolean()) then failwith (response.RootElement.GetRawText())
    let data = response.RootElement.GetProperty("data")
    let comparable = JsonNode.Parse(data.GetRawText()).AsObject()
    comparable.Remove("engine") |> ignore
    let digest = comparable.ToJsonString() |> Text.Encoding.UTF8.GetBytes |> Security.Cryptography.SHA256.HashData |> Convert.ToHexString
    let candidates = data.GetProperty("candidates").GetArrayLength()
    {| Id = id; SeedCount = seedCount; Candidates = candidates; DataSha256 = digest; Cost = profile run |}
let runtime = [runtimeCase "speed-inverse-8" 16; runtimeCase "gear-4-slots" 8]
let proc = Process.GetCurrentProcess()
printfn "%s" (JsonSerializer.Serialize(
    {| Framework = RuntimeInformation.FrameworkDescription; OS = RuntimeInformation.OSDescription
       PeakWorkingSet = proc.PeakWorkingSet64; Cases = cases; Runtime = runtime |}, JsonSerializerOptions(WriteIndented = true)))
