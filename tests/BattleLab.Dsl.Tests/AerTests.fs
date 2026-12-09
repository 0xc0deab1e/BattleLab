module BattleLab.Dsl.AerTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ "units/aer.battle"; "statuses/aer-gear-pierce.battle"; "statuses/outerplane-critical-up.battle"; "statuses/aer-growth-critical-damage.battle" ]
    |> List.map read
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("aer-test.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/aer.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 20, 3)>]
[<TestCase(2, 25, 3)>]
[<TestCase(3, 25, 2)>]
[<TestCase(5, 30, 2)>]
let beachDispelsEvenAtHighResilienceAndGainsGaugeOnlyWhileCriticalBuffed level gauge cooldown =
    let scenario = String.concat "\n" [
        "(status test-buff (category buff))"
        "(status test-protected (category buff) (dispellable false))"
        "(status test-debuff (category debuff))"
        "(unit fixture-ally (stats (speed 80) (max_hp 1000)) (skill idle (input_targets none))"
        "  (passive (trigger prep entered_battle owner 1 (targets other_allies (apply outerplane-critical-up)))))"
        "(unit fixture-foe (stats (speed 80) (max_hp 1000) (resilience 9999)) (skill idle (input_targets none))"
        "  (passive (trigger prepare entered_battle owner 1 (each self (apply test-buff) (apply test-protected) (apply test-debuff)))))"
        "(scenario (seed 17) (max_turns 1)"
        $"  (fighter a aer blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (to-the-beach {level})))"
        "  (fighter s fixture-ally blue) (fighter e fixture-foe red (critical_damage_reduction 80%))"
        "  (act a to-the-beach e))"
    ]
    let result = run scenario
    let a = result.State.Units["a"]
    let e = result.State.Units["e"]
    eq (Rational.ofInt gauge) a.Gauge
    eq cooldown a.Cooldowns["to-the-beach"]
    eq false (Map.containsKey "test-buff" e.Statuses)
    eq true (Map.containsKey "test-protected" e.Statuses)
    eq true (Map.containsKey "test-debuff" e.Statuses)

[<TestCase("", true)>]
[<TestCase("(apply test-buff)", false)>]
[<TestCase("(apply test-debuff)", true)>]
let surfingExtraTurnDependsOnAnyBuffNotDebuffs grant expected =
    let scenario = String.concat "\n" [
        "(status test-buff (category buff))"
        "(status test-debuff (category debuff))"
        "(unit fixture-foe (stats (speed 80) (max_hp 1000)) (skill idle (input_targets none))"
        $"  (passive (trigger prep entered_battle owner 1 (each self {grant} (sequence)))))"
        "(scenario (seed 17) (max_turns 1)"
        "  (fighter a aer blue (attack 100) (critical_rate 0%) (damage_increase 0%) (gauge 100)) (fighter e fixture-foe red (critical_damage_reduction 80%))"
        "  (act a gone-surfing e))"
    ]
    let result = run scenario
    eq (if expected then Some "a" else None) result.State.ExtraTurn
    eq 4 result.State.Units["a"].Cooldowns["gone-surfing"]
    eq (if grant = "(apply test-buff)" then 625 else 750) result.State.Units["e"].Hp

[<Test>]
let burstThreeResetsSurfingAndConsumesExactly160Ap () =
    let name = "scenarios/aer-surfing-loop.battle"
    let result = run (File.ReadAllText(Path.Combine(root, name)))
    let a = result.State.Units["a"]
    eq 0 a.ActionPoints
    eq 0 (Map.tryFind "gone-surfing" a.Cooldowns |> Option.defaultValue 0)
    eq 3 a.Cooldowns["to-the-beach"]
    eq (Rational.ofInt 0) a.Gauge

[<TestCase(1,0,150)>]
[<TestCase(2,0,160)>]
[<TestCase(3,0,160)>]
[<TestCase(4,0,175)>]
[<TestCase(5,0,190)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor aer blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (whatever {level})))
      (fighter enemy coefficient-dummy red )
       (act actor whatever {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,190)>]
[<TestCase(2,0,190)>]
[<TestCase(3,0,190)>]
[<TestCase(4,0,205)>]
[<TestCase(5,0,225)>]
[<TestCase(1,1,247)>]
[<TestCase(5,1,292)>]
[<TestCase(1,2,285)>]
[<TestCase(5,2,337)>]
[<TestCase(1,3,384)>]
[<TestCase(5,3,437)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor aer blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (to-the-beach {level})))
      (fighter enemy coefficient-dummy red )
       (act actor to-the-beach {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,250)>]
[<TestCase(2,0,260)>]
[<TestCase(3,0,260)>]
[<TestCase(4,0,275)>]
[<TestCase(5,0,295)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor aer blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (gone-surfing {level})))
      (fighter enemy coefficient-dummy red )
       (act actor gone-surfing {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1, 364)>]
[<TestCase(2, 410)>]
[<TestCase(3, 554)>]
let beachBurstsAddEarthRateSeparatelyFromElementAdvantage tier damage =
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000)) (element earth) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor aer blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%))
      (fighter enemy dummy red)
      (act actor to-the-beach (burst {tier}) enemy))"""
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", "to-the-beach", 0, 0)>]
[<TestCase("(equipment aer-ee)", "to-the-beach", 0, 200)>]
[<TestCase("(equipment aer-ee-plus10)", "to-the-beach", 0, 200)>]
[<TestCase("(equipment aer-ee aer-ee-plus10)", "to-the-beach", 3, 200)>]
[<TestCase("(equipment aer-ee)", "gone-surfing", 0, 0)>]
[<TestCase("(equipment aer-ee-plus10)", "gone-surfing", 0, 200)>]
let gearPenetrationIsLimitedToOriginatingSkills equipment skill tier (pierce:int) =
    let burst = if tier=0 then "" else $" (burst {tier})"
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a aer blue (growth 5) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (ap 160) {equipment})
      (fighter e foe red)
      (act a {skill}{burst} e))
    """
    let factor = if skill="gone-surfing" then 2500 elif tier=3 then 2565 else 1900
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = bigint factor; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = (if tier=3 then 1500I else 1000I)
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000 - result.State.Units["e"].Hp))
    eq false (Map.containsKey "aer-gear-pierce" result.State.Units["a"].Statuses)

[<TestCase(200, true)>]
[<TestCase(10000, false)>]
let surfingGrantsAnExtraTurnForDefeatingBuffedFoes hp shouldGrant =
    let result = run $"""
    (status boon (category buff))
    (unit foe (stats (speed 1) (max_hp {hp})) (skill wait (input_targets none))
      (passive (trigger opening entered_battle owner 1 (targets self (apply boon)))))
    (scenario (seed 17) (max_turns 1)
      (fighter a aer blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100))
      (fighter e foe red) (fighter reserve foe red)
      (act a gone-surfing e))
    """
    eq (if shouldGrant then Some "a" else None) result.State.ExtraTurn

[<TestCase("earth", true, 400)>]
[<TestCase("earth", false, 0)>]
[<TestCase("water", true, 0)>]
let surfingBossModifierRequiresEarthAndBoss element boss extra =
    let tags = if boss then "(combat_tags boss)" else ""
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (element {element}) {tags} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a aer blue (attack 100) (element {element}) (critical_rate 0%%) (damage_increase 0%%) (gauge 100))
      (fighter e foe red) (act a gone-surfing e))
    """
    eq ((250*(1000+extra))/1000) (10000-result.State.Units["e"].Hp)
