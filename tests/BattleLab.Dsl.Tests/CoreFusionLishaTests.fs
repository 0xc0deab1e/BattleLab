module BattleLab.Dsl.CoreFusionLishaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in ["units/core-fusion-lisha.battle"; "statuses/core-fusion-lisha-gear-attack.battle"
                   "statuses/outerplane-attack-up.battle"; "statuses/outerplane-critical-damage-up.battle"
                   "statuses/outerplane-penetration-up.battle"; "statuses/lisha-growth-critical.battle"] do
        yield file, File.ReadAllText(Path.Combine(root, file)) ]
let private run source = Dsl.loadMany (("fusion-lisha-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private contacts skill events =
    events |> List.choose (function
        | UnquantifiedAttackHit(trace, target, _) when trace.Action.Choice.SkillId = skill -> Some target
        | _ -> None)
let private duration id (unit: BattleUnit) = unit.Statuses[id].Head.RemainingTurns
let private gauge expected (unit: BattleUnit) = eq (Rational.ofInt expected) unit.Gauge

[<TestCase(1, 3, 2)>]
[<TestCase(3, 2, 2)>]
[<TestCase(5, 2, 3)>]
let unbuffedStormUsesTwoTargetsAndOneEarthPriority level cooldown span =
    let result = run $"""
    (unit foe (stats (speed 10) (max_hp 1000)) (element earth) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l core-fusion-lisha blue (gauge 100) (levels (fierce-lightning-storm {level})))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act l fierce-lightning-storm a c))
    """
    eq ["a"; "c"] (contacts "fierce-lightning-storm" result.Events)
    let lisha = result.State.Units["l"]
    eq cooldown lisha.Cooldowns["fierce-lightning-storm"]
    eq (Some span) (duration "outerplane-penetration-up" lisha)
    gauge 30 lisha

[<Test>]
let ultimateBuffChangesStormToOneTargetAndReducesUltimate () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/core-fusion-lisha-walpurgis-cycle.battle")) |> run
    eq ["e"; "w"] (contacts "walpurgis-light" result.Events)
    eq ["e"] (contacts "fierce-lightning-storm" result.Events)
    let lisha = result.State.Units["l"]
    eq 1 lisha.Cooldowns["walpurgis-light"]
    eq (Some 2) (duration "outerplane-critical-damage-up" lisha)
    eq 25 lisha.ActionPoints
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State lisha CriticalRateStat)

[<Test>]
let burstThreeUsesAreaAndTakesImmediateExtraTurn () =
    let result = run """
    (unit foe (stats (speed 200) (max_hp 1000)) (element water) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter l core-fusion-lisha blue (gauge 100) (ap 160) (levels (swoosh-zap 5)))
      (fighter a foe red (gauge 99)) (fighter b foe red) (fighter c foe red)
      (act l fierce-lightning-storm (burst 3)) (act l swoosh-zap b))
    """
    eq ["a"; "b"; "c"] (contacts "fierce-lightning-storm" result.Events)
    eq ["b"] (contacts "swoosh-zap" result.Events)
    let lisha = result.State.Units["l"]
    eq 0 lisha.ActionPoints
    eq (Some 2) (duration "outerplane-attack-up" lisha)

// Seed 17 selects bucket 3 of 5: it fails at 60% and succeeds at 80%.
[<TestCase(1, false, 1)>]
[<TestCase(2, false, 1)>]
[<TestCase(3, true, 1)>]
[<TestCase(4, true, 1)>]
[<TestCase(5, true, 2)>]
let basicBuffPrecedesContactAtEveryLevel level grants span =
    let result = run $"""
    (unit foe (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l core-fusion-lisha blue (gauge 100) (levels (swoosh-zap {level})))
      (fighter a foe red)
      (act l swoosh-zap a))
    """
    let beforeContact =
        result.Events |> List.takeWhile (function
           | UnquantifiedAttackHit(trace, _, _) -> trace.Action.Choice.SkillId <> "swoosh-zap"
           | _ -> true)
    eq grants (beforeContact |> List.exists (function StatusApplied("l", "outerplane-attack-up", _) -> true | _ -> false))
    let status = Map.tryFind "outerplane-attack-up" result.State.Units["l"].Statuses
    eq (if grants then Some span else None) (status |> Option.bind (fun rows -> rows.Head.RemainingTurns))

[<TestCase("mage", 5)>]
[<TestCase("striker", 0)>]
let plusTenCountsOnlyOtherMageActionsAndCapsAtFive battleType stacks =
    let result = run $"""
    (unit ally (stats (speed 1000) (max_hp 1000)) (battle_type {battleType}) (skill wait (input_targets none)))
    (unit foe (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 6)
      (fighter a ally blue (gauge 100))
      (fighter l core-fusion-lisha blue (speed 1) (equipment core-fusion-lisha-ee-plus10))
      (fighter e foe red)
      (act a wait) (act a wait) (act a wait) (act a wait) (act a wait) (act a wait))
    """
    let lisha = result.State.Units["l"]
    eq stacks (lisha.Statuses |> Map.tryFind "core-fusion-lisha-gear-attack" |> Option.map (fun rows -> rows.Head.Stacks) |> Option.defaultValue 0)

[<Test>]
let assembledCritDoesNotReapplyTranscendence () =
    let result = run """
    (unit foe (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter m core-fusion-lisha blue (growth 5))
      (fighter l core-fusion-lisha blue (growth 6) (stat_source assembled)
        (speed 124) (max_hp 7665) (attack 2679) (defense 1217) (critical_rate 21%)
        (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%)
        (critical_damage_reduction 0%) (final_damage_increase 0%) (final_damage_reduction 0%)
        (effectiveness 140) (resilience 130))
      (fighter e foe red (gauge 100)) (act e wait))
    """
    eq (Rational.ofDecimal 0.18m) (EffectiveStats.value result.State result.State.Units["m"] CriticalRateStat)
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State result.State.Units["l"] CriticalRateStat)
    eq 25 result.State.Units["l"].ActionPoints
