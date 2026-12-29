module BattleLab.Dsl.EventGearDamageTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Outerplane
open NUnit.Framework

let private hit = "(targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))"
let private area = "(targets enemies (integer_damage 1000 normal (hit 500 2 reuse) (attack_rate 1000 1000)))"
let private gear slot id tier = $"(outerplane-{slot}-{id} (breakthrough {tier}))"
let private apply target status = $"(targets {target} (apply {status}))"
let private remove target status = $"(targets {target} (force_remove {status}))"
let private sequence effects = "(sequence " + String.concat " " effects + ")"

let private definitions effects =
    let extra =
        [ "laine-poison", "(semantic_group ordinary-poison)"; "core-fusion-notia-poison", "(semantic_group ordinary-poison)"
          "shichifuja-poison", "(semantic_group ordinary-poison)"; "gnosis-viella-acid-poison", "(semantic_group acid-poison)"
          "synthetic-untagged-poison", "" ]
        |> List.map (fun (id, semantic) -> $"(status {id} {semantic} (category debuff) (duration owner_turn_end 3) (periodic_damage poison owner_turn_start source_attack 755 dynamic once))")
        |> String.concat "\n"
    extra + $"""
    (status effectiveness-up (category buff) (modifier effectiveness flat 231 always dynamic))
    (status effectiveness-half (category buff) (modifier effectiveness rate 50%% always dynamic))
    (status buff1 (category buff))
    (status buff2 (category buff))
    (status unique1 (category unique))
    (status debuff1 (category debuff))
    (status outerplane-freeze (category debuff) (blocks_action true))
    (status outerplane-stun (category debuff) (blocks_action true))
    (status shield (category buff) (interceptor incoming 0 (shield)))
    (unit owner (stats (speed 100) (max_hp 20000) (attack 1000) (defense 0))
      (skill cast (input_targets enemies 1)
        (effect effects {effects}) (burst 1 1 0) (burst 2 2 0) (burst 3 3 0))
      (skill weaken (input_targets enemies 1)
        (effect hit {hit}) (effect wg (targets chosen (wg_damage 1))) (effect extra (targets self (extra_turn))))
      (skill during-break (input_targets enemies 1)
        (effect hit {hit}) (effect recover (targets chosen (restore_wg))) (effect after {hit})))
    (unit target (stats (speed 1) (max_hp 50000) (defense 0)) (skill wait (input_targets none)))
    """

let private run equipment effects burst =
    let args = if burst = 0 then "e" else $"(burst {burst}) e"
    let source = definitions effects + $"""
    (scenario (seed 7) (max_turns 1)
      (fighter a owner blue (gauge 100) (ap 10) (equipment {equipment}))
      (fighter e target red) (fighter f target red)
      (act a cast {args}))"""
    source |> load |> ok |> Scenario.run |> ok

let private requests target events =
    events |> List.choose (function DamageResolved r when r.Context.TargetId = target -> Some r.Context.Requested | _ -> None)

[<TestCase(0, 100, 75)>]
[<TestCase(1, 125, 90)>]
[<TestCase(2, 150, 115)>]
[<TestCase(3, 175, 130)>]
[<TestCase(4, 200, 150)>]
let eventEquipmentUsesEveryAliasAndBreakthrough tier damageRate breakRate =
    let rows =
        [ "weapon", 633, hit, 1; "accessory", 1650, hit, 1
          "weapon", 637, sequence [apply "self" "buff1"; hit], 0
          "weapon", 638, sequence [apply "self" "buff1"; hit], 0
          "accessory", 1642, sequence [apply "self" "buff1"; hit], 0
          "accessory", 1649, sequence [apply "self" "buff1"; hit], 0
          "weapon", 639, hit, 0; "accessory", 1648, hit, 0
          "accessory", 1643, sequence [apply "chosen" "outerplane-freeze"; hit], 0
          "accessory", 1645, sequence [apply "chosen" "laine-poison"; hit], 0 ]
    for slot, id, effects, burst in rows do
        eq true (NormalEquipmentPassives.Supports(slot, id, System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports((if slot = "weapon" then "accessory" else "weapon"), id, System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports(slot, id, System.Nullable 5))
        let result = run (gear slot id tier) effects burst
        eq [1000 + damageRate] (requests "e" result.Events)
    let breakEquipment = gear "weapon" 635 tier
    let source = definitions hit + $"""
    (scenario (seed 7) (max_turns 2)
      (fighter a owner blue (gauge 100) (equipment {breakEquipment}))
      (fighter e target red (weakness_gauge 1))
      (act a weaken e) (act a during-break e))"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq true (NormalEquipmentPassives.Supports("weapon", 635, System.Nullable tier))
    eq [1000; 1000+breakRate; 1000] (requests "e" result.Events)

[<TestCase(0, 1000)>]
[<TestCase(1, 1400)>]
[<TestCase(2, 1400)>]
[<TestCase(3, 1400)>]
let burstDamageIsAdditiveAndNeverAppliesAtB0 burst expected =
    let equipment = gear "weapon" 633 4 + " " + gear "accessory" 1650 4
    eq [expected] (requests "e" (run equipment hit burst).Events)
    eq [1000] (requests "e" (run "" hit burst).Events)

[<Test>]
let ownerBuffDamageIsBinaryAndReadsCurrentBuffsOnly () =
    let equipment = gear "weapon" 637 4 + " " + gear "accessory" 1649 4
    let effects = sequence [hit; apply "self" "unique1"; apply "self" "debuff1"; hit
                            apply "self" "buff1"; hit; apply "self" "buff2"; hit
                            remove "self" "buff1"; hit; remove "self" "buff2"; hit]
    eq [1000;1000;1400;1400;1400;1000] (requests "e" (run equipment effects 0).Events)

[<Test>]
let targetUnbuffedUsesEachRecipientAndUpdatesAfterRemoval () =
    let equipment = gear "weapon" 639 4 + " " + gear "accessory" 1648 4
    let effects = sequence [area; apply "chosen" "buff1"; area; remove "chosen" "buff1"
                            apply "chosen" "unique1"; apply "chosen" "debuff1"; area]
    let result = run equipment effects 0
    eq [1400;1000;1400] (requests "e" result.Events)
    eq [1400;1400;1400] (requests "f" result.Events)

[<Test>]
let frozenAndOrdinaryPoisonUseExplicitStatusSemantics () =
    let freezeEffects = sequence [area; apply "chosen" "outerplane-stun"; area
                                  apply "chosen" "outerplane-freeze"; area
                                  remove "chosen" "outerplane-freeze"; area]
    let frozen = run (gear "accessory" 1643 4) freezeEffects 0
    eq [1000;1000;1200;1000] (requests "e" frozen.Events)
    eq [1000;1000;1000;1000] (requests "f" frozen.Events)
    let poisonEffects =
        [ yield area
          for id in ["laine-poison"; "core-fusion-notia-poison"; "shichifuja-poison"; "gnosis-viella-acid-poison"; "synthetic-untagged-poison"] do
              yield apply "chosen" id
              yield area
              yield remove "chosen" id
              yield area ]
    let poisoned = run (gear "accessory" 1645 4) (sequence poisonEffects) 0
    eq [1000;1200;1000;1200;1000;1200;1000;1000;1000;1000;1000] (requests "e" poisoned.Events)
    eq (List.replicate 11 1000) (requests "f" poisoned.Events)

[<Test>]
let conditionalRatesLeaveFixedDamageAndDotRequestsUnchanged () =
    let effects = sequence [apply "self" "buff1"; "(targets chosen (apply shield 100))"; area
                            "(targets chosen (damage 1000))"; "(targets chosen (dot_damage 1000 1000))"]
    let equipped = run (gear "weapon" 637 4) effects 0
    eq [1200;1000;1000] (requests "e" equipped.Events)
    eq [1200] (requests "f" equipped.Events)
    eq [1000;1000;1000] (requests "e" (run "" effects 0).Events)

let private runPrecision equipment effectiveness targetEffectiveness effects =
    let source = definitions effects + $"""
    (scenario (seed 7) (max_turns 1)
      (fighter a owner blue (gauge 100) (effectiveness {effectiveness}) (equipment {equipment}))
      (fighter e target red (effectiveness {targetEffectiveness}))
      (fighter f target red (effectiveness 500))
      (act a cast e))"""
    source |> load |> ok |> Scenario.run |> ok

[<TestCase(0, 99)>]
[<TestCase(1, 116)>]
[<TestCase(2, 140)>]
[<TestCase(3, 175)>]
[<TestCase(4, 233)>]
let ambitionPrecisionUsesEveryAliasAndBreakthrough tier bonus =
    for id in [1795; 93271; 93272; 93273; 9921795; 9931795; 9941795; 9951795; 9961795; 9971795] do
        eq true (NormalEquipmentPassives.Supports("accessory", id, System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports("weapon", id, System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports("accessory", id, System.Nullable 5))
        let result = runPrecision (gear "accessory" id tier) 70 300 area
        eq [1000 + bonus] (requests "e" result.Events)
        eq [1000 + bonus] (requests "f" result.Events)

[<TestCase(0, 1000)>]
[<TestCase(70, 1233)>]
[<TestCase(300, 1999)>]
[<TestCase(301, 2000)>]
[<TestCase(500, 2000)>]
let ambitionPrecisionOwnRatingAndCap effectiveness expected =
    let result = runPrecision (gear "accessory" 1795 4) effectiveness 300 area
    eq [expected] (requests "e" result.Events)
    eq [expected] (requests "f" result.Events)
    eq [1000] (requests "e" (runPrecision "" effectiveness 300 area).Events)

[<Test>]
let ambitionPrecisionReadsLiveOwnerStatAndLeavesOtherDamageKindsUnchanged () =
    let effects = sequence [area; apply "chosen" "effectiveness-up"; area
                            apply "self" "effectiveness-up"; area; remove "self" "effectiveness-up"; area
                            "(targets chosen (damage 1000))"; "(targets chosen (dot_damage 1000 1000))"]
    let result = runPrecision (gear "accessory" 1795 4) 70 1 effects
    eq [1233;1233;2000;1233;1000;1000] (requests "e" result.Events)
    eq [1233;1233;2000;1233] (requests "f" result.Events)

[<Test>]
let ambitionPrecisionSharesFractionalStatTruncation () =
    let effects = sequence [hit; apply "self" "effectiveness-half"; hit]
    let result = runPrecision (gear "accessory" 1795 4) 71 500 effects
    // Engine retains 106.5 rating until shared general damage rate truncation.
    eq [1236;1354] (requests "e" result.Events)

[<TestCase(0, 200)>]
[<TestCase(1, 250)>]
[<TestCase(2, 300)>]
[<TestCase(3, 350)>]
[<TestCase(4, 400)>]
let vanityAggressionUsesActualIrregularReceiverOnly tier bonus =
    let tags spec id = $"(unit {id} (combat_tags {spec}) (stats (speed 1) (max_hp 50000) (defense 0)) (skill wait (input_targets none)))"
    let source mode equipment =
        definitions (sequence [area; "(targets chosen (damage 1000))"; "(targets chosen (dot_damage 1000 1000))"]) +
        tags "boss irregular" "irregular" + tags "boss" "ordinary-boss" + $"""
        (scenario (seed 7) (max_turns 1) (battle_mode {mode})
          (fighter a owner blue (gauge 100) (equipment {equipment}))
          (fighter e irregular red) (fighter f ordinary-boss red) (fighter g target red)
          (act a cast e))"""
    for id in [1798; 93301; 93302; 93303] do
        eq true (NormalEquipmentPassives.Supports("accessory", id, System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports("weapon", id, System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports("accessory", id, System.Nullable 5))
        for mode in ["pve"; "pvp"] do
            let result = source mode (gear "accessory" id tier) |> load |> ok |> Scenario.run |> ok
            eq [1000+bonus;1000;1000] (requests "e" result.Events)
            eq [1000] (requests "f" result.Events)
            eq [1000] (requests "g" result.Events)
    let off = source "pve" "" |> load |> ok |> Scenario.run |> ok
    eq [1000;1000;1000] (requests "e" off.Events)

[<TestCase(0,25)>]
[<TestCase(1,31)>]
[<TestCase(2,37)>]
[<TestCase(3,43)>]
[<TestCase(4,50)>]
let militarismFestivalUsesSameOtherAllyDefenseScaling tier bonus =
    let source id =
        let equipped = gear "weapon" id tier
        definitions hit + $"""
        (scenario (seed 7) (max_turns 1)
          (fighter a owner blue (gauge 100))
          (fighter p owner blue (speed 1) (defense 1000) (equipment {equipped}))
          (fighter e target red)
          (act a cast e))"""
    for id in [646;775] do
        eq true (NormalEquipmentPassives.Supports("weapon",id,System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports("accessory",id,System.Nullable tier))
        eq [1000+bonus] (requests "e" (source id |> load |> ok |> Scenario.run |> ok).Events)
