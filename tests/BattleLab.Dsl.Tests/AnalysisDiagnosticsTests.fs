module BattleLab.Dsl.AnalysisDiagnosticsTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private scenario =
    load """
    (unit lead (stats (speed 100) (max_hp 100)) (skill wait))
    (unit far (stats (speed 1) (max_hp 100)) (skill wait))
    (scenario (seed 17) (max_turns 2)
      (fighter a lead blue (gauge 100)) (fighter b far red))
    """ |> ok

let private impossible =
    let related = AnalysisAst.matchesEvent (EventPattern.SkillUsed("a", None, None))
    let goal =
        { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> false) }
    AnalysisDiagnostics.fromConstraint "missing goal" false related goal

[<Test>]
let diagnosticsRetainRelatedEventsAndASeededReplay () =
    let report = AnalysisDiagnostics.search SearchSettings.Default { MaxDepth = 2; MaxNodes = None } [impossible] scenario |> ok
    let example = report.Counterexamples |> List.exactlyOne
    eq DiagnosticReason.ConditionFailed example.Reason
    eq (DiagnosticReplay.Seed 17UL) example.Replay
    eq ["missing goal", Verdict.No] (example.Conditions |> List.map (fun e -> e.Name, e.Verdict))
    let input = { example.Input with Actions = example.Actions |> List.map (fun step -> step.ActorId, step.Choice) }
    let replay = Scenario.run input |> ok
    eq (example.Conditions.Head.Events |> List.map snd) (replay.Events |> List.filter impossible.Related)

[<Test>]
let policyRejectionAndNodeCutoffAreReportedSeparately () =
    let rejection =
        { Scope = PolicyScope.Battle
          Policy = ActionPolicy.Fixed { SkillId = "missing"; BurstLevel = 0; Targets = [] } }
    let rejected = AnalysisDiagnostics.search { SearchSettings.Default with Policies = [rejection] }
                       { MaxDepth = 2; MaxNodes = None } [impossible] scenario |> ok
    eq 1 rejected.Statistics.PolicyRejectedPaths
    eq [DiagnosticReason.NoValidAction] (rejected.Counterexamples |> List.map _.Reason)
    let capped = AnalysisDiagnostics.search SearchSettings.Default { MaxDepth = 2; MaxNodes = Some 1 } [impossible] scenario |> ok
    eq true capped.Statistics.NodeLimitReached
    eq [DiagnosticReason.LimitReached "nodes"] (capped.Counterexamples |> List.map _.Reason)

let private realContent units source =
    let pack = System.IO.Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let read relative =
        let path = System.IO.Path.Combine(pack, relative)
        path, System.IO.File.ReadAllText path
    let statuses = System.IO.Directory.GetFiles(System.IO.Path.Combine(pack, "statuses"), "*.battle")
                   |> Array.toList |> List.map (fun p -> p, System.IO.File.ReadAllText p)
    Dsl.loadMany (("d17-fixture.battle", source) :: (List.map read units @ statuses)) |> ok

// D16 lineup in isolation: real Notia/Ame content, synthetic opponent and gauges.
// Keep this replay independent of the optional D16 library registrations.
let private notiaLineup (notiaGauge: int) =
    realContent ["units/notia.battle"; "units/mystic-sage-ame.battle"] $"""
    (unit d17-quiet-target (stats (speed 50) (max_hp 10000) (attack 100))
      (element earth) (skill wait (input_targets none)))
    (scenario (seed 44) (max_turns 3)
      (fighter ame mystic-sage-ame blue (speed 150) (gauge 100) (attack 50)
        (growth 3) (equipment (mystic-sage-ame-ee (enhancement 10))) (levels (time-of-enlightenment 5)))
      (fighter notia notia blue (speed 100) (gauge {notiaGauge}) (growth 5) (ap 160)
        (attack 120) (effectiveness 999) (critical_rate 0) (equipment notia-ee) (levels (nimble-dance 5)))
      (fighter foe d17-quiet-target red (gauge 99) (weakness_gauge 30) (resilience 0)))
    """

let private pick = function
    | "ame" -> { SkillId = "time-of-enlightenment"; BurstLevel = 0; Targets = [] }
    | "notia" -> { SkillId = "nimble-dance"; BurstLevel = 3; Targets = [] }
    | _ -> { SkillId = "wait"; BurstLevel = 0; Targets = [] }

let private notiaSettings =
    let policy = ActionPolicy.Dynamic (fun view -> ActionPolicy.Fixed(pick view.Turn.ActorId))
    { SearchSettings.Default with Policies = [{ Scope = PolicyScope.Battle; Policy = policy }] }

let private notiaLimits = { MaxDepth = 3; MaxNodes = None }
let private foe = EventPattern.SkillUsed("foe", None, Some Selected)
let private notia = EventPattern.SkillUsed("notia", Some "nimble-dance", Some Selected)
let private crystal = EventPattern.SkillUsed("notia", Some "swift-support", Some FollowUp)
let private repent = EventPattern.SkillUsed("ame", Some "repent", Some Reaction)
let private first pattern = { Pattern = pattern; Number = 1 }
let private notiaBeforeFoe =
    ConditionExpr.And
        [ ConditionExpr.Compare(MetricExpr.Count(crystal, EventRange.Before (first foe)), CountComparison.Exactly 1)
          ConditionExpr.Precedes(first notia, first crystal)
          ConditionExpr.Precedes(first crystal, first repent)
          ConditionExpr.Precedes(first repent, first foe) ]

[<Test>]
let notiaMandalaInverseFindsTheFirstPassingGaugeInTheDeclaredGrid () =
    let variable =
        { ActorId = "notia"; Field = InputField.InitialGauge
          Values = InputValues.Discrete [70m; 80m] }
    let request =
        { Variables = [variable]; MaxCombinations = None; Limits = notiaLimits; Window = None
          Constraints = []; Goal = None; Objective = { Metric = (fun _ -> 0m); Direction = OptimizationDirection.Minimize } }
    let assess = AnalysisAst.assessHistory EvaluationScope.Final (fun _ -> true) notiaBeforeFoe
    let result = InverseSearch.paths false notiaSettings.Policies assess request (notiaLineup 80) |> ok
    eq [80m] result.MinimumObserved.Value.Values
    eq true result.IsProvenMinimumOnGrid
    eq [{ Variable = variable; Passing = [80m]; Failing = [70m] }] result.Boundaries

[<TestCase(80, true)>]
[<TestCase(70, false)>]
let notiaMandalaDistinguishesFirstEnemyActionFromEqualTotalCounts gauge succeeds =
    let scenario = notiaLineup gauge
    let start = SearchStart.Simulation(Scenario.prepare scenario |> ok)
    let selection = EvaluationScope.Final
    let inWindow = fun _ -> true
    let report = AnalysisAst.findUsing notiaSettings true selection inWindow notiaBeforeFoe notiaLimits start |> ok
    eq (if succeeds then Verdict.Yes else Verdict.No) report.Exists
    eq 0 report.IndeterminatePaths
    let histories = ResizeArray<SearchHistory>()
    Search.visitWith notiaSettings histories.Add notiaLimits start |> ok |> ignore
    let history = Seq.exactlyOne histories
    let events = history.Checkpoints |> List.collect _.Events
    for event in [notia; crystal; repent; foe] do
        eq 1 (events |> List.filter (AnalysisAst.matchesEvent event) |> List.length)
    let cp = AnalysisAst.checkpointAfter (first notia) history |> Option.get
    let stateValue field = AnalysisAst.tryValue (MetricExpr.State field) cp
    let expect field expected = eq (Some(Rational.ofInt expected)) (stateValue field)
    expect (StateValue.Ap "notia") 0
    expect (StateValue.Gauge "notia") 45
    expect (StateValue.Cooldown("notia", "swift-support")) 3
    if succeeds then
        expect (StateValue.Ap "ame") 0
        expect (StateValue.Gauge "ame") 60
        expect (StateValue.Cooldown("ame", "time-of-enlightenment")) 2
        eq 2 cp.Depth
    else
        let patterns = [notia; crystal; repent; foe]
        let named = AnalysisDiagnostics.fromExpression "Notia chain before foe" false
                        (fun event -> patterns |> List.exists (fun p -> AnalysisAst.matchesEvent p event))
                        selection inWindow notiaBeforeFoe
        let diagnostic = AnalysisDiagnostics.search notiaSettings notiaLimits [named] scenario |> ok
        let counterexample = diagnostic.Counterexamples |> List.exactlyOne
        eq DiagnosticReason.ConditionFailed counterexample.Reason
        eq (DiagnosticReplay.Seed 44UL) counterexample.Replay
        let actions = counterexample.Actions |> List.map (fun step -> step.ActorId, step.Choice)
        let replay = Scenario.run { counterexample.Input with Actions = actions } |> ok
        eq ([foe; notia; crystal; repent] |> List.map (fun p -> replay.Events |> List.findIndex (AnalysisAst.matchesEvent p)))
           (counterexample.Conditions.Head.Events |> List.map fst)

[<Test>]
let notiaMissingFoeAnchorRemainsUnknownInNamedDiagnostics () =
    let scenario = { notiaLineup 80 with MaxTurns = 2 }
    let expression =
        ConditionExpr.Compare(MetricExpr.Count(crystal, EventRange.Before(first foe)), CountComparison.Exactly 1)
    let matches = AnalysisAst.matchesEvent crystal
    let everywhere = fun _ -> true
    let named = AnalysisDiagnostics.fromExpression "strict foe boundary" false matches EvaluationScope.Final everywhere expression
    let legacy =
        AnalysisAst.toConstraint EvaluationScope.Final everywhere expression
        |> AnalysisDiagnostics.fromConstraint "legacy Boolean boundary" false matches
    let example condition =
        let result = AnalysisDiagnostics.search notiaSettings notiaLimits [condition] scenario |> ok
        result.Counterexamples |> List.exactlyOne
    let result = example named
    eq DiagnosticReason.Indeterminate result.Reason
    eq Verdict.Unknown result.Conditions.Head.Verdict
    eq DiagnosticReason.ConditionFailed (example legacy).Reason

[<Test>]
let santaGiftIncrementSeparatesSeedSamplesFromExactMass () =
    let scenario =
        realContent ["units/santa-sweetheart-luna.battle"] """
        (unit d17-gift-target (stats (speed 1) (max_hp 20000)) (element earth) (skill wait))
        (scenario (seed 77) (max_turns 1)
          (fighter luna santa-sweetheart-luna blue (growth 5) (gauge 100) (ap 0) (speed 120)
            (max_hp 1000) (hp 400) (attack 100) (critical_rate 0%) (damage_increase 0%)
            (levels (santa-cannon 1)))
          (fighter foe d17-gift-target red)
          (act luna santa-cannon foe))
        """
    let choose (view: PolicyContext) =
        view.Choices |> Seq.tryFind (fun c -> c.SkillId = "santa-cannon" && c.BurstLevel = 0 && c.Targets = ["foe"])
    let boxes = "santa-luna-gift-boxes"
    let metric = AnalysisAst.toMetric (MetricExpr.State(StateValue.StatusStackSum("luna", boxes, Some "luna")))
    let goal : Constraint =
        { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun x -> metric x = 3m }
    let limits = { MaxDepth = 1; MaxNodes = None }
    let sample =
        { Seeds = SeedSet.Consecutive(0UL,16); MaxSeeds = None; Mode = SeedMode.Single choose
          Policies = []; Window = None; Limits = limits; Goal = goal; Constraints = []
          Objective = { Direction = OptimizationDirection.Maximize; Metric = metric }; Quantiles = [] }
    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single choose; Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []
          Metric = metric; RetainLeaves = true }
    let seed = SeedAnalysis.run sample scenario |> ok
    let analyzed = ExactAnalysis.run exact scenario |> ok
    let probability = analyzed.Summary.Value
    eq true seed.Complete
    // A deterministic replay of this finite seed set, not the modeled event probability.
    eq (Some { Numerator = 12; Denominator = 16 }) seed.SingleSuccess
    eq true probability.IsDeterminate
    // EnteredBattle grants two boxes; B0 Lv1 adds a third with a 60% chance.
    eq [(2m, Rational.ofDecimal 0.4m); (3m, Rational.ofDecimal 0.6m)] probability.Distribution
    eq (Rational.ofDecimal 0.6m, Rational.ofDecimal 0.4m) (probability.Success, probability.Failure)
    let gainedBox =
        EventPattern.StatusStacksChanged
            { ActorId = "luna"; StatusId = boxes; SourceId = Some "luna"; InstanceId = None
              Before = Some 2; After = Some 3 }
    let count field = MetricExpr.State field |> AnalysisAst.toMetric
    for leaf in analyzed.Leaves do
        let history = leaf.History.Value
        let checkpoint = Analysis.checkpoints history |> Seq.last
        eq 1m (count (StateValue.StatusCount("luna", boxes)) checkpoint)
        eq (metric checkpoint = 3m) (List.exists (AnalysisAst.matchesEvent gainedBox) checkpoint.Events)

[<Test>]
let statusAnalysisDistinguishesSourcesInstancesStacksAndMissingValues () =
    let source = """
    (status ink (category buff) (stacking independent) (duration permanent))
    (unit lead (stats (speed 120) (max_hp 100))
      (skill draw (input_targets none) (effect ink (each self (apply ink 5) (apply ink 7)))))
    (unit helper (stats (speed 100) (max_hp 100))
      (skill draw (input_targets allies 1) (effect ink (targets chosen (apply ink 11)))))
    (unit dummy (stats (speed 1) (max_hp 100)) (skill wait))
    (scenario (seed 3) (max_turns 2)
      (fighter a lead blue (gauge 100)) (fighter b helper blue (gauge 99)) (fighter e dummy red)
      (act a draw) (act b draw a))
    """
    let scenario = load source |> ok
    let plan = RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive
    let settings = { SearchSettings.Default with Policies = [plan] }
    let simulation = Scenario.prepare scenario |> ok |> SearchStart.Simulation
    let paths = ResizeArray<SearchHistory>()
    Search.visitWith settings paths.Add { MaxDepth = 2; MaxNodes = None } simulation |> ok |> ignore
    let checkpoint = Analysis.checkpoints (Seq.exactlyOne paths) |> Seq.last
    let read field = AnalysisAst.tryValue (MetricExpr.State field) checkpoint
    let value local selection = StateValue.StatusValue("a", local, selection) |> read
    let rational expected = Some(Rational.ofInt expected)
    eq (rational 3) (read (StateValue.StatusCount("a", "ink")))
    eq (rational 2) (read (StateValue.StatusCountFrom("a", "ink", "a")))
    eq (rational 3) (read (StateValue.StatusStackSum("a", "ink", None)))
    eq (rational 1) (read (StateValue.StatusStackSum("a", "ink", Some "b")))
    eq (rational 11) (value "ink" (StatusValueSelection.Source "b"))
    eq None (value "ink" StatusValueSelection.Only)
    eq None (value "ink" (StatusValueSelection.Source "a"))
    eq None (value "missing" StatusValueSelection.Only)
    eq (rational 0) (read (StateValue.StatusStackSum("a", "missing", None)))
    let instance = checkpoint.State.Units["a"].Statuses["ink"] |> List.find (fun status -> status.Value = Rational.ofInt 5)
    eq (rational 5) (value "ink" (StatusValueSelection.Instance instance.InstanceId))
