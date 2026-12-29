module BattleLab.Dsl.OuterplaneTalismanTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private document folder id =
    let path = Path.Combine(pack, folder, id + ".battle")
    path, File.ReadAllText path

let private gearId name = "talisman-" + name

let private sources equipment units source =
    [ for id in equipment -> document "equipment" (gearId id)
      for id in units -> document "units" id
      if not (List.isEmpty units) then
          yield! Directory.GetFiles(Path.Combine(pack, "statuses"), "*.battle")
                 |> Array.sort
                 |> Array.map (fun path -> path, File.ReadAllText path)
      yield "talisman-probe.battle", source ]
    |> Dsl.loadMany
    |> ok

let private fixture = """
(unit dummy (stats (speed 1) (max_hp 10000) (attack 100))
 (skill wait (input_targets none)))
(unit probe (stats (speed 100) (max_hp 10000) (attack 100))
 (skill basic (slot 1) (input_targets enemies 1)
   (effect hit (targets chosen (integer_damage 1000 normal)))
   (effect wg (targets (contacts action) (wg_damage 2))))
 (skill support-wg (skill_class non_attack) (input_targets none)
   (effect wg (targets enemies (wg_damage 2))))
 (skill no-wg (input_targets enemies 1)
   (effect hit (targets chosen (integer_damage 1000 normal))))
 (skill area (input_targets none) (damage_policy area allow_revival)
   (effect hit (targets enemies (integer_damage 1000 normal (hit 500 2 reuse))))
   (effect wg (targets (contacts action) (wg_damage 2))))
 (skill critical (input_targets none) (damage_policy area allow_revival)
   (effect hit (targets enemies (integer_damage 1000 critical (hit 500 2 reuse)))))
 (skill contact (input_targets none) (damage_policy area allow_revival)
   (effect hit (targets enemies (attack_contact))))
 (skill call (input_targets enemies 1)
   (effect help (targets other_allies (assist))))
 (skill add-on (input_targets none)
   (effect follow (targets self (follow_up critical))))
 (skill unmapped-area-follow-up (input_targets none)
   (effect follow (targets self (follow_up area)))))
"""

let private eqCp expected (state: BattleState) =
    eq expected (Map.tryFind "blue" state.TeamChainPoints |> Option.defaultValue 0)

let private wg id (state: BattleState) = state.Units[id].WeaknessGauge.Value.Current

let private ap id (state: BattleState) = state.Units[id].ActionPoints

let private apChanges actor events =
    events |> List.choose (function ActionPointsChanged(id, before, after) when actor = id -> Some (before, after) | _ -> None)

[<TestCase("dynamic", 1, 0, 0, 30)>]
[<TestCase("dynamic", 2, 10, 0, 39)>]
[<TestCase("dynamic", 2, 10, 195, 200)>]
[<TestCase("split", 2, 10, 0, 0)>]
[<TestCase("support", 2, 10, 0, 0)>]
[<TestCase("automatic", 2, 10, 0, 0)>]
let mageCharmUsesTheFinishedAttackScope skill enemyCount enhancement initialAp finalAp =
    let enemies = [1..enemyCount] |> List.map (fun id -> $"(fighter x{id} dummy red)") |> String.concat " "
    let result =
        sources ["mages-charm"] [] $"""
        {fixture}
        (unit scope-probe (stats (speed 100) (max_hp 10000) (attack 100))
          (skill dynamic (skill_class attack) (input_targets none)
            (effect strike (targets enemies
              (with_damage_policy (scope area) (integer_damage 1000 normal (hit 500 2 reuse))))))
          (skill split (skill_class attack) (input_targets enemies 2)
            (effect strike (targets chosen (integer_damage 1000 normal))))
          (skill support (skill_class non_attack) (input_targets none) (damage_policy area allow_revival)
            (effect recovery (targets allies (heal 10))))
          (skill automatic (skill_class non_attack) (input_targets none)
            (effect follow (targets self (follow_up dynamic)))))
        (scenario (seed 2) (max_turns 1)
          (fighter a scope-probe blue (gauge 100) (ap {initialAp}) (max_ap 200)
            (equipment (talisman-mages-charm (stars 6) (enhancement {enhancement}))))
          {enemies} (act a {skill}{if skill = "split" then " x1 x2" else ""}))"""
        |> Scenario.run |> ok
    eq finalAp (ap "a" result.State)
    eq (if finalAp = initialAp then [] else [initialAp, finalAp]) (apChanges "a" result.Events)

let private cpChanges events =
    events |> List.choose (function ChainPointsChanged("blue", before, after) -> Some (before, after) | _ -> None)

let private actionWg events =
    let actions =
        events |> List.choose (function SkillUsed action -> Some (action.Id, action.Action.Kind) | _ -> None)
               |> Map.ofList
    events
    |> List.choose (function
        | WeaknessGaugeChanged(id, before, after, Some action) -> Some (actions[action], id, before - after)
        | _ -> None)

let private ready state =
    match Scenario.advance state |> ok with
    | InputRequired decision -> decision
    | outcome -> failwithf "Expected a player choice, got %A" outcome

let private cast actor skill tier targets (decision: SimulationDecision) =
    eq actor decision.Action.Turn.ActorId
    match Scenario.submit { SkillId = skill; BurstLevel = tier; Targets = targets } decision |> ok with
    | TurnAdvanced (result, events) -> result, events
    | outcome -> failwithf "Expected a completed turn, got %A" outcome

let private fromProbe name gear other skill targets =
    sources [name] [] $"""
    {fixture}
    (scenario (seed 2) (max_turns 1)
      (fighter a probe blue (gauge 100) {gear}) {other}
      (fighter x dummy red (weakness_gauge 10))
      (fighter y dummy red (weakness_gauge 10))
      (act a {skill} {targets}))"""
    |> Scenario.run |> ok

[<TestCase(0, 1150, 1175, 587)>]
[<TestCase(1, 1120, 1140, 569)>]
[<TestCase(2, 1000, 1000, 499)>]
[<TestCase(3, 1150, 1175, 586)>]
let teamTalismanUsesLargestLivingProviderAndUpdatesForRevival turns expectedAttack expectedHp expectedCurrent =
    let actions = ["(act a defeat-best)"; "(act a defeat-second)"; "(act a revive-best)"] |> List.take turns |> String.concat " "
    let scenario = sources [] [] $"""
      (unit lead (stats (speed 1000) (max_hp 1000) (attack 1000))
        (skill defeat-best (input_targets none)
          (effect defeat (targets (where other_allies (battle_type target best)) (defeat fixture))))
        (skill defeat-second (input_targets none)
          (effect defeat (targets (where other_allies (battle_type target second)) (defeat fixture))))
        (skill revive-best (input_targets none)
          (effect revive (targets (where (life other_allies dead) (battle_type target best)) (revive 500)))))
      (unit best (battle_type best) (stats (speed 1) (max_hp 1000) (attack 1000)) (skill wait))
      (unit second (battle_type second) (stats (speed 1) (max_hp 1000) (attack 1000)) (skill wait))
      (scenario (seed 1) (max_turns {turns})
        (fighter a lead blue (gauge 100) (hp 500))
        (fighter b best blue (team_talisman (attack 40001 150) (max_hp 40003 175)))
        (fighter c second blue (team_talisman (attack 10201 120) (max_hp 10203 140)))
        (fighter x best red (team_talisman (attack 10001 80) (damage_reduction 10006 77)))
        {actions})"""
    let state = (Scenario.run scenario |> ok).State
    for id in ["a"; "b"; "c"] do
        eq (Rational.ofInt expectedAttack) (EffectiveStats.value state state.Units[id] AttackStat)
        eq expectedHp state.Units[id].MaxHp
    eq expectedCurrent state.Units["a"].Hp
    eq (Rational.ofInt 1080) (EffectiveStats.value state state.Units["x"] AttackStat)
    eq (Rational.ofDecimal 0.077m) (EffectiveStats.value state state.Units["x"] DamageReductionStat)
    eq (Rational.ofInt 0) (EffectiveStats.value state state.Units["x"] FinalDamageReductionStat)
    eq 1000 state.Units["x"].MaxHp

[<Test>]
let teamTalismanRendersTheNineStatsInTheirExistingLayers () =
    let scenario = sources [] [] """
      (unit striker (stats (speed 100) (max_hp 1000) (attack 1000) (critical_rate 20%)
          (critical_damage 150%) (effectiveness 100) (resilience 200))
        (skill hit (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
      (unit control (stats (speed 1) (max_hp 10000)) (skill wait))
      (scenario (seed 1) (max_turns 1)
        (fighter a striker blue (gauge 100) (defense 200))
        (fighter b striker blue
          (team_talisman (defense 10202 150) (critical_rate 10204 90) (critical_damage 10205 120)
            (damage_increase 10207 120) (effectiveness 10208 90) (resilience 10209 90)))
        (fighter x control red (final_damage_reduction 25%) (team_talisman (damage_reduction 10206 144)))
        (act a hit x))"""
    let result = Scenario.run scenario |> ok
    let read stat = EffectiveStats.value result.State result.State.Units["a"] stat
    eq (Rational.ofInt 230) (read DefenseStat)
    eq (Rational.ofDecimal 0.29m) (read CriticalRateStat)
    eq (Rational.ofDecimal 1.62m) (read CriticalDamageStat)
    eq (Rational.ofInt 109) (read EffectivenessStat)
    eq (Rational.ofInt 218) (read ResilienceStat)
    eq [732] (result.Events |> List.choose (function DamageResolved row -> Some row.HpLost | _ -> None))

[<TestCase("earth", false, 4, 100, 5)>]
[<TestCase("fire", false, 4, 100, 0)>]
[<TestCase("fire", true, 4, 100, 5)>]
[<TestCase("fire", true, 5, 100, 7)>]
[<TestCase("earth", false, 6, 100, 10)>]
[<TestCase("earth", false, 6, 93, 3)>]
[<TestCase("earth", false, 0, 100, 0)>]
let sagePaysOnceForResolvedSingleTargetAdvantage element forced stars limit award =
    let gear = if stars = 0 then "" else $"(equipment (talisman-sages-charm (stars {stars}) (enhancement 10)))"
    let apply = if forced then "(effect affinity (targets self (apply forced)))" else ""
    let result =
        sources ["sages-charm"] [] $"""
        (status forced (category unique) (duration permanent) (attack_element_advantage all))
        (unit striker (element fire) (stats (speed 100) (max_hp 1000))
          (skill strike (input_targets enemies 1) {apply}
            (effect hit (targets chosen (integer_damage 100 normal (hit 500 2 reuse))))))
        (unit target (element {element}) (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
        (scenario (seed 2) (max_turns 1) (team_cp blue 90 {limit})
          (fighter a striker blue (gauge 100) (ap 5) {gear})
          (fighter x target red)
          (act a strike x))"""
        |> Scenario.run |> ok
    eqCp (90 + award) result.State
    eq (if award = 0 then [] else [90, 90 + award]) (cpChanges result.Events)
    eq 5 (ap "a" result.State)
    eq [] (apChanges "a" result.Events)

[<TestCase("", 0)>]
[<TestCase("(equipment (talisman-mages-charm (enhancement 10)))", 0)>]
[<TestCase("(equipment (talisman-mages-charm (stars 4) (enhancement 10)))", 15)>]
[<TestCase("(equipment (talisman-mages-charm (stars 5) (enhancement 10)))", 22)>]
[<TestCase("(equipment (talisman-mages-charm (stars 6)))", 30)>]
[<TestCase("(equipment (talisman-mages-charm (stars 6) (enhancement 0)))", 30)>]
[<TestCase("(equipment (talisman-mages-charm (stars 6) (enhancement 9)))", 30)>]
[<TestCase("(equipment (talisman-mages-charm (stars 6) (enhancement 10)))", 39)>]
let realAmeAreaMultihitPaysOnceAndCanUnlockTheNextExtraTurnBurst gear award =
    let initial =
        sources ["mages-charm"] ["mystic-sage-ame"] $"""
        {fixture}
        (scenario (seed 2) (max_turns 2)
          (fighter ame mystic-sage-ame blue (growth 3) (gauge 100) (attack 30) (ap 90) {gear})
          (fighter x dummy red)
          (fighter y dummy red))"""
        |> Scenario.prepare |> ok
    let after, events = initial |> ready |> cast "ame" "sacred-paw" 0 []
    let hits = events |> List.choose (function AttackHit hit -> Some hit | _ -> None)
    eq (set ["x"; "y"]) (hits |> List.map _.TargetId |> set)
    eq true (hits |> List.exists (fun hit -> hit.ClipLandedHits |> Option.exists (fun landed -> landed > 1L)))
    eq (if award = 0 then [] else [90, 90 + award]) (apChanges "ame" events)
    let recordedFinish =
        events |> List.findIndex (function ActionFinished action -> action.Choice.SkillId = "sacred-paw" | _ -> false)
    if award > 0 then
        let paid =
            events |> List.findIndex (function ActionPointsChanged("ame", 90, _) -> true | _ -> false)
        Assert.That(paid, Is.GreaterThan(recordedFinish))

    let next = ready after
    eq Extra next.Action.Turn.Source
    eq (90 + award) (ap "ame" next.Action.State)
    let b2 = next.Presentation |> List.find (fun row -> row.Option.SkillId = "time-of-enlightenment" && row.Option.BurstLevel = 2)
    eq (if award >= 30 then None else Some "ap") b2.Unavailable
    if award >= 30 then
        let state, burstEvents = cast "ame" "time-of-enlightenment" 2 [] next
        eq [90 + award, award - 30] (apChanges "ame" burstEvents)
        eq (award - 30) (ap "ame" state.State)

[<Test>]
let actualAmeTalismanAndExclusiveGearBothRun () =
    let result =
        sources ["mages-charm"] ["mystic-sage-ame"] $"""
        {fixture}
        (scenario (seed 2) (max_turns 3)
          (fighter ame mystic-sage-ame blue (growth 3) (gauge 100) (attack 100) (speed 100) (ap 90)
            (equipment mystic-sage-ame-ee-plus10 (talisman-mages-charm (stars 6) (enhancement 0))))
          (fighter ally dummy blue (attack 1))
          (fighter x dummy red) (fighter y dummy red)
          (act ame sacred-paw)
          (act ame time-of-enlightenment (burst 2))
          (act ame repent x))"""
        |> Scenario.run |> ok
    eq [90,120; 120,0] (apChanges "ame" result.Events)
    eq (Rational.ofInt 25) result.State.Units["ame"].Gauge

[<TestCase("critical", "", 7)>]
[<TestCase("area", "", 0)>]
[<TestCase("contact", "", 0)>]
[<TestCase("add-on", "", 0)>]
let progenitorNeedsActualCriticalAndSettlesOnlyOnceAcrossTargetsAndHits skill targets expected =
    let gear = "(equipment (talisman-progenitors-charm (stars 5) (enhancement 0)))"
    let result = fromProbe "progenitors-charm" gear "" skill targets
    eqCp expected result.State
    eq (if expected = 0 then [] else [0,expected]) (cpChanges result.Events)
    let criticalEvents =
        result.Events
        |> List.choose (function AttackHit hit when hit.Result.Context.Profile.IsCritical -> Some hit | _ -> None)
    if skill = "critical" || skill = "add-on" then
        eq (set ["x"; "y"]) (criticalEvents |> List.map _.TargetId |> set)
        eq true (criticalEvents |> List.exists (fun hit -> hit.ClipLandedHits |> Option.exists (fun landed -> landed > 1L)))
    else eq [] criticalEvents

[<Test>]
let prophetBattleEntryAmountsComeFromEachEquippedWearer () =
    let scenario =
        sources ["prophets-charm"] [] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter a probe blue (gauge 100) (equipment (talisman-prophets-charm (stars 4))))
          (fighter b dummy blue (equipment (talisman-prophets-charm (stars 5))))
          (fighter c dummy blue (equipment (talisman-prophets-charm (stars 6) (enhancement 10))))
          (fighter d probe blue (equipment talisman-prophets-charm))
          (fighter x dummy red)
          (act a no-wg x))"""
    let result = Scenario.run scenario |> ok
    eqCp 36 result.State
    eq [8; 12; 16] (cpChanges result.Events |> List.map (fun (before, after) -> after - before) |> List.sort)

[<TestCase(0, "basic", "x", 8, 10)>]
[<TestCase(10, "basic", "x", 7, 10)>]
[<TestCase(10, "no-wg", "x", 10, 10)>]
[<TestCase(10, "area", "", 8, 8)>]
[<TestCase(10, "support-wg", "", 8, 8)>]
let prophetWgNeedsSingleAttackAndAnExistingBaseCharge enhancement skill targets x y =
    let gear = $"(equipment (talisman-prophets-charm (stars 6) (enhancement {enhancement})))"
    let result = fromProbe "prophets-charm" gear "" skill targets
    eq (x, y) (wg "x" result.State, wg "y" result.State)

[<TestCase("prophets-charm", 2)>]
[<TestCase("gladiators-charm", 3)>]
let actualAssistWithBaseWgUsesGladiatorButNotProphet name expected =
    let partner = $"(fighter b probe blue (equipment ({gearId name} (stars 6) (enhancement 10))))"
    let result = fromProbe name "" partner "call" "x"
    eq [(Assist,"x",expected)] (actionWg result.Events)

[<TestCase("sacred-paw", "", 22)>]
[<TestCase("repent", "x", 0)>]
let actualGladiatorUltimateAccumulatesSeparatelyFromTheSkillCp skill targets total =
    let result =
        sources ["gladiators-charm"] ["mystic-sage-ame"] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter ame mystic-sage-ame blue (growth 3) (gauge 100) (attack 30)
            (equipment (talisman-gladiators-charm (stars 6) (enhancement 0))))
          (fighter x dummy red)
          (act ame {skill} {targets}))"""
        |> Scenario.run |> ok
    eqCp total result.State
    eq (if total = 0 then [] else [0,10; 10,22]) (cpChanges result.Events)

[<TestCase("area", "", 0, 50)>]
[<TestCase("area", "", 10, 60)>]
[<TestCase("basic", "v", 10, 0)>]
let vanguardSettlesAtTheAttackersTurnBoundaryOnlyForTheEquippedAreaTarget skill (targets: string) enhancement award =
    let initial =
        sources ["vanguards-charm"] [] $"""
        {fixture}
        (scenario (seed 2) (max_turns 2)
          (fighter a probe red (gauge 101))
          (fighter v dummy blue (gauge 100) (equipment (talisman-vanguards-charm (stars 6) (enhancement {enhancement}))))
          (fighter z dummy blue))"""
        |> Scenario.prepare |> ok
    let after, events = initial |> ready |> cast "a" skill 0 (targets.Split(' ') |> List.ofArray |> List.filter (fun s -> s <> ""))
    eq (if award = 0 then [] else [0,award]) (apChanges "v" events)
    eq [] (apChanges "z" events)
    if award > 0 then
        let settled =
            events |> List.findIndex (function TurnEnded turn when turn.ActorId = "a" -> true | _ -> false)
        let paid =
            events |> List.findIndex (function ActionPointsChanged("v", _, _) -> true | _ -> false)
        Assert.That(paid, Is.GreaterThan(settled))
    let next = ready after
    eq "v" next.Action.Turn.ActorId
    eq award (ap "v" next.Action.State)

[<Test>]
let actualMageCharmPersistsThroughSearchSweepSeedAndExactAnalysis () =
    let scenario =
        sources ["mages-charm"] [] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter a probe blue (gauge 100) (equipment (talisman-mages-charm (stars 6) (enhancement 10))))
          (fighter x dummy red)
          (fighter y dummy red))"""
    let limits = { MaxDepth = 1; MaxNodes = None }
    let policies =
        [{ Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed { SkillId = "area"; BurstLevel = 0; Targets = [] } }]
    let settings = { SearchSettings.Default with Policies = policies }
    let goal =
        { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun view -> ap "a" view.State = 39) }
    let metric (view: EvaluationContext) = decimal (ap "a" view.State)
    let objective = { Metric = metric; Direction = OptimizationDirection.Maximize }
    let search = Scenario.prepare scenario |> ok |> SearchStart.Simulation |> Search.runWith settings limits |> ok
    eq [39] (search.Paths |> List.map (fun path -> ap "a" path.FinalState))
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.Equipment "talisman-mages-charm"; Values = InputValues.Discrete [0m;1m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    let rows = (Sweep.runWith policies sweep scenario |> ok).Combinations
    eq [Verdict.No; Verdict.Yes] (rows |> List.map (fun row -> (row.Evaluation |> ok).Exists))
    let seeded =
        { Seeds = SeedSet.Explicit [2UL; 9UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = policies
          Window = None; Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let samples = SeedAnalysis.run seeded scenario |> ok
    eq (Some 1.0) samples.All.Value
    let exact =
        { Settings = settings; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = metric; RetainLeaves = false }
    eq [(39m, Rational.ofInt 1)] (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution

[<TestCase("sages-charm", 2)>]
[<TestCase("saints-charm", 3)>]
let areaChainUsesSaintAndNotSageAtPlusTen name firstCharge =
    let gear = $"(equipment ({gearId name} (stars 6) (enhancement 10)))"
    let scenario =
        sources [name] [] $"""
        (unit lancer (stats (speed 100) (max_hp 1000) (attack 10))
          (skill start (input_targets none) (chain_cost 50)
            (effect four (targets allies (chain_member join))))
          (skill join (selectable false) (input_targets none) (damage_policy area allow_revival) (skill_class attack)
            (effect hits (targets enemies (integer_damage 1000 normal)))
            (effect wg (targets (contacts action) (wg_damage 2)))))
        (unit dummy (stats (speed 1) (max_hp 10000))
          (skill wait (input_targets none)))
        (scenario (seed 2) (max_turns 1)
          (team_cp blue 50)
          (fighter a lancer blue (gauge 100) {gear})
          (fighter b lancer blue)
          (fighter c lancer blue)
          (fighter d lancer blue)
          (fighter x dummy red (weakness_gauge 12))
          (act a start))
        """
    let result = Scenario.run scenario |> ok
    eq [for amount in [firstCharge; 2; 2; 2] -> ChainMember, "x", amount] (actionWg result.Events)
    eqCp 0 result.State

[<TestCase(0, 8, false)>]
[<TestCase(10, 0, true)>]
let sageAreaWithPositiveBaseWgPreservesTheExistingBreakTransition enhancement remaining breaks =
    let initialWg = if breaks then 3 else 10
    let result =
        sources ["sages-charm"] [] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter a probe blue (gauge 100) (equipment (talisman-sages-charm (stars 6) (enhancement {enhancement}))))
          (fighter x dummy red (weakness_gauge 10 {initialWg}))
          (fighter y dummy red (weakness_gauge 10))
          (act a area))"""
        |> Scenario.run |> ok
    eq remaining (wg "x" result.State)
    eq (if enhancement = 10 then 7 else 8) (wg "y" result.State)
    eq breaks (result.Events |> List.exists (function BreakEntered "x" -> true | _ -> false))

[<TestCase(false, 0)>]
[<TestCase(true, 45)>]
let undertakerOnceWhenASelectedAttackDefeatsTwoEnemies defeated award =
    let hp = if defeated then 1 else 10000
    let result =
        sources ["undertakers-charm"] [] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter a probe blue (gauge 100) (equipment (talisman-undertakers-charm (stars 6) (enhancement 10))))
          (fighter x dummy red (hp {hp}))
          (fighter y dummy red (hp {hp}))
          (fighter survivor dummy red (max_hp 20000))
          (act a area))"""
        |> Scenario.run |> ok
    eq defeated result.State.Units["x"].IsDead
    eq defeated result.State.Units["y"].IsDead
    eq false result.State.Units["survivor"].IsDead
    eq (if defeated then [0,award] else []) (apChanges "a" result.Events)

[<Test>]
let existingDeltaAndLunaResourceFlowCoexistsWithRealAmeTalismanAndBurst () =
    let result =
        sources ["mages-charm"] ["mystic-sage-ame"; "demiurge-delta"; "demiurge-luna"] $"""
        {fixture}
        (scenario (seed 2) (max_turns 4)
          (fighter ame mystic-sage-ame blue (growth 3) (gauge 103) (attack 30) (ap 90)
            (equipment (talisman-mages-charm (stars 6) (enhancement 0))))
          (fighter delta demiurge-delta blue (growth 3) (gauge 102) (attack 30) (ap 60))
          (fighter luna demiurge-luna blue (growth 3) (gauge 101) (attack 30) (hp 10) (ap 30))
          (fighter x dummy red) (fighter y dummy red)
          (act ame sacred-paw)
          (act ame time-of-enlightenment (burst 2))
          (act delta code-purifier (burst 1) x)
          (act luna heavens-fall (burst 1) x))"""
        |> Scenario.run |> ok
    eq [(90,120); (120,0)] (apChanges "ame" result.Events)
    eq [(60,0)] (apChanges "delta" result.Events)
    eq [(30,100); (100,0)] (apChanges "luna" result.Events)

[<Test>]
let sharedTalismanBattleEffectIsIdenticalOnManualAndAssembledStats () =
    let play stats =
        sources ["mages-charm"] [] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter a probe blue (gauge 100) {stats} (equipment (talisman-mages-charm (stars 6) (enhancement 10))))
          (fighter x dummy red)
          (act a area))"""
        |> Scenario.run |> ok
    let manual = play ""
    let assembled =
        play ("(stat_source assembled) (speed 100) (max_hp 10000) (attack 100) (defense 0) (effectiveness 0) (resilience 0) " +
              "(critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)")
    eq [0,39] (apChanges "a" assembled.Events)
    eq manual.State assembled.State
    eq manual.Events assembled.Events

[<TestCase(false, 7, 10)>]
[<TestCase(true, 8, 8)>]
let prophetDoesNotMisclassifyLunasTargetlessPolarNightAsASingleAttack polar first second =
    let turns, actions =
        if polar then 2, "(act luna abraxas) (act luna moonlight-heralding-dawn)"
        else 1, "(act luna moonlight-heralding-dawn x)"
    let result =
        sources ["prophets-charm"] ["demiurge-luna"] $"""
        {fixture}
        (scenario (seed 2) (max_turns {turns})
          (fighter luna demiurge-luna blue (growth 3) (gauge 100) (attack 30)
            (equipment (talisman-prophets-charm (stars 6) (enhancement 10))))
          (fighter x dummy red (weakness_gauge 10))
          (fighter y dummy red (weakness_gauge 10))
          {actions})"""
        |> Scenario.run |> ok
    eq (first,second) (wg "x" result.State, wg "y" result.State)

[<Test>]
let equipIdIsNotEnoughWithoutTheSharedDocument () =
    let run equipment =
        sources equipment [] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter a probe blue (gauge 100) (equipment (talisman-mages-charm (stars 6) (enhancement 10))))
          (fighter x dummy red)
          (act a area))"""
        |> Scenario.run |> ok
    eq [] (apChanges "a" (run []).Events)
    eq [0,39] (apChanges "a" (run ["mages-charm"]).Events)

[<TestCase(0, 1)>]
[<TestCase(10, 2)>]
let prophetRecognizesTheSourceMappedSingleTargetAeroManaFollowUp enhancement followUpWg =
    let result =
        sources ["prophets-charm"] ["ryu-lion"] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter ryu ryu-lion blue (gauge 100) (equipment (talisman-prophets-charm (stars 6) (enhancement {enhancement}))))
          (fighter x dummy red (weakness_gauge 10))
          (fighter y dummy red (speed 2) (weakness_gauge 10))
          (act ryu surge x))"""
        |> Scenario.run |> ok
    eq [(FollowUp,"y",followUpWg)] (actionWg result.Events |> List.filter (fun (kind, _, _) -> kind = FollowUp))
    eq (10 - followUpWg) (wg "y" result.State)

[<TestCase(0, 1)>]
[<TestCase(10, 2)>]
let sageRecognizesNoasAreaFollowUpWithoutChangingTheParentBurstWg enhancement followUpWg =
    let result =
        sources ["sages-charm"] ["noa"] $"""
        {fixture}
        (scenario (seed 2) (max_turns 1)
          (fighter noa noa blue (gauge 100) (attack 100) (ap 80) (equipment (talisman-sages-charm (stars 6) (enhancement {enhancement}))))
          (fighter x dummy red (weakness_gauge 10))
          (fighter y dummy red (weakness_gauge 10))
          (act noa kaizer-knuckle (burst 1) x))"""
        |> Scenario.run |> ok
    eq [(Selected,"x",1); (FollowUp,"x",followUpWg); (FollowUp,"y",followUpWg)]
        (actionWg result.Events)
    eq (9 - followUpWg, 10 - followUpWg) (wg "x" result.State, wg "y" result.State)

[<Test>]
let sageDoesNotInferEligibilityForUnmappedAreaFollowUps () =
    let gear = "(equipment (talisman-sages-charm (stars 6) (enhancement 10)))"
    let result = fromProbe "sages-charm" gear "" "unmapped-area-follow-up" ""
    eq [(FollowUp,"x",2); (FollowUp,"y",2)] (actionWg result.Events)

[<TestCase("water", "", "", "", 120, 120, 120)>]
[<TestCase("water", "(equipment summer-knights-dream-ember-ee)", "", "", 170, 120, 170)>]
[<TestCase("water", "(equipment (summer-knights-dream-ember-ee (enhancement 9)))", "", "", 170, 120, 170)>]
[<TestCase("water", "(equipment (summer-knights-dream-ember-ee (enhancement 10)) summer-knights-dream-ember-ee-plus10 summer-ember-ee-plus10)", "", "", 170, 120, 170)>]
[<TestCase("water", "(equipment summer-ember-ee-plus10)", "", "", 170, 120, 170)>]
[<TestCase("fire", "(equipment summer-knights-dream-ember-ee-plus10)", "", "", 120, 120, 120)>]
[<TestCase("water", "", "(equipment (viella-ee (enhancement 9)))", "", 120, 120, 120)>]
[<TestCase("water", "", "(equipment (viella-ee (enhancement 10)))", "", 120, 150, 120)>]
[<TestCase("water", "", "(equipment viella-ee-plus10)", "", 120, 150, 120)>]
[<TestCase("water", "", "", "(equipment (talisman-rogues-charm (stars 5) (enhancement 10)))", 120, 120, 120)>]
[<TestCase("water", "", "", "(equipment (talisman-rogues-charm (stars 6) (enhancement 9)))", 120, 120, 120)>]
[<TestCase("water", "", "", "(equipment (talisman-rogues-charm (stars 6) (enhancement 10)))", 130, 120, 120)>]
[<TestCase("water", "(equipment summer-knights-dream-ember-ee)", "(equipment (viella-ee (enhancement 10)) viella-ee-plus10)", "(equipment (talisman-rogues-charm (stars 6) (enhancement 10)))", 180, 150, 170)>]
let d114DamageRateEquipmentResolvesEachTargetAndDoesNotStackAliases element ember viella charm brokenBoss poisonedNonboss intactBoss =
    let result =
        sources ["rogues-charm"] ["summer-knights-dream-ember"; "viella"] $"""
        (unit probe (element {element}) (stats (speed 300) (max_hp 10000) (attack 100))
          (skill prime (input_targets enemies 1) (damage_policy area allow_revival)
            (effect poison (targets chosen (apply laine-poison)))
            (effect baseline (targets enemies (integer_damage 1000 normal (damage_rate 200))))
            (effect weaken (targets (contacts action) (wg_damage 1)))
            (effect extra (targets self (extra_turn))))
          (skill sweep (input_targets enemies 1) (damage_policy area allow_revival)
            (effect active (targets enemies (integer_damage 1000 normal (damage_rate 200))))
            (effect recover (targets enemies (restore_wg)))
            (effect recovered (targets enemies (integer_damage 1000 normal (damage_rate 200))))))
        (unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
        (unit boss (combat_tags boss) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
        (scenario (seed 7) (max_turns 2)
          (fighter p probe blue (gauge 100) {charm})
          (fighter e summer-knights-dream-ember blue (growth 3) {ember})
          (fighter v viella blue (growth 3) {viella})
          (fighter x boss red (weakness_gauge 1))
          (fighter y dummy red (weakness_gauge 1))
          (fighter z boss red (weakness_gauge 5))
          (act p prime y) (act p sweep y))"""
        |> Scenario.run |> ok
    let requests target =
        result.Events |> List.choose (function
          | DamageResolved row when row.Context.SourceId = "p" && row.Context.TargetId = target -> Some row.Context.Requested
          | _ -> None)
    eq [intactBoss; brokenBoss; intactBoss] (requests "x")
    let ownBreakBonus = brokenBoss - intactBoss
    eq [poisonedNonboss; poisonedNonboss + ownBreakBonus; poisonedNonboss] (requests "y")
    eq [intactBoss; intactBoss; intactBoss] (requests "z")
    let hpLost target =
        result.Events |> List.sumBy (function
          | AttackHit hit when hit.TargetId = target -> hit.HpLost
          | _ -> 0)
    for target in ["x"; "y"; "z"] do
        eq (10000 - hpLost target) result.State.Units[target].Hp
