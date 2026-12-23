module BattleLab.Dsl.ExactTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private example name =
    File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "../../examples/analysis", name)) |> load |> ok

let private fraction numerator denominator = Rational.tryCreate (bigint (numerator: int)) (bigint (denominator: int)) |> Option.get
let private ap id (view: EvaluationContext) = decimal view.State.Units[id].ActionPoints
let private first = ExactMode.Single(fun view -> Seq.tryHead view.Choices)
let private firstSeed = SeedMode.Single(fun view -> Seq.tryHead view.Choices)
let private goal predicate = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = predicate }
let private options depth =
    { Settings = SearchSettings.Default; Mode = first; Limits = { MaxDepth = depth; MaxNodes = None }
      Budget = { MaxAttempts = None; MaxSplits = None }; Metric = ap "a"; Goal = goal (fun view -> ap "a" view > 0m)
      Constraints = []; RetainLeaves = true }

let private events (leaf: ExactLeaf) = leaf.History.Value.Checkpoints |> List.collect _.Events
let private answers leaf = leaf.Route |> List.choose (function ExactStep.Random(choice, _) -> Some choice | _ -> None)
let private total = Rational.ofInt 1
let private zero = Rational.ofInt 0

let private gaugeFixture policy speed gauge reversed =
    let left, right = $"(fighter a probe blue (speed 230) (gauge {gauge}))", $"(fighter b probe red (speed {speed}))"
    let fighters = if reversed then right + left else left + right
    $"""
(unit probe (stats (speed 1) (max_hp 100))
 (skill wait (input_targets none)))
(scenario (seed 42) (max_turns 1) {policy} {fighters})
""" |> load |> ok

[<TestCase(231, 15)>]
[<TestCase(242, 1)>]
[<TestCase(243, 0)>]
let initialGaugeGridPreservesWeightAndSpeedOrdering speed expected =
    let aStarts (view: EvaluationContext) =
        view.Events |> List.exists (function TurnStarted turn -> turn.ActorId = "a" | _ -> false)
    let request = { options 1 with Goal = goal aStarts }
    for reversed in [false; true] do
        let scenario = gaugeFixture "(initial_gauge_random on)" speed 0 reversed
        let report = ExactAnalysis.run request scenario |> ok
        eq 36 report.Leaves.Length
        eq (fraction expected 36) report.Summary.Value.Success
        eq total report.Summary.Value.Total
        eq zero report.Summary.Value.Unexplored
        let pairs =
            report.Leaves |> List.map (fun leaf ->
                eq (fraction 1 36) leaf.Weight
                events leaf |> List.choose (function InitialGaugeRolled(id, points, _) -> Some(id, points) | _ -> None))
        eq (set [ for a in 0..5 do for b in 0..5 -> ["a", a; "b", b] ]) (set pairs)
        let truncated = ExactAnalysis.run { request with Budget = { request.Budget with MaxSplits = Some 2 } } scenario |> ok
        eq (fraction 5 6) truncated.Summary.Value.Unexplored
        eq total truncated.Summary.Value.Total

[<Test>]
let initialGaugeSeedAndOffAreReproducible () =
    let firstActor scenario =
        match Scenario.prepare scenario |> ok |> Scenario.advance |> ok with
        | InputRequired decision -> decision.Action.Turn.ActorId
        | step -> failwithf "Expected input, got %A" step
    let implicitOff = gaugeFixture "" 231 0 false
    let explicitOff = gaugeFixture "(initial_gauge_random off)" 231 0 false
    eq "b" (firstActor implicitOff)
    eq "b" (firstActor explicitOff)
    eq "a" (firstActor (gaugeFixture "(initial_gauge_random off)" 231 1 false))
    eq (Scenario.prepare implicitOff |> ok).InitialEvents (Scenario.prepare explicitOff |> ok).InitialEvents
    let on = gaugeFixture "(initial_gauge_random on)" 231 0 false
    let prepared = Scenario.prepare on |> ok
    eq prepared.InitialEvents (Scenario.prepare on |> ok).InitialEvents
    eq (firstActor on) (firstActor (gaugeFixture "(initial_gauge_random on)" 231 0 true))
    eq 2 (prepared.InitialEvents |> List.filter (function InitialGaugeRolled _ -> true | _ -> false) |> List.length)

[<Test>]
let initialGaugePrecedesEntryEffectsAndUsesTheSeedStream () =
    let source = """
(unit entrant (stats (speed 230) (max_hp 100))
 (passive (trigger entry entered_battle owner 1
   (sequence (targets self (gauge 10)) (chance 50% (targets self (ap 7)) (targets self (ap 0))))))
 (skill wait (input_targets none)))
(unit neutral (stats (speed 231) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 42) (max_turns 1) (initial_gauge_random on)
 (fighter a entrant blue (gauge 2)) (fighter b neutral red))
"""
    let scenario = source |> load |> ok
    let a, random = BattleRandom.initialize 42UL |> BattleRandom.nextBelow 6I |> ok
    let b, random = random |> BattleRandom.nextBelow 6I |> ok
    let roll, random = random |> BattleRandom.roll (fraction 1 2) |> ok
    let battle = Scenario.prepare scenario |> ok
    match battle.InitialEvents with
    | InitialGaugeRolled("a", pa, ga) :: InitialGaugeRolled("b", pb, gb) :: EnteredBattle "a" :: _ ->
        eq (int a, int b) (pa, pb)
        eq (Rational.ofInt (2 + pa), Rational.ofInt pb) (ga, gb)
    | events -> failwithf "Unexpected entry order %A" events
    eq (Rational.ofInt (12 + int a)) battle.State.Units["a"].Gauge
    eq (if roll.Succeeded then 7 else 0) battle.State.Units["a"].ActionPoints
    eq random.DrawCount battle.State.Random.DrawCount
    let exact = ExactAnalysis.run (options 1) scenario |> ok
    eq (fraction 1 2) exact.Summary.Value.Success
    eq total exact.Summary.Value.Total
    eq 72 exact.Leaves.Length

[<Test>]
let criticalContactReplaysOneExactOutcomeAcrossBothListeners () =
    let source = criticalContactFixture.Replace("RATE","50%").Replace("OPTIONS","roll_critical").Replace("SEED","0")
    let result = ExactAnalysis.run (options 1) (load source |> ok) |> ok
    eq 1L result.Splits
    eq [0m, fraction 1 2; 18m, fraction 1 2] result.Summary.Value.Distribution
    for leaf in result.Leaves do
        eq 0I leaf.History.Value.Path.FinalState.Random.DrawCount
        eq 1 (answers leaf).Length

[<Test>]
let mixedDamageCoverageDistinguishesAnExactKnownZeroFromUnknownHpLoss () =
    let source = """
(unit actor (stats (speed 100) (max_hp 100) (critical_rate 50%))
 (skill hit (input_targets enemies 1)
  (effect fixed (targets chosen (damage 7)))
  (effect contact (targets chosen (attack_contact roll_critical))))
 (skill zero (input_targets enemies 1) (effect fixed (targets chosen (damage 0)))))
(unit dummy (stats (speed 10) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a actor blue (gauge 100)) (fighter b dummy red))
"""
    let scenario = source |> load |> ok
    let request = { options 1 with Mode = ExactMode.AllChoices; Metric = fun view -> decimal view.DamageCoverage.ModeledHpLost }
    let exact = ExactAnalysis.run request scenario |> ok
    let seeded = scenario |> Scenario.prepare |> ok |> Search.run request.Limits |> ok
    let expectations = ["hit", (1, 7L, None); "zero", (0, 0L, Some 0L)]
    let check (path: SearchPath) =
        let skill = path.Actions.Head.Choice.SkillId
        let coverage = path.DamageCoverage
        eq ((Map.ofList expectations)[skill]) (coverage.UnquantifiedContacts, coverage.ModeledHpLost, coverage.TotalHpLost)
        eq 1 coverage.ResolvedRequests
    eq 2 seeded.CompletedPaths
    eq 1 seeded.PathsWithUnquantifiedDamage
    eq 3 exact.Leaves.Length
    seeded.Paths |> List.iter check
    exact.Leaves |> List.iter (fun leaf -> check leaf.History.Value.Path)
    let single = { request with Mode = first; RetainLeaves = false }
    let summarized = ExactAnalysis.run single scenario |> ok
    eq [] summarized.Leaves
    eq total summarized.Summary.Value.UnquantifiedDamageMass

[<Test>]
let coinHasExactMomentsAndNoRawDraws () =
    let result = ExactAnalysis.run (options 1) (example "seed-coin.battle") |> ok
    let summary = result.Summary.Value
    eq (fraction 1 2) summary.Success
    eq (fraction 1 2) summary.Failure
    eq total summary.Total
    eq (Some(fraction 1 2)) summary.ExpectedValue
    eq (Some(fraction 1 4)) summary.Variance
    eq [0m, fraction 1 2; 1m, fraction 1 2] summary.Distribution
    eq 1L result.Splits
    for leaf in result.Leaves do
        eq 0I leaf.History.Value.Path.FinalState.Random.DrawCount
        eq false (events leaf |> List.exists (function RandomDecision _ -> true | _ -> false))
        eq true (events leaf |> List.exists (function ProbabilityDecision { Outcome = ChanceDecided(_, roll) } -> roll.Sample.IsNone | _ -> false))

[<Test>]
let activationFailureOmitsTheResistanceRoll () =
    let request = { options 1 with Goal = goal (fun view -> ap "b" view = 0m); Metric = ap "b" }
    let report = ExactAnalysis.run request (example "exact-resistance.battle") |> ok
    eq (fraction 3 5) report.Summary.Value.Success
    eq (fraction 2 5) report.Summary.Value.Failure
    eq total report.Summary.Value.Total
    let outcomes =
        report.Leaves |> List.map (fun leaf ->
            let check = events leaf |> List.pick (function EffectApplicationChecked trace -> Some trace.Result | _ -> None)
            check, (leaf.Weight, (answers leaf).Length)) |> Map.ofList
    eq (fraction 3 5, 2) outcomes[PassedApplication]
    eq (fraction 1 5, 2) outcomes[ResistedApplication]
    eq (fraction 1 5, 1) outcomes[ActivationFailed]

[<Test>]
let randomTargetsAreOrderedAndWithoutReplacement () =
    let source = """
(unit a (stats (speed 100) (max_hp 100))
 (skill select (input_targets none) (effect picks (targets (random enemies 2) (ap 1)))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red) (fighter c b red) (fighter d b red))
"""
    let report = ExactAnalysis.run (options 1) (load source |> ok) |> ok
    let order leaf =
        answers leaf |> List.choose (fun answer -> match answer.Outcome with ProbabilityOutcome.Target id -> Some id | _ -> None)
    eq [["b";"c"];["b";"d"];["c";"b"];["c";"d"];["d";"b"];["d";"c"]] (report.Leaves |> List.map order)
    eq true (report.Leaves |> List.forall (fun leaf -> leaf.Weight = fraction 1 6))
    eq total report.Summary.Value.Total
    let all = ExactAnalysis.run (options 1) (load (source.Replace("random enemies 2", "random enemies 3")) |> ok) |> ok
    eq 0L all.Splits
    eq 1 all.Leaves.Length

[<Test>]
let randomBuffTransfersSplitOnlyBetweenEligibleBuffs () =
    let result = ExactAnalysis.run (options 1) (load randomBuffTransferFixture |> ok) |> ok
    let transferred = events >> List.choose (function StatusRemoved(_, id, _, Transferred) -> Some id | _ -> None)
    eq [(["first"; "second"], fraction 1 2); (["second"; "first"], fraction 1 2)]
        (result.Leaves |> List.map (fun row -> transferred row, row.Weight) |> List.sortBy fst)
    eq total result.Summary.Value.Total
    eq 1L result.Splits

[<Test>]
let adaptiveChoiceUsesOnlyAlreadySettledOutcomes () =
    let source = """
(unit a (stats (speed 100) (max_hp 100))
 (skill coin (input_targets none) (cooldown 3)
   (effect roll (each self (chance 50% (ap 1) (ap 0)) (extra_turn))))
 (skill cash (input_targets none)
   (burst 1 1 0 (effect payout (targets self (ap 10))))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 2)
 (fighter a a blue (gauge 100)) (fighter b b red))
"""
    let choose (view: PolicyContext) =
        let choice =
            if view.Depth = 0 then { SkillId = "coin"; BurstLevel = 0; Targets = [] }
            else { SkillId = "cash"; BurstLevel = view.State.Units["a"].ActionPoints; Targets = [] }
        Some choice
    let report = ExactAnalysis.run { options 2 with Mode = ExactMode.Single choose } (load source |> ok) |> ok
    eq [0m, fraction 1 2; 10m, fraction 1 2] report.Summary.Value.Distribution
    for leaf in report.Leaves do
        match leaf.Route with
        | [ExactStep.Action first; ExactStep.Random(outcome, chance); ExactStep.Action last] ->
            eq "coin" first.Choice.SkillId
            eq "cash" last.Choice.SkillId
            eq (fraction 1 2) chance
            eq (if outcome.Outcome = ProbabilityOutcome.Pass true then 1 else 0) last.Choice.BurstLevel
        | other -> failwithf "Unexpected route %A" other

[<Test>]
let criticalHitCanTriggerAnAutomaticEffectWithResistance () =
    let source = """
(unit a (stats (speed 100) (max_hp 100) (attack 20) (critical_rate 50%))
 (skill strike (input_targets enemies 1)
   (effect hit (targets chosen (scaled_damage (stat actor attack) 1))))
 (passive (trigger after-hit attack_hit owner unlimited (when (event_critical)) (probability 50%)
   (each (role event_target) (attempt ap_reduction skip (bonus (/ 2 3)) check (ap -1))))))
(unit b (stats (speed 1) (max_hp 1000) (resilience 34)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red (ap 1)))
"""
    let request = { options 1 with Metric = ap "b"; Goal = goal (fun view -> ap "b" view = 0m) }
    let report = ExactAnalysis.run request (load source |> ok) |> ok
    eq (fraction 3 16) report.Summary.Value.Success
    eq [fraction 3 16; fraction 1 16; fraction 1 4; fraction 1 2] (report.Leaves |> List.map _.Weight)
    let applied = events report.Leaves.Head
    let index predicate = applied |> List.findIndex predicate
    eq true (index (function AttackHit _ -> true | _ -> false) < index (function EffectActivated _ -> true | _ -> false))
    eq true (index (function EffectActivated _ -> true | _ -> false) < index (function EffectApplicationChecked _ -> true | _ -> false))

[<Test>]
let probabilisticTriggersAtEntryStartAndSettlementAreAllBranched () =
    let source = """
(unit a (stats (speed 100) (max_hp 100))
 (skill wait (input_targets none))
 (passive (trigger entry entered_battle owner 1 (probability 50%) (targets self (ap 1))))
 (passive (trigger start turn_started owner 1 (probability 50%) (targets self (ap 2))))
 (passive (trigger finish turn_ended owner 1 (probability 50%) (targets self (ap 4)))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red))
"""
    let scenario = load source |> ok
    let report = ExactAnalysis.run (options 1) scenario |> ok
    eq 8 report.Leaves.Length
    eq [0..7] (report.Summary.Value.Distribution |> List.map (fst >> int))
    eq true (report.Leaves |> List.forall (fun leaf -> leaf.Weight = fraction 1 8))
    let atStart = { ThroughTime = None; StopAt = [WindowBoundary.Event(function TurnStarted _ -> true | _ -> false)] }
    let capped = ExactAnalysis.run { options 1 with Settings = { SearchSettings.Default with Window = Some atStart }; Budget = { MaxAttempts = None; MaxSplits = Some 1 } } scenario |> ok
    eq true capped.Summary.Value.IsComplete
    eq 1L capped.Splits
    eq true (capped.Leaves |> List.forall (fun leaf -> leaf.History.Value.Path.ChoicesConsumed = 0))

[<Test>]
let incompleteMassAndPolicyRejectionAreNeverRenormalized () =
    let scenario = example "seed-coin.battle"
    let request = options 1
    let limited = ExactAnalysis.run { request with Budget = { MaxAttempts = Some 5; MaxSplits = None } } scenario |> ok
    let summary = limited.Summary.Value
    eq total summary.Total
    eq (fraction 1 2) summary.SuccessLowerBound
    eq total summary.SuccessUpperBound
    eq (fraction 1 2) summary.Unexplored
    eq None summary.ConditionalSuccess
    eq None summary.ExpectedValue
    let noSplits = ExactAnalysis.run { request with Budget = { MaxAttempts = None; MaxSplits = Some 0 } } scenario |> ok
    eq total noSplits.Summary.Value.Unexplored
    eq true noSplits.SplitLimitReached
    let none = ExactAnalysis.run { request with Mode = ExactMode.Single(fun _ -> None) } scenario |> ok
    eq total none.Summary.Value.PolicyRejected
    eq zero none.Summary.Value.Success
    let excluded = ExactAnalysis.run { request with Constraints = [goal (fun _ -> false)] } scenario |> ok
    eq total excluded.Summary.Value.ConstraintExcluded
    eq None excluded.Summary.Value.ExpectedValue
    let error = ExactAnalysis.run request { scenario with MaxTurns = -1 } |> ok
    eq total error.Summary.Value.Error

[<Test>]
let strategicChoicesDoNotGetProbabilities () =
    let source = """
(unit a (stats (speed 100) (max_hp 100))
 (skill one (input_targets none)) (skill two (input_targets none)))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red))
"""
    let report = ExactAnalysis.run { options 1 with Mode = ExactMode.AllChoices } (load source |> ok) |> ok
    eq None report.Summary
    eq [total; total] (report.Leaves |> List.map _.Weight)
    eq [["one"]; ["two"]] (report.Leaves |> List.map (fun leaf -> leaf.History.Value.Path.Actions |> List.map (fun step -> step.Choice.SkillId)))

[<Test>]
let sampledCoinConvergesAroundExactMeanAndSeededTraceIsStable () =
    let scenario = example "seed-coin.battle"
    let request = options 1
    let exact = ExactAnalysis.run request scenario |> ok
    let seeded =
        { Seeds = SeedSet.Generated(42UL, 256); MaxSeeds = None; Mode = firstSeed; Policies = []; Window = None
          Limits = request.Limits; Goal = request.Goal; Constraints = []
          Objective = { Metric = request.Metric; Direction = OptimizationDirection.Maximize }; Quantiles = [] }
    let sampled = SeedAnalysis.run seeded scenario |> ok
    let mean = exact.Summary.Value.ExpectedValue.Value
    eq true (abs (sampled.Maxima.Mean.Value - float mean.Numerator / float mean.Denominator) < 0.1)
    let input = { scenario with Actions = ["a", { SkillId = "toss"; BurstLevel = 0; Targets = [] }] }
    let left = Scenario.run input |> ok
    ExactAnalysis.run request input |> ok |> ignore
    let right = Scenario.run input |> ok
    eq left right
    eq 1I right.State.Random.DrawCount
    eq true (right.Events |> List.exists (function RandomDecision { Outcome = ChanceDecided(_, roll) } -> roll.Sample.IsSome | _ -> false))

[<Test>]
let inputSweepKeepsCandidateProbabilityAndUntestedValues () =
    let source = """
(unit a (stats (speed 100) (max_hp 100))
 (skill cast (input_targets none)
   (effect roll (each self (chance (stat actor critical_rate) (ap 1) (ap 0))))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red))
"""
    let variables = [{ ActorId = "a"; Field = InputField.Stat CriticalRateStat
                       Values = InputValues.Discrete [0m; 0.5m; 1m] }]
    let scenario = load source |> ok
    let sweep = ExactAnalysis.sweep variables (Some 2) (options 1) scenario |> ok
    let summaries = sweep.Combinations |> List.map (fun (_, report) -> (report |> ok).Summary.Value.Success)
    eq [zero; fraction 1 2] summaries
    eq [[1m]] (sweep.Untested |> Seq.toList)
    let complete = ExactAnalysis.sweep variables None (options 1) scenario |> ok
    let full = complete.Combinations |> List.map (fun (_, report) -> report |> ok)
    eq [0L; 1L; 0L] (full |> List.map _.Splits)
    eq total full[2].Summary.Value.Success

[<Test>]
let errorMassDoesNotDiscardTheOtherBranches () =
    let source = """
(unit a (stats (speed 100) (max_hp 100) (attack 2))
 (skill cast (input_targets none)
   (effect roll (each self
     (chance 50% (ap 1) (chance (stat actor attack) (ap 1) (ap 0)))))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red))
"""
    let report = ExactAnalysis.run (options 1) (load source |> ok) |> ok
    let summary = report.Summary.Value
    eq (fraction 1 2) summary.Success
    eq (fraction 1 2) summary.Error
    eq zero summary.Unexplored
    eq total summary.Total
    eq total summary.SuccessUpperBound
