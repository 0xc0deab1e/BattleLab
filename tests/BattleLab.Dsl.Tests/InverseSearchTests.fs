module BattleLab.Dsl.InverseSearchTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private final expression = AnalysisAst.assessHistory EvaluationScope.Final (fun _ -> true) expression
let private zeroMetric : Objective = { Metric = (fun _ -> 0m); Direction = OptimizationDirection.Minimize }
let private limits = { MaxDepth = 1; MaxNodes = None }
let private scenario =
    let source = """
    (unit lead (stats (speed 100) (max_hp 100)) (skill wait))
    (unit slow (stats (speed 1) (max_hp 100)) (skill wait))
    (scenario (seed 1) (max_turns 1) (fighter a lead blue (gauge 100)) (fighter e slow red))
    """
    load source |> ok

let private compare field op number =
    ConditionExpr.CompareValues(MetricExpr.State field, op, Rational.ofInt number)
let private exposure values = { ActorId = "a"; Field = InputField.InitialAp; Values = values }
let private speed values = { ActorId = "a"; Field = InputField.Stat SpeedStat; Values = values }
let private goal =
    ConditionExpr.And [
        ConditionExpr.Or [ compare (StateValue.Stat("a", SpeedStat)) NumericComparison.Equal 100
                           compare (StateValue.Stat("a", SpeedStat)) NumericComparison.Equal 120 ]
        compare (StateValue.Ap "a") NumericComparison.Equal 10
    ]

[<Test>]
let inverseFindsNonMonotoneRegionsOnEachAxisWithoutCrossingUntestedInputs () =
    let request =
        { Variables = [speed (InputValues.Range(100m, 120m, 10m)); exposure (InputValues.Discrete [0m;10m])]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = None; Objective = zeroMetric }
    let result = InverseSearch.paths false [] (final goal) request scenario |> ok
    eq [100m;10m] result.MinimumObserved.Value.Values
    eq true result.IsProvenMinimumOnGrid
    eq [[100m;10m]; [120m;10m]] (result.Candidates |> List.filter (fun c -> c.Verdict = Verdict.Yes) |> List.map _.Values)
    eq 4 result.Boundaries.Length
    let capped =
        { request with Variables = [speed (InputValues.Discrete [110m;120m;100m]); exposure (InputValues.Discrete [10m])]
                       MaxCombinations = Some 2 }
    let partial = InverseSearch.paths false [] (final goal) capped scenario |> ok
    eq [120m;10m] partial.MinimumObserved.Value.Values
    eq false partial.IsProvenMinimumOnGrid
    eq 1I partial.UntestedCount
    eq [[100m;10m]] (List.ofSeq partial.Untested)
    eq [[110m;10m]] (partial.Boundaries |> List.map _.Failing)

[<Test>]
let exactAndSampleInversionDistinguishObservedRateAndProvenProbability () =
    let coin =
        File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "../../examples/analysis/seed-coin.battle")) |> load |> ok
    let expression = compare (StateValue.Ap "a") NumericComparison.GreaterOrEqual 1
    let goal = AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true) expression
    let choose (view: PolicyContext) = Seq.tryHead view.Choices
    let variable = exposure (InputValues.Discrete [0m;1m])
    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single choose; Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = (fun _ -> 0m)
          RetainLeaves = false }
    let runExact request = InverseSearch.exact (Rational.ofDecimal 0.75m) (final expression) [variable] None request coin |> ok
    let probabilities = runExact exact
    eq [Verdict.No;Verdict.Yes] (probabilities.Candidates |> List.map _.Verdict)
    eq [1m] probabilities.MinimumObserved.Value.Values
    eq true probabilities.IsProvenMinimumOnGrid
    let limited = runExact { exact with Budget = { exact.Budget with MaxSplits = Some 0 } }
    eq [Verdict.Unknown;Verdict.Unknown] (limited.Candidates |> List.map _.Verdict)
    let seed =
        { Seeds = SeedSet.Explicit [0UL;2UL]; MaxSeeds = None; Mode = SeedMode.Single choose; Policies = []
          Window = None; Limits = limits; Goal = goal; Constraints = []; Objective = zeroMetric; Quantiles = [] }
    let request =
        { Variables = [variable]; MaxCombinations = None; Experiment = seed; Threshold = 0.75
          Score = (fun row -> row.OverallSuccess.Value); Direction = OptimizationDirection.Minimize }
    let samples = InverseSearch.seeds (final expression) request coin |> ok
    eq [Verdict.No;Verdict.Yes] (samples.Candidates |> List.map _.Verdict)
    eq (InverseEvidence.SeedSample(2,1,1,2)) samples.Candidates.Head.Evidence
    let partial = InverseSearch.seeds (final expression) { request with Experiment = { seed with MaxSeeds = Some 1 } } coin |> ok
    eq Verdict.Unknown partial.Candidates[1].Verdict
    eq (InverseEvidence.SeedSample(1,1,0,2)) partial.Candidates[1].Evidence

let private registeredWith transform scenarioName unitIds =
    let content = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs")
    let pack = Path.Combine(content, "outerplane")
    let read path = path, File.ReadAllText path
    let scenario = read (Path.Combine(pack, "scenarios", scenarioName + ".battle"))
    let units = unitIds |> List.map (fun id -> read (Path.Combine(pack, "units", id + ".battle")))
    let statuses = Directory.GetFiles(Path.Combine(pack, "statuses"), "*.battle") |> Array.toList |> List.map read
    let reserve = read (Path.Combine(content, "synthetic/units/reserve.battle"))
    let originalPath, originalText = scenario
    Dsl.loadMany ((originalPath, transform originalText) :: reserve :: (units @ statuses)) |> ok

let private registered = registeredWith id

let private selected actor skill = EventPattern.SkillUsed(actor, skill, Some Selected)
let private occurrence pattern number = { Pattern = pattern; Number = number }
let private count pattern range comparison = ConditionExpr.Compare(MetricExpr.Count(pattern, range), comparison)
let private action skill burst targets = { SkillId = skill; BurstLevel = burst; Targets = targets }
let private one actor field values = { ActorId = actor; Field = field; Values = values }
let private filter choose = [{ Scope = PolicyScope.Battle; Policy = ActionPolicy.Dynamic(fun view -> ActionPolicy.Fixed(choose view)) }]
let private grid depth variables =
    { Variables = variables; MaxCombinations = None; Limits = { MaxDepth = depth; MaxNodes = Some 30 }
      Window = None; Constraints = []; Goal = None; Objective = zeroMetric }

let private polarScenario =
    lazy (registered "d18-ame-delta-polar-early" ["mystic-sage-ame"; "demiurge-luna"; "delta"])
let private polarChoose (view: PolicyContext) =
    match view.Turn.ActorId with
    | "ame" -> action "time-of-enlightenment" 0 []
    | "delta" -> action "forbidden-technique" 0 ["foe"]
    | "luna" when view.SinceStart.Actions |> List.exists (fun step -> step.ActorId = "luna") ->
        action "moonlight-heralding-dawn" 0 []
    | "luna" -> action "abraxas" 0 []
    | _ -> action "hold" 0 []
let private polarTwiceBeforeFoe =
    let s3 = selected "luna" (Some "moonlight-heralding-dawn")
    let second = occurrence s3 2
    ConditionExpr.And [
        count s3 EventRange.ThroughCheckpoint (CountComparison.AtLeast 2)
        count (selected "foe" None) (EventRange.Before second) (CountComparison.Exactly 0)
    ]

[<Test>]
let d21PolarNightSpeedAndInitialGaugeGrid () =
    let request = grid 5 [
        one "luna" (InputField.Stat SpeedStat) (InputValues.Range(180m,210m,10m))
        one "luna" InputField.InitialGauge (InputValues.Range(43m,45m,1m))
    ]
    let run request = InverseSearch.paths false (filter polarChoose) (final polarTwiceBeforeFoe) request polarScenario.Value |> ok
    let report = run request
    printfn "polar %A min=%A proof=%b" (report.Candidates |> List.map (fun c -> c.Values,c.Verdict)) (report.MinimumObserved |> Option.map _.Values) report.IsProvenMinimumOnGrid
    eq [Verdict.No;Verdict.No;Verdict.Yes; Verdict.No;Verdict.No;Verdict.Yes; Verdict.No;Verdict.No;Verdict.Yes; Verdict.No;Verdict.Yes;Verdict.Yes] (report.Candidates |> List.map _.Verdict)
    eq (Some [180m;45m]) (report.MinimumObserved |> Option.map _.Values)
    eq true report.IsProvenMinimumOnGrid
    eq 0I report.UntestedCount
    eq true (report.Boundaries |> List.exists (fun b -> b.Passing = [210m;44m] && b.Failing = [200m;44m]))

[<Test>]
let d21NormalDeltaAndLunaOrderGrid () =
    let expression = count (selected "luna" None) EventRange.ThroughCheckpoint (CountComparison.Exactly 1)
    let scenario =
        registeredWith (fun source -> source.Replace("(gauge 98)", "(gauge 60)"))
            "d18-ame-delta-polar-early" ["mystic-sage-ame"; "demiurge-luna"; "delta"]
    let request = grid 2 [
        one "delta" (InputField.Stat SpeedStat) (InputValues.Range(40m,240m,40m))
        one "luna" InputField.InitialGauge (InputValues.Discrete [63m;65m])
        one "delta" InputField.InitialGauge (InputValues.Discrete [65m])
    ]
    let report = InverseSearch.paths false (filter polarChoose) (final expression) request scenario |> ok
    printfn "order %A min=%A proof=%b" (report.Candidates |> List.map (fun c -> c.Values,c.Verdict)) (report.MinimumObserved |> Option.map _.Values) report.IsProvenMinimumOnGrid
    eq [Verdict.Yes;Verdict.Yes; Verdict.Yes;Verdict.Yes; Verdict.Yes;Verdict.Yes;
        Verdict.No;Verdict.Yes; Verdict.No;Verdict.No; Verdict.No;Verdict.No] (report.Candidates |> List.map _.Verdict)
    for failing, passing in [(160m,120m);(200m,160m)] do
        eq true (report.Boundaries |> List.exists (fun b ->
            b.Variable.Field = InputField.Stat SpeedStat && b.Failing.Head = failing && b.Passing.Head = passing))

[<Test>]
let d21NormalDeltaSpeedHasABoundedTurnOrderWindow () =
    let scenario =
        registeredWith (fun source -> source.Replace("(gauge 98)", "(gauge 96)"))
            "d18-ame-delta-polar-early" ["mystic-sage-ame"; "demiurge-luna"; "delta"]
    let request = grid 3 [
        one "delta" (InputField.Stat SpeedStat) (InputValues.Discrete [120m;160m;200m])
        one "delta" InputField.InitialGauge (InputValues.Discrete [65m])
        one "luna" InputField.InitialGauge (InputValues.Discrete [63m])
    ]
    let foe, delta = selected "foe" None, selected "delta" None
    let expression = ConditionExpr.And [
        count foe EventRange.ThroughCheckpoint (CountComparison.Exactly 1)
        count delta EventRange.ThroughCheckpoint (CountComparison.Exactly 1)
        ConditionExpr.Precedes(occurrence foe 1, occurrence delta 1)
    ]
    let report = InverseSearch.paths false (filter polarChoose) (final expression) request scenario |> ok
    printfn "bounded order %A" (report.Candidates |> List.map (fun c -> c.Values,c.Verdict))
    eq [Verdict.No;Verdict.Yes;Verdict.No] (report.Candidates |> List.map _.Verdict)
    eq (Some [160m;65m;63m]) (report.MinimumObserved |> Option.map _.Values)
    eq true report.IsProvenMinimumOnGrid
    eq 2 report.Boundaries.Length

let private notiaScenario = lazy (registered "d16-notia-mandala" ["notia"; "mystic-sage-ame"])
let private notiaChoose (view: PolicyContext) =
    match view.Turn.ActorId with
    | "ame" -> action "time-of-enlightenment" 0 []
    | "notia" -> action "nimble-dance" 3 []
    | _ -> action "wait" 0 []
let private notiaChain =
    let crystal = EventPattern.SkillUsed("notia", Some "swift-support", Some FollowUp)
    let repent = EventPattern.SkillUsed("ame", Some "repent", Some Reaction)
    ConditionExpr.And [
        ConditionExpr.Precedes(occurrence crystal 1, occurrence repent 1)
        ConditionExpr.Precedes(occurrence repent 1, occurrence (selected "foe" None) 1)
    ]

[<Test>]
let d21NotiaAndAmeFineGaugeGrid () =
    let variable = one "notia" InputField.InitialGauge (InputValues.Range(70m,80m,2m))
    let report = InverseSearch.paths false (filter notiaChoose) (final notiaChain) (grid 3 [variable]) notiaScenario.Value |> ok
    printfn "notia %A min=%A proof=%b" (report.Candidates |> List.map (fun c -> c.Values,c.Verdict)) (report.MinimumObserved |> Option.map _.Values) report.IsProvenMinimumOnGrid
    eq [Verdict.No;Verdict.No;Verdict.Yes;Verdict.Yes;Verdict.Yes;Verdict.Yes] (report.Candidates |> List.map _.Verdict)
    eq (Some [74m]) (report.MinimumObserved |> Option.map _.Values)
    eq true report.IsProvenMinimumOnGrid
    eq [{ Variable = variable; Failing = [72m]; Passing = [74m] }] report.Boundaries

let private chooseLegal choose (view: PolicyContext) = view.Choices |> Seq.tryFind ((=) (choose view))
let private seedGrid variables maxSeeds requested limits choose threshold =
    { Variables = variables; MaxCombinations = None; Threshold = threshold; Direction = OptimizationDirection.Minimize
      Score = (fun row -> row.OverallSuccess.Value)
      Experiment =
        { Seeds = requested; MaxSeeds = maxSeeds; Mode = SeedMode.Single(chooseLegal choose)
          Policies = []; Window = None; Limits = limits; Goal = AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true) (ConditionExpr.And [])
          Constraints = []; Objective = zeroMetric; Quantiles = [] } }

[<Test>]
let d21PolarNightSampleMinimumRequiresTheRequestedSeedSet () =
    let variables = [
        one "luna" (InputField.Stat SpeedStat) (InputValues.Range(185m,215m,10m))
        one "luna" InputField.InitialGauge (InputValues.Discrete [44m])
    ]
    let request = seedGrid variables None (SeedSet.Explicit [0UL;1UL;35UL;77UL]) { MaxDepth = 5; MaxNodes = Some 30 } polarChoose 0.75
    let run req = InverseSearch.seeds (final polarTwiceBeforeFoe) req polarScenario.Value |> ok
    let report = run request
    let partial = run { request with Experiment = { request.Experiment with MaxSeeds = Some 1 } }
    printfn "seed polar %A min=%A proof=%b partial=%A" (report.Candidates |> List.map (fun c -> c.Values,c.Verdict,c.Evidence)) (report.MinimumObserved |> Option.map _.Values) report.IsProvenMinimumOnGrid (partial.Candidates |> List.map (fun c -> c.Verdict,c.Evidence))
    eq [Verdict.No;Verdict.No;Verdict.No;Verdict.Yes] (report.Candidates |> List.map _.Verdict)
    eq [InverseEvidence.SeedSample(4,0,4,4); InverseEvidence.SeedSample(4,0,4,4)
        InverseEvidence.SeedSample(4,0,4,4); InverseEvidence.SeedSample(4,4,0,4)] (report.Candidates |> List.map _.Evidence)
    eq (Some [215m;44m]) (report.MinimumObserved |> Option.map _.Values)
    eq true report.IsProvenMinimumOnGrid
    eq [Verdict.Unknown;Verdict.Unknown;Verdict.Unknown;Verdict.Unknown] (partial.Candidates |> List.map _.Verdict)
    eq (InverseEvidence.SeedSample(1,1,0,4)) partial.Candidates[3].Evidence
    eq None partial.MinimumObserved
    eq false partial.IsProvenMinimumOnGrid

[<Test>]
let d21SantaSkillLevelThresholdDiffersBetweenExactAndSample () =
    let scenario = registered "d18-santa-delta-ap200" ["santa-sweetheart-luna"; "delta"]
    let variable = one "santa" (InputField.SkillLevel "santa-cannon") (InputValues.Discrete [1m;3m;5m])
    let choose _ = action "santa-cannon" 0 ["foe"]
    let limits = { MaxDepth = 1; MaxNodes = Some 30 }
    let hasThreeBoxes (c: EvaluationContext) =
        (c.State.Units["santa"].Statuses |> Map.tryFind "santa-luna-gift-boxes" |> Option.defaultValue [] |> List.sumBy _.Stacks) = 3
    let assess history =
        (Analysis.checkpoints history |> Seq.tryLast |> Option.map (fun c -> if hasThreeBoxes c then Verdict.Yes else Verdict.No) |> Option.defaultValue Verdict.Unknown), None
    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(chooseLegal choose); Limits = limits
          Budget = { MaxAttempts = Some 64; MaxSplits = Some 32 }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = hasThreeBoxes }
          Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = false }
    let exactReport = InverseSearch.exact (Rational.ofDecimal 0.75m) assess [variable] None exact scenario |> ok
    let sampled = InverseSearch.seeds assess
                    (seedGrid [variable] None (SeedSet.Consecutive(0UL,16)) limits choose 0.75) scenario |> ok
    printfn "santa exact %A sample %A" (exactReport.Candidates |> List.map (fun c -> c.Values,c.Verdict,match c.Evidence with InverseEvidence.ExactProbability s -> Some (s.SuccessLowerBound,s.SuccessUpperBound) | _ -> None)) (sampled.Candidates |> List.map (fun c -> c.Values,c.Verdict,c.Evidence))
    eq [Verdict.No;Verdict.Yes;Verdict.Yes] (exactReport.Candidates |> List.map _.Verdict)
    eq [Verdict.Yes;Verdict.Yes;Verdict.Yes] (sampled.Candidates |> List.map _.Verdict)
    let interval (candidate: InverseCandidate) =
        match candidate.Evidence with
        | InverseEvidence.ExactProbability summary -> summary.SuccessLowerBound, summary.SuccessUpperBound
        | _ -> failwith "Expected exact success interval"
    eq ([0.6m;0.8m;1m] |> List.map (fun v -> Rational.ofDecimal v,Rational.ofDecimal v)) (exactReport.Candidates |> List.map interval)
    eq [InverseEvidence.SeedSample(16,12,4,16);InverseEvidence.SeedSample(16,13,3,16)
        InverseEvidence.SeedSample(16,16,0,16)] (sampled.Candidates |> List.map _.Evidence)
    eq (Some [3m]) (exactReport.MinimumObserved |> Option.map _.Values)
    eq (Some [1m]) (sampled.MinimumObserved |> Option.map _.Values)
    eq true exactReport.IsProvenMinimumOnGrid
    eq true sampled.IsProvenMinimumOnGrid

[<Test>]
let d21AmeEquipmentChangesThePolarGaugeRequirement () =
    // Sweep's Equipment axis toggles the legacy effect key, not the explicit numeric rank map.
    let scenario =
        registeredWith (fun source -> source.Replace("(equipment (mystic-sage-ame-ee (enhancement 10)))", ""))
            "d18-ame-delta-polar-early" ["mystic-sage-ame"; "demiurge-luna"; "delta"]
    let request = grid 5 [
        one "ame" (InputField.Equipment "mystic-sage-ame-ee-plus10") (InputValues.Discrete [0m;1m])
        one "luna" InputField.InitialGauge (InputValues.Range(45m,75m,5m))
    ]
    let report = InverseSearch.paths false (filter polarChoose) (final polarTwiceBeforeFoe) request scenario |> ok
    printfn "gear %A" (report.Candidates |> List.map (fun c -> c.Values,c.Verdict))
    eq (List.replicate 7 Verdict.No @ List.replicate 7 Verdict.Yes) (report.Candidates |> List.map _.Verdict)
    eq (Some [1m;45m]) (report.MinimumObserved |> Option.map _.Values)
    eq true report.IsProvenMinimumOnGrid

let private santaReuseChoose (view: PolicyContext) =
    let used skill burst =
        view.SinceStart.Actions |> List.exists (fun step ->
            step.ActorId = view.Turn.ActorId && step.Choice.SkillId = skill && step.Choice.BurstLevel = burst)
    match view.Turn.ActorId with
    | "santa" ->
        if not (used "gifty-holiday" 0) || used "santa-cannon" 3 then action "gifty-holiday" 0 ["foe"]
        else
            let burst = action "santa-cannon" 3 ["foe"]
            if Seq.contains burst view.Choices then burst else action "santa-cannon" 0 ["foe"]
    | "delta" ->
        if used "forbidden-technique" 0 then action "delta-burst" 0 ["foe"]
        else action "forbidden-technique" 0 ["foe"]
    | _ -> action "hold" 0 []

[<Test>]
let d21SantaApBoundaryForUltimateReuseUsesLegalFallback () =
    let scenario = registered "d18-santa-delta-ap200" ["santa-sweetheart-luna"; "delta"]
    let request = grid 4 [
        one "santa" InputField.Growth (InputValues.Discrete [4m; 5m])
        one "santa" InputField.InitialAp (InputValues.Range(145m,153m,1m))
    ]
    let s3 = selected "santa" (Some "gifty-holiday")
    let goal = count s3 EventRange.ThroughCheckpoint (CountComparison.Exactly 2)
    let report = InverseSearch.paths false (filter santaReuseChoose) (final goal) request scenario |> ok
    printfn "santa AP %A" (report.Candidates |> List.map (fun c -> c.Values,c.Verdict))
    eq (List.replicate 14 Verdict.No @ List.replicate 4 Verdict.Yes) (report.Candidates |> List.map _.Verdict)
    eq (Some [5m;150m]) (report.MinimumObserved |> Option.map _.Values)
    eq true report.IsProvenMinimumOnGrid
    eq true (report.Boundaries |> List.exists (fun b -> b.Passing = [5m;150m] && b.Failing = [5m;149m]))
    for row in report.Candidates do
        match row.Evidence with
        | InverseEvidence.Paths evaluation ->
            eq 1 evaluation.EligiblePaths
            eq 0 evaluation.Statistics.PolicyRejectedPaths
        | _ -> failwith "Expected one completed legal policy path"
