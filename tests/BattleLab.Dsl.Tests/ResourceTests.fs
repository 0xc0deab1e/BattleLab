module BattleLab.Dsl.ResourceTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private resourceChanges events =
    events |> List.choose (function
        | ActionPointsChanged(id, before, after) -> Some("ap", id, before, after)
        | ChainPointsChanged(team, before, after) -> Some("cp", team, before, after)
        | _ -> None)

let private ap id (state: BattleState) = state.Units[id].ActionPoints
let private cp team (state: BattleState) = Map.tryFind team state.TeamChainPoints |> Option.defaultValue 0

// Synthetic values isolate the resource contract from any OUTERPLANE policy.
let private boundedPools = """
(unit actor (stats (speed 100) (max_hp 100))
  (skill gain (input_targets none) (effect points (each self (ap 2147483647) (cp 2147483647) (ap 1) (cp 1))))
  (skill spend (input_targets none) (effect points (each self (ap -20) (cp -20)))))
(unit ally (stats (speed 50) (max_hp 100))
  (skill gain (input_targets none) (effect points (each self (ap 3) (cp 2)))))
(unit enemy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 3)
  (team_cp blue 3 8) (team_cp red 4)
  (fighter a actor blue (gauge 101) (ap 2) (max_ap 5))
  (fighter h ally blue (gauge 100) (ap 1)) (fighter b enemy red (ap 4))
  (act a gain) (act h gain) (act a spend))
"""

[<Test>]
let boundedResourcesAreIndependentAndOnlyEmitActualChanges () =
    let scenario = load boundedPools |> ok
    let initial = Scenario.prepare scenario |> ok
    eq (2, 1, 4, 3, 4) (ap "a" initial.State, ap "h" initial.State, ap "b" initial.State, cp "blue" initial.State, cp "red" initial.State)
    eq [] (resourceChanges initial.InitialEvents)
    let result = Scenario.run scenario |> ok
    eq [("ap", "a", 2, 5); ("cp", "blue", 3, 8); ("ap", "h", 1, 4); ("ap", "a", 5, 0); ("cp", "blue", 8, 0)]
       (resourceChanges result.Events)
    eq (0, 4, 4, 0, 4) (ap "a" result.State, ap "h" result.State, ap "b" result.State, cp "blue" result.State, cp "red" result.State)
    eq false (Map.containsKey "blue" result.State.TeamChainPoints)

[<TestCase("(ap 2)", "(ap 6)")>]
[<TestCase("(max_ap 5)", "(max_ap -1)")>]
[<TestCase("(team_cp blue 3 8)", "(team_cp blue 9 8)")>]
[<TestCase("(team_cp blue 3 8)", "(team_cp unknown 3 8)")>]
[<TestCase("(team_cp blue 3 8)", "(team_cp blue 3 8) (team_cp blue 0)")>]
let invalidInitialResourcesAreRejected (before: string) (after: string) =
    eq true (boundedPools.Replace(before, after) |> load |> Result.isError)

let private orderedSpending = """
(unit actor (stats (speed 100) (max_hp 100))
  (passive (trigger opening turn_acquired owner unlimited
    (when (event_turn_source normal)) (each self (ap 3) (cp 2))))
  (passive (trigger reward skill_used owner (per_action 1)
    (when (event_action_kind selected)) (each self (ap 2) (cp 3))))
  (skill chain (input_targets none) (chain_cost 5)
    (effect refund (each self (ap 1) (cp 1)))
    (burst 1 4 0)))
(unit enemy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1) (team_cp blue 3 8) (fighter a actor blue (gauge 100) (ap 2) (max_ap 6))
  (fighter b enemy red) (act a chain (burst 1)))
"""

[<Test>]
let acquiredResourcesUnlockChoiceAndBothCostsPrecedeSkillRefunds () =
    let scenario = load orderedSpending |> ok
    let result = Scenario.run scenario |> ok
    let ordering = result.Events |> List.choose (function
        | TurnAcquired _ -> Some("turn_acquired", "a", 0, 0)
        | SkillUsed trace -> Some("skill_used", trace.Action.ActorId, trace.Action.Choice.BurstLevel, 0)
        | event -> resourceChanges [event] |> List.tryHead)
    eq [ ("turn_acquired", "a", 0, 0); ("ap", "a", 2, 5); ("cp", "blue", 3, 5)
         ("ap", "a", 5, 1); ("skill_used", "a", 1, 0); ("cp", "blue", 5, 0)
         ("ap", "a", 1, 2); ("cp", "blue", 0, 1); ("ap", "a", 2, 4); ("cp", "blue", 1, 4) ] ordering
    eq (4, 4) (ap "a" result.State, cp "blue" result.State)

[<Test>]
let normalAndExtraTurnRulesAreExplicitAndSeparateFromSkillUse () =
    let source = """
(unit actor (stats (speed 100) (max_hp 100))
  (passive (trigger not-a-turn entered_battle owner unlimited
    (when (event_turn_source normal)) (targets self (ap 100))))
  (passive (trigger normal turn_acquired owner unlimited
    (when (event_turn_source normal)) (targets self (ap 2))))
  (passive (trigger extra turn_acquired owner unlimited
    (when (event_turn_source extra)) (targets self (ap 5))))
  (passive (trigger skill skill_used owner unlimited
    (when (and (event_turn_source extra) (event_action_kind selected))) (targets self (cp 7))))
  (skill repeat (input_targets none) (effect extra (targets self (extra_turn))))
  (skill wait (input_targets none)))
(unit enemy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2) (fighter a actor blue (gauge 100)) (fighter b enemy red)
  (act a repeat) (act a wait))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq [Normal; Extra] (result.Events |> List.choose (function TurnAcquired turn -> Some turn.Source | _ -> None))
    eq [("ap", "a", 0, 2); ("ap", "a", 2, 7); ("cp", "blue", 0, 7)] (resourceChanges result.Events)

[<Test>]
let automaticSkillKindsCanHaveDifferentRewards () =
    let source = """
(unit lead (stats (speed 100) (max_hp 100))
  (passive (trigger follow skill_used owner unlimited (when (event_action_kind follow_up)) (targets self (ap 2))))
  (skill attack (input_targets enemies 1)
    (effect hit (targets chosen (attack_contact)))
    (effect combo (sequence (targets self (follow_up extra chosen))
                           (targets other_allies (assist)) (targets other_allies (chain_member join)))))
  (skill extra (selectable false) (input_targets enemies 1)))
(unit helper (stats (speed 60) (max_hp 100))
  (passive (trigger assist skill_used owner unlimited (when (event_action_kind assist)) (targets self (ap 3))))
  (passive (trigger chain skill_used owner unlimited (when (event_action_kind chain_member)) (targets self (cp 4))))
  (skill basic (slot 1) (input_targets enemies 1))
  (skill join (selectable false) (chain_cost 20) (input_targets enemies 1)))
(unit enemy (stats (speed 1) (max_hp 100))
  (passive (trigger counter attack_contact enemy unlimited (target owner) (counter_basic)))
  (passive (trigger revenge attack_contact enemy unlimited (target owner) (kind revenge) (use_skill answer keep)))
  (passive (trigger swift attack_contact enemy unlimited (target owner) (kind swift_response) (use_skill answer keep)))
  (passive (trigger give-counter skill_used owner unlimited (when (event_action_kind counter)) (targets self (ap 5))))
  (passive (trigger give-revenge skill_used owner unlimited (when (event_action_kind revenge)) (targets self (ap 7))))
  (passive (trigger give-swift skill_used owner unlimited (when (event_action_kind swift_response)) (targets self (cp 11))))
  (skill basic (slot 1) (input_targets enemies 1))
  (skill answer (selectable false) (input_targets none)))
(scenario (seed 7) (max_turns 1) (fighter a lead blue (gauge 100)) (fighter h helper blue)
  (fighter b enemy red) (act a attack b))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let skills = result.Events |> List.choose (function SkillUsed trace -> Some(trace.Action.ActorId, trace.Action.Kind) | _ -> None)
    eq (set ["a", Selected; "a", FollowUp; "h", Assist; "h", ChainMember; "b", Counter; "b", Revenge; "b", SwiftResponse]) (set skills)
    eq 7 skills.Length
    eq (2, 3, 12, 4, 11) (ap "a" result.State, ap "h" result.State, ap "b" result.State, cp "blue" result.State, cp "red" result.State)

let private hitRewards = """
(unit caster (battle_type attacker) (element fire) (stats (speed 100) (max_hp 100) (attack 10))
  (passive (equipment rules) (trigger attack attack_hit owner LIMIT
    (when (and (battle_type event_target defender) (element_is event_target earth))) (targets self (ap 1))))
  (passive (equipment rules) (trigger composition skill_used owner (per_action 1)
    (targets self (cp (target_count (where other_allies (same_element actor target)))))))
  (passive (equipment rules) (trigger per-hit attack_hit owner unlimited
    (when (battle_type event_target healer)) (targets self (cp event_clip_hits))))
  (skill area (input_targets none)
    (effect hits (sequence
      (targets enemies (integer_damage 1000 normal (hit 500 2 reuse) (hit 500 1 missed) (hit 0 2 normal)))
      (targets enemies (integer_damage 1000 normal (hit 500 2 reuse)))))))
(unit bystander (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(unit tank (battle_type defender) (element earth) (stats (speed 10) (max_hp 100))
  (passive (equipment rules) (trigger received attack_hit enemy (per_action 1) (target owner) (targets self (ap 3))))
  (skill wait (input_targets none)))
(unit healer (battle_type healer) (element earth) (stats (speed 10) (max_hp 100))
  (passive (equipment rules) (trigger watched attack_contact enemy (per_action_target 1) (target other_ally)
    (targets self (ap 4))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1) (fighter a caster blue (gauge 100) ENABLE)
  (fighter fire bystander blue (element fire)) (fighter fire2 bystander blue (element fire))
  (fighter dark bystander blue (element dark))
  (fighter t tank red ENABLE) (fighter u tank red ENABLE) (fighter other tank red (element water) ENABLE)
  (fighter h healer red ENABLE) (act a area))
"""

[<TestCase("unlimited", 4)>]
[<TestCase("(per_action 1)", 1)>]
[<TestCase("(per_action_target 1)", 2)>]
let hitRewardsCanCountEachHitOncePerActionOrOncePerTarget limit expected =
    let run enabled = hitRewards.Replace("LIMIT", limit).Replace("ENABLE", enabled) |> load |> ok |> Scenario.run |> ok
    let result = run "(equipment rules)"
    eq 8 (result.Events |> List.sumBy (function AttackHit _ -> 1 | _ -> 0))
    eq (expected, 3, 3, 3, 12, 6) (ap "a" result.State, ap "t" result.State, ap "u" result.State, ap "other" result.State, ap "h" result.State, cp "blue" result.State)
    let disabled = run ""
    eq [] (resourceChanges disabled.Events)
    eq (0, 0) (ap "a" disabled.State, cp "blue" disabled.State)

[<Test>]
let analysisEntryPointsUseTheSameResourceStateAndEvents () =
    let scenario = load orderedSpending |> ok
    let limits = { MaxDepth = 1; MaxNodes = None }
    let selected (step: SearchAction) = step.Choice.BurstLevel = 1
    let choice = { SkillId = "chain"; BurstLevel = 1; Targets = [] }
    let policy = { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed choice }
    let settings = { SearchSettings.Default with Policies = [policy] }
    let metric (context: EvaluationContext) = decimal (ap "a" context.State + cp "blue" context.State)
    let objective = { Metric = metric; Direction = OptimizationDirection.Maximize }
    let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun context -> metric context = 8m }
    let initial = Scenario.prepare scenario |> ok
    let direct = Scenario.run scenario |> ok
    let histories = ResizeArray<SearchHistory>()
    Search.visitWith settings histories.Add limits (SearchStart.Simulation initial) |> ok |> ignore
    let history = Seq.exactlyOne histories
    eq true (List.exactlyOne history.Path.Actions |> selected)
    eq (4, 4) (ap "a" history.Path.FinalState, cp "blue" history.Path.FinalState)
    eq (resourceChanges direct.Events) (history.Checkpoints |> List.collect _.Events |> resourceChanges)

    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.InitialAp; Values = InputValues.Discrete [2m; 7m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    let rows = (Sweep.runWith [policy] sweep scenario |> ok).Combinations
    let first = (List.head rows).Evaluation |> ok
    eq (Verdict.Yes, 8m) (first.Exists, first.Maximum.Value.Value)
    eq true ((List.last rows).Evaluation |> Result.isError)

    let seeds =
        { Seeds = SeedSet.Explicit [7UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = [policy]
          Window = None; Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let seed = (SeedAnalysis.run seeds scenario |> ok).Samples.Head.Evaluation |> ok
    eq (Verdict.Yes, 8m) (seed.Exists, seed.Maximum.Value.Value)

    let exact =
        { Settings = settings; Mode = ExactMode.Single(fun context -> context.Choices |> Seq.tryHead); Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = metric; RetainLeaves = true }
    let result = ExactAnalysis.run exact scenario |> ok
    eq [(8m, Rational.ofInt 1)] result.Summary.Value.Distribution
    eq (Rational.ofInt 1) result.Summary.Value.Success
    let exactHistory = (List.exactlyOne result.Leaves).History.Value
    eq (resourceChanges direct.Events) (exactHistory.Checkpoints |> List.collect _.Events |> resourceChanges)

[<Test>]
let exactResourceRewardTracksOneSharedRollAcrossRepeatedClipHits () =
    let scenario =
        load """
        (unit actor (stats (speed 100) (max_hp 100) (attack 10))
          (passive (trigger reward attack_hit owner unlimited (targets self (ap event_clip_hits))))
          (skill strike (input_targets enemies 1)
            (effect clip (targets chosen (integer_damage 1000 normal (evade_rate 50%) (hit 500 2 roll))))))
        (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 12) (max_turns 1) (fighter a actor blue (gauge 100)) (fighter b dummy red))
        """ |> ok
    let metric (context: EvaluationContext) = decimal (ap "a" context.State)
    let request =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun context -> context.Choices |> Seq.tryHead)
          Limits = { MaxDepth = 1; MaxNodes = None }; Budget = { MaxAttempts = None; MaxSplits = None }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun context -> metric context > 0m }
          Constraints = []; Metric = metric; RetainLeaves = true }
    let exact = ExactAnalysis.run request scenario |> ok
    let half = Rational.ofDecimal 0.5m
    eq 1L exact.Splits
    eq [(0m, half); (2m, half)] exact.Summary.Value.Distribution
    eq (half, half) (exact.Summary.Value.Success, exact.Summary.Value.Failure)
