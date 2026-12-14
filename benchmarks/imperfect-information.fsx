#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let dec (value: Rational) = decimal value.Numerator / decimal value.Denominator
let ap (point: EvaluationContext) = decimal point.State.Units["a"].ActionPoints
let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun p -> ap p >= 60m) }
let score = { Direction = OptimizationDirection.Maximize; Metric = ap }
let choose id burst targets = { SkillId = id; BurstLevel = burst; Targets = targets }
let safe = choose "safe" 0 []
let risky = choose "risky" 0 ["b"]

type Opening = Safe | Risky
type PublicOpening = { Actor: string; VisibleSignal: bool option }
type Plan = { WithoutSignal: Opening; WithSignal: Opening }
let plans = [ for no in [Safe; Risky] do for yes in [Safe; Risky] -> { WithoutSignal = no; WithSignal = yes } ]
let constant action = { WithoutSignal = action; WithSignal = action }
let decide plan publicView = if publicView.VisibleSignal = Some true then plan.WithSignal else plan.WithoutSignal
let visible (context: PolicyContext) =
    context.SinceStart.Events |> List.exists (function StatusApplied("b", "signal", _) -> true | _ -> false)

// Only the adapter reads an allow-listed public event. The policy takes the public value.
let selector observe plan (context: PolicyContext) =
    let actor = context.Turn.ActorId
    let view = { Actor = actor; VisibleSignal = if observe then Some(visible context) else None }
    if view.Actor = "a" && context.Depth = 0 then
        Some (match decide plan view with Safe -> safe | Risky -> risky)
    elif view.Actor = "b" && context.Depth = 1 then
        context.Choices |> Seq.filter (fun action -> action.SkillId = "guard") |> Seq.sortByDescending _.BurstLevel |> Seq.tryHead
    else Some (choose "wait" 0 [])

let scenario bad signal depth serial =
    let burst =
        if bad then "(each chosen (chance 75% (ap -75) (ap -100)))"
        else "(targets chosen (ap 0))"
    let chance = if bad then "12.5%" else "87.5%"
    let entry =
        if signal then $"(passive (trigger reveal entered_battle owner 1 (each self (chance {chance} (apply signal) (ap 0)))))"
        else ""
    let source =
        $"""(status signal)
            (unit offense (stats (speed 100) (max_hp 100))
              (skill risky (input_targets enemies 1)
                (effect payoff (sequence (targets self (ap 100)) (targets chosen (ap 10)))))
              (skill safe (input_targets none) (effect payoff (targets self (ap 60))))
              (skill wait (input_targets none)))
            (unit defense (stats (speed 1) (max_hp 100) (defense {serial})) {entry}
              (skill wait (input_targets none))
              (skill guard (input_targets enemies 1) (burst 1 10 0 (effect punish {burst}))))
            (scenario (seed 0) (max_turns {depth})
               (fighter a offense blue (gauge 101)) (fighter b defense red (gauge 100)))"""
    Dsl.load "hidden-defense.battle" source |> ok

let limits depth = { MaxDepth = depth; MaxNodes = Some 2000 }
let budget = { MaxAttempts = Some 4000; MaxSplits = Some 128 }
let exact observe plan depth world =
    let result = ExactAnalysis.run
                    { Settings = SearchSettings.Default; Mode = ExactMode.Single(selector observe plan)
                      Limits = limits depth; Budget = budget; Goal = goal; Constraints = []; Metric = ap
                      RetainLeaves = true } world |> ok
    let summary = result.Summary.Value
    assert (summary.IsDeterminate && dec summary.Total = 1m && dec summary.Error = 0m)
    result, summary

let informationOracle world =
    let request : ExpectiminimaxRequest =
        { Settings = SearchSettings.Default
          Roles = [ { Scope = PolicyScope.Actor "a"; Role = RolePolicy.Max }
                    { Scope = PolicyScope.Actor "b"; Role = RolePolicy.Min } ]
          Other = selector false (constant Safe); Limits = limits 2; Budget = budget
          Goal = goal; Constraints = []; Purpose = ExpectimaxPurpose.Metric(score, 0m, 0m, Some(0m, 200m)) }
    let report = Expectiminimax.run request world |> ok
    assert report.IsProvenOptimal
    dec report.OptimalValue.Value

let weights = [| 0.75m; 0.25m |]
let evaluate observe plan depth worlds =
    let metrics = worlds |> Array.map (exact observe plan depth)
    let utilities = metrics |> Array.map (fun (_, summary) -> dec summary.ExpectedValue.Value)
    let success = metrics |> Array.map (fun (_, summary) -> dec summary.SuccessLowerBound)
    {| Policy = $"{plan.WithoutSignal}/{plan.WithSignal}"; Utility = utilities
       Expected = Array.map2 (*) weights utilities |> Array.sum; Worst = Array.min utilities
       SuccessFloor = Array.min success; Attempts = metrics |> Array.sumBy (fun (report, _) -> report.Attempts) |}

let worlds = [| scenario false false 2 0; scenario true false 2 1 |]
let signalled = [| scenario false true 2 0; scenario true true 2 1 |]
let fullInformation = worlds |> Array.map informationOracle
assert (fullInformation = [|100m; 60m|])

let assertInformationSets () =
    let observed = ResizeArray<PublicOpening * string list>()
    let pick context =
        if context.Turn.ActorId = "a" && context.Depth = 0 then
            observed.Add({ Actor = "a"; VisibleSignal = None }, (context.Choices |> Seq.map _.SkillId |> Seq.sort |> Seq.toList))
        selector false (constant Risky) context
    for world in worlds do
        ExactAnalysis.run
            { Settings = SearchSettings.Default; Mode = ExactMode.Single pick; Limits = limits 2; Budget = budget
              Goal = goal; Constraints = []; Metric = ap; RetainLeaves = false } world |> ok |> ignore
    assert (observed.Count = 2 && observed[0] = observed[1])
    for plan in plans do
        let view = fst observed[0]
        assert (decide plan view = plan.WithoutSignal)
assertInformationSets ()

let fixedRows = [| Safe; Risky |] |> Array.map (fun action -> evaluate false (constant action) 2 worlds)
let adaptive = plans |> List.map (fun plan -> evaluate true plan 2 signalled)
let expected = fixedRows |> Array.maxBy _.Expected
let robust = fixedRows |> Array.maxBy _.Worst
let observed = adaptive |> List.maxBy _.Expected
assert (expected.Policy = "Risky/Risky" && expected.Utility = [|100m;18.75m|])
assert (robust.Policy = "Safe/Safe" && robust.Utility = [|60m;60m|])
assert (observed.Policy = "Safe/Risky" && observed.Expected = 84.9609375m)
let complete = Array.map2 (*) weights fullInformation |> Array.sum
let expectedRegret = complete - expected.Expected
let expectedWorstRegret = Array.map2 (-) fullInformation expected.Utility |> Array.max
let robustWorstRegret = Array.map2 (-) fullInformation robust.Utility |> Array.max

let seeded =
    signalled |> Array.map (fun world ->
        let result = SeedAnalysis.run
                        { Seeds = SeedSet.Consecutive(0UL, 128); MaxSeeds = Some 128
                          Mode = SeedMode.Single(selector true { WithoutSignal = Safe; WithSignal = Risky })
                          Policies = []; Window = None; Limits = limits 2; Goal = goal; Constraints = []
                          Objective = score; Quantiles = [] } world |> ok
        let rate = result.SingleSuccess.Value
        assert (result.SeedsComplete && result.PathsComplete && rate.Denominator = 128)
        {| Samples = result.Samples.Length; Successful = rate.Numerator; MeanAp = result.Maxima.Mean |})

let scaling =
    [ for count, depth in [2, 2; 8, 2; 8, 4; 16, 6] do
        let inputs = Array.init count (fun i -> scenario (i % 2 = 1) true depth i)
        let run () = inputs |> Array.map (exact true { WithoutSignal = Safe; WithSignal = Risky } depth)
        run () |> ignore
        let samples = Array.init 5 (fun _ ->
            let before = GC.GetAllocatedBytesForCurrentThread()
            let start = Stopwatch.GetTimestamp()
            let values = run ()
            let ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
            ms, GC.GetAllocatedBytesForCurrentThread() - before, values |> Array.sumBy (fun (report, _) -> report.Attempts))
        let _, _, attempts = samples[0]
        yield {| Candidates = count; Depth = depth; Attempts = attempts
                 MedianMs = samples |> Array.map (fun (ms, _, _) -> ms) |> Array.sort |> fun rows -> rows[2]
                 MedianBytes = samples |> Array.map (fun (_, bytes, _) -> bytes) |> Array.sort |> fun rows -> rows[2] |} ]

printfn "%s" (JsonSerializer.Serialize(
    {| FullInformation = fullInformation; FullExpected = complete; Weights = weights
       Fixed = fixedRows; Adaptive = adaptive; ExpectedRegret = expectedRegret
       WorstRegret = [|expectedWorstRegret; robustWorstRegret|]; InformationValue = observed.Expected - expected.Expected
       SeedEvaluations = seeded; Scaling = scaling
       ProcessPeakBytes = Process.GetCurrentProcess().PeakWorkingSet64 |}, JsonSerializerOptions(WriteIndented = true)))
