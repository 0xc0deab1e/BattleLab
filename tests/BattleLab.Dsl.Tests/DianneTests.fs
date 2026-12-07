module BattleLab.Dsl.DianneTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "dianne.battle", File.ReadAllText(Path.Combine(root, "units/dianne.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]
let private run source = Dsl.loadMany (("dianne-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private cd skill (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind skill |> Option.defaultValue 0

[<TestCase(1,20)>]
[<TestCase(5,30)>]
let s1AdvancesHighestAttack level points =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dianne blue (gauge 100) (attack 1) (levels (hubby-captured {level})))
      (fighter a helper blue (attack 300)) (fighter b helper blue (attack 100))
      (fighter e helper red)
      (act d hubby-captured e))
    """
    eq (Rational.ofInt points) result.State.Units["a"].Gauge
    eq (Rational.ofInt 0) result.State.Units["b"].Gauge

[<TestCase(1,200,3,3)>]
[<TestCase(3,200,4,3)>]
[<TestCase(4,200,4,2)>]
[<TestCase(5,300,4,2)>]
let s2ExtendsFiniteBuffsAndHeals level healing turns cooldown =
    let result = run $"""
    (status blessing (category buff) (duration owner_turn_end 2))
    (status permanent-blessing (category buff) (duration permanent))
    (status bruise (category debuff) (duration owner_turn_end 2))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1
        (each self (apply blessing) (apply permanent-blessing) (apply bruise)))))
    (scenario (seed 17) (max_turns 1)
      (fighter d dianne blue (gauge 100) (max_hp 1000) (levels (not-letting-you-go {level})))
      (fighter a helper blue (hp 400))
      (fighter e1 helper red) (fighter e2 helper red)
      (act d not-letting-you-go))
    """
    let a = result.State.Units["a"]
    eq (400 + healing) a.Hp
    eq (Some turns) (duration "blessing" a)
    eq None (duration "permanent-blessing" a)
    eq (Some 2) (duration "bruise" a)
    eq (Rational.ofInt 20) result.State.Units["d"].Gauge
    eq cooldown (cd "not-letting-you-go" result.State.Units["d"])

[<TestCase(1,350,3,3)>]
[<TestCase(4,450,3,2)>]
[<TestCase(5,550,4,2)>]
let s3CleansesAndGrantsImmunity level healing turns cooldown =
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply bruise)))))
    (scenario (seed 17) (max_turns 1)
      (fighter d dianne blue (gauge 100) (max_hp 1000) (levels (blessed-wedding-road {level})))
      (fighter a helper blue (hp 100))
      (fighter e helper red)
      (act d blessed-wedding-road))
    """
    let a = result.State.Units["a"]
    eq (100 + healing) a.Hp
    eq false (has "bruise" a)
    eq (Some turns) (duration "outerplane-debuff-immunity" a)
    eq cooldown (cd "blessed-wedding-road" result.State.Units["d"])

[<TestCase(3,1,100,0,25)>]
[<TestCase(3,2,150,0,25)>]
[<TestCase(5,3,200,50,50)>]
let burstUsesCorrectUnlockAndApScope growth burst cost selfAp allyAp =
    let result = run $"""
    (unit helper (stats (speed 200) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dianne blue (growth {growth}) (gauge 100) (ap {cost}))
      (fighter a helper blue)
      (fighter e1 helper red) (fighter e2 helper red)
      (act d not-letting-you-go (burst {burst})))
    """
    eq selfAp result.State.Units["d"].ActionPoints
    eq allyAp result.State.Units["a"].ActionPoints
    eq (Rational.ofInt 20) result.State.Units["a"].Gauge
    eq (Rational.ofInt 20) result.State.Units["d"].Gauge

[<TestCase(3,0,0)>]
[<TestCase(4,5,0)>]
[<TestCase(6,10,25)>]
let growthSpeedAndEntryAp growth bonus ap =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dianne blue (growth {growth}) (gauge 100) (attack 1))
      (fighter a helper blue (attack 300))
      (fighter e helper red)
      (act d hubby-captured e))
    """
    eq (Rational.ofInt (112 + bonus)) (EffectiveStats.value result.State result.State.Units["d"] SpeedStat)
    eq (Rational.ofInt (80 + bonus)) (EffectiveStats.value result.State result.State.Units["a"] SpeedStat)
    eq ap result.State.Units["d"].ActionPoints

[<TestCase("dianne-ee",5)>]
[<TestCase("dianne-ee dianne-ee-plus10",8)>]
let equipmentGrantsGaugeOnceForMultipleContacts equipment points =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dianne blue (gauge 100) (equipment {equipment}))
      (fighter a helper blue) (fighter e1 helper red) (fighter e2 helper red)
      (act d not-letting-you-go))
    """
    eq (Rational.ofInt points) result.State.Units["a"].Gauge
    eq (Rational.ofInt (20 + points)) result.State.Units["d"].Gauge
