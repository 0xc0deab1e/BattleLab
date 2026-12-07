module BattleLab.Dsl.CindyTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [ read "units/cindy.battle"; read "statuses/outerplane-attack-up.battle"; read "statuses/outerplane-speed-up.battle" ]
let private run source =
    Dsl.loadMany (("cindy-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private duration id (unit: BattleUnit) = unit.Statuses[id].Head.RemainingTurns

[<TestCase(1, 5, 1)>]
[<TestCase(4, 3, 2)>]
[<TestCase(5, 2, 2)>]
let shineAppliesBuffsAndUsesLevelData level cooldown turns =
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter c cindy blue (gauge 100) (levels (shine-crystal {level})))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act c shine-crystal))
    """
    for id in ["c"; "a"] do
        eq (Some turns) (duration "outerplane-attack-up" result.State.Units[id])
        eq (Some turns) (duration "outerplane-speed-up" result.State.Units[id])
    eq 0 result.State.Units["e"].Statuses.Count
    eq cooldown result.State.Units["c"].Cooldowns["shine-crystal"]

[<TestCase(1, 2, 60, 1)>]
[<TestCase(2, 3, 90, 1)>]
[<TestCase(3, 5, 120, 2)>]
let stormBurstKeepsSpeedAndConsumesExactAP burst growth ap turns =
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter c cindy blue (growth {growth}) (gauge 100) (ap {ap}) (levels (storm-crystal 5)) (equipment cindy-ee-plus10))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act c storm-crystal (burst {burst})))
    """
    eq 0 result.State.Units["c"].ActionPoints
    eq (Some turns) (duration "outerplane-speed-up" result.State.Units["c"])
    eq (Rational.ofInt 15) result.State.Units["c"].Gauge
    eq 0 result.State.Units["a"].Statuses.Count

[<Test>]
let stormExtendsBothBuffsOnTeamWithoutExtendingEnemies () =
    let result = read "scenarios/cindy-buff-cycle.battle" |> snd |> run
    for effect in ["outerplane-attack-up"; "outerplane-speed-up"] do
        eq (Some 2) (duration effect result.State.Units["c"])
        eq (Some 3) (duration effect result.State.Units["a"])
    eq 0 result.State.Units["e"].Statuses.Count
    eq 25 result.State.Units["c"].ActionPoints
    eq (Rational.ofInt 15) result.State.Units["c"].Gauge
