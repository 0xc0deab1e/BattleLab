module BattleLab.Dsl.SofiaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ read "units/sofia.battle"
      read "statuses/outerplane-speed-up.battle"
      read "statuses/sofia-growth-critical.battle"
      read "statuses/sofia-tempest-priority.battle" ]

let private run source = Dsl.loadMany (("sofia-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, false, 10)>]
[<TestCase(2, false, 15)>]
[<TestCase(3, false, 15)>]
[<TestCase(4, false, 15)>]
[<TestCase(5, false, 20)>]
[<TestCase(5, true, 26)>]
let lungePriorityFollowsLevelAndEquipment level equipped expected =
    let equipment = if equipped then "(equipment sofia-ee-plus10)" else ""
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s sofia blue (growth 6) (gauge 100) (levels (lunge {level})) {equipment})
      (fighter e dummy red)
      (act s lunge e))
    """
    let sofia = result.State.Units["s"]
    eq (Rational.ofInt expected) sofia.Gauge
    eq 25 sofia.ActionPoints
    eq (Rational.ofDecimal 1.88m) (EffectiveStats.value result.State sofia CriticalDamageStat)

[<Test>]
let assistingUsesItsOwnPriorityRatherThanAddingTheLevelOneBonus () =
    let result = run """
    (unit caller (stats (speed 150) (max_hp 1000))
      (skill call (input_targets enemies 1) (effect assist (targets other_allies (assist)))))
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter c caller blue (gauge 100))
      (fighter s sofia blue (growth 2) (levels (lunge 1)) (equipment sofia-ee-plus10))
      (fighter e dummy red)
      (act c call e))
    """
    let sofia = result.State.Units["s"]
    eq (Rational.ofInt 26) sofia.Gauge
    eq 0 sofia.ActionPoints
    eq (Rational.ofDecimal 1.80m) (EffectiveStats.value result.State sofia CriticalDamageStat)

[<TestCase(1, 2, 80, 0, 0, 1)>]
[<TestCase(2, 3, 120, 0, 0, 1)>]
[<TestCase(3, 5, 160, 1, 1, 2)>]
let quickAssaultBurstSpeedDurationAndGating burst growth ap twoAllies levelFive duration =
    let extra = if twoAllies = 1 then "(fighter b partner blue)" else ""
    let level = if levelFive = 1 then 5 else 1
    let result = run $"""
    (unit partner (stats (speed 90) (max_hp 1000))
      (skill partner-strike (input_targets enemies 1) (effect damage (targets chosen (damage 10)))))
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s sofia blue (growth {growth}) (gauge 100) (levels (quick-assault {level})) (ap {ap}))
      (fighter a partner blue) {extra}
      (fighter e dummy red)
      (act s quick-assault (burst {burst}) e))
    """
    let sofia = result.State.Units["s"]
    eq 0 sofia.ActionPoints
    eq (if levelFive = 1 then 1 else 2) sofia.Cooldowns["quick-assault"]
    eq (Some duration) sofia.Statuses["outerplane-speed-up"].Head.RemainingTurns
    eq (if twoAllies = 1 then 1000 else 990) result.State.Units["e"].Hp
