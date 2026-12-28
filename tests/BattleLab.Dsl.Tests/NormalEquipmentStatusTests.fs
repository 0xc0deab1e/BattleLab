module BattleLab.Dsl.NormalEquipmentStatusTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Outerplane
open NUnit.Framework

let private fixture = """
(unit gear-owner (stats (speed 100) (max_hp 20000) (attack 1000) (defense 0))
 (skill single-hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))) (burst 1 1 0))
 (skill double-hit (input_targets enemies 1)
  (effect hit1 (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000))))
  (effect hit2 (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill evade-test (input_targets enemies 1)
  (effect hit (targets chosen (integer_damage 1000 missed (attack_rate 1000 1000)))))
 (skill area-hit (input_targets enemies 1) (damage_policy area allow_revival)
  (effect hit (targets enemies (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill auto-hit (input_targets none) (skill_class attack)
  (effect hit (targets (highest enemies speed) (damage 100))))
 (skill two-target-hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets (chosen_plus (highest enemies speed)) (damage 100))))
 (skill support (input_targets none) (skill_class non_attack)))
(unit dummy (stats (speed 1) (max_hp 20000) (defense 0))
 (skill wait (input_targets none) (skill_class non_attack)))
"""

let private load equipment action extra targetFields =
    let source = fixture + extra + $"""
        (scenario (seed 7) (max_turns 1)
         (fighter a gear-owner blue (gauge 100) (effectiveness 10000) (ap 10) {equipment})
         (fighter h dummy blue)
         (fighter b dummy red {targetFields})
         (fighter c dummy red (immunity debuff))
         (act a {action}))"""
    Dsl.loadMany ["normal-status-fixture.battle", source] |> ok

let private rank (slot: string) (id: int) tier = $"(equipment (outerplane-{slot}-{id} (breakthrough {tier})))"
let private has id status (state: BattleState) = state.Units[id].Statuses.ContainsKey status
let private durations id status (state: BattleState) =
    state.Units[id].Statuses |> Map.tryFind status |> Option.defaultValue [] |> List.map _.RemainingTurns
let private application status events =
    events |> List.choose (function EffectApplicationChecked r when r.Kind = StatusEffect status -> Some r | _ -> None)

[<TestCase(756, "single-hit b", "outerplane-burn", 2)>]
[<TestCase(606, "single-hit b", "outerplane-burn", 2)>]
[<TestCase(756, "double-hit b", "outerplane-burn", 2)>]
[<TestCase(756, "evade-test b", "outerplane-burn", 2)>]
[<TestCase(761, "single-hit b", "outerplane-chain-marked", 1)>]
[<TestCase(762, "area-hit b", "outerplane-bleed", 1)>]
let ordinaryGearStatusPoliciesLoadWithoutUnrelatedUnitDependencies id action status turns =
    let result = load (rank "weapon" id 4) action "" "" |> Scenario.run |> ok
    eq [Some turns] (durations "b" status result.State)
    eq false (has "a" status result.State)
    eq false (has "c" status result.State)
    let applications = application status result.Events
    eq (if id = 762 then 2 else 1) applications.Length
    eq PassedApplication applications.Head.Result
    if id = 762 then eq ImmuneApplication applications.Tail.Head.Result
    if action = "evade-test b" then eq 19500 result.State.Units["b"].Hp

[<TestCase(756, "area-hit b")>]
[<TestCase(761, "area-hit b")>]
[<TestCase(762, "single-hit b")>]
let ordinaryEquipmentAttackScopeSuppressesWrongKind id action =
    let result = load (rank "weapon" id 4) action "" "" |> Scenario.run |> ok
    eq true result.State.Units["b"].Statuses.IsEmpty
    eq true (application "outerplane-burn" result.Events).IsEmpty
    eq true (application "outerplane-bleed" result.Events).IsEmpty
    eq true (application "outerplane-chain-marked" result.Events).IsEmpty

[<Test>]
let gearMarkUsesCanonicalReceivedDamageNonretroactively () =
    let source = fixture + """
      (scenario (seed 7) (max_turns 2)
       (fighter a gear-owner blue (gauge 100) (effectiveness 10000) (equipment (outerplane-weapon-761 (breakthrough 4))))
       (fighter h gear-owner blue (gauge 99))
       (fighter b dummy red)
       (act a single-hit b) (act h single-hit b))"""
    let result = Dsl.loadMany ["normal-gear-mark.battle", source] |> ok |> Scenario.run |> ok
    let hits = result.Events |> List.choose (function DamageResolved r when r.Context.TargetId = "b" -> Some r.HpLost | _ -> None)
    eq [1000;1150] hits

[<Test>]
let gearMarkRespectsAuthoredCanonicalStatusWithoutDuplicate () =
    let explicitStatus = "(status outerplane-chain-marked (category debuff) (duration owner_turn_end 2) (stacking refresh_duration) (received_attack_multiplier 1150))"
    let result = load (rank "weapon" 761 4) "single-hit b" explicitStatus "" |> Scenario.run |> ok
    eq [Some 1] (durations "b" "outerplane-chain-marked" result.State)

[<TestCase(756, 0, 500)>]
[<TestCase(756, 1, 625)>]
[<TestCase(756, 2, 750)>]
[<TestCase(756, 3, 875)>]
[<TestCase(756, 4, 1000)>]
[<TestCase(655, 0, 350)>]
[<TestCase(655, 1, 437)>]
[<TestCase(655, 2, 525)>]
[<TestCase(655, 3, 612)>]
[<TestCase(655, 4, 700)>]
let ordinaryGearDebuffActivationRetainsEveryRawTier id tier expected =
    let action, status = if id = 655 then "area-hit b", "outerplane-bleed" else "single-hit b", "outerplane-burn"
    let scenario = load (rank "weapon" id tier) action "" ""
    let result = Scenario.run scenario |> ok
    let a = (application status result.Events).Head
    eq (Some(Rational.ofDecimal(decimal expected / 1000m))) a.ActivationRate

[<Test>]
let ordinaryGearDebuffUsesExistingResistanceAndImmunity () =
    let result = load (rank "weapon" 762 4) "area-hit b" "" "(resilience 20000)" |> Scenario.run |> ok
    let checks = application "outerplane-bleed" result.Events
    eq (Some(Rational.tryCreate 1I 101I |> Option.get)) checks.Head.ResistancePassRate
    eq ImmuneApplication checks.Tail.Head.Result

[<Test>]
let ordinaryGearExactActivationMatchesRawChance () =
    let scenario = load (rank "weapon" 756 0) "single-hit b" "" ""
    let limits = { MaxDepth=1; MaxNodes=None }
    let policies = [{ Scope=PolicyScope.Actor "a"; Policy=ActionPolicy.Fixed { SkillId="single-hit"; BurstLevel=0; Targets=["b"] }}]
    let settings = { SearchSettings.Default with Policies=policies }
    let goal = { Scope=EvaluationScope.Final; InWindow=(fun _ -> true); Predicate=(fun v -> has "b" "outerplane-burn" v.State) }
    let metric (view: EvaluationContext) = if has "b" "outerplane-burn" view.State then 1m else 0m
    let exact =
        { Settings=settings; Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits=limits
          Budget={ MaxAttempts=None; MaxSplits=None }; Goal=goal; Constraints=[]; Metric=metric; RetainLeaves=false }
    eq [(0m,Rational.ofDecimal 0.5m);(1m,Rational.ofDecimal 0.5m)] (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution

[<TestCase(763, "weapon", "single-hit (burst 1) b", "outerplane-defense-up", true)>]
[<TestCase(778, "weapon", "support", "outerplane-speed-up", false)>]
[<TestCase(789, "weapon", "single-hit (burst 1) b", "outerplane-effect-resistance", false)>]
[<TestCase(1802, "accessory", "single-hit (burst 1) b", "outerplane-effectiveness-up", true)>]
let ordinaryGearConditionalBuffsGrantOneTurn id slot action status team =
    let result = load (rank slot id 4) action "" "" |> Scenario.run |> ok
    eq [Some 1] (durations "a" status result.State)
    eq team (has "h" status result.State)
    eq false (has "b" status result.State)

[<TestCase(763, "weapon", "single-hit b", "outerplane-defense-up")>]
[<TestCase(778, "weapon", "single-hit b", "outerplane-speed-up")>]
[<TestCase(789, "weapon", "single-hit b", "outerplane-effect-resistance")>]
[<TestCase(1802, "accessory", "single-hit b", "outerplane-effectiveness-up")>]
let ordinaryGearConditionalBuffsDoNotGrantOnWrongAction id slot action status =
    let result = load (rank slot id 4) action "" "" |> Scenario.run |> ok
    eq false (has "a" status result.State)
    eq false (has "h" status result.State)

[<Test>]
let ordinaryGearKillBuffPairUsesOneApplicationAndLivingOwner () =
    let result = load (rank "weapon" 786 4) "single-hit b" "" "(hp 1)" |> Scenario.run |> ok
    eq [Some 1] (durations "a" "outerplane-attack-up" result.State)
    eq [Some 1] (durations "a" "outerplane-debuff-immunity" result.State)
    eq false (has "h" "outerplane-attack-up" result.State)

[<Test>]
let ordinaryGearTurnStartCriticalDamageRequiresDebuff () =
    let scenario withDebuff =
        let extra = if withDebuff then """
(status gear-test-down (category debuff) (duration owner_turn_end 2) (stacking refresh_duration))
(unit afflictor (stats (speed 1) (max_hp 100))
 (passive (trigger test entered_battle owner 1 (targets enemies (apply gear-test-down))))
 (skill wait (input_targets none)))""" else ""
        let enemy = if withDebuff then "afflictor" else "dummy"
        fixture + extra + $"""
         (scenario (seed 7) (max_turns 1)
          (fighter a gear-owner blue (gauge 100) (equipment (outerplane-accessory-1765 (breakthrough 4))))
          (fighter b {enemy} red)
          (act a support))"""
        |> fun source -> Dsl.loadMany ["gear-start.battle", source] |> ok |> Scenario.run |> ok
    eq true (has "a" "outerplane-critical-damage-up" (scenario true).State)
    eq false (has "a" "outerplane-critical-damage-up" (scenario false).State)

[<TestCase("area-hit a", true)>]
[<TestCase("single-hit a", false)>]
let ordinaryGearAreaDefenseRespondsOnlyToEnemyAreaHit action expected =
    let source = fixture + $"""
     (scenario (seed 7) (max_turns 1)
      (fighter a dummy blue (equipment (outerplane-accessory-1799 (breakthrough 4))))
      (fighter x gear-owner red (gauge 100))
      (act x {action}))"""
    let result = Dsl.loadMany ["gear-defense.battle", source] |> ok |> Scenario.run |> ok
    eq expected (has "a" "outerplane-defense-up" result.State)

[<Test>]
let ordinaryGearStatusRegistrationMatchesAllEquivalentIdsAndWrongSlots () =
    let rows = NormalEquipmentPassives.Definitions |> Seq.filter (fun r ->
        r.Effect = NormalEquipmentEffect.Scorching || r.Effect = NormalEquipmentEffect.Hunt
        || r.Effect = NormalEquipmentEffect.Incision || r.Effect = NormalEquipmentEffect.VanityDetermination
        || r.Effect = NormalEquipmentEffect.ArchmonidesExpansion)
    eq 36 (rows |> Seq.sumBy (fun row -> row.DefinitionIds.Count))
    for row in rows do
        for id in row.DefinitionIds do
            for tier in 0..4 do eq true (NormalEquipmentPassives.Supports(row.Slot,id,System.Nullable tier))
            eq false (NormalEquipmentPassives.Supports((if row.Slot = "weapon" then "accessory" else "weapon"), id, System.Nullable 4))


[<TestCase(780, "weapon", false, "single-hit")>]
[<TestCase(1792, "accessory", true, "single-hit")>]
[<TestCase(1491, "accessory", true, "evade-test")>]
let ordinaryGearPenetrationHasThirtyPercentExactAtTierFour id slot incoming hitSkill =
    let equipment = rank slot id 4
    let source =
        if incoming then
            fixture + $"""
             (scenario (seed 7) (max_turns 1)
              (fighter a dummy blue {equipment})
              (fighter x gear-owner red (gauge 100)))"""
        else
            fixture + $"""
             (scenario (seed 7) (max_turns 1)
              (fighter a gear-owner blue (gauge 100) {equipment})
              (fighter x dummy red))"""
    let scenario = Dsl.loadMany ["gear-pierce.battle", source] |> ok
    let policies =
        if incoming then [{ Scope=PolicyScope.Actor "x"; Policy=ActionPolicy.Fixed { SkillId=hitSkill; BurstLevel=0; Targets=["a"] }}]
        else [{ Scope=PolicyScope.Actor "a"; Policy=ActionPolicy.Fixed { SkillId="single-hit"; BurstLevel=0; Targets=["x"] }}]
    let goal = { Scope=EvaluationScope.Final; InWindow=(fun _ -> true); Predicate=(fun v -> has "a" "outerplane-penetration-up" v.State) }
    let metric (view: EvaluationContext) = if has "a" "outerplane-penetration-up" view.State then 1m else 0m
    let exact =
        { Settings={ SearchSettings.Default with Policies=policies }
          Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits={ MaxDepth=1; MaxNodes=None }
          Budget={ MaxAttempts=None; MaxSplits=None }; Goal=goal; Constraints=[]; Metric=metric; RetainLeaves=false }
    eq [(0m,Rational.ofDecimal 0.7m);(1m,Rational.ofDecimal 0.3m)] (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution

[<Test>]
let ordinaryGearZeroDamageContactDoesNotGrantHitBuff () =
    let source = fixture + """
     (status test-invulnerable (category buff) (interceptor incoming 0 (block)))
     (unit guarded (stats (speed 1) (max_hp 10000))
      (passive (trigger enter entered_battle owner 1 (targets self (apply test-invulnerable))))
      (skill wait (input_targets none)))
     (scenario (seed 7) (max_turns 1)
      (fighter a guarded blue (equipment (outerplane-accessory-1792 (breakthrough 4))))
      (fighter x gear-owner red (gauge 100))
      (act x single-hit a))"""
    let result = Dsl.loadMany ["gear-miss.battle", source] |> ok |> Scenario.run |> ok
    eq false (has "a" "outerplane-penetration-up" result.State)
    let activated = result.Events |> List.exists (function
        | EffectActivated t when t.TriggerId = Some "equipment/outerplane-accessory-1792/passive" -> true
        | _ -> false)
    eq false activated

[<TestCase(0, 1)>]
[<TestCase(4, 2)>]
let ordinaryGearDefenseIntervalUsesOwnerConsumedTurns tier expected =
    let gear = rank "accessory" 1799 tier
    let source = fixture + $"""
     (scenario (seed 7) (max_turns 3)
      (fighter a gear-owner blue (gauge 99) {gear})
      (fighter x gear-owner red (gauge 100))
      (act x area-hit a) (act a support) (act x area-hit a))"""
    let result = Dsl.loadMany ["gear-interval.battle", source] |> ok |> Scenario.run |> ok
    let activated = result.Events |> List.filter (function
        | EffectActivated t when t.TriggerId = Some "equipment/outerplane-accessory-1799/passive" -> true
        | _ -> false)
    eq expected activated.Length

let private entrySource seed equipment turns actions targetFields =
    fixture + $"""
      (scenario (seed {seed}) (max_turns {turns})
       (fighter a gear-owner blue (gauge 99) (effectiveness 10000) (critical_rate 0.1) {equipment})
       (fighter h gear-owner blue (gauge 100))
       (fighter b dummy red (critical_damage 1.5) {targetFields})
       (fighter d dummy red (critical_damage 1.5))
       (fighter c dummy red (immunity debuff))
       {actions})"""
let private entryScenario seed equipment turns actions fields =
    entrySource seed equipment turns actions fields |> Dsl.load "entry-gear.battle" |> ok
let private stat id key (result: ScenarioResult) =
    EffectiveStats.value result.State result.State.Units[id] key

[<TestCase(0,375)>]
[<TestCase(1,468)>]
[<TestCase(2,562)>]
[<TestCase(3,656)>]
[<TestCase(4,750)>]
let entryCalmMindHasIndependentExactTierChances tier permille =
    let scenario = entryScenario 7 ( rank "accessory" 1655 tier) 1 "(act h support)" ""
    let r = Scenario.run scenario |> ok
    for statusId in ["outerplane-critical-up"; "outerplane-effectiveness-up"] do
        let attempt = application statusId r.Events |> List.exactlyOne
        eq "a" attempt.TargetId
        eq (Some(Rational.ofDecimal(decimal permille / 1000m))) attempt.ActivationRate
        eq false attempt.ChecksResistance
    let policies = [{ Scope=PolicyScope.Actor "h"; Policy=ActionPolicy.Fixed { SkillId="support"; BurstLevel=0; Targets=[] }}]
    let count (view: EvaluationContext) = ["outerplane-critical-up";"outerplane-effectiveness-up"] |> List.filter (fun id -> has "a" id view.State) |> List.length
    let p = decimal permille / 1000m
    let exact =
        { Settings={SearchSettings.Default with Policies=policies}
          Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits={MaxDepth=1;MaxNodes=None}; Budget={MaxAttempts=None;MaxSplits=None}
          Goal={ Scope=EvaluationScope.Final; InWindow=(fun _ -> true); Predicate=(fun v -> count v = 2) }
          Constraints=[]; Metric=(fun v -> decimal (count v)); RetainLeaves=false }
    eq [(0m,Rational.ofDecimal ((1m-p)*(1m-p))); (1m,Rational.ofDecimal (2m*p*(1m-p))); (2m,Rational.ofDecimal (p*p))]
        (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution

[<Test>]
let scornUsesTargetSpecificActivationAndResistance () =
    let states = [0..39] |> List.map (fun seed ->
        entryScenario seed (rank "accessory" 1783 4) 1 "(act h support)" "(resilience 20000)"
        |> Scenario.run |> ok)
    for r in states do
        let attempts = application "outerplane-critical-damage-down" r.Events
        eq 3 attempts.Length
        let b = attempts |> List.find (fun a -> a.TargetId = "b")
        let d = attempts |> List.find (fun a -> a.TargetId = "d")
        let c = attempts |> List.find (fun a -> a.TargetId = "c")
        eq ImmuneApplication c.Result
        eq (Some(Rational.ofDecimal 0.75m)) b.ActivationRate
        eq (Some(Rational.ofDecimal 0.75m)) d.ActivationRate
        if b.Result <> ActivationFailed then eq (Some(Rational.tryCreate 1I 101I |> Option.get)) b.ResistancePassRate
        eq (if d.Result = PassedApplication then Rational.ofInt 1 else Rational.ofDecimal 1.5m) (stat "d" CriticalDamageStat r)
        if d.Result = PassedApplication then eq [Some 1] (durations "d" "outerplane-critical-damage-down" r.State)
        eq false (has "h" "outerplane-critical-damage-down" r.State)
    eq true (states |> List.exists(fun r -> has "d" "outerplane-critical-damage-down" r.State))
    eq true (states |> List.exists(fun r -> not(has "d" "outerplane-critical-damage-down" r.State)))
    eq true (states |> List.exists(fun r -> application "outerplane-critical-damage-down" r.Events |> List.exists(fun a -> a.Result = ResistedApplication)))

[<Test>]
let calmMindAliasesApplyBeforeOwnerFirstActionAndExpire () =
    let trySeed id seed =
        entryScenario seed (rank "accessory" id 4) 1 "(act h support)" "" |> Scenario.run |> ok
    let seed = [0..20] |> List.find(fun seed -> let r = trySeed 1767 seed in has "a" "outerplane-critical-up" r.State && has "a" "outerplane-effectiveness-up" r.State)
    for id in [1017;1167;1317;1467;1617;1655;1767;93071;93072;93073] do
        let r = trySeed id seed
        // Same source mechanics; exact random stream is independent of item ID.
        eq (Rational.ofDecimal 0.6m) (stat "a" CriticalRateStat r)
        eq (Rational.ofInt 10100) (stat "a" EffectivenessStat r)
        eq [Some 1] (durations "a" "outerplane-critical-up" r.State)
        eq [Some 1] (durations "a" "outerplane-effectiveness-up" r.State)
    let after = entryScenario seed (rank "accessory" 1767 4) 2 "(act h support) (act a support)" "" |> Scenario.run |> ok
    eq false (has "a" "outerplane-critical-up" after.State)
    eq false (has "a" "outerplane-effectiveness-up" after.State)
    let plain = entryScenario seed "" 1 "(act h support)" "" |> Scenario.run |> ok
    eq (Rational.ofDecimal 0.1m) (stat "a" CriticalRateStat plain)
    eq (Rational.ofInt 10000) (stat "a" EffectivenessStat plain)

[<TestCase(1652, "outerplane-effectiveness-up", "outerplane-defense-up")>]
[<TestCase(1799, "outerplane-defense-up", "outerplane-effectiveness-up")>]
let rawAreaHitBuffsUseDifferentStats id expected forbidden =
    let equipment = rank "accessory" id 4
    let source = fixture + $"""
     (scenario (seed 7) (max_turns 1)
      (fighter a dummy blue {equipment})
      (fighter x gear-owner red (gauge 100))
      (act x area-hit a))"""
    let result = Dsl.load "raw-gear-stat.battle" source |> ok |> Scenario.run |> ok
    eq [Some 1] (durations "a" expected result.State)
    eq false (has "a" forbidden result.State)

[<TestCase(false)>]
[<TestCase(true)>]
let scornExpiresOrCanBeDispelled dispel =
    let effect = if dispel then "(effect clear (targets self (clear_debuffs 1)))" else ""
    let results = [0..20] |> List.map(fun seed ->
        let source = fixture + $"""
         (unit cleanser (stats (speed 100) (max_hp 20000) (critical_damage 1.5))
          (skill clean (input_targets none) {effect}))
         (scenario (seed {seed}) (max_turns 1)
          (fighter a gear-owner blue (equipment (outerplane-accessory-1783 (breakthrough 4))) (effectiveness 10000))
          (fighter b cleanser red (gauge 100))
          (act b clean))"""
        Dsl.load "gear-dispel-expiry.battle" source |> ok |> Scenario.run |> ok)
    let r = results |> List.find(fun r -> application "outerplane-critical-damage-down" r.Events
                                          |> List.exists(fun a -> a.Result = PassedApplication))
    let removals = r.Events |> List.choose(function
        | StatusRemoved("b", "outerplane-critical-damage-down", _, reason) -> Some reason
        | _ -> None)
    eq [if dispel then Dispelled else Expired] removals
    eq (Rational.ofDecimal 1.5m) (stat "b" CriticalDamageStat r)

[<Test>]
let scornExactTargetsHaveIndependentProbabilityMass () =
    let scenario = entryScenario 7 (rank "accessory" 1783 4) 1 "(act h support)" ""
    let count (view: EvaluationContext) = ["b";"d"] |> List.filter(fun id -> has id "outerplane-critical-damage-down" view.State) |> List.length
    let policies = [{ Scope=PolicyScope.Actor "h"; Policy=ActionPolicy.Fixed { SkillId="support"; BurstLevel=0; Targets=[] }}]
    let exact =
        { Settings={SearchSettings.Default with Policies=policies}
          Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits={MaxDepth=1;MaxNodes=None}; Budget={MaxAttempts=None;MaxSplits=None}
          Goal={Scope=EvaluationScope.Final; InWindow=(fun _ -> true); Predicate=(fun v -> count v = 2)}
          Constraints=[]; Metric=(fun v -> decimal(count v)); RetainLeaves=false }
    eq [(0m,Rational.ofDecimal 0.0625m);(1m,Rational.ofDecimal 0.375m);(2m,Rational.ofDecimal 0.5625m)]
        (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution

let private shieldValues status events =
    events |> List.choose (function
        | StatusApplied(target, _, value) when value.Definition.Id = status -> Some(target, value.Value)
        | StatusReplaced(target, _, _, value) when value.Definition.Id = status -> Some(target, value.Value)
        | _ -> None)

[<TestCase(0, 3000)>]
[<TestCase(1, 3740)>]
[<TestCase(2, 4500)>]
[<TestCase(3, 5240)>]
[<TestCase(4, 6000)>]
let resonanceUsesReceiverMaximumHpAndLowestRatio tier amount =
    let gear = rank "weapon" 768 tier
    let source = fixture + $"""
      (scenario (seed 7) (max_turns 1)
       (fighter a gear-owner blue (gauge 100) (max_hp 10000) (hp 4000) {gear})
       (fighter h dummy blue (hp 6000))
       (fighter b dummy red)
       (act a single-hit b))"""
    let result = Dsl.loadMany ["resonance.battle",source] |> ok |> Scenario.run |> ok
    eq [("h", Rational.ofInt amount)] (shieldValues "outerplane-normal-gear-resonance" result.Events)
    eq [Some 1] (durations "h" "outerplane-normal-gear-resonance" result.State)

[<TestCase("area-hit b")>]
[<TestCase("support")>]
let resonanceDoesNotTriggerForAreaOrSupport action =
    let result = load (rank "weapon" 92143 4) action "" "" |> Scenario.run |> ok
    eq [] (shieldValues "outerplane-normal-gear-resonance" result.Events)

let private counterFixture = """
(unit counter-owner (stats (speed 1) (max_hp 20000) (attack 1000) (defense 0))
 (passive (trigger reply attack_contact enemy (per_action 1) (target owner) (counter_basic)))
 (skill hit (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000))))))
"""

[<TestCase(0, 500)>]
[<TestCase(1, 650)>]
[<TestCase(2, 700)>]
[<TestCase(3, 850)>]
[<TestCase(4, 1000)>]
let vanguardUsesCounterAndCasterEffectiveAttack tier amount =
    let gear = rank "accessory" 1786 tier
    let source = fixture + counterFixture + $"""
      (scenario (seed 7) (max_turns 2)
       (fighter a gear-owner red (gauge 100))
       (fighter h counter-owner blue {gear})
       (act a single-hit h) (act a single-hit h))"""
    let result = Dsl.loadMany ["vanguard.battle",source] |> ok |> Scenario.run |> ok
    eq [("h", Rational.ofInt amount)] (shieldValues "outerplane-normal-gear-vanguard" result.Events)

[<Test>]
let vanguardDoesNotTriggerForOrdinarySkill () =
    let result = load (rank "accessory" 93443 4) "single-hit b" "" "" |> Scenario.run |> ok
    eq [] (shieldValues "outerplane-normal-gear-vanguard" result.Events)

let private precisionFixture = """
(status long-boon (category buff) (duration owner_turn_end 20))
(status eternal-boon (category buff) (duration permanent))
(status short-curse (category debuff) (duration owner_turn_end 20))
(unit precision-owner (stats (speed 100) (max_hp 10000) (attack 1))
 (passive (trigger begin entered_battle owner 1
  (each self (apply long-boon) (apply eternal-boon) (apply short-curse))))
 (skill area (input_targets enemies 1) (skill_class attack) (damage_policy area allow_revival)
  (effect hit (targets enemies (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill single (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill wait (input_targets none) (skill_class non_attack)))
"""

[<TestCase(0, 2)>]
[<TestCase(1, 2)>]
[<TestCase(2, 2)>]
[<TestCase(3, 3)>]
[<TestCase(4, 6)>]
let wrathPrecisionExtendsOnlyFiniteBuffsAtOwnerTurnIntervals tier expected =
    let gear = rank "weapon" 788 tier
    let actions = List.replicate 6 "(act a area b)" |> String.concat " "
    let source = fixture + precisionFixture + $"""
      (scenario (seed 7) (max_turns 6)
       (fighter a precision-owner blue (gauge 100) {gear})
       (fighter b dummy red)
       {actions})"""
    let result = Dsl.loadMany ["precision.battle",source] |> ok |> Scenario.run |> ok
    let extended = result.Events |> List.choose (function StatusDurationExtended("a", id, _, _) -> Some id | _ -> None)
    eq (List.replicate expected "long-boon") extended

[<TestCase("single b")>]
[<TestCase("wait")>]
let wrathPrecisionExcludesNonAreaActions action =
    let gear = rank "weapon" 92323 4
    let source = fixture + precisionFixture + $"""
      (scenario (seed 7) (max_turns 1)
       (fighter a precision-owner blue (gauge 100) {gear})
       (fighter b dummy red)
       (act a {action}))"""
    let result = Dsl.loadMany ["precision.battle",source] |> ok |> Scenario.run |> ok
    eq [] (result.Events |> List.choose (function StatusDurationExtended(_, id, _, _) -> Some id | _ -> None))

[<Test>]
let shieldAndDurationRegistrationUsesAllExactAliases () =
    let rows = NormalEquipmentPassives.Definitions |> Seq.filter (fun r ->
         r.Effect = NormalEquipmentEffect.Resonance || r.Effect = NormalEquipmentEffect.Vanguard || r.Effect = NormalEquipmentEffect.WrathPrecision)
    eq 25 (rows |> Seq.sumBy (fun row -> row.DefinitionIds.Count))
    for row in rows do
        for id in row.DefinitionIds do
            for tier in 0..4 do eq true (NormalEquipmentPassives.Supports(row.Slot, id, System.Nullable tier))
            eq false (NormalEquipmentPassives.Supports((if row.Slot = "weapon" then "accessory" else "weapon"), id, System.Nullable 4))

[<Test>]
let resonanceRefreshesSameFamilyWithoutDuplicatingShield () =
    let source = fixture + """
      (scenario (seed 7) (max_turns 2)
       (fighter a gear-owner blue (gauge 100) (hp 6000)
        (equipment (outerplane-weapon-768 (breakthrough 4)) (outerplane-accessory-1784 (breakthrough 4))))
       (fighter x gear-owner blue (gauge 99) (equipment (outerplane-weapon-92143 (breakthrough 4))))
       (fighter b dummy red)
       (act a single-hit b) (act x single-hit b))"""
    let result = Dsl.loadMany ["resonance-refresh.battle",source] |> ok |> Scenario.run |> ok
    eq [("a", Rational.ofInt 6000);("a", Rational.ofInt 6000)] (shieldValues "outerplane-normal-gear-resonance" result.Events)
    eq 1 result.State.Units["a"].Statuses["outerplane-normal-gear-resonance"].Length

[<TestCase(654, "outerplane-taunt")>]
[<TestCase(777, "outerplane-stun")>]
let skillFinishWeaponAttemptsOnceAfterTheFinalContact id status =
    let result = load (rank "weapon" id 4) "double-hit b" "" "" |> Scenario.run |> ok
    let contacts = result.Events |> List.indexed |> List.choose (function i, AttackHit _ -> Some i | _ -> None)
    let checks = result.Events |> List.indexed |> List.choose (function
        | i, EffectApplicationChecked r when r.Kind = StatusEffect status -> Some(i, r)
        | _ -> None)
    eq 2 contacts.Length
    eq 1 checks.Length
    let index, check = checks.Head
    eq true (index > List.last contacts)
    eq "b" check.TargetId
    eq (Some (Rational.ofDecimal 0.3m)) check.ActivationRate

[<TestCase("two-target-hit b", "")>]
[<TestCase("area-hit b", "")>]
[<TestCase("single-hit b", "(hp 1)")>]
let skillFinishWeaponSkipsMultiTargetAreaAndDeadTargets action fields =
    let result = load (rank "weapon" 777 4) action "" fields |> Scenario.run |> ok
    eq [] (application "outerplane-stun" result.Events)

[<Test>]
let skillFinishWeaponUsesAutomaticallyResolvedTargetAndRespectsImmunity () =
    let result = load (rank "weapon" 777 4) "auto-hit" "" "" |> Scenario.run |> ok
    eq ["b"] (application "outerplane-stun" result.Events |> List.map _.TargetId)
    let immune = load (rank "weapon" 777 4) "single-hit c" "" "" |> Scenario.run |> ok
    eq [ImmuneApplication] (application "outerplane-stun" immune.Events |> List.map _.Result)

[<Test>]
let derisionAppliesBeforeTheFirstHitAndClampsAndRespectsImmunity () =
    let result = load (rank "weapon" 770 4) "area-hit b" "" "(ap 20)" |> Scenario.run |> ok
    let ap = result.Events |> List.findIndex (function ActionPointsChanged("b",20,0) -> true | _ -> false)
    let hit = result.Events |> List.findIndex (function AttackHit _ -> true | _ -> false)
    eq true (ap < hit)
    let checks = result.Events |> List.choose (function
        | EffectApplicationChecked check when check.Kind = ActionPointReduction -> Some(check.TargetId, check.Result)
        | _ -> None)
    eq [("b", PassedApplication); ("c", PassedApplication)] checks
    let warded = fixture + $"""
      (status ap-ward (immunity ap_reduction))
      (unit warded (stats (max_hp 2000) (speed 1)) (skill wait)
       (passive (trigger ward entered_battle owner 1 (targets self (apply ap-ward)))))
      (scenario (seed 7) (max_turns 1)
       (fighter a gear-owner blue (gauge 100) {rank "weapon" 770 4})
       (fighter b warded red (ap 20)) (act a single-hit b))"""
    let immune = Dsl.loadMany ["derision-ward.battle", warded] |> ok |> Scenario.run |> ok
    eq 20 immune.State.Units["b"].ActionPoints
    let resisted = load (rank "weapon" 770 4) "single-hit b" "" "(ap 20) (resilience 1000000)" |> Scenario.run |> ok
    eq 20 resisted.State.Units["b"].ActionPoints
    let unarmed = load "" "area-hit b" "" "(ap 20)" |> Scenario.run |> ok
    eq 20 unarmed.State.Units["b"].ActionPoints

[<Test>]
let aggressionRechargesAfterTwoOwnerTurnsAndUsesActualRange () =
    let source = fixture + $"""
      (scenario (seed 7) (max_turns 3)
       (fighter a gear-owner blue (gauge 100) {rank "weapon" 781 4})
       (fighter b dummy red) (fighter c dummy red)
       (act a single-hit b) (act a single-hit b) (act a single-hit b))"""
    let result = Dsl.loadMany ["aggression.battle", source] |> ok |> Scenario.run |> ok
    let boundaries = result.Events |> List.choose (function
        | ActionStarted action when action.ActorId = "a" -> Some "start"
        | StatusApplied("a","outerplane-defense-up",_) -> Some "defense"
        | SkillUsed trace when trace.Action.ActorId = "a" -> Some "skill"
        | _ -> None)
    eq ["start";"defense";"skill";"start";"skill";"start";"defense";"skill"] boundaries
    let multi = load (rank "weapon" 781 4) "two-target-hit b" "" "" |> Scenario.run |> ok
    eq false (has "a" "outerplane-defense-up" multi.State)

[<Test>]
let precisionChangesResistanceForTheSameAreaAttack () =
    let run equipment =
        let definitions = """
          (status check (category debuff) (duration owner_turn_end 2))
          (unit attacker (stats (speed 100) (max_hp 2000))
           (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
            (effect hit (targets enemies (damage 10)))
            (effect weak (each enemies (attempt check skip normal check (apply check))))))
          (unit dummy (stats (max_hp 2000) (speed 1)) (skill wait))
        """
        let source = definitions + $"""
          (scenario (seed 7) (max_turns 1)
           (fighter a attacker blue (gauge 100) {equipment})
           (fighter b dummy red (resilience 100))
           (act a area))"""
        Dsl.loadMany ["precision.battle", source] |> ok |> Scenario.run |> ok
    let checks = [run ""; run (rank "weapon" 783 4)] |> List.map (fun result -> (application "check" result.Events).Head)
    eq (Some (Rational.ofInt 0)) checks[0].Effectiveness
    eq (Some (Rational.ofInt 100)) checks[1].Effectiveness
    eq PassedApplication checks[1].Result

[<Test>]
let commonStunAndTauntAreRemovedWhenTheCasterDies () =
    let statuses =
        ["outerplane-taunt"; "outerplane-stun"] |> List.map (fun id ->
            let path = System.IO.Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane/statuses", id + ".battle")
            path, System.IO.File.ReadAllText path)
    let source = """
      (unit caster (stats (speed 100) (max_hp 100))
       (skill apply-both (input_targets enemies 1)
        (effect debuffs (each chosen (apply outerplane-taunt) (apply outerplane-stun)))
        (effect self-cost (targets self (defeat self-cost)))))
      (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait))
      (scenario (seed 7) (max_turns 1)
       (fighter a caster blue (gauge 100)) (fighter ally dummy blue) (fighter b dummy red)
       (act a apply-both b))"""
    let result = Dsl.loadMany (statuses @ ["common-control.battle",source]) |> ok |> Scenario.run |> ok
    eq ["outerplane-stun"; "outerplane-taunt"]
        (result.Events |> List.choose (function StatusRemoved("b",id,_,SourceDeath) -> Some id | _ -> None) |> List.sort)

[<TestCase(777, "outerplane-stun", false)>]
[<TestCase(781, "outerplane-defense-up", false)>]
[<TestCase(783, "outerplane-effectiveness-up", true)>]
let allEnemyAttackRetainsAreaWhenOnlyOneEnemyRemains id status granted =
    let source = $"""
      (unit attacker (stats (speed 100) (max_hp 2000))
       (skill area (slot 1) (input_targets none) (effect hit (targets enemies (damage 10)))))
      (unit dummy (stats (max_hp 2000) (speed 1)) (skill wait))
      (scenario (seed 7) (max_turns 1)
       (fighter a attacker blue (gauge 100) {rank "weapon" id 4})
       (fighter b dummy red) (act a area))"""
    let result = Dsl.loadMany ["single-survivor-area.battle", source] |> ok |> Scenario.run |> ok
    eq granted (has "a" status result.State)
    eq [] (application status result.Events)

[<TestCase("one", true)>]
[<TestCase("team", false)>]
let aggressionRecognizesAutomaticallyTargetedSupport action granted =
    let source = $"""
      (unit supporter (stats (speed 100) (max_hp 2000))
       (skill one (skill_class non_attack) (input_targets none) (effect heal (targets (lowest other_allies hp_ratio) (heal 10))))
       (skill team (skill_class non_attack) (input_targets none) (effect heal (targets allies (heal 10)))))
      (unit dummy (stats (max_hp 2000) (speed 1)) (skill wait))
      (scenario (seed 7) (max_turns 1)
       (fighter a supporter blue (gauge 100) {rank "weapon" 781 4})
       (fighter p dummy blue (hp 100)) (fighter b dummy red) (act a {action}))"""
    let result = Dsl.loadMany ["automatic-support.battle", source] |> ok |> Scenario.run |> ok
    eq granted (has "a" "outerplane-defense-up" result.State)

[<TestCase("chain", "ChainMember")>]
[<TestCase("dual", "Assist")>]
let derisionSkipsChainAndDualButWorksOnTheOrdinaryAttack action expectedKind =
    let equipment = rank "weapon" 770 4
    let source = $"""
      (unit attacker (stats (speed 100) (max_hp 2000))
       (skill chain (input_targets enemies 1) (chain_cost 10)
        (effect hit (targets chosen (damage 10)))
        (effect join (targets other_allies (chain_member joined))))
       (skill dual (input_targets enemies 1)
        (effect hit (targets chosen (damage 10)))
        (effect join (targets other_allies (assist)))))
      (unit partner (stats (speed 1) (max_hp 2000))
       (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 10))))
       (skill joined (selectable false) (input_targets enemies 1) (effect hit (targets chosen (damage 10)))))
      (unit dummy (stats (max_hp 2000) (speed 1)) (skill wait))
      (scenario (seed 7) (max_turns 1) (team_cp blue 10)
       (fighter a attacker blue (gauge 100) (effectiveness 500) {equipment})
       (fighter p partner blue (effectiveness 500) {equipment})
       (fighter b dummy red (ap 100)) (act a {action} b))"""
    let result = Dsl.loadMany ["derision-automatic.battle", source] |> ok |> Scenario.run |> ok
    eq true (result.Events |> List.exists (function
        | SkillUsed trace -> trace.Action.ActorId = "p" && string trace.Action.Kind = expectedKind
        | _ -> false))
    eq (if action = "chain" then 100 else 70) result.State.Units["b"].ActionPoints
