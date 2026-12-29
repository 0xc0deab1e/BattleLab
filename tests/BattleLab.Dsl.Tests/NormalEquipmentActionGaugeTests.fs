module BattleLab.Dsl.NormalEquipmentActionGaugeTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

// Synthetic outcomes from the GV1.11.802 rules in #717. These are not live observations.
let private fixture = """
(status outerplane-defense-down (category debuff) (duration owner_turn_end 2))
(status tamamo-defense-down-short (category debuff) (duration owner_turn_end 1))
(status unrelated (category debuff) (modifier defense rate -50% always dynamic))
(status curse (category debuff) (duration owner_turn_end 1) (ends_on_holder_death true))
(status second-curse (category debuff) (duration permanent))
(status locked (category debuff) (dispellable false))
(status boon (category buff))
(unit probe (stats (speed 100) (max_hp 1000) (attack 100))
 PASSIVE
 (skill hit (slot 1) (input_targets enemies 1)
  (effect attack (targets chosen (integer_damage 1000 normal (hit 500 2 reuse)))))
 (skill area (input_targets none) (damage_policy area allow_revival)
  (effect attack (targets enemies (integer_damage 1000 normal (hit 500 2 reuse)))))
 (skill test (input_targets enemies 1)
  (effect attack (targets chosen (damage 10)))
  (effect change (targets chosen OPERATION)))
 (skill support (input_targets none)
  (effect cleanse (targets SELECTOR OPERATION)))
 (skill call (input_targets enemies 1)
  (effect assist (targets other_allies (assist))))
 (skill follow (input_targets none)
  (effect next (targets self (follow_up support))))
 (skill wait (input_targets none)))
(unit down (stats (speed 1) (max_hp 1000))
 (passive (trigger setup entered_battle owner 1 (each self (apply outerplane-defense-down))))
 (skill wait (input_targets none)))
(unit equivalent (stats (speed 1) (max_hp 1000))
 (passive (trigger setup entered_battle owner 1 (each self (apply tamamo-defense-down-short))))
 (skill wait (input_targets none)))
(unit fake (stats (speed 1) (max_hp 1000) (defense 1))
 (passive (trigger setup entered_battle owner 1 (each self (apply unrelated))))
 (skill wait (input_targets none)))
(unit marked (stats (speed 1) (max_hp 1000))
 (passive (trigger setup entered_battle owner 1 (each self (apply curse) (apply second-curse) (apply boon))))
 (skill wait (input_targets none)))
(unit blocked (stats (speed 1) (max_hp 1000))
 (passive (trigger setup entered_battle owner 1 (each self (apply locked))))
 (skill wait (input_targets none)))
(unit dead (stats (speed 1) (max_hp 1000))
 (passive (trigger setup entered_battle owner 1 (targets self (defeat fixture))))
 (skill wait (input_targets none)))
"""

let private run turns fighters actions operation selector passive =
    let definitions = fixture.Replace("OPERATION", operation).Replace("SELECTOR", selector).Replace("PASSIVE", passive)
    Dsl.load "normal-equipment-action-gauge.battle" (definitions + $"""
      (scenario (seed 7) (max_turns {turns}) {fighters} {actions})""")
    |> ok |> Scenario.run |> ok

let private gear slot id tier = $"(equipment (outerplane-{slot}-{id} (breakthrough {tier})))"
let private gauge actor (result: ScenarioResult) = result.State.Units[actor].Gauge
let private expectGauge actor expected result = eq (Rational.ofDecimal expected) (gauge actor result)
let private wearer equipment = $"(fighter a probe blue (gauge 100) {equipment})"
let private foes first options second =
    $"(fighter e {first} red {options}) (fighter f {second} red)"
let private weaponBattle equipment enemies action operation =
    run 1 (wearer equipment + enemies) $"(act a {action})" operation "allies" ""

[<TestCase(0, 25)>]
[<TestCase(1, 31)>]
[<TestCase(2, 37)>]
[<TestCase(3, 43)>]
[<TestCase(4, 50)>]
let weaponUsesOneGrantPerAttackForBothIds tier permille =
    for id in [629; 998] do
        let equipped = gear "weapon" id tier
        for first, second, action in ["down", "fake", "hit e"; "fake", "down", "area"; "down", "equivalent", "area"] do
            weaponBattle equipped (foes first "" second) action "(clear_debuffs all)"
            |> expectGauge "a" (decimal permille / 10m)

[<TestCase("fake", "", "down", "hit e", "(clear_debuffs all)", 0)>]
[<TestCase("down", "(hp 1)", "fake", "area", "(clear_debuffs all)", 0)>]
[<TestCase("down", "(hp 1)", "equivalent", "area", "(clear_debuffs all)", 5)>]
[<TestCase("down", "", "fake", "test e", "(clear_debuffs all)", 0)>]
[<TestCase("fake", "", "fake", "test e", "(apply outerplane-defense-down)", 5)>]
[<TestCase("fake", "", "fake", "test e", "(apply tamamo-defense-down-short)", 5)>]
let weaponChecksOnlyLivingContactsAtFinish first options second action operation expected =
    weaponBattle (gear "weapon" 629 4) (foes first options second) action operation
    |> expectGauge "a" (decimal expected)

[<Test>]
let weaponGrantsToActualAssistAttacker () =
    let equipped = gear "weapon" 998 4
    let fighters = wearer "" + $"(fighter h probe blue (gauge 70) {equipped})" + foes "down" "" "fake"
    let result = run 1 fighters "(act a call e)" "(clear_debuffs all)" "allies" ""
    expectGauge "a" 0m result
    expectGauge "h" 75m result

let private party kind =
    $"(fighter h {kind} blue (gauge 70)) (fighter j probe blue (gauge 30)) (fighter k dead blue)"
    + "(fighter e marked red (gauge 20))"
let private accessory = gear "accessory" 1647
let private cleanse equipment kind action operation selector passive =
    run 1 (wearer equipment + party kind) $"(act a {action})" operation selector passive
let private removals reason (result: ScenarioResult) =
    result.Events |> List.choose (function StatusRemoved(id, status, _, why) when why = reason -> Some(id, status) | _ -> None)

[<TestCase(0, 25)>]
[<TestCase(1, 31)>]
[<TestCase(2, 37)>]
[<TestCase(3, 43)>]
[<TestCase(4, 50)>]
let accessoryGrantsEveryLivingOtherAllyOnce tier permille =
    let allies = party "marked" + "(fighter m marked blue (gauge 40))"
    let result = run 1 (wearer (accessory tier) + allies) "(act a support)" "(clear_debuffs all)" "allies" ""
    eq [("h", "curse"); ("h", "second-curse"); ("m", "curse"); ("m", "second-curse")] (removals Dispelled result)
    let grant = decimal permille / 10m
    for id, expected in ["a", 0m; "h", 70m + grant; "j", 30m + grant; "m", 40m + grant; "k", 0m; "e", 20m] do
        expectGauge id expected result

[<TestCase("probe", "(clear_debuffs all)", "allies")>]
[<TestCase("blocked", "(clear_debuffs all)", "allies")>]
[<TestCase("marked", "(shorten_debuffs 1)", "allies")>]
[<TestCase("marked", "(clear_buffs all)", "allies")>]
[<TestCase("marked", "(clear_debuffs all)", "enemies")>]
[<TestCase("marked", "(force_remove curse)", "allies")>]
[<TestCase("marked", "(defeat fixture)", "(where other_allies (has_status target curse))")>]
let accessoryRequiresSuccessfulAlliedDebuffDispel kind operation selector =
    let result = cleanse (accessory 4) kind "support" operation selector ""
    expectGauge "j" 30m result

[<Test>]
let accessoryCreditsNamedRemovalAndAutomaticSkill () =
    let result = cleanse (accessory 4) "marked" "follow" "(remove curse)" "allies" ""
    eq [("h", "curse")] (removals Dispelled result)
    expectGauge "h" 75m result
    expectGauge "j" 35m result

[<Test>]
let accessoryExcludesInlineIndependentEffectSharingTheSkillTrace () =
    let passive = "(passive (trigger clear before_skill_effects owner unlimited (targets allies (clear_debuffs all))))"
    let result = cleanse (accessory 4) "marked" "wait" "(clear_debuffs all)" "allies" passive
    eq [("h", "curse"); ("h", "second-curse")] (removals Dispelled result)
    expectGauge "j" 30m result

[<Test>]
let actionDispelConditionIsAvailableToAuthoredEffects () =
    let passive = """(passive (trigger reward action_finished owner unlimited
      (when (event_action_dispelled debuff (life allies any))) (targets other_allies (gauge 5%p))))"""
    let result = cleanse "" "marked" "support" "(clear_debuffs all)" "allies" passive
    expectGauge "j" 35m result

[<TestCase(false)>]
[<TestCase(true)>]
let accessoryDoesNotReuseAnotherActionsDispels sameOwner =
    let ownerGear = accessory 4
    let passive = """(passive (trigger lead action_finished owner unlimited
      (when (event_skill support)) (targets self (follow_up wait))))"""
    let fighters, actions, extra =
        if sameOwner then wearer ownerGear + party "marked", "(act a support)", passive
        else
            wearer ownerGear + party "marked" + "(fighter b probe blue (gauge 110))",
            "(act b support) (act a wait)", ""
    let result = run (if sameOwner then 1 else 2) fighters actions "(clear_debuffs all)" "allies" extra
    let finished = result.Events |> List.choose (function
        | ActionFinished action when PendingAction.usesSkill action -> Some(action.ActorId, action.Choice.SkillId)
        | _ -> None)
    eq [((if sameOwner then "a" else "b"), "support"); ("a", "wait")] finished
    expectGauge "h" (if sameOwner then 75m else 70m) result
    expectGauge "j" (if sameOwner then 35m else 30m) result
