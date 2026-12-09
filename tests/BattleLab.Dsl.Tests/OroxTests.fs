module BattleLab.Dsl.OroxTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/orox.battle"
      read "statuses/outerplane-effect-resistance.battle"
      read "statuses/leo-resilience-up-short.battle" ]

let private run source = BattleLab.Dsl.ChainPackFixtures.load (("orox-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/orox.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 21, 2)>]
[<TestCase(17, 1, 3)>]
let oneHitCheckControlsBothGaugeAndCooldown seed gauge cooldown =
    let result = run $"""
    (unit striker (stats (speed 94) (max_hp 1000))
      (skill jab (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
    (scenario (seed {seed}) (max_turns 2)
      (fighter o orox blue (attack 100) (max_hp 1000) (critical_rate 0%%) (growth 6) (gauge 100) (levels (sturdy-body 5) (pressure-festival 5)))
      (fighter e striker red (gauge 99))
      (act o pressure-festival)
      (act e jab o))
    """
    let orox = result.State.Units["o"]
    eq (Rational.ofInt gauge) orox.Gauge
    eq cooldown orox.Cooldowns["pressure-festival"]
    eq 25 orox.ActionPoints

[<TestCase(3, 4, "leo-resilience-up-short")>]
[<TestCase(4, 3, "leo-resilience-up-short")>]
[<TestCase(5, 3, "outerplane-effect-resistance")>]
let ultimateCooldownAndStatusFollowTheRawLevel level cooldown buff =
    let result = run $"""
    (unit enemy (stats (speed 94) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 1) (max_turns 1)
      (fighter o orox blue (attack 100) (max_hp 1000) (critical_rate 0%%) (gauge 100) (levels (pressure-festival {level})))
      (fighter e enemy red)
      (act o pressure-festival))
    """
    let orox = result.State.Units["o"]
    eq cooldown orox.Cooldowns["pressure-festival"]
    Assert.That(orox.Statuses.ContainsKey buff, Is.True)

[<TestCase(1, 1, 80)>]
[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let tackleBurstCostsExactApAndKeepsFirstBuff burst growth ap =
    let result = run $"""
    (unit enemy (stats (speed 94) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 1) (max_turns 1)
      (fighter o orox blue (attack 100) (max_hp 1000) (critical_rate 0%%) (growth {growth}) (gauge 100) (ap {ap}))
      (fighter e enemy red)
      (act o shoulder-tackle (burst {burst})))
    """
    let orox = result.State.Units["o"]
    eq 0 orox.ActionPoints
    Assert.That(orox.Statuses.ContainsKey "leo-resilience-up-short", Is.True)

[<TestCase(1,0,61)>]
[<TestCase(2,0,66)>]
[<TestCase(3,0,77)>]
[<TestCase(4,0,87)>]
[<TestCase(5,0,102)>]
[<TestCase(1,1,61)>]
[<TestCase(5,1,102)>]
[<TestCase(1,2,92)>]
[<TestCase(5,2,153)>]
[<TestCase(1,3,61)>]
[<TestCase(5,3,102)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor orox blue (gauge 100) (growth 5) (ap 300) (attack 100) (max_hp 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (shoulder-tackle {level})))
      (fighter enemy coefficient-dummy red )
       (act actor shoulder-tackle {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,125)>]
[<TestCase(2,0,136)>]
[<TestCase(3,0,136)>]
[<TestCase(4,0,136)>]
[<TestCase(5,0,156)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor orox blue (gauge 100) (growth 3) (ap 300) (attack 100) (max_hp 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (pressure-festival {level})))
      (fighter enemy coefficient-dummy red )
       (act actor pressure-festival {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(2,120,0)>]
[<TestCase(3,160,30)>]
let auditBurstPenetrationAttachesOnlyToEnhancedDamage tier cost (percent:int) =
    let target = if tier=2 then "" else ""
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element earth) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter actor orox blue (growth 5) (gauge 100) (attack 100) (max_hp 1000)
        (ap {cost}) (critical_rate 0%%) (damage_increase 0%%))
      (fighter e foe red)
      (act actor shoulder-tackle (burst {tier}){target}))
    """
    let found =
        result.Events
        |> List.choose (function
            | DamageResolved row when row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "shoulder-tackle") ->
                Some row.Context.Profile.Policy.PenetrationBonus
            | _ -> None)
    eq false (List.isEmpty found)
    for value in found do
        eq (bigint percent * value.Denominator) (100I * value.Numerator)
