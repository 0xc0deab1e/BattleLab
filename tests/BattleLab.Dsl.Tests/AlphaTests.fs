module BattleLab.Dsl.AlphaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ for path in [ "units/alpha.battle"; "statuses/alpha-growth-effectiveness.battle"
                    "statuses/alpha-gear-effectiveness.battle"; "statuses/outerplane-defense-down.battle"
                    "statuses/outerplane-attack-down.battle"; "statuses/outerplane-stun.battle" ] -> read path ]

let private run source =
    Dsl.loadMany (("alpha-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private getChecks (events: BattleEvent list) =
    events |> List.choose (function EffectApplicationChecked report -> Some report | _ -> None)

[<TestCase(1, 40, 70)>]
[<TestCase(3, 50, 85)>]
[<TestCase(5, 60, 100)>]
let attackAndDefenseDownHaveDifferentLevelCurves level defenseChance attackChance =
    let result = run $"""
    (unit target (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter a alpha blue (gauge 100) (levels (wailing-rhapsody {level}) (valiant-concerto {level})))
      (fighter enemy target red)
      (fighter other target red)
      (act a wailing-rhapsody enemy)
      (act a valiant-concerto))
    """
    let rates status =
        getChecks result.Events |> List.filter (fun report -> report.Kind = StatusEffect status)
        |> List.map _.ActivationRate
    let ratio rate = Some(Rational.ofDecimal (decimal rate / 100m))
    eq [ratio defenseChance] (rates "outerplane-defense-down")
    eq [ratio attackChance; ratio attackChance] (rates "outerplane-attack-down")

[<TestCase(1, 0, 2, 0, 50, true, 4)>]
[<TestCase(3, 1, 2, 80, 65, true, 3)>]
[<TestCase(5, 1, 2, 80, 85, true, 3)>]
[<TestCase(1, 2, 3, 160, 80, true, 4)>]
[<TestCase(5, 2, 3, 160, 100, true, 3)>]
[<TestCase(1, 3, 5, 200, 80, false, 4)>]
[<TestCase(5, 3, 5, 200, 100, false, 3)>]
let burstUsesOneRollPerTargetWithGrowthGates level burst growth ap rate checksResistance cooldown =
    let burstInput = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
    (status ward (immunity outerplane-stun))
    (unit target (stats (speed 80) (max_hp 1000) (resilience 999)) (skill wait (input_targets none)))
    (unit immune (stats (speed 80) (max_hp 1000) (resilience 999)) (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply ward)))))
    (scenario (seed 17) (max_turns 1)
      (fighter a alpha blue (gauge 100) (growth {growth}) (ap {ap}) (levels (night-at-the-opera {level})))
      (fighter foe target red)
      (fighter shielded immune red)
      (act a night-at-the-opera {burstInput}))
    """
    let checks = getChecks result.Events |> List.filter (fun report -> report.Kind = StatusEffect "outerplane-stun")
    eq 2 checks.Length
    let ordinary = checks |> List.find (fun report -> report.TargetId = "foe")
    let shielded = checks |> List.find (fun report -> report.TargetId = "shielded")
    eq (Some(Rational.ofDecimal (decimal rate / 100m))) ordinary.ActivationRate
    eq checksResistance ordinary.ChecksResistance
    eq false ordinary.IgnoresImmunity
    eq ImmuneApplication shielded.Result
    eq 0 result.State.Units["a"].ActionPoints
    eq cooldown result.State.Units["a"].Cooldowns["night-at-the-opera"]
    if burst = 3 && rate = 100 then
        eq (Some 1) result.State.Units["foe"].Statuses["outerplane-stun"].Head.RemainingTurns
