module BattleLab.Dsl.CounterGaugeEquipmentTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private units = """
(status seal (category debuff) (duration permanent) (blocks_reaction_skills true))
(unit striker (stats (speed 100) (max_hp 10000) (attack 1000))
 (skill hit (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 100 normal))))
 (skill invite (input_targets enemies 1)
  (effect aid (targets other_allies (assist))))
 (skill sealed-hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (attack_contact)))
  (effect seal (targets chosen (apply seal))))
 (skill kill (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 10000 normal)))))
(unit wearer (stats (speed 1) (max_hp 10000) (attack 1000))
 INTRINSIC
 (skill hit (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 100 normal))))
 (skill wait (input_targets none)))
(unit idle (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
"""
let private intrinsic = "(passive (trigger reply attack_contact enemy (per_action 1) (target owner) (counter_basic)))"
let private gear tier = $"(equipment (outerplane-accessory-1646 (breakthrough {tier})))"
let private seeded seed passive fighters actions turns =
    let source = units.Replace("INTRINSIC", passive) + $"""
    (scenario (seed {seed}) (max_turns {turns}) {fighters} {actions})"""
    Dsl.load "counter-gauge-equipment.battle" source |> ok |> Scenario.run |> ok
let private run = seeded 7

let private counters (result: ScenarioResult) =
    result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = Counter && trace.Action.ActorId = "h" -> Some trace
        | _ -> None)
let private procs (result: ScenarioResult) =
    result.Events |> List.choose (function
        | EffectActivated trace when trace.TriggerId = Some "equipment/outerplane-accessory-1646/passive" -> Some trace
        | _ -> None)
let private gauge (result: ScenarioResult) = result.State.Units["h"].Gauge

[<TestCase(0,50)>]
[<TestCase(1,62)>]
[<TestCase(2,75)>]
[<TestCase(3,87)>]
[<TestCase(4,100)>]
let ownCounterCompletionAwardsEveryTier (tier: int) (amount: int) =
    let result =
        run intrinsic $"(fighter a striker red (gauge 100)) (fighter h wearer blue {gear tier})"
            "(act a hit h)" 1
    eq 1 (counters result).Length
    eq 1 (procs result).Length
    eq (Rational.ofDecimal (decimal amount / 10m)) (gauge result)

[<Test>]
let armorSetAndPreservationCounterAreRecognized () =
    for equipment in [gear 4; "(equipment (outerplane-weapon-24 (breakthrough 4)) (outerplane-accessory-1646 (breakthrough 4)))"] do
        let result =
            run "" $"(fighter a striker red (gauge 100)) (fighter h wearer blue (counter_rate 1000) {equipment})"
                "(act a hit h)" 1
        eq 1 (counters result).Length
        eq (Rational.ofInt 10) (gauge result)
    let bare = run "" "(fighter a striker red (gauge 100)) (fighter h wearer blue (counter_rate 1000))" "(act a hit h)" 1
    eq 1 (counters bare).Length
    eq (Rational.ofInt 0) (gauge bare)

[<Test>]
let weaponOnlyPreservationCounterAndOtherWearerPunishmentAreSeparated () =
    let weapon =
        [0..31] |> List.map (fun seed ->
            seeded seed "" "(fighter a striker red (gauge 100)) (fighter h wearer blue (hp 1000) (equipment (outerplane-weapon-24 (breakthrough 4)) (outerplane-accessory-1646 (breakthrough 4))))"
                "(act a hit h)" 1)
        |> List.find (fun result -> (counters result).Length = 1)
    eq 1 (procs weapon).Length
    eq (Rational.ofInt 10) (gauge weapon)
    // Punishment occupies the same accessory slot: use a separate ally rather
    // than equipping mutually exclusive items on one unit.
    let ally =
        [0..31] |> List.map (fun seed ->
            seeded seed "" $"(fighter a striker red (gauge 100)) (fighter h wearer blue {gear 4}) (fighter p wearer blue (equipment (outerplane-accessory-1011 (breakthrough 4))))"
                "(act a hit h)" 1)
        |> List.find (fun result ->
            result.Events |> List.exists (function ActionFinished a when a.Kind = Counter && a.ActorId = "p" -> true | _ -> false))
    eq [] (counters ally)
    eq [] (procs ally)
    eq (Rational.ofInt 0) (gauge ally)

[<Test>]
let repeatedEnemyCountersDoNotRechargeUntilWearerConsumesTurn () =
    let result =
        run intrinsic $"(fighter a striker red (gauge 102)) (fighter b striker red (gauge 101)) (fighter h wearer blue (gauge 90) {gear 4})"
            "(act a hit h) (act b hit h) (act h wait) (act a hit h)" 4
    eq 3 (counters result).Length
    eq ["a";"b";"h";"a"] (result.Events |> List.choose (function TurnAcquired turn -> Some turn.ActorId | _ -> None))
    // First counter is ready, subsequent enemy turn cannot refresh it. The
    // wearer consumes a turn before the third counter, which recharges it.
    let first, second, third =
        match counters result with
        | [first; second; third] -> first, second, third
        | otherwise -> failwithf "Unexpected counter actions: %A" otherwise
    eq [Some first.Id; Some third.Id] (procs result |> List.map _.ParentAction)
    eq false (procs result |> List.exists (fun trace -> trace.ParentAction = Some second.Id))

[<Test>]
let multipleCountersWithinSameOriginatingTurnAwardOnlyOnce () =
    let two = intrinsic.Replace("(trigger reply", "(trigger first") + intrinsic.Replace("(trigger reply", "(trigger second")
    let result =
        run two $"(fighter a striker red (gauge 100)) (fighter h wearer blue {gear 4})" "(act a hit h)" 1
    eq 2 (counters result).Length
    eq 1 (procs result).Length
    eq (Rational.ofInt 10) (gauge result)

[<Test>]
let gainChangesNextCandidate () =
    let result =
        run intrinsic $"(fighter a striker red (gauge 101)) (fighter b idle red (gauge 100)) (fighter h wearer blue (gauge 95) {gear 4})"
            "(act a hit h) (act h wait)" 2
    eq ["a";"h"] (result.Events |> List.choose (function TurnAcquired turn -> Some turn.ActorId | _ -> None))
    let bare =
        run intrinsic "(fighter a striker red (gauge 101)) (fighter b idle red (gauge 100)) (fighter h wearer blue (gauge 95))"
            "(act a hit h) (act b wait)" 2
    eq ["a";"b"] (bare.Events |> List.choose (function TurnAcquired turn -> Some turn.ActorId | _ -> None))

[<Test>]
let regularAssistAndDeathDoNotAward () =
    let own =
        run intrinsic $"(fighter h wearer blue (gauge 100) {gear 4}) (fighter b idle red)" "(act h hit b)" 1
    eq [] (counters own)
    eq (Rational.ofInt 0) (gauge own)
    let assist =
        run intrinsic $"(fighter a striker blue (gauge 100)) (fighter h wearer blue {gear 4}) (fighter b idle red)" "(act a invite b)" 1
    eq true (assist.Events |> List.exists (function ActionFinished a when a.Kind = Assist && a.ActorId = "h" -> true | _ -> false))
    eq [] (counters assist)
    eq (Rational.ofInt 0) (gauge assist)
    let dead =
        run intrinsic $"(fighter a striker red (gauge 100)) (fighter h wearer blue {gear 4}) (fighter reserve idle blue)"
            "(act a kill h)" 1
    eq true dead.State.Units["h"].IsDead
    eq [] (counters dead)
    eq (Rational.ofInt 0) (gauge dead)

[<Test>]
let cancelledCounterDoesNotAward () =
    let result =
        run intrinsic $"(fighter a striker red (gauge 100)) (fighter h wearer blue {gear 4})"
            "(act a sealed-hit h)" 1
    eq true (result.Events |> List.exists (function ActionCancelled a when a.Kind = Counter && a.ActorId = "h" -> true | _ -> false))
    eq [] (counters result)
    eq [] (procs result)
    eq (Rational.ofInt 0) (gauge result)

[<Test>]
let chainMemberDoesNotAward () =
    let source = """
    (unit lead (stats (speed 100) (max_hp 10000))
      (skill start (input_targets enemies 1) (chain_cost 10)
        (effect members (targets other_allies (chain_member join)))))
    (unit wearer (stats (speed 1) (max_hp 10000))
      (skill join (selectable false) (input_targets enemies 1)
        (effect hit (targets chosen (damage 100)))))
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 7) (max_turns 1) (team_cp blue 10)
      (fighter a lead blue (gauge 100))
      (fighter h wearer blue (equipment (outerplane-accessory-1646 (breakthrough 4))))
      (fighter e foe red) (act a start e))
    """
    let result = Dsl.load "counter-gauge-chain.battle" source |> ok |> Scenario.run |> ok
    eq true (result.Events |> List.exists (function ActionFinished a when a.Kind = ChainMember && a.ActorId = "h" -> true | _ -> false))
    eq [] (procs result)
    eq (Rational.ofInt 0) (gauge result)
