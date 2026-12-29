module BattleLab.Dsl.NormalEquipmentSurvivalTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Outerplane
open NUnit.Framework

let private fixture = """
(status fixture-lock (category debuff) (block_buffs new refresh stack extend))
(status fixture-loyalty (category unique) (dispellable false)
 (ends_on_holder_death true) (interceptor other_ally_incoming 0 (share_by_max_hp 35%)))
(status fixture-cap (category unique) (interceptor incoming 0 (request_cap 500)))
(unit attacker (stats (speed 1000) (max_hp 10000) (attack 1000) (defense 0))
 (skill hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill kill (input_targets enemies 1) (effect hit (targets chosen (damage 20000))))
 (skill extinct (input_targets enemies 1) (damage_policy single block_revival)
  (effect hit (targets chosen (integer_damage 20000 normal (attack_rate 1000 1000)))))
 (skill defeat (input_targets enemies 1) (effect hit (targets chosen (defeat fixture))))
 (skill clear (input_targets enemies 1) (effect hit (targets chosen (clear_buffs 1))))
 (skill area (input_targets none) (damage_policy area allow_revival)
  (effect hit (targets enemies (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill raise (input_targets none) (effect revive (targets (life enemies dead) (revive 1000))))
 (skill wait (input_targets none) (skill_class non_attack)))
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0))
 (skill wait (input_targets none) (skill_class non_attack)))
(unit loyal (stats (speed 1) (max_hp 10000) (defense 0))
 (passive (trigger entry entered_battle owner 1 (targets self (apply fixture-loyalty))))
 (skill wait (input_targets none)))
(unit capped (stats (speed 1) (max_hp 10000) (defense 0))
 (passive (trigger entry entered_battle owner 1 (targets self (apply fixture-cap))))
 (skill wait (input_targets none)))
(unit blocker (stats (speed 1) (max_hp 10000))
 (passive (trigger entry entered_battle owner 1 (targets enemies (apply fixture-lock))))
 (skill wait (input_targets none)))
(unit alternate (stats (speed 1) (max_hp 10000))
 (passive (trigger revive death any (per_battle 1) (target owner) (kind death_reaction)
    (eligibility dead false false true) (targets (life self dead) (revive 100))))
 (skill wait (input_targets none)))
"""
let private gear id tier = $"(equipment (outerplane-accessory-{id} (breakthrough {tier})))"
let private scenario seed turns fighters actions =
    Dsl.load "normal-gear-survival.battle" (fixture + $"""
      (scenario (seed {seed}) (max_turns {turns}) {fighters} {actions})""") |> ok
let private run turns fighters actions = scenario 7 turns fighters actions |> Scenario.run |> ok
let private hp id (result: ScenarioResult) = result.State.Units[id].Hp
let private shield = "outerplane-normal-gear-splendor"
let private value id (result: ScenarioResult) =
    result.State.Units[id].Statuses |> Map.tryFind shield
    |> Option.map (List.head >> _.Value)
let private shared events =
    events |> List.choose (function DamageShared r -> Some(r.SharedWith, r.Shared) | _ -> None)
let private revivals events = events |> List.choose (function Revived id -> Some id | _ -> None)
let private exactValue inputs id skill targets metric success =
    let policy = [{ Scope=PolicyScope.Actor id; Policy=ActionPolicy.Fixed { SkillId=skill; BurstLevel=0; Targets=targets }}]
    let exact =
        { Settings={ SearchSettings.Default with Policies=policy }
          Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits={MaxDepth=1;MaxNodes=None}; Budget={MaxAttempts=None;MaxSplits=None}
          Goal={Scope=EvaluationScope.Final;InWindow=(fun _ -> true);Predicate=success}
          Constraints=[];Metric=metric;RetainLeaves=false }
    (ExactAnalysis.run exact inputs |> ok).Summary.Value.Distribution

[<TestCase(0,500)>]
[<TestCase(1,625)>]
[<TestCase(2,750)>]
[<TestCase(3,875)>]
[<TestCase(4,1000)>]
let splendorExactAllTierChances tier chance =
    for id in [1654; 1782] do
        let source = $"(fighter a dummy blue {gear id tier}) (fighter e attacker red (gauge 100))"
        let inputs = scenario 7 1 source ""
        let hasShield (v: EvaluationContext) = Map.containsKey shield v.State.Units["a"].Statuses
        let actual = exactValue inputs "e" "wait" [] (fun v -> if hasShield v then 2500m else 0m) hasShield
        let p = decimal chance / 1000m
        let expected = [ if p < 1m then yield 0m,Rational.ofDecimal(1m-p)
                         yield 2500m,Rational.ofDecimal p ]
        eq expected actual

[<Test>]
let splendorAbsorbsFirstNormalHitAndExpiresAfterHolderTurn () =
    let fighters = $"(fighter a dummy blue (gauge 99) (speed 100) {gear 1782 4}) (fighter e attacker red (gauge 100))"
    let first = run 1 fighters "(act e hit a)"
    eq 10000 (hp "a" first)
    eq (Some(Rational.ofInt 1500)) (value "a" first)
    let full = run 2 fighters "(act e hit a) (act a wait)"
    eq None (value "a" full)
    eq true (full.Events |> List.exists (function StatusRemoved("a", id, _, Expired) when id=shield -> true | _ -> false))
    let unarmed = run 1 (fighters.Replace(gear 1782 4, "")) "(act e hit a)"
    eq 9000 (hp "a" unarmed)

[<Test>]
let splendorProtectiveStatusCanBeDispelledOrBlocked () =
    let normal = run 1 $"(fighter a dummy blue {gear 1782 4}) (fighter e attacker red (gauge 100))" "(act e clear a)"
    eq None (value "a" normal)
    eq true (normal.Events |> List.exists(function StatusRemoved("a",id,_,Dispelled) when id=shield -> true | _ -> false))
    let blocked = run 1 $"(fighter lock blocker red) (fighter a dummy blue {gear 1782 4}) (fighter e attacker red (gauge 100))" "(act e hit a)"
    eq None (value "a" blocked)
    eq 9000 (hp "a" blocked)

[<TestCase(0,500,1500)>]
[<TestCase(1,625,1850)>]
[<TestCase(2,750,2200)>]
[<TestCase(3,875,2600)>]
[<TestCase(4,1000,3000)>]
let reincarnationExactAtEveryTier tier chance restored =
    let inputs = scenario 7 1 $"(fighter a dummy blue {gear 1769 tier}) (fighter e attacker red (gauge 100))" ""
    let metric (v: EvaluationContext) = decimal v.State.Units["a"].Hp
    let actual = exactValue inputs "e" "kill" ["a"] metric (fun v -> metric v > 0m)
    let p = decimal chance / 1000m
    let expected = [ if p < 1m then yield 0m,Rational.ofDecimal(1m-p)
                     yield decimal restored,Rational.ofDecimal p ]
    eq expected actual

[<Test>]
let reincarnationRunsOnceAfterConfirmedDeathWithoutPreventingWipe () =
    let fighters = $"(fighter a dummy blue {gear 1769 4}) (fighter e attacker red (gauge 100))"
    let once = run 1 fighters "(act e kill a)"
    eq 3000 (hp "a" once)
    eq ["a"] (revivals once.Events)
    eq false once.State.Units["a"].IsDead
    let twice = run 2 fighters "(act e kill a) (act e kill a)"
    eq 0 (hp "a" twice)
    eq ["a"] (revivals twice.Events)
    eq true twice.State.Units["a"].IsDead

[<Test>]
let reincarnationDirectDefeatAndRevivalProhibitionReuseLifeContract () =
    let fighters = $"(fighter a dummy blue {gear 1769 4}) (fighter e attacker red (gauge 100))"
    let defeat = run 1 fighters "(act e defeat a)"
    eq 3000 (hp "a" defeat)
    let blocked = run 1 fighters "(act e extinct a)"
    eq 0 (hp "a" blocked)
    eq [] (revivals blocked.Events)
    eq true (blocked.Events |> List.exists(function RevivalAttemptBlocked("a",_) -> true | _ -> false))
    let plain = run 1 (fighters.Replace(gear 1769 4, "")) "(act e kill a)"
    eq 0 (hp "a" plain)

[<Test>]
let reincarnationDoesNotDuplicateAnotherReviveAndIsNotHealing () =
    let fighters = $"(fighter a alternate blue {gear 1769 4}) (fighter h dummy blue (equipment (outerplane-weapon-776 (breakthrough 4)))) (fighter e attacker red (gauge 100))"
    let r = run 1 fighters "(act e kill a)"
    eq ["a"] (revivals r.Events)
    // Declaration / existing reservation order decides which qualified reaction executes;
    // whichever wins, Devotion cannot modify revival HP or produce a Heal event.
    eq true ([100;3000] |> List.contains (hp "a" r))
    eq false (r.Events |> List.exists(function Healed change when change.TargetId = "a" -> true | _ -> false))
    let ordinary = run 1 (fighters.Replace("a alternate","a dummy")) "(act e kill a)"
    eq 3000 (hp "a" ordinary)

[<TestCase(0,150)>]
[<TestCase(1,187)>]
[<TestCase(2,225)>]
[<TestCase(3,262)>]
[<TestCase(4,300)>]
let solidarityUsesEveryShareTierWithoutRecursiveTransfer tier amount =
    let r = run 1 $"(fighter a dummy blue) (fighter s dummy blue {gear 1771 tier}) (fighter e attacker red (gauge 100))" "(act e hit a)"
    eq (9000+amount) (hp "a" r)
    eq (10000-amount) (hp "s" r)
    eq [Some "s",amount] (shared r.Events)
    eq 1 (r.Events |> List.filter(function DamageResolved row when row.Context.Transfer.IsSome -> true | _ -> false) |> List.length)

[<TestCase(10000,"s")>]
[<TestCase(20000,"t")>]
let solidarityUsesHighestMaximumHpThenCurrentCommonOrder secondHp expected =
    let r = run 1 $"(fighter a dummy blue) (fighter s dummy blue {gear 1771 4}) (fighter t dummy blue (max_hp {secondHp}) (hp 10) {gear 1021 4}) (fighter e attacker red (gauge 100))" "(act e hit a)"
    eq [Some expected,300] (shared r.Events)
    eq 9300 (hp "a" r)
    // Existing shared-damage recipient policy retains a minimum 1 HP.
    eq (if expected="s" then 9700 else 10000) (hp "s" r)
    eq (if expected="t" then 1 else 10) (hp "t" r)

[<Test>]
let solidarityDoesNotShareOwnDamageAndCompetesWithExistingRankedProvider () =
    let own = run 1 $"(fighter s dummy blue {gear 1771 4}) (fighter e attacker red (gauge 100))" "(act e hit s)"
    eq 9000 (hp "s" own)
    eq [] (shared own.Events)
    let both = run 1 $"(fighter a dummy blue) (fighter s dummy blue {gear 1771 4}) (fighter d loyal blue (max_hp 20000)) (fighter e attacker red (gauge 100))" "(act e hit a)"
    eq [Some "d",350] (shared both.Events)

[<Test>]
let solidaritySourceDeathStopsSupplyingAndNoRegrantOnRevive () =
    let fighters = $"(fighter a dummy blue) (fighter s dummy blue (max_hp 20000) {gear 1771 4}) (fighter t dummy blue {gear 1771 4}) (fighter e attacker red (gauge 100))"
    let r = run 4 fighters "(act e defeat s) (act e hit a) (act e raise) (act e hit a)"
    eq [Some "t",300;Some "t",300] (shared r.Events)
    eq 1000 (hp "s" r)
    eq ["s"] (revivals r.Events)
    eq 8600 (hp "a" r)

[<Test>]
let solidarityKeepsExistingShieldCapAndAreaOrder () =
    let fighters = $"(fighter a capped blue {gear 1782 4}) (fighter s dummy blue {gear 1771 4}) (fighter e attacker red (gauge 100))"
    let r = run 1 fighters "(act e hit a)"
    eq 10000 (hp "a" r)
    eq (Some(Rational.ofInt 2000)) (value "a" r)
    eq [Some "s",300] (shared r.Events)
    let area = run 1 fighters "(act e area)"
    eq 10000 (hp "a" area)
    eq 8700 (hp "s" area)
    eq [Some "s",300] (shared area.Events)

[<Test>]
let gearSurvivalRegistersEveryAliasAndOnlyItsOwnSlot () =
    let rows = NormalEquipmentPassives.Definitions |> Seq.filter(fun r ->
        r.Effect=NormalEquipmentEffect.Splendor || r.Effect=NormalEquipmentEffect.Reincarnation || r.Effect=NormalEquipmentEffect.Solidarity)
    eq 28 (rows |> Seq.sumBy(fun r -> r.DefinitionIds.Count))
    for row in rows do
        for id in row.DefinitionIds do
            for tier in 0..4 do eq true (NormalEquipmentPassives.Supports("accessory",id,System.Nullable tier))
            eq false (NormalEquipmentPassives.Supports("weapon",id,System.Nullable 4))

[<Test>]
let splendorCoexistsWithAnotherShieldFamilyAndDoesNotReapplyAfterRevival () =
    let dual =
        run 1 $"(fighter a dummy blue (hp 5000) {gear 1782 4}) (fighter h attacker blue (gauge 100) (equipment (outerplane-weapon-768 (breakthrough 4)))) (fighter e dummy red)" "(act h hit e)"
    eq (Some(Rational.ofInt 2500)) (value "a" dual)
    eq (Rational.ofInt 3000) dual.State.Units["a"].Statuses["outerplane-normal-gear-resonance"].Head.Value
    let fighters = $"(fighter a dummy blue {gear 1782 4}) (fighter h dummy blue) (fighter e attacker red (gauge 100))"
    let revived = run 2 fighters "(act e kill a) (act e raise)"
    eq ["a"] (revivals revived.Events)
    eq None (value "a" revived) // Lethal damage has consumed the original value.
    eq 1 (revived.Events |> List.filter(function StatusApplied("a",id,_) when id=shield -> true | _ -> false) |> List.length)
    // Existing shield policy (EndsOnHolderDeath=false) keeps an unspent
    // barrier through direct defeat; it is not a second application.
    let directlyDefeated = run 2 fighters "(act e defeat a) (act e raise)"
    eq (Some(Rational.ofInt 2500)) (value "a" directlyDefeated)
    eq 1 (directlyDefeated.Events |> List.filter(function StatusApplied("a",id,_) when id=shield -> true | _ -> false) |> List.length)

[<Test>]
let failedReincarnationRollAllowsAnotherAttemptOnlyAfterIndependentRevival () =
    let fighters = $"(fighter a dummy blue {gear 1769 0}) (fighter h dummy blue) (fighter e attacker red (gauge 100))"
    let inputs seed = scenario seed 3 fighters "(act e kill a) (act e raise) (act e kill a)"
    let result =
        [0..30] |> List.map(fun seed -> Scenario.run(inputs seed) |> ok)
        |> List.find(fun r -> hp "a" r = 1500 && List.length (revivals r.Events) = 2)
    eq 1500 (hp "a" result)
    eq 2 (result.Events |> List.filter(function Died "a" -> true | _ -> false) |> List.length)
    let tiny = run 1 $"(fighter a dummy blue (max_hp 2) {gear 1769 4}) (fighter e attacker red (gauge 100))" "(act e kill a)"
    eq 1 (hp "a" tiny)
