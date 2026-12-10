module BattleLab.Dsl.SharedResourceRuleTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Dsl
open NUnit.Framework

let private run source = load source |> ok |> Scenario.run |> ok
let private ap id (state: BattleState) = state.Units[id].ActionPoints
let private wg id (state: BattleState) = state.Units[id].WeaknessGauge.Value.Current
let private cp (state: BattleState) = Map.tryFind "blue" state.TeamChainPoints |> Option.defaultValue 0

[<Test>]
let suppliedDefinitionsRemainInactiveUntilTheScenarioSelectsThem () =
    let rules = "resource.battle", """
      (rule bonus (scope unit) (passive (trigger enter entered_battle owner 1 (targets self (ap 2)))))
      (rule other (scope team) (passive (trigger enter entered_battle owner 1 (targets self (cp 4)))))
    """
    let chain = "chain.battle", "(chain_opener open-chain (chain_cost 1) (member_count 1) (member_skill wait))"
    let scenario rule = "battle.battle", $"""
      (unit idle (stats (speed 100) (max_hp 100)) (skill wait (input_targets none)))
      (scenario (seed 4) (max_turns 1) {rule}
        (fighter a idle blue (gauge 100)) (fighter x idle red) (act a wait))
    """
    let runDocuments docs = docs |> Dsl.loadMany |> ok |> Scenario.run |> ok
    let bare = runDocuments [scenario ""]
    let supplied = runDocuments [rules; chain; scenario ""]
    eq bare.Events supplied.Events
    eq bare.State supplied.State
    let active = runDocuments [rules; chain; scenario "(enable_rule bonus (team blue))"]
    eq (2, 0, 0) (ap "a" active.State, ap "x" active.State, cp active.State)
    let catalog = Dsl.loadCatalog [rules; chain] |> ok
    eq ["bonus"; "other"] (catalog.Rules |> List.map (fst >> _.Id))
    eq ["resource.battle"; "resource.battle"] (catalog.Rules |> List.map (snd >> _.StreamName))
    eq ["open-chain"] (catalog.ChainOpeners |> List.map (fst >> _.Id))
    eq true (Dsl.loadMany [scenario "(enable_rule bonus)"] |> Result.isError)
    eq true (Dsl.loadMany [scenario "(enable_chain open-chain (openers a) (members a))"] |> Result.isError)
    eq true (Dsl.loadMany [rules; "duplicate.battle", snd rules; scenario ""] |> Result.isError)

let private shared = """
(status polar (category unique))
(rule profession (scope unit)
  (passive (trigger entry entered_battle owner 1 (when (battle_type owner mage)) (targets self (ap 1))))
  (passive (trigger hit attack_hit owner (per_action_target 1)
    (when (and (battle_type owner mage) (event_area))) (targets self (ap 2)))))
(rule opening (scope team)
  (passive (trigger entry entered_battle owner 1
    (targets self (cp (+ 7 (target_count (where other_allies (same_element owner target)))))))))
(equipment seal
  (passive (trigger hit attack_hit owner (per_action 1) (targets self (ap 5)))))
(unit mage (battle_type mage) (element fire) (stats (speed 100) (max_hp 100) (attack 10))
  (passive (trigger polar entered_battle owner 1 (targets self (apply polar))))
  (passive (trigger hit attack_hit owner (per_action 1) (targets self (ap 3))))
  (skill hit (input_targets none)
    (damage_policy_patch (when (has_status actor polar)) (scope area))
    (effect clip (targets enemies (integer_damage 1000 normal (hit 500 0 reuse) (hit 500 0 reuse))))
    (effect repeat (targets enemies (damage 2)))))
(unit healer (battle_type healer) (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 4) (max_turns 2) RULES
  (fighter a mage blue (gauge 101) (equipment seal)) (fighter h mage blue (gauge 100))
  (fighter c healer blue (element water)) (fighter d mage blue (element earth))
  (fighter x healer red) (fighter y healer red) (act a hit) (act h hit))
"""

let private optIn = "(enable_rule profession (team blue) (except d)) (enable_rule opening (team blue))"

[<TestCase(false)>]
[<TestCase(true)>]
let oneDefinitionSharesRulesWithoutSharingOwnerCountsOrDuplicatingTeamCp enabled =
    let result = shared.Replace("RULES", if enabled then optIn else "") |> run
    let points = ["a"; "h"; "c"; "d"; "x"; "y"] |> List.map (fun id -> ap id result.State)
    eq (if enabled then [13; 8; 0; 0; 0; 0] else [8; 3; 0; 0; 0; 0]) points
    eq (if enabled then 8 else 0) (cp result.State)
    eq (if enabled then [0, 8] else []) (result.Events |> List.choose (function ChainPointsChanged("blue",before,after) -> Some(before,after) | _ -> None))

[<Test>]
let duplicateActivationIsRejected () =
    eq true (shared.Replace("RULES", optIn + " (enable_rule profession)") |> load |> Result.isError)

[<Test>]
let assembledInputsUseTheSameRuleAndGearComposition () =
    let source = shared.Replace("RULES", optIn)
    let assembled =
        """(stat_source assembled) (speed 100) (max_hp 100) (attack 10) (defense 0)
          (effectiveness 0) (resilience 0) (critical_rate 0) (critical_damage 150%)
          (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0)"""
    let manual = run source
    let imported = source.Replace("(gauge 101) (equipment seal)", "(gauge 101) (equipment seal) " + assembled) |> run
    eq manual.Events imported.Events
    eq (ap "a" manual.State, cp manual.State) (ap "a" imported.State, cp imported.State)

[<Test>]
let aTeamRuleDoesNotDependOnItsAnchorSurviving () =
    let result = run """
    (rule redress (scope team)
      (passive (trigger gain death any 1 (target ally)
        (targets (life (role owner) any) (cp 5)))))
    (unit caster (stats (speed 100) (max_hp 100))
      (skill hit (input_targets enemies 1) (effect hit (targets chosen (damage 120)))))
    (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
    (scenario (seed 4) (max_turns 1) (enable_rule redress (team blue))
      (fighter a dummy blue) (fighter h dummy blue) (fighter x caster red (gauge 100)) (act x hit a))
    """
    eq true result.State.Units["a"].IsDead
    eq 5 (cp result.State)

let private automation = """
(status awake (category unique))
(status seal (category unique) (blocks_reaction_skills true))
(equipment partner
  (wg_modifier wet other_allies
    (rate ceil (if (and (has_status owner awake) (and (action_kind assist) (element_is actor water))) 70% 0))))
(equipment reprisal
  (wg_modifier reply self (rate floor (if (action_kind counter) 50% 0))))
(unit caller (element fire) (stats (speed 120) (max_hp 100))
  (skill open (input_targets enemies 1)
    (effect request (targets (where other_allies (element_is target water))
      (with_wg_modifier (flat (* 2 burst_level)) (assist))))
    (effect late (targets (where other_allies (element_is target dark)) (apply awake)))
    CANCEL
    (burst 1 1 0)))
(unit provider (element dark) (stats (speed 1) (max_hp 100))
  (wg_modifier other_allies (flat (if (and (action_kind assist) (element_is actor water)) 1 0)))
  (skill wait (input_targets none)))
(unit helper (element water) (stats (speed 110) (max_hp 100))
  (skill basic (slot 1) (input_targets enemies 1)
    (effect hit (targets chosen (attack_contact)))
    (effect wg (targets chosen (wg_damage 1)))
    (effect again (when (action_kind assist) (targets chosen (wg_damage BASE))))
    (effect ap (targets self
      (ap (if (and (parent_skill open) (and (element_is parent_actor fire) (= parent_burst_level 1)))
        (+ 4 burst_level) 1))))
    (level 2 (effect wg (targets chosen (wg_damage (if (action_kind assist) BASE 1)))))))
(unit retaliator (stats (speed 2) (max_hp 100))
  (passive (trigger counter attack_contact enemy 1 (target owner) (counter_basic)))
  (skill basic (slot 1) (input_targets enemies 1)
    (effect wg (targets chosen (wg_damage 3)))))
(scenario (seed 4) (max_turns 2)
  (fighter a caller blue (gauge 101) (ap 2))
  (fighter h helper blue (gauge 100) (levels (basic 2)) (weakness_gauge 20))
  (fighter p provider blue (equipment partner))
  (fighter x retaliator red (equipment reprisal) (weakness_gauge 20))
  (act a open (burst 1) x) (act h basic x))
"""

let private automated zero cancel =
    let seal = if cancel then "(effect seal (targets (where other_allies (element_is target water)) (apply seal)))" else ""
    automation.Replace("BASE", if zero then "0" else "3").Replace("CANCEL", seal)

[<TestCase(false, false, 10, 5)>]
[<TestCase(true, false, 19, 5)>]
[<TestCase(false, true, 19, 1)>]
let queuedAndLiveWgModifiersSettleOnTheActualAction zero cancel expectedGauge expectedAp =
    let result = automated zero cancel |> run
    let skills = result.Events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
    let caller = skills |> List.find (fun trace -> trace.Action.ActorId = "a")
    let moves = skills |> List.filter (fun trace -> trace.Action.ActorId = "h")
    let expected = if cancel then [Selected, None] else [Assist, Some caller.Id; Selected, None]
    eq expected (moves |> List.map (fun trace -> trace.Action.Kind, trace.ParentAction))
    eq [("basic", 0)] (moves |> List.map (fun trace -> trace.Action.Choice.SkillId, trace.Action.Choice.BurstLevel) |> List.distinct)
    eq (expectedGauge, 16, expectedAp, 1, 0) (wg "x" result.State, wg "h" result.State, ap "h" result.State, ap "a" result.State, ap "p" result.State)
    let drains = result.Events |> List.choose (function WeaknessGaugeChanged("x",before,after,Some id) -> Some(before-after,id) | _ -> None)
    let selected = List.last moves
    eq (if cancel || zero then [1, selected.Id] else [9, moves.Head.Id; 1, selected.Id]) drains
    eq cancel (result.Events |> List.exists (function ActionCancelled action when action.Kind = Assist -> true | _ -> false))

[<Test>]
let nestedAutomaticActionsReadOnlyTheirImmediateParent () =
    let result = run """
    (unit caster (stats (speed 100) (max_hp 100))
      (skill open (input_targets none) (burst 1 1 0)
        (effect next (targets self (follow_up first))))
      (skill first (selectable false) (input_targets none)
        (effect gift (targets self (ap (if (and (parent_skill open) (= parent_burst_level 1)) 3 100))))
        (effect next (targets self (invoke second))))
      (skill second (selectable false) (input_targets none)
        (effect gift (targets self
          (ap (if (and (parent_action_kind follow_up) (and (parent_skill first) (= parent_burst_level 0))) 5 100))))))
    (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
    (scenario (seed 1) (max_turns 1) (fighter a caster blue (gauge 100) (ap 1)) (fighter x dummy red)
      (act a open (burst 1)))
    """
    eq 8 (ap "a" result.State)
    let traces = result.Events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
    eq [None; Some traces[0].Id; Some traces[1].Id] (traces |> List.map _.ParentAction)

[<Test>]
let commonRulesAndWgModifiersPersistAcrossAnalysisAndSweep () =
    let scenario = (automated false false).Replace("(scenario (seed 4)", "(scenario (enable_rule reward) (seed 4)")
    let rule = """
    (rule reward (scope unit)
      (passive (trigger aid skill_used owner (per_action 1)
        (when (event_action_kind assist)) (targets self (cp 6)))))
    """
    let input = load (rule + scenario) |> ok
    let direct = Scenario.run input |> ok
    let limits = { MaxDepth = 2; MaxNodes = None }
    let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun ctx -> cp ctx.State = 6 }
    let metric (context: EvaluationContext) = decimal (wg "x" context.State)
    let objective = { Metric = metric; Direction = OptimizationDirection.Minimize }
    let policies =
        [ { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed { SkillId = "open"; BurstLevel = 1; Targets = ["x"] } }
          { Scope = PolicyScope.Actor "h"; Policy = ActionPolicy.Fixed { SkillId = "basic"; BurstLevel = 0; Targets = ["x"] } } ]
    let settings = { SearchSettings.Default with Policies = policies }
    let search = Analysis.findUsing settings true goal limits (SearchStart.Simulation (Scenario.prepare input |> ok)) |> ok
    eq direct.Events search.FirstFound.Value.At.Events
    let sweep =
        { Variables = [{ ActorId = "p"; Field = InputField.Equipment "partner"; Values = InputValues.Discrete [0m; 1m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    let report = Sweep.runWith policies sweep input |> ok
    eq [Verdict.Yes, 13m; Verdict.Yes, 10m] (report.Combinations |> List.map (fun row ->
        let value = row.Evaluation |> ok
        value.Exists, value.Minimum.Value.Value))
    let seeds =
        { Seeds = SeedSet.Explicit [4UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = policies; Window = None
          Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let seeded = (SeedAnalysis.run seeds input |> ok).Samples.Head.Evaluation |> ok
    eq direct.Events seeded.Success.Value.At.Events
    let exact =
        { Settings = settings; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = limits; Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []
          Metric = metric; RetainLeaves = false }
    eq [(10m, Rational.ofInt 1)] (ExactAnalysis.run exact input |> ok).Summary.Value.Distribution
