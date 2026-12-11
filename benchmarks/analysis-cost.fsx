#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Engine.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Content.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Dsl.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Outerplane.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.IO
open System.Reflection
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Runtime

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let check expected actual = if actual <> expected then failwith "Analysis benchmark verification mismatch"
let arguments = fsi.CommandLineArgs |> Array.skip 1
let file, samples =
    match arguments with
    | [| file |] -> file, 7
    | [| file; count |] -> file, Int32.Parse count
    | _ -> failwith "Usage: dotnet fsi benchmarks/analysis-cost.fsx FIXTURES_JSON [SAMPLES]"
if samples < 3 || samples > 40 then invalidArg "samples" "Use 3–40 samples"

let quantiles (values: float array) =
    let sorted = Array.sort values
    let middle = sorted.Length / 2
    let median = if sorted.Length % 2 = 0 then (sorted[middle - 1] + sorted[middle]) / 2.0 else sorted[middle]
    let mean = Array.average sorted
    let deviation = sqrt ((sorted |> Array.sumBy (fun value -> (value - mean) ** 2.0)) / float (sorted.Length - 1))
    {| Min = sorted[0]; Median = median; Max = sorted[sorted.Length - 1]; StdDev = deviation |}

// Bind the existing internal projection once. Reflection is outside every timed operation.
let projection =
    let runtime = typeof<RuntimeSession>.Assembly.GetType("BattleLab.Runtime.Projection", true)
    let method' = runtime.GetMethod("analysisCounterexample", BindingFlags.Static ||| BindingFlags.Public ||| BindingFlags.NonPublic)
    method'.CreateDelegate<Func<AnalysisCounterexample,JsonNode>>()

let measure name execute =
    for _ in 1 .. 2 do execute () |> GC.KeepAlive
    let collections () = Array.init (GC.MaxGeneration + 1) GC.CollectionCount
    let gcBefore = collections ()
    let readings =
        Array.init samples (fun _ ->
            let beforeBytes = GC.GetAllocatedBytesForCurrentThread()
            let before = Stopwatch.GetTimestamp()
            let value = execute ()
            let elapsed = Stopwatch.GetElapsedTime(before).TotalMilliseconds
            let allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes
            GC.KeepAlive value
            elapsed, float allocated)
    {| Name = name; Ms = readings |> Array.map fst |> quantiles; Bytes = readings |> Array.map snd |> quantiles
       Collections = Array.map2 (-) (collections ()) gcBefore |}

let inspectRuntime id (request: JsonElement) =
    let run = RuntimeSession().Handle
    let payload = request.GetRawText()
    let parse () = JsonNode.Parse(run payload)
    let initial = parse ()
    check true (initial["ok"].GetValue<bool>())
    let data = initial["data"]
    let after = parse ()
    check true (JsonNode.DeepEquals(data, after["data"]))
    {| Id = id; Samples = samples; Warmup = 2
       JsonBytes = Encoding.UTF8.GetByteCount(initial.ToJsonString())
       Measurements =
         [ measure "Runtime JSON request and response" (fun () -> run payload)
           measure "Runtime result JSON serialization" data.ToJsonString ] |}

let inspect (fixture: JsonElement) =
    let id = fixture.GetProperty("id").GetString()
    let request = fixture.GetProperty "request"
    let documents =
        request.GetProperty("documents").EnumerateArray()
        |> Seq.map (fun doc -> doc.GetProperty("file").GetString(), doc.GetProperty("source").GetString())
        |> List.ofSeq
    let scenario = Dsl.loadMany documents |> ok
    let prepared = Scenario.prepare scenario |> ok |> SearchStart.Simulation
    let depth = max scenario.Actions.Length (request.GetProperty("depth").GetInt32())
    let limits = { MaxDepth = depth; MaxNodes = Some 5000 }
    let plan = RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive
    let settings = { SearchSettings.Default with Policies = [plan] }
    let paths () = Search.runWith settings limits prepared |> ok
    let capture () =
        let histories = ResizeArray<SearchHistory>()
        let stats = Search.visitWith settings histories.Add limits prepared |> ok
        stats, List.ofSeq histories
    let plain = paths ()
    let stats, captured = capture ()
    check plain.Paths (captured |> List.map _.Path)
    check plain.VisitedNodes stats.VisitedNodes
    let row = request.GetProperty("goals")[0]
    let event = EventPattern.SkillUsed(row.GetProperty("actorId").GetString(), Some(row.GetProperty("skillId").GetString()), None)
    let lower = if id = "d16-polar" then 2 else row.GetProperty("minimum").GetInt32()
    let count = ConditionExpr.Compare(MetricExpr.Count(event, EventRange.ThroughCheckpoint), CountComparison.AtLeast lower)
    let expression =
        if id = "d16-notia" then
            let enemy = { Pattern = EventPattern.SkillUsed("foe", None, Some Selected); Number = 1 }
            ConditionExpr.And [count; ConditionExpr.Precedes({ Pattern = event; Number = 1 }, enemy)]
        else count
    let testCondition = AnalysisAst.assessHistory EvaluationScope.Final (fun _ -> true) expression
    if id = "d16-notia" || id = "d16-polar" then
        check [Verdict.Yes] (captured |> List.map (testCondition >> fst))
    let events = captured |> List.sumBy (fun history -> history.Checkpoints |> List.sumBy (fun point -> point.Events.Length))
    let traceSignature histories =
        histories |> List.map (fun (history: SearchHistory) ->
            let events = history.Checkpoints |> List.collect _.Events
            history.Path.FinalState.Random.DrawCount, events)
    let baselineTrace = traceSignature captured

    let runtime = RuntimeSession()
    let payload = request.GetRawText()
    let response = runtime.Handle payload
    let envelope = JsonNode.Parse response
    check true (envelope["ok"].GetValue<bool>())
    let data = envelope["data"]
    let work =
        [ measure "seed paths" paths
          measure "seed paths with histories" capture
          measure "condition on pre-captured histories" (fun () -> captured |> List.map testCondition)
          measure "diagnostic JSON data serialization" (fun () -> data.ToJsonString()) ]
    let statsAfter, capturedAfter = capture ()
    check stats.VisitedNodes statsAfter.VisitedNodes
    check baselineTrace (traceSignature capturedAfter)

    let exactMeasurements, attempts, splits, leaves, exactNodes =
        if request.GetProperty("mode").GetString() = "exact" then
            let goal = AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true) expression
            let options =
                { Settings = settings; Mode = ExactMode.Single (fun view -> Seq.tryHead view.Choices)
                  Limits = limits; Budget = { MaxAttempts = Some 5000; MaxSplits = Some 128 }
                  Goal = goal; Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = false }
            let exact retain () = ExactAnalysis.runAssessing testCondition { options with RetainLeaves = retain } scenario |> ok
            let aggregate, retained = exact false (), exact true ()
            check aggregate.Summary retained.Summary
            check aggregate.Attempts retained.Attempts
            check (Rational.ofInt 1) aggregate.Summary.Value.Total
            let diagnostic =
                { Name = row.GetProperty("name").GetString(); Assess = (testCondition >> fst)
                  Related = AnalysisAst.matchesEvent (EventPattern.SkillUsed(row.GetProperty("actorId").GetString(), None, None)) }
            let counterexample = retained.Leaves |> List.tryPick (AnalysisDiagnostics.fromExactLeaf scenario [diagnostic])
            let projectionCost =
                counterexample |> Option.map (fun example ->
                    let actual = projection.Invoke example
                    check true (JsonNode.DeepEquals(actual, data["counterexamples"][0]))
                    measure "counterexample DTO projection" (fun () -> projection.Invoke example))
                |> Option.toList
            let measurements = [measure "exact aggregate" (exact false); measure "exact retain leaves" (exact true)] @ projectionCost
            let repeated = exact true ()
            check retained.Leaves repeated.Leaves
            measurements, retained.Attempts, retained.Splits, retained.Leaves.Length, retained.ChoiceNodes
        else [], 0L, 0L, 0, 0L
    {| Id = id; Samples = samples; Warmup = 2; Depth = depth; SeedNodes = stats.VisitedNodes; TraceEvents = events
       ExactAttempts = attempts; ExactSplits = splits; ExactLeaves = leaves; ExactNodes = exactNodes
       JsonBytes = Encoding.UTF8.GetByteCount response; Measurements = work @ exactMeasurements |}

let results =
    use fixtures = JsonDocument.Parse(File.ReadAllText file)
    fixtures.RootElement.EnumerateArray() |> Seq.map (fun fixture ->
        let id = fixture.GetProperty("id").GetString()
        let request = fixture.GetProperty "request"
        match request.GetProperty("op").GetString() with
        | "diagnose_analysis" -> JsonSerializer.SerializeToNode(inspect fixture)
        | _ -> JsonSerializer.SerializeToNode(inspectRuntime id request)) |> Seq.toArray
printfn "%s" (JsonSerializer.Serialize results)
