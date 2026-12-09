module BattleLab.Dsl.FaenanTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ read "units/faenan.battle"
      read "statuses/faenan-growth-speed.battle"
      read "statuses/outerplane-debuff-immunity.battle" ]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("faenan-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 650, 800, 4)>]
[<TestCase(3, 700, 900, 3)>]
[<TestCase(5, 800, 1100, 2)>]
let normalPrayerHealsCasterAndSelectedAlly level selfHp allyHp cooldown =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter f faenan blue (growth 2) (max_hp 1000) (hp 500) (gauge 100) (levels (healing-prayer {level})))
      (fighter a dummy blue (max_hp 2000) (hp 500) (gauge 20))
      (fighter b dummy blue (hp 100) (gauge 10))
      (fighter e dummy red)
      (act f healing-prayer a))
    """
    let units = result.State.Units
    eq selfHp units["f"].Hp
    eq allyHp units["a"].Hp
    eq 100 units["b"].Hp
    eq (Rational.ofInt 40) units["a"].Gauge
    eq (Rational.ofInt 10) units["b"].Gauge
    eq cooldown units["f"].Cooldowns["healing-prayer"]

[<TestCase(1, 1, 2, 100, 0, 15)>]
[<TestCase(1, 2, 3, 150, 0, 25)>]
[<TestCase(1, 3, 5, 200, 50, 25)>]
[<TestCase(2, 1, 2, 100, 0, 20)>]
[<TestCase(2, 2, 3, 150, 0, 30)>]
[<TestCase(2, 3, 5, 200, 50, 30)>]
[<TestCase(3, 1, 2, 100, 0, 20)>]
[<TestCase(3, 2, 3, 150, 0, 30)>]
[<TestCase(3, 3, 5, 200, 50, 30)>]
[<TestCase(4, 1, 2, 100, 0, 25)>]
[<TestCase(4, 2, 3, 150, 0, 35)>]
[<TestCase(4, 3, 5, 200, 50, 35)>]
[<TestCase(5, 1, 2, 100, 0, 30)>]
[<TestCase(5, 2, 3, 150, 0, 40)>]
[<TestCase(5, 3, 5, 200, 50, 40)>]
let burstPrayerHealsAndRaisesGaugeForAllies level burst growth cost expectedAp rate =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter f faenan blue (growth {growth}) (max_hp 1000) (hp 400) (gauge 100) (ap {cost}) (levels (healing-prayer {level})))
      (fighter a dummy blue (max_hp 2000) (hp 500) (gauge 20))
      (fighter e dummy red)
      (act f healing-prayer (burst {burst})))
    """
    let units = result.State.Units
    eq (400+10*rate) units["f"].Hp
    eq (500+20*rate) units["a"].Hp
    eq (Rational.ofInt 20) units["f"].Gauge
    eq (Rational.ofInt 40) units["a"].Gauge
    eq expectedAp units["f"].ActionPoints
    eq expectedAp units["a"].ActionPoints

[<TestCase(1, 600, 1, 4)>]
[<TestCase(3, 660, 2, 4)>]
[<TestCase(5, 750, 2, 3)>]
let protectionUsesLevelSpecificHealingImmunityAndCooldown level hp duration cooldown =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter f faenan blue (growth 2) (max_hp 1000) (hp 400) (gauge 100) (levels (lunar-protection {level})))
      (fighter a dummy blue (hp 400))
      (fighter e dummy red)
      (act f lunar-protection))
    """
    let units = result.State.Units
    eq hp units["f"].Hp
    eq hp units["a"].Hp
    for id in ["f"; "a"] do
        eq (Some duration) units[id].Statuses["outerplane-debuff-immunity"].Head.RemainingTurns
    eq cooldown units["f"].Cooldowns["lunar-protection"]

[<TestCase("", 3)>]
[<TestCase("(equipment faenan-ee-plus10)", 2)>]
let enhancedGearLowersPrayerCooldown equipment cooldown =
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter f faenan blue (growth 2) (max_hp 1000) (gauge 100) {equipment})
      (fighter a dummy blue)
      (fighter e dummy red)
      (act f healing-prayer a) (act f lunar-protection))
    """
    eq cooldown result.State.Units["f"].Cooldowns["healing-prayer"]

[<TestCase(1,135)>]
[<TestCase(2,145)>]
[<TestCase(3,145)>]
[<TestCase(4,155)>]
[<TestCase(5,155)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a faenan blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (luster-explosion {level})))
      (fighter d coefficient-dummy red) (act a luster-explosion d))"""
    eq (10000-damage) result.State.Units["d"].Hp
