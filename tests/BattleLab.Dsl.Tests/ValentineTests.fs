module BattleLab.Dsl.ValentineTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "valentine.battle", File.ReadAllText(Path.Combine(root, "units/valentine.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]

let private run source = Dsl.loadMany (("valentine-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns

[<TestCase(1, 10)>]
[<TestCase(5, 20)>]
let triggerHappyAdvancesHighestAttack level points =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
    (scenario (seed 17) (max_turns 1)
      (fighter v valentine blue (gauge 100) (attack 1) (levels (trigger-happy {level})))
      (fighter a helper blue (attack 300)) (fighter b helper blue (attack 100))
      (fighter foe helper red)
      (act v trigger-happy foe))
    """
    eq (Rational.ofInt points) result.State.Units["a"].Gauge
    eq (Some 1) (duration "outerplane-speed-up" result.State.Units["a"])
    eq (Rational.ofInt 0) result.State.Units["b"].Gauge
    eq false (has "outerplane-speed-up" result.State.Units["b"])

[<TestCase(1, 2, 2, 5)>]
[<TestCase(3, 2, 2, 3)>]
[<TestCase(4, 3, 2, 3)>]
[<TestCase(5, 3, 3, 2)>]
let luckyOrDieBuffsTeamAndFireAllies level critTurns attackTurns cooldown =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter v valentine blue (gauge 100) (attack 1) (levels (lucky-or-die {level})))
      (fighter fire helper blue (element fire) (attack 300))
      (fighter water helper blue (element water) (attack 100))
      (fighter foe helper red)
      (act v lucky-or-die) (act v trigger-happy foe))
    """
    for id in ["fire";"water"] do
        eq (Some critTurns) (duration "outerplane-critical-up" result.State.Units[id])
        eq (Some critTurns) (duration "outerplane-critical-damage-up" result.State.Units[id])
    eq (Some attackTurns) (duration "outerplane-attack-up" result.State.Units["fire"])
    eq false (has "outerplane-attack-up" result.State.Units["water"])
    eq false (has "outerplane-attack-up" result.State.Units["v"])
    eq 2L result.State.Units["v"].TurnsConsumed
    eq cooldown result.State.Units["v"].Cooldowns["lucky-or-die"]

[<TestCase(1, 999, 60, 60, 4)>]
[<TestCase(1, 0, 40, 45, 4)>]
[<TestCase(3, 999, 60, 60, 3)>]
[<TestCase(5, 999, 25, 35, 3)>]
let bloodyValentineChecksResistanceUntilLevelFive level resilience earthRemaining waterRemaining cooldown =
    let result = run $"""
    (status gauge-ward (immunity gauge_reduction))
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (unit warded (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger entry-ward entered_battle owner 1 (targets self (apply gauge-ward)))))
    (scenario (seed 17) (max_turns 1)
      (fighter v valentine blue (gauge 100) (levels (my-bloody-valentine {level})))
      (fighter earth helper red (element earth) (gauge 60) (resilience {resilience}))
      (fighter water helper red (element water) (gauge 60) (resilience {resilience}))
      (fighter immune warded red (element earth) (gauge 60))
      (act v my-bloody-valentine))
    """
    eq (Rational.ofInt earthRemaining) result.State.Units["earth"].Gauge
    eq (Rational.ofInt waterRemaining) result.State.Units["water"].Gauge
    eq (Rational.ofInt 60) result.State.Units["immune"].Gauge
    eq cooldown result.State.Units["v"].Cooldowns["my-bloody-valentine"]

[<TestCase(0, 1)>]
[<TestCase(3, 2)>]
let equipmentAndBurstDoNotDuplicateAssist burst count =
    let choice = if burst = 0 then "" else "(burst 3)"
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
    (scenario (seed 17) (max_turns 1)
      (fighter v valentine blue (gauge 100) (growth 6) (attack 1) (ap 200)
        (equipment valentine-ee valentine-ee-plus10))
      (fighter a helper blue (attack 300) (element fire))
      (fighter b helper blue (attack 100) (element water))
      (fighter foe helper red)
      (act v trigger-happy {choice} foe))
    """
    let assisted = result.Events |> List.choose (function SkillUsed trace when trace.Action.Kind = Assist -> Some trace.Action.ActorId | _ -> None)
    eq count assisted.Length
    eq (if count = 1 then ["a"] else ["a";"b"]) assisted
    eq 0L result.State.Units["a"].TurnsConsumed
    eq true (has "valentine-fire-speed" result.State.Units["a"])
    eq false (has "valentine-fire-speed" result.State.Units["b"])
    eq (225 - (if burst = 3 then 160 else 0)) result.State.Units["v"].ActionPoints


[<TestCase(1, 80, false, 1, 20)>]
[<TestCase(2, 120, true, 1, 20)>]
[<TestCase(1, 80, false, 5, 30)>]
[<TestCase(2, 120, true, 5, 30)>]
let burstsReplaceSingleTargetGaugeButSpeedStillExpands burst cost teamSpeed level gauge =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1)
        (effect contact (targets chosen (attack_contact)))))
    (scenario (seed 17) (max_turns 1)
      (fighter v valentine blue (growth 3) (gauge 100) (attack 1) (ap {cost}) (levels (trigger-happy {level})))
      (fighter a helper blue (attack 300))
      (fighter b helper blue (attack 100))
      (fighter foe helper red)
      (act v trigger-happy (burst {burst}) foe))
    """
    eq (Rational.ofInt gauge) result.State.Units["a"].Gauge
    eq (Rational.ofInt gauge) result.State.Units["b"].Gauge
    eq (Some 1) (duration "outerplane-speed-up" result.State.Units["a"])
    eq teamSpeed (has "outerplane-speed-up" result.State.Units["b"])
    eq 0 result.State.Units["v"].ActionPoints
