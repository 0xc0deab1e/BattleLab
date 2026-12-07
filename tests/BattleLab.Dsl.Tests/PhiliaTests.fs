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
      read "statuses/philia-growth-critical.battle"
      read "statuses/outerplane-stun.battle"
      read "statuses/outerplane-effectiveness-up.battle" ]

let private run source =
    Dsl.loadMany (("philia-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private getChecks (events: BattleEvent list) =
    events |> List.choose (function EffectApplicationChecked report -> Some report | _ -> None)

[<TestCase(1, 40)>]
[<TestCase(4, 50)>]
let s1ShockUsesLevelChance level rate =
    let result = run $"""
    (unit philia-test-target (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter p philia blue (gauge 100) (effectiveness 999) (levels (just-the-two-of-us {level})))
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
      (fighter p philia blue (gauge 100) (effectiveness 999) (growth {growth})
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
      (fighter p philia blue (gauge 100) (growth 6) (levels (out-of-my-way 3)) {equipment})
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
