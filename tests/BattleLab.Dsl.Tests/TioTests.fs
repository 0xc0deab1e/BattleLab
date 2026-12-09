module BattleLab.Dsl.TioTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [
    read "units/tio.battle"
    read "statuses/outerplane-defense-up.battle"
    read "statuses/tio-barrier.battle"
    read "statuses/outerplane-debuff-immunity.battle"
]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("tio-test.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 15, 4, 1)>]
[<TestCase(2, 20, 4, 1)>]
[<TestCase(3, 25, 3, 1)>]
[<TestCase(4, 25, 3, 0)>]
[<TestCase(5, 30, 2, 0)>]
let firstAidUsesSkillLevelAndRunsOncePerHostAction level percent cooldown remaining =
    let result = run $"""
    (status d-one (category debuff) (duration owner_turn_end 3))
    (status d-two (category debuff) (duration owner_turn_end 3))
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (unit enemy (stats (speed 1) (max_hp 1000))
      (skill contaminate (input_targets enemies 1)
        (effect debuffs (each chosen (apply d-one) (apply d-two)))))
    (scenario (seed 17) (max_turns 1)
      (fighter t tio blue (max_hp 2000) (hp 500) (levels (basic-first-aid {level})))
      (fighter a dummy blue (hp 200))
      (fighter e enemy red (gauge 100))
      (act e contaminate a))
    """
    let st = result.State.Units
    eq (500 + 20 * percent) st["t"].Hp
    eq (200 + 10 * percent) st["a"].Hp
    eq remaining st["a"].Statuses.Count
    eq cooldown st["t"].Cooldowns["basic-first-aid"]
    eq 1000 st["e"].Hp

[<TestCase(0, 2, 0, 2, 0, 500, false)>]
[<TestCase(1, 2, 60, 1, 0, 800, false)>]
[<TestCase(2, 3, 90, 1, 75, 800, false)>]
[<TestCase(3, 5, 120, 1, 75, 800, true)>]
let shotAccumulatesBurstOptionsAndPlusTenOnlyHealsOnBurst burst growth ap cooldown targetAp selfHp immunity =
    let suffix = if burst > 0 then $"(burst {burst})" else ""
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t tio blue (max_hp 2000) (hp 500) (gauge 100)
        (growth {growth}) (ap {ap}) (levels (this-shot-wont-hurt 5)) (equipment tio-ee-plus10))
      (fighter a dummy blue (hp 100))
      (fighter e dummy red)
      (act t this-shot-wont-hurt {suffix} a))
    """
    let st = result.State.Units
    eq selfHp st["t"].Hp
    eq 0 st["t"].ActionPoints
    eq cooldown st["t"].Cooldowns["this-shot-wont-hurt"]
    eq 800 st["a"].Hp
    eq targetAp st["a"].ActionPoints
    eq (Some 2) st["a"].Statuses["outerplane-defense-up"].Head.RemainingTurns
    eq immunity (Map.containsKey "outerplane-debuff-immunity" st["a"].Statuses)
    eq false (Map.containsKey "outerplane-debuff-immunity" st["t"].Statuses)

[<Test>]
let firstAidWithEquipmentGainsPriorityAndKeepsEntryAp () =
    let result = read "scenarios/tio-first-aid.battle" |> snd |> run
    for id in ["t"; "a"] do
        eq (Rational.ofInt 20) result.State.Units[id].Gauge
    eq 25 result.State.Units["t"].ActionPoints

[<TestCase(1,134)>]
[<TestCase(2,134)>]
[<TestCase(3,144)>]
[<TestCase(4,159)>]
[<TestCase(5,159)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a tio blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (simple-self-defense {level})))
      (fighter d coefficient-dummy red) (act a simple-self-defense d))"""
    eq (10000-damage) result.State.Units["d"].Hp

[<TestCase(1, 150)>]
[<TestCase(2, 200)>]
[<TestCase(3, 200)>]
[<TestCase(4, 200)>]
[<TestCase(5, 250)>]
let selfDefenseBarrierUsesCasterMaxHpAndLowestHpRatio level amount =
    let result = run $"""
    (unit dummy (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t tio blue (max_hp 1000) (attack 80) (gauge 100)
        (levels (simple-self-defense {level})))
      (fighter lower-ratio dummy blue (max_hp 2500) (hp 500))
      (fighter lower-hp dummy blue (max_hp 1000) (hp 400))
      (fighter e dummy red)
      (act t simple-self-defense e))
    """
    let statuses = result.State.Units["lower-ratio"].Statuses
    eq (Some 1) statuses["tio-barrier"].Head.RemainingTurns
    eq (Rational.ofInt amount) statuses["tio-barrier"].Head.Value
    for id in ["t"; "lower-hp"; "e"] do
        eq false (Map.containsKey "tio-barrier" result.State.Units[id].Statuses)

[<TestCase(1, 0, 0, 1)>]
[<TestCase(2, 1, 60, 1)>]
[<TestCase(3, 3, 120, 1)>]
[<TestCase(4, 0, 0, 2)>]
[<TestCase(5, 3, 120, 2)>]
let shotUsesRankSpecificSharedDefenseDuration level burst cost turns =
    let selection = if burst > 0 then $" (burst {burst})" else ""
    let result = run $"""
    (unit dummy (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t tio blue (gauge 100) (growth 5) (ap {cost})
        (levels (this-shot-wont-hurt {level})))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act t this-shot-wont-hurt{selection} a))
    """
    eq (Some turns) result.State.Units["a"].Statuses["outerplane-defense-up"].Head.RemainingTurns
    eq false (Map.containsKey "outerplane-defense-up" result.State.Units["t"].Statuses)
