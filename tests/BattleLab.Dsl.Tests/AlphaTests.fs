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
    BattleLab.Dsl.ChainPackFixtures.load (("alpha-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private getChecks (events: BattleEvent list) =
    events |> List.choose (function EffectApplicationChecked report -> Some report | _ -> None)


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/alpha.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 40, 70)>]
[<TestCase(3, 50, 85)>]
[<TestCase(5, 60, 100)>]
let attackAndDefenseDownHaveDifferentLevelCurves level defenseChance attackChance =
    let result = run $"""
    (unit target (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter a alpha blue (gauge 100) (attack 100) (critical_rate 0%%) (levels (wailing-rhapsody {level}) (valiant-concerto {level})))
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

[<TestCase(1,0,120)>]
[<TestCase(2,0,130)>]
[<TestCase(3,0,130)>]
[<TestCase(4,0,140)>]
[<TestCase(5,0,150)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor alpha blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (wailing-rhapsody {level})))
      (fighter enemy coefficient-dummy red )
      (act actor wailing-rhapsody {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,87)>]
[<TestCase(2,0,97)>]
[<TestCase(3,0,97)>]
[<TestCase(4,0,107)>]
[<TestCase(5,0,117)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor alpha blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (valiant-concerto {level})))
      (fighter enemy coefficient-dummy red )
      (act actor valiant-concerto {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,114)>]
[<TestCase(2,0,124)>]
[<TestCase(3,0,124)>]
[<TestCase(4,0,134)>]
[<TestCase(5,0,134)>]
[<TestCase(1,1,114)>]
[<TestCase(5,1,134)>]
[<TestCase(1,2,114)>]
[<TestCase(5,2,134)>]
[<TestCase(1,3,114)>]
[<TestCase(5,3,134)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor alpha blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (night-at-the-opera {level})))
      (fighter enemy coefficient-dummy red )
      (act actor night-at-the-opera {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("(equipment alpha-ee)", 100, 1)>]
[<TestCase("(equipment alpha-ee-plus10)", 100, 2)>]
[<TestCase("(equipment alpha-ee-plus10)", 10000, 1)>]
let onlyPlusTenRefreshesEffectivenessOnAttackDefeat equipment hp applications =
    let result = run $"""
    (unit target (stats (speed 1) (max_hp {hp})) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter a alpha blue (attack 100) (gauge 100) {equipment})
      (fighter enemy target red) (fighter reserve target red (max_hp 10000))
      (act a wailing-rhapsody enemy)
      (act a wailing-rhapsody reserve))
    """
    let defeatGrants = result.Events |> List.filter (function
      | StatusApplied("a","alpha-gear-effectiveness",_)
      | StatusRefreshed("a","alpha-gear-effectiveness",_,_) -> true
      | _ -> false)
    eq applications defeatGrants.Length
