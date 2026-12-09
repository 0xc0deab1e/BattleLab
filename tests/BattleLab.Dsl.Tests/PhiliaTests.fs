module BattleLab.Dsl.PhiliaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/philia.battle"
      read "statuses/philia-shocked-marker.battle"
      read "statuses/sigma-shock.battle"
      read "statuses/philia-growth-critical.battle"
      read "statuses/outerplane-stun.battle"
      read "statuses/outerplane-effectiveness-up.battle" ]

let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("philia-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private getChecks (events: BattleEvent list) =
    events |> List.choose (function EffectApplicationChecked report -> Some report | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/philia.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 40)>]
[<TestCase(4, 50)>]
let s1ShockUsesLevelChance level rate =
    let result = run $"""
    (unit philia-test-target (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter p philia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (effectiveness 999) (levels (just-the-two-of-us {level})))
      (fighter foe philia-test-target red)
      (act p just-the-two-of-us foe))
    """
    let shock = getChecks result.Events |> List.find (fun report -> report.Kind = StatusEffect "philia-shocked-marker")
    eq (Some(Rational.ofDecimal (decimal rate / 100m))) shock.ActivationRate

[<TestCase(1, 2, 80)>]
[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let everyUnlockedBurstCarriesB1Shock burst growth ap =
    let result = run $"""
    (unit philia-test-target (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter p philia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (effectiveness 999) (growth {growth})
        (levels (the-apple-of-your-eye 5)) (ap {ap}))
      (fighter foe philia-test-target red)
      (act p the-apple-of-your-eye (burst {burst}) foe))
    """
    eq 0 result.State.Units["p"].ActionPoints
    eq 2 result.State.Units["p"].Cooldowns["the-apple-of-your-eye"]
    eq (Some 1) result.State.Units["foe"].Statuses["philia-shocked-marker"].Head.RemainingTurns
    let stun = getChecks result.Events |> List.find (fun report -> report.Kind = StatusEffect "outerplane-stun")
    eq (Some(Rational.ofDecimal 0.85m)) stun.ActivationRate

[<TestCase("", false, false)>]
[<TestCase("(equipment philia-ee)", true, false)>]
[<TestCase("(equipment philia-ee-plus10)", true, true)>]
let gaugeImmunityIsSeparateFromGearShockAndStun equipment hasShock checksStun =
    let result = run $"""
    (status priority-ward (immunity gauge_reduction))
    (unit warded (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none))
      (passive (trigger enter entered_battle owner 1 (targets self (apply priority-ward)))))
    (scenario (seed 17) (max_turns 1)
      (fighter p philia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (growth 6) (levels (out-of-my-way 3)) {equipment})
      (fighter foe warded red (gauge 70) (resilience 999))
      (act p out-of-my-way foe))
    """
    let reports = getChecks result.Events
    let foe = result.State.Units["foe"]
    eq (Rational.ofInt 70) foe.Gauge
    eq ImmuneApplication (reports |> List.find (fun report -> report.Kind = GaugeReduction)).Result
    eq hasShock (Map.containsKey "philia-shocked-marker" foe.Statuses)
    eq (if hasShock then 1 else 0) (reports |> List.filter (fun report ->
        report.Kind = StatusEffect "philia-shocked-marker" && not report.ChecksResistance && not report.IgnoresImmunity) |> List.length)
    eq (if checksStun then 1 else 0) (reports |> List.filter (fun report ->
        report.Kind = StatusEffect "outerplane-stun" && report.ActivationRate = Some(Rational.ofDecimal 0.30m)) |> List.length)
    let philia = result.State.Units["p"]
    eq 25 philia.ActionPoints
    eq 3 philia.Cooldowns["out-of-my-way"]
    eq (Some 2) philia.Statuses["outerplane-effectiveness-up"].Head.RemainingTurns

[<TestCase(3, false, 15, 0)>]
[<TestCase(4, false, 18, 0)>]
[<TestCase(6, false, 21, 25)>]
[<TestCase(6, true, 21, 25)>]
let growthCritDoesNotDoubleAssembledStats growth assembled expectedCrit expectedAp =
    let origin =
        if assembled then
            "(stat_source assembled) (speed 119) (max_hp 6857) (attack 2460) (defense 1186) (effectiveness 140) (resilience 130) (critical_rate 21%) (critical_damage 180%) (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0)"
        else ""
    let result = run $"""
    (unit philia-test-target (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter p philia blue (gauge 100) (growth {growth}) {origin})
      (fighter foe philia-test-target red)
      (act p just-the-two-of-us foe))
    """
    let philia = result.State.Units["p"]
    eq (Rational.ofDecimal (decimal expectedCrit / 100m)) (EffectiveStats.value result.State philia CriticalRateStat)
    eq expectedAp philia.ActionPoints

[<TestCase(1,0,125)>]
[<TestCase(2,0,135)>]
[<TestCase(3,0,145)>]
[<TestCase(4,0,145)>]
[<TestCase(5,0,155)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor philia blue (critical_damage 100%%) (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (just-the-two-of-us {level})))
      (fighter enemy coefficient-dummy red )
       (act actor just-the-two-of-us {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,174)>]
[<TestCase(2,0,184)>]
[<TestCase(3,0,184)>]
[<TestCase(4,0,199)>]
[<TestCase(5,0,199)>]
[<TestCase(1,1,226)>]
[<TestCase(5,1,258)>]
[<TestCase(1,2,313)>]
[<TestCase(5,2,358)>]
[<TestCase(1,3,348)>]
[<TestCase(5,3,398)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor philia blue (critical_damage 100%%) (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (the-apple-of-your-eye {level})))
      (fighter enemy coefficient-dummy red )
       (act actor the-apple-of-your-eye {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,256)>]
[<TestCase(2,0,256)>]
[<TestCase(3,0,256)>]
[<TestCase(4,0,271)>]
[<TestCase(5,0,286)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor philia blue (critical_damage 100%%) (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (out-of-my-way {level})))
      (fighter enemy coefficient-dummy red )
       (act actor out-of-my-way {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("philia-shocked-marker")>]
[<TestCase("sigma-shock")>]
let preexistingShockAdds300PermilleBeforeBurstApplication shock =
    let result = runCoefficient $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill wait (input_targets none))
      (passive (trigger init entered_battle owner 1 (targets self (apply {shock})))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor philia blue (growth 3) (gauge 100) (ap 120) (attack 100)
        (critical_rate 0%%) (critical_damage 100%%) (damage_increase 0%%))
      (fighter enemy coefficient-dummy red)
      (act actor the-apple-of-your-eye (burst 2) enemy))
    """
    eq (10000 - 313) result.State.Units["enemy"].Hp

[<TestCase(0, false, 0, 174)>]
[<TestCase(1, false, 1, 226)>]
[<TestCase(2, false, 1, 313)>]
[<TestCase(3, false, 1, 348)>]
[<TestCase(1, true, 0, 174)>]
let burstShockIsCheckedBeforeDamageAndTicksOnce tier immune ticks directDamage =
    let burst = if tier=0 then "" else $" (burst {tier})"
    let immunity = if immune then "(immunity outerplane-stun philia-shocked-marker)" else "(immunity outerplane-stun)"
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (element dark) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter p philia blue (attack 100) (effectiveness 999) (critical_rate 0%%) (damage_increase 0%%)
        (gauge 100) (growth 5) (ap 160))
      (fighter foe foe red (speed 100) (gauge 90) {immunity})
      (act p the-apple-of-your-eye{burst} foe)
      (act foe wait))
    """
    eq (10000-directDamage-68*ticks) result.State.Units["foe"].Hp
