module BattleLab.Dsl.EquipmentEffectTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private fixture = """
(unit caster (stats (speed 120) (max_hp 100) (attack 10))
  (equipment_max_hp seal 20%)
  (passive (trigger innate entered_battle owner 1 (targets self (ap 1))))
  (passive (equipment seal) (trigger seal-entry entered_battle owner 1 (targets self (cp 2))))
  (passive (equipment seal (stars 6) (enhancement 10))
    (trigger seal-area attack_hit owner (per_action 1) (when (and (event_area) (event_action_kind selected))) (targets self (ap 4))))
  (passive (equipment seal (enhancement 10))
    (trigger seal-burst skill_used owner (per_action 1) (when (> event_burst_level 0)) (targets self (ap 2))))
  (passive (equipment badge) (trigger badge-entry entered_battle owner 1 (targets self (ap 3))))
  (passive (equipment badge) (trigger badge-crit attack_hit owner 1 (when (event_critical))
    (probability 50%) (targets self (cp 3))))
  (wg_bonus (equipment seal (stars 6) (enhancement 10))
    (if (and (not (action_area)) (not (action_kind assist))) 1 0))
  (wg_bonus (equipment badge (enhancement 2)) (if (action_kind selected) 2 0))
  (skill basic (slot 1) (input_targets enemies 1)
    (effect hit (targets chosen (damage 1)))
    (effect wg (targets (contacts action) (wg_damage 2)))
    (effect duplicate (targets (contacts action) (wg_damage 9))))
  (skill call (input_targets enemies 1)
    (effect more (targets self (follow_up basic chosen)))
    (effect help (targets other_allies (assist))))
  (skill area (input_targets none) (damage_policy area allow_revival)
    (effect hits (targets enemies (integer_damage 1000 normal (hit 500 2 reuse))))
    (effect wg (targets (contacts action) (wg_damage 2))) (burst 1 1 0))
  (skill critical (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 critical)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 8) (max_turns TURNS)
 (fighter a caster blue (gauge 100) GEAR STATS)
 HELPER
 (fighter x dummy red (weakness_gauge 20)) (fighter y dummy red (weakness_gauge 20)) ACT)
"""

let private input gear stats helper turns act =
    fixture.Replace("GEAR", gear).Replace("STATS", stats).Replace("HELPER", helper).Replace("TURNS", turns).Replace("ACT", act)
    |> load |> ok

let private ranked = "(equipment (seal (stars 6) (enhancement 10)))"
let private ranks enhancement stars = $"(equipment (seal (stars {stars}) (enhancement {enhancement})))"
let private ap id (state: BattleState) = state.Units[id].ActionPoints
let private wg id (state: BattleState) = state.Units[id].WeaknessGauge.Value.Current
let private cp (state: BattleState) = Map.tryFind "blue" state.TeamChainPoints |> Option.defaultValue 0

[<TestCase("", 1, 0, 100, 18)>]
[<TestCase("(equipment seal)", 1, 2, 120, 18)>]
[<TestCase("(equipment (seal (stars 5) (enhancement 10)))", 1, 2, 120, 18)>]
[<TestCase("(equipment (seal (stars 6) (enhancement 9)))", 1, 2, 120, 18)>]
[<TestCase("(equipment (seal (stars 6) (enhancement 10)) (badge (enhancement 2)))", 4, 2, 120, 15)>]
let equipmentRankAndIndependentGearModifyOnlyTheirOwnEffects gear expectedAp expectedCp hp expectedWg =
    let result = input gear "" "" "1" "(act a basic x)" |> Scenario.run |> ok
    eq (expectedAp, expectedCp, hp, expectedWg) (ap "a" result.State, cp result.State, result.State.Units["a"].MaxHp, wg "x" result.State)
    eq [20,expectedWg] (result.Events |> List.choose (function WeaknessGaugeChanged("x", before, after, _) -> Some(before, after) | _ -> None))

[<Test>]
let rankedGearRunsInAssembledInputWithoutReassemblingHp () =
    let manual = input ranked "" "" "1" "(act a basic x)" |> Scenario.run |> ok
    let assembled =
        "(stat_source assembled) (max_hp 120) (speed 120) (attack 10) (defense 0) (effectiveness 0) (resilience 0) " +
        "(critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
    let imported = input ranked assembled "" "1" "(act a basic x)" |> Scenario.run |> ok
    eq manual.State imported.State
    eq manual.Events imported.Events

[<Test>]
let rankedBurstAndAreaRewardsUseCauseAndSettleOnceAcrossTheClipTargets () =
    let scenario = input ranked "" "" "1" "(act a area (burst 1))"
    let result = Scenario.run scenario |> ok
    eq (6,2,18,18) (ap "a" result.State, cp result.State, wg "x" result.State, wg "y" result.State)
    eq [(0,1); (1,0); (0,2); (2,6)] (result.Events |> List.choose (function ActionPointsChanged("a",before,after) -> Some(before,after) | _ -> None))
    let low = input (ranks 9 6) "" "" "1" "(act a area (burst 1))" |> Scenario.run |> ok
    eq (0,18,18) (ap "a" low.State, wg "x" low.State, wg "y" low.State)

[<Test>]
let weaknessBonusAppliesToFollowUpsButExcludesAssists () =
    let helper = $"(fighter h caster blue {ranked})"
    let scenario = input ranked "" helper "1" "(act a call x)"
    let result = Scenario.run scenario |> ok
    let trace = result.Events |> List.choose (function SkillUsed trace -> Some(trace.Id, trace.Action.Kind) | _ -> None) |> Map.ofList
    let changes = result.Events |> List.choose (function
        | WeaknessGaugeChanged("x", before, after, Some action) -> Some(trace[action], before - after)
        | _ -> None)
    eq [(FollowUp,3); (Assist,2)] changes

[<Test>]
let rankGatesAndEquipmentSweepLeaveExactProbabilityWithTheExistingTrigger () =
    let scenario = input "(equipment badge)" "" "" "1" "(act a critical x)"
    let limits = { MaxDepth = 1; MaxNodes = None }
    let fixedChoice = { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed { SkillId = "critical"; BurstLevel = 0; Targets = ["x"] } }
    let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun view -> ap "a" view.State = 4 }
    let metric (view: EvaluationContext) = decimal (cp view.State)
    let settings = { SearchSettings.Default with Policies = [fixedChoice] }
    let request =
        { Settings = settings; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = metric; RetainLeaves = false }
    let exact = ExactAnalysis.run request scenario |> ok
    let half = Rational.ofDecimal 0.5m
    eq [(0m,half); (3m,half)] exact.Summary.Value.Distribution
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.Equipment "badge"; Values = InputValues.Discrete [0m;1m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal
          Objective = { Metric = metric; Direction = OptimizationDirection.Maximize } }
    let rows = (Sweep.runWith [fixedChoice] sweep scenario |> ok).Combinations
    eq [Verdict.No; Verdict.Yes] (rows |> List.map (fun row -> (row.Evaluation |> ok).Exists))
