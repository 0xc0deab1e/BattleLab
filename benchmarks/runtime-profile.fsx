#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Engine.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Content.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Dsl.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Outerplane.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Runtime

let unwrap = function Ok value -> value | Error error -> failwithf "%A" error
let options = JsonSerializerOptions(WriteIndented = true)
let json value = JsonSerializer.Serialize(value, options)
let check condition description = if not condition then failwith description
let warmup = 2
let samples = 7
let quantiles (values: float array) =
    let sorted = Array.sort values
    let mean = Array.average values
    let stddev = sqrt (Array.sumBy (fun value -> (value - mean) ** 2.0) values / float (values.Length - 1))
    {| Min = sorted[0]; Median = sorted[sorted.Length / 2]; Max = Array.last sorted; StdDev = stddev |}

let currentProcess = Process.GetCurrentProcess()
let peak () =
    currentProcess.Refresh()
    currentProcess.PeakWorkingSet64

let measure name execute =
    for _ in 1 .. warmup do execute () |> GC.KeepAlive
    let collections () = Array.init (GC.MaxGeneration + 1) GC.CollectionCount
    let gcBefore = collections ()
    let peakBefore = peak ()
    let readings = Array.init samples (fun _ ->
        let bytes = GC.GetAllocatedBytesForCurrentThread()
        let timestamp = Stopwatch.GetTimestamp()
        let result = execute ()
        let elapsed = Stopwatch.GetElapsedTime timestamp
        let allocated = GC.GetAllocatedBytesForCurrentThread() - bytes
        GC.KeepAlive result
        elapsed.TotalMilliseconds, float allocated)
    let gcAfter = collections ()
    {| Name = name; Ms = readings |> Array.map fst |> quantiles; Bytes = readings |> Array.map snd |> quantiles
       Collections = Array.map2 (-) gcAfter gcBefore; PeakBefore = peakBefore; PeakAfter = peak () |}

let scenarioFrom (request: JsonElement) =
    request.GetProperty("documents").EnumerateArray()
    |> Seq.map (fun doc -> doc.GetProperty("file").GetString(), doc.GetProperty("source").GetString())
    |> List.ofSeq |> Dsl.loadMany |> unwrap

let readResponse (response: string) =
    let envelope = JsonNode.Parse response
    check (envelope["ok"].GetValue<bool>()) (string envelope["error"])
    envelope

let inspect id (request: JsonElement) =
    let runtime = RuntimeSession()
    let payload = request.GetRawText()
    let run () = runtime.Handle payload
    let response = run ()
    let envelope = readResponse response
    let data = envelope["data"]
    let runtimeCost = measure "Runtime.Handle" run
    check (JsonNode.DeepEquals(data, (run () |> readResponse)["data"])) (id + " returned different data")
    let prepared =
        if request.GetProperty("op").GetString() = "batch" then
            let scenario = scenarioFrom request
            let execute () = Scenario.runDetailed scenario |> unwrap
            let baseline = execute ()
            let cost = measure "Scenario.runDetailed after DSL loading" execute
            check (baseline = execute ()) (id + " changed the state, RNG or event stream")
            {| EventCount = baseline.Events.Length; RngDraws = string baseline.State.Random.DrawCount
               Cost = cost |} |> JsonSerializer.SerializeToNode
        else null
    let summary = JsonObject()
    for key in ["kind"; "complete"; "statistics"; "slotProduct"; "legalAssignments"; "assignmentNodes";
                "isProvenOptimal"; "budgetExhausted"; "completedCount"; "outcome"] do
        if not (isNull data[key]) then summary[key] <- data[key].DeepClone()
    for key in ["candidates"; "events"; "turns"; "untested"; "counterexamples"] do
        match data[key] with
        | :? JsonArray as rows -> summary[key] <- JsonValue.Create rows.Count
        | _ -> ()
    let evidence =
        match data["candidates"] with
        | :? JsonArray as rows ->
            seq {
                if not (isNull data["baseline"]) then yield data["baseline"]["evidence"]
                for row in rows do yield row["evidence"]
            } |> Seq.toArray
        | _ -> [||]
    let count (key: string) (row: JsonNode) =
        match row[key] with
        | :? JsonArray as rows -> int64 rows.Count
        | null -> 0L
        | value -> Int64.Parse(value.GetValue<string>())
    let work =
        {| EvidenceRows = evidence.Length; CompleteRows = evidence |> Array.sumBy (fun row -> if row["complete"].GetValue<bool>() then 1 else 0)
           Attempts = evidence |> Array.sumBy (count "attempts"); ChoiceNodes = evidence |> Array.sumBy (count "choiceNodes")
           Splits = evidence |> Array.sumBy (count "splits"); Seeds = evidence |> Array.sumBy (count "samples")
           UnrunSeeds = evidence |> Array.sumBy (count "unrunSeeds")
           FirstEvidence = if evidence.Length = 1 then evidence[0] else null |}
    {| Id = id; RequestBytes = Encoding.UTF8.GetByteCount payload; ResponseBytes = Encoding.UTF8.GetByteCount response
       Runtime = runtimeCost; Serialize = measure "Prebuilt response JSON serialization" envelope.ToJsonString
       Deserialize = measure "Existing response JSON parsing" (fun () -> JsonNode.Parse response)
       PreparedBattle = prepared; Summary = summary; Work = work |}

let eventCount (leaves: ExactLeaf list) =
    leaves |> List.sumBy (fun leaf ->
        leaf.History |> Option.map (fun history -> history.Checkpoints |> List.sumBy (fun point -> point.Events.Length))
        |> Option.defaultValue 0)

let exactCore id (request: JsonElement) =
    let scenario = scenarioFrom request
    let budget = request.GetProperty("budget")
    let configured =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single (fun view -> Seq.tryHead view.Choices)
          Limits = { MaxDepth = 1; MaxNodes = Some(budget.GetProperty("maxNodes").GetInt32()) }
          Budget = { MaxAttempts = Some(budget.GetProperty("maxAttempts").GetInt32())
                     MaxSplits = Some(budget.GetProperty("maxSplits").GetInt32()) }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
                   Predicate = (fun point -> point.State.Units["a"].ActionPoints >= 1) }
          Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = true }
    let run retain () = ExactAnalysis.run { configured with RetainLeaves = retain } scenario |> unwrap
    let baseline = run true ()
    let aggregate = run false ()
    let summary = baseline.Summary.Value
    check (baseline.Summary = aggregate.Summary && baseline.Attempts = aggregate.Attempts) (id + " changed exact mass or attempts")
    check (summary.Total = Rational.ofInt 1) (id + " lost exact mass")
    let response = RuntimeSession().Handle(request.GetRawText()) |> readResponse
    let evidence = response["data"].["candidates"].[0].["evidence"]
    check (evidence["attempts"].GetValue<string>() = string baseline.Attempts
           && evidence["complete"].GetValue<bool>() = summary.IsComplete) (id + " core/runtime work mismatch")
    let retained = measure "ExactAnalysis retaining leaves" (run true)
    let withoutLeaves = measure "ExactAnalysis aggregating leaves" (run false)
    let repeated = run true ()
    check (baseline.Leaves = repeated.Leaves) (id + " changed paths or checkpoint events")
    {| Id = id; Attempts = baseline.Attempts; Nodes = baseline.ChoiceNodes; Splits = baseline.Splits
       Leaves = baseline.Leaves.Length; RetainedEvents = eventCount baseline.Leaves
       Complete = summary.IsComplete; Retain = retained; Aggregate = withoutLeaves |}

let policyScenario () =
    let file = Path.Combine(__SOURCE_DIRECTORY__, "../examples/analysis/expectiminimax-pvp.battle")
    let source = File.ReadAllText(file).Replace("(max_turns 2)", "(max_turns 4)")
    Dsl.load file source |> unwrap

let solvePolicy scenario depth attempts =
    let objective = { Direction = OptimizationDirection.Maximize
                      Metric = (fun (point: EvaluationContext) -> decimal point.State.Units["a"].ActionPoints) }
    let request : ExpectiminimaxRequest =
        { Settings = SearchSettings.Default
          Roles = [ { Scope = PolicyScope.Team "blue"; Role = RolePolicy.Max }
                    { Scope = PolicyScope.Team "red"; Role = RolePolicy.Min } ]
          Other = (fun view -> Seq.tryHead view.Choices); Limits = { MaxDepth = depth; MaxNodes = Some 256 }
          Budget = { MaxAttempts = Some attempts; MaxSplits = Some 64 }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
          Constraints = []; Purpose = ExpectimaxPurpose.Metric(objective, 0m, 0m, Some(0m, 400m)) }
    Expectiminimax.run request scenario |> unwrap

let inspectPolicy scenario (depth, attempts) =
    let run () = solvePolicy scenario depth attempts
    let baseline = run ()
    let stats = baseline.Statistics
    let cost = measure "Expectiminimax.run" run
    let repeated = run ()
    check (baseline.Root = repeated.Root && baseline.Selected = repeated.Selected) "Policy tree was not reproducible"
    if depth = 2 && attempts = 256 then
        check (baseline.OptimalValue = Some(Rational.ofInt 60)) "R4 reference policy value changed"
    {| Depth = depth; AttemptBudget = attempts; Attempts = stats.Attempts; Nodes = stats.ChoiceNodes; Splits = stats.Splits
       AttemptLimit = stats.AttemptLimitReached; SelectedLeaves = baseline.Selected.Leaves.Length
       SelectedEvents = eventCount baseline.Selected.Leaves; Unexplored = sprintf "%A" baseline.Selected.Unexplored
       Complete = baseline.ExplorationComplete; Proven = baseline.IsProvenOptimal
       Value = sprintf "%A" baseline.OptimalValue; Cost = cost |}

[<MethodImpl(MethodImplOptions.NoInlining)>]
let profileLoop iterations execute =
    let start = Stopwatch.GetTimestamp()
    for _ in 1 .. iterations do execute () |> GC.KeepAlive
    Stopwatch.GetElapsedTime(start).TotalMilliseconds

let arguments = fsi.CommandLineArgs |> Array.skip 1
if arguments.Length < 1 || arguments.Length > 3 then
    failwith "Usage: dotnet fsi benchmarks/runtime-profile.fsx FIXTURES_JSON [CASE [PROFILE_ITERATIONS]]"

let cases =
    use fixtures = JsonDocument.Parse(File.ReadAllText arguments[0])
    fixtures.RootElement.EnumerateArray() |> Seq.map (fun row -> row.GetProperty("id").GetString(), row.GetProperty("request"))
    |> Seq.map (fun (id, request) -> id, request.Clone()) |> Seq.toArray
let find id = cases |> Array.find (fst >> (=) id)

match arguments with
| [| _; id; iterations |] ->
    let execute =
        if id = "policy" then
            let scenario = policyScenario ()
            fun () -> solvePolicy scenario 4 256 |> box
        elif id = "engine" then
            let _, request = find "battle-7"
            let scenario = scenarioFrom request
            fun () -> Scenario.runDetailed scenario |> unwrap |> box
        else
            let _, request = find id
            let runtime = RuntimeSession()
            let payload = request.GetRawText()
            runtime.Handle payload |> readResponse |> ignore
            fun () -> runtime.Handle payload |> box
    let iterations = Int32.Parse iterations
    check (iterations > 0) "Profile iterations must be positive"
    for _ in 1 .. 10 do execute () |> GC.KeepAlive
    printfn "%s" (json {| Case = id; Iterations = iterations; Ms = profileLoop iterations execute |})
| _ ->
    let paths = if arguments.Length = 2 then [| find arguments[1] |] else cases
    let operations = paths |> Array.map (fun (id, request) -> inspect id request)
    let exact = paths |> Array.choose (fun (id, request) ->
        if id.StartsWith("exact-") && id <> "exact-lisha" then Some(exactCore id request) else None)
    let policy =
        if arguments.Length = 1 then
            let scenario = policyScenario ()
            [| 1, 256; 2, 256; 4, 256; 4, 4 |] |> Array.map (inspectPolicy scenario)
        else [||]
    let report =
        {| Framework = RuntimeInformation.FrameworkDescription; OS = RuntimeInformation.OSDescription
           ProcessorCount = Environment.ProcessorCount; Samples = samples; Warmup = warmup
           ServerGC = System.Runtime.GCSettings.IsServerGC
           Operations = operations; ExactCore = exact; Policy = policy |}
    printfn "%s" (json report)
