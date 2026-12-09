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
      read "statuses/outerplane-attack-up.battle"
      read "statuses/sofia-growth-critical.battle"
      read "statuses/sofia-tempest-priority.battle" ]

let private run source = BattleLab.Dsl.ChainPackFixtures.load (("sofia-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/sofia.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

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
      (fighter s sofia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth 6) (gauge 100) (levels (lunge {level})) {equipment})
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
      (fighter s sofia blue (attack 100) (critical_rate 0%) (damage_increase 0%) (growth 2) (levels (lunge 1)) (equipment sofia-ee-plus10))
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
      (fighter s sofia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (gauge 100) (levels (quick-assault {level})) (ap {ap}))
      (fighter a partner blue) {extra}
      (fighter e dummy red)
      (act s quick-assault (burst {burst}) e))
    """
    let sofia = result.State.Units["s"]
    eq 0 sofia.ActionPoints
    eq (if levelFive = 1 then 1 else 2) sofia.Cooldowns["quick-assault"]
    eq (Some duration) sofia.Statuses["outerplane-speed-up"].Head.RemainingTurns
    eq (1000 - (if burst=1 then 184 elif burst=2 then 276 else 346) - (if twoAllies = 1 then 0 else 10)) result.State.Units["e"].Hp

[<TestCase(1,0,145)>]
[<TestCase(2,0,145)>]
[<TestCase(3,0,155)>]
[<TestCase(4,0,165)>]
[<TestCase(5,0,165)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor sofia blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (lunge {level})))
      (fighter enemy coefficient-dummy red )
       (act actor lunge {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,184)>]
[<TestCase(2,0,194)>]
[<TestCase(3,0,194)>]
[<TestCase(4,0,204)>]
[<TestCase(5,0,204)>]
[<TestCase(1,1,184)>]
[<TestCase(5,1,204)>]
[<TestCase(1,2,276)>]
[<TestCase(5,2,306)>]
[<TestCase(1,3,312)>]
[<TestCase(5,3,346)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor sofia blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (quick-assault {level})))
      (fighter enemy coefficient-dummy red )
       (act actor quick-assault {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,243)>]
[<TestCase(2,0,253)>]
[<TestCase(3,0,253)>]
[<TestCase(4,0,263)>]
[<TestCase(5,0,273)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor sofia blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (noble-strike {level})))
      (fighter enemy coefficient-dummy red )
       (act actor noble-strike {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1000,"",0)>]
[<TestCase(50,"",50)>]
[<TestCase(50,"(equipment sofia-ee-plus10)",65)>]
let nobleStrikeGrantsOnlyItsAttackDefeatReward hp equipment gauge =
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 1000)) (element water) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s sofia blue (growth 3) (gauge 100) (attack 100) (critical_rate 0%%) {equipment})
      (fighter e foe red (hp {hp}))
      (fighter other foe red)
      (act s noble-strike e))
    """
    let actor = result.State.Units["s"]
    eq (Rational.ofInt gauge) actor.Gauge
    let attack = actor.Statuses |> Map.tryFind "outerplane-attack-up"
    eq (gauge>0) (Option.isSome attack)
    attack |> Option.iter (fun x -> eq (Some 3) x.Head.RemainingTurns)
