module BattleLab.Dsl.CoreFusionSnowTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ read "units/core-fusion-snow.battle"; read "statuses/cf-snow-ee-penetration.battle"; read "statuses/cf-snow-boss-pierce.battle"; read "statuses/outerplane-freeze.battle"
      read "statuses/outerplane-speed-up.battle" ]
let private dummy =
    "(unit frost-target (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
let private run lines =
    let source = String.concat "\n" (dummy :: lines)
    BattleLab.Dsl.ChainPackFixtures.load (("fusion-snow-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private frozen (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind "outerplane-freeze" |> Option.bind (fun rows -> rows.Head.RemainingTurns)
let private contacts skill result =
    result.Events |> List.choose (function
        | DamageResolved row when (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = skill)) -> Some row.Context.TargetId
        | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/core-fusion-snow.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, "fire", 15, 60)>]
[<TestCase(2, "water", 5, 60)>]
[<TestCase(3, "fire", 15, 80)>]
[<TestCase(4, "water", 5, 80)>]
[<TestCase(5, "fire", 25, 100)>]
[<TestCase(5, "water", 15, 100)>]
let arrowUsesRankedChanceAndElementalMagnitude (level: int) (element: string) reduction odds =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $"(fighter s core-fusion-snow blue (attack 100) (speed 100) (critical_rate 0%%) (damage_increase 0%%) (growth 5) (gauge 100) (effectiveness 999) (levels (icicle-arrow {level})))"
        $"(fighter e frost-target red (element {element}) (gauge 70))"
        "(act s icicle-arrow e))" ]
    let checks = result.Events |> List.choose (function
        | EffectApplicationChecked check when check.Kind = GaugeReduction -> Some check
        | _ -> None)
    eq 1 checks.Length
    eq (Some (Rational.ofDecimal (decimal odds / 100m))) checks.Head.ActivationRate
    let expected = if checks.Head.Result = PassedApplication then 70 - reduction else 70
    eq (Rational.ofInt expected) result.State.Units["e"].Gauge

[<TestCase(1, 5, 0, false)>]
[<TestCase(3, 6, 1, false)>]
[<TestCase(5, 5, 2, false)>]
[<TestCase(5, 5, 2, true)>]
let snowBreakKeepsGrowthApAndImmunity level growth burst immune =
    let cost = if burst = 0 then 0 elif burst = 1 then 80 else 120
    let ap = if growth = 6 then max 0 (cost - 25) else cost
    let immunity = if immune then "(immunity outerplane-freeze)" else ""
    let action = if burst = 0 then "(act s snow-break e))" else $"(act s snow-break (burst {burst}) e))"
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $"(fighter s core-fusion-snow blue (attack 100) (speed 100) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (gauge 100) (ap {ap}) (levels (snow-break {level})))"
        $"(fighter e frost-target red (resilience 999) {immunity})"
        action ]
    eq 0 result.State.Units["s"].ActionPoints
    eq (Rational.ofInt (if level = 5 then 20 else 10)) result.State.Units["s"].Gauge
    eq (if level >= 3 then 2 else 3) result.State.Units["s"].Cooldowns["snow-break"]
    eq (if burst >= 2 && not immune then Some 2 else None) (frozen result.State.Units["e"])

[<TestCase(1, "fire", 1, 4, 60)>]
[<TestCase(3, "water", 1, 3, 70)>]
[<TestCase(5, "fire", 2, 3, 60)>]
let glacialRainAppliesSpeedAndRankedFreeze (level: int) (element: string) duration cooldown gauge =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $"(fighter s core-fusion-snow blue (attack 100) (speed 100) (critical_rate 0%%) (damage_increase 0%%) (growth 5) (gauge 100) (effectiveness 999) (levels (glacial-rain {level})))"
        $"(fighter e frost-target red (element {element}) (gauge 70))"
        "(act s glacial-rain e))" ]
    eq (Some duration) (frozen result.State.Units["e"])
    eq (Rational.ofInt gauge) result.State.Units["e"].Gauge
    eq cooldown result.State.Units["s"].Cooldowns["glacial-rain"]
    eq (Some 1) result.State.Units["s"].Statuses["outerplane-speed-up"].Head.RemainingTurns
    let speed = result.Events |> List.findIndex (function StatusApplied("s", "outerplane-speed-up", _) -> true | _ -> false)
    let hit = result.Events |> List.findIndex (function DamageResolved row when row.Context.TargetId = "e" -> true | _ -> false)
    Assert.That(speed, Is.LessThan hit)

[<Test>]
let aoeBurstClearsAnActiveUltimateAndInheritsBypass () =
    let result = run [
        "(scenario (seed 17) (max_turns 2)"
        "(fighter s core-fusion-snow blue (attack 100) (speed 100) (critical_rate 0%) (damage_increase 0%) (growth 5) (gauge 100) (ap 160) (levels (snow-break 5)))"
        "(fighter f frost-target red (element fire) (resilience 999))"
        "(fighter w frost-target red (element water) (resilience 999))"
        "(act s glacial-rain f)"
        "(act s snow-break (burst 3)))" ]
    eq ["f"; "w"] (contacts "snow-break" result |> List.sort)
    eq (Some 2) (frozen result.State.Units["f"])
    eq (Some 2) (frozen result.State.Units["w"])
    eq 0 (result.State.Units["s"].Cooldowns |> Map.tryFind "glacial-rain" |> Option.defaultValue 0)
    eq 0 result.State.Units["s"].ActionPoints
    eq (Rational.ofInt 40) result.State.Units["s"].Gauge

[<TestCase(1,0,135)>]
[<TestCase(2,0,146)>]
[<TestCase(3,0,146)>]
[<TestCase(4,0,157)>]
[<TestCase(5,0,179)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-snow blue (gauge 100) (growth 5) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (icicle-arrow {level})))
      (fighter enemy coefficient-dummy red )
       (act actor icicle-arrow {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,177)>]
[<TestCase(2,0,188)>]
[<TestCase(3,0,188)>]
[<TestCase(4,0,199)>]
[<TestCase(5,0,210)>]
[<TestCase(1,1,258)>]
[<TestCase(5,1,306)>]
[<TestCase(1,2,258)>]
[<TestCase(5,2,306)>]
[<TestCase(1,3,258)>]
[<TestCase(5,3,306)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (true && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-snow blue (gauge 100) (growth 5) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (snow-break {level})))
      (fighter enemy coefficient-dummy red )
       (act actor snow-break {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,316)>]
[<TestCase(2,0,327)>]
[<TestCase(3,0,327)>]
[<TestCase(4,0,350)>]
[<TestCase(5,0,350)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-snow blue (gauge 100) (growth 5) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (glacial-rain {level})))
      (fighter enemy coefficient-dummy red )
       (act actor glacial-rain {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", 177)>]
[<TestCase("(passive (trigger chilled entered_battle owner 1 (targets self (apply outerplane-freeze))))", 258)>]
let ordinarySnowBreakChecksFreezeBeforeItsOwnHit status damage =
    let result = runCoefficient $"""
    (unit dummy (element water) (stats (speed 1) (max_hp 10000)) {status} (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-snow blue (growth 5) (gauge 100) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%))
      (fighter enemy dummy red)
      (act actor snow-break enemy))"""
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", true, 0)>]
[<TestCase("(equipment core-fusion-snow-ee-plus10)", false, 0)>]
[<TestCase("(equipment core-fusion-snow-ee-plus10)", true, 300)>]
let upgradedIciclePiercesOnlyBossAndDoesNotPersist equipment boss (pierce:int) =
    let tags = if boss then "(combat_tags boss)" else ""
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element water) {tags} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s core-fusion-snow blue (speed 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) {equipment})
      (fighter e foe red)
      (act s icicle-arrow e))
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = 1235I; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1100I
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000-result.State.Units["e"].Hp))
    eq false (Map.containsKey "cf-snow-boss-pierce" result.State.Units["s"].Statuses)
