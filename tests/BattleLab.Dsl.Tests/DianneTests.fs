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
      yield "dianne-ee.battle", File.ReadAllText(Path.Combine(root, "equipment/dianne-ee.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("dianne-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private cd skill (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind skill |> Option.defaultValue 0


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/dianne.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(89,1,10)>]
[<TestCase(89,2,10)>]
[<TestCase(17,1,0)>]
[<TestCase(17,2,0)>]
[<TestCase(17,3,10)>]
[<TestCase(17,4,10)>]
[<TestCase(17,5,20)>]
let s1AdvancesHighestAttack seed level points =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed {seed}) (max_turns 1)
      (fighter d dianne blue (gauge 100) (attack 1) (levels (hubby-captured {level})))
      (fighter a helper blue (attack 300)) (fighter b helper blue (attack 100))
      (fighter e helper red)
      (act d hubby-captured e))
    """
    eq (Rational.ofInt points) result.State.Units["a"].Gauge
    eq (Rational.ofInt 0) result.State.Units["b"].Gauge

[<TestCase(1,200,2,4)>]
[<TestCase(2,200,2,4)>]
[<TestCase(3,200,3,4)>]
[<TestCase(4,200,3,3)>]
[<TestCase(5,400,3,3)>]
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
      (fighter a helper blue (max_hp 2000) (hp 400))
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

[<TestCase(1,300,2,4)>]
[<TestCase(2,300,2,4)>]
[<TestCase(3,300,2,3)>]
[<TestCase(4,500,2,3)>]
[<TestCase(5,700,3,3)>]
let s3CleansesAndGrantsImmunity level healing turns cooldown =
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply bruise)))))
    (scenario (seed 17) (max_turns 1)
      (fighter d dianne blue (gauge 100) (max_hp 1000) (levels (blessed-wedding-road {level})))
      (fighter a helper blue (max_hp 2000) (hp 100))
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
    if burst >= 2 then
        eq (Some 1) (duration "outerplane-sustained-recovery" result.State.Units["a"])
        eq (Some 1) (duration "outerplane-sustained-recovery" result.State.Units["d"])
    else
        eq false (has "outerplane-sustained-recovery" result.State.Units["a"])

[<TestCase(1,100,800)>]
[<TestCase(2,150,1100)>]
[<TestCase(3,200,1100)>]
let s2SustainedRecoveryTicksOnceOnRecipientsTurn burst cost expected =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter d dianne blue (growth 5) (gauge 100) (ap {cost}) (attack 1) (max_hp 1000)
        (levels (not-letting-you-go 5)))
      (fighter a helper blue (max_hp 2000) (hp 400) (gauge 99))
      (fighter e helper red)
      (act d not-letting-you-go (burst {burst}))
      (act a wait))
    """
    let ally = result.State.Units["a"]
    eq expected ally.Hp
    eq false (has "outerplane-sustained-recovery" ally)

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

[<TestCase(1,0,98)>]
[<TestCase(2,0,108)>]
[<TestCase(3,0,108)>]
[<TestCase(4,0,118)>]
[<TestCase(5,0,118)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor dianne blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (hubby-captured {level})))
      (fighter enemy coefficient-dummy red )
      (act actor hubby-captured {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,72)>]
[<TestCase(2,0,82)>]
[<TestCase(3,0,82)>]
[<TestCase(4,0,82)>]
[<TestCase(5,0,82)>]
[<TestCase(1,1,72)>]
[<TestCase(5,1,82)>]
[<TestCase(1,2,72)>]
[<TestCase(5,2,82)>]
[<TestCase(1,3,97)>]
[<TestCase(5,3,107)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor dianne blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (not-letting-you-go {level})))
      (fighter enemy coefficient-dummy red )
      (act actor not-letting-you-go {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,94)>]
[<TestCase(2,0,104)>]
[<TestCase(3,0,104)>]
[<TestCase(4,0,104)>]
[<TestCase(5,0,104)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor dianne blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (blessed-wedding-road {level})))
      (fighter enemy coefficient-dummy red )
      (act actor blessed-wedding-road {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", 0, 0)>]
[<TestCase("(equipment dianne-ee)", 170, 5)>]
[<TestCase("(equipment (dianne-ee (enhancement 5)))", 197, 5)>]
[<TestCase("(equipment (dianne-ee (enhancement 9)))", 223, 5)>]
[<TestCase("(equipment (dianne-ee (enhancement 10)))", 230, 8)>]
[<TestCase("(equipment dianne-ee-plus10)", 230, 8)>]
[<TestCase("(equipment (dianne-ee (enhancement 10)) dianne-ee-plus10)", 230, 8)>]
[<TestCase("(equipment (dianne-ee (enhancement 9)) dianne-ee-plus10)", 230, 8)>]
let exclusiveDarkRateUsesEnhancementOncePerTarget equipment bonus gauge =
    let assembled =
        """(stat_source assembled) (max_hp 8489) (speed 112) (defense 2166)
           (effectiveness 120) (resilience 246) (penetration 0%)
           (critical_damage 180%) (damage_reduction 7.5%) (critical_damage_reduction 0%)"""
    for stats in [""; assembled] do
        let result = run $"""
        (unit helper (stats (speed 1) (max_hp 100000)) (skill wait (input_targets none)))
        (scenario (seed 89) (max_turns 1)
          (fighter d dianne blue (gauge 100) (growth 3) (attack 10000)
            (critical_rate 0%%) (damage_increase 0%%) {stats} {equipment})
          (fighter ally helper blue)
          (fighter e1 helper red (element dark))
          (fighter e2 helper red (element light))
          (act d not-letting-you-go))
        """
        // S2 Lv1 has a 720‰ coefficient. Dark also receives existing light/dark advantage.
        let dark = int (7200L * int64 (1000 + bonus) * 1200L / 1000000L)
        eq (100000 - dark) result.State.Units["e1"].Hp
        eq (100000 - 7200) result.State.Units["e2"].Hp
        eq (Rational.ofInt gauge) result.State.Units["ally"].Gauge
