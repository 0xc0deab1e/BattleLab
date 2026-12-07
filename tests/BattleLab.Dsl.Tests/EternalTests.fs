module BattleLab.Dsl.EternalTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "eternal.battle", File.ReadAllText(Path.Combine(root, "units/eternal.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]

let private load source = Dsl.loadMany (("eternal-fixture.battle", source) :: pack) |> ok
let private run source = load source |> Scenario.run |> ok
let private has key (unit: BattleUnit) = Map.containsKey key unit.Statuses
let private duration key (unit: BattleUnit) = unit.Statuses[key].Head.RemainingTurns

[<Test>]
let ultimateWeakensUnselectedEnemiesToo () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e eternal blue (gauge 100) (effectiveness 1000) (levels (cannot-live-forever 5)))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act e cannot-live-forever a b))
    """
    for id in ["a"; "b"; "c"] do
        for effect in ["outerplane-defense-down"; "outerplane-speed-down"; "outerplane-heal-block"] do
            eq (Some 3) (duration effect result.State.Units[id])

[<Test>]
let basicCanTargetTheFinalEnemy () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e eternal blue (gauge 100) (effectiveness 1000) (levels (feast-of-the-dead 5)))
      (fighter a foe red)
      (act e feast-of-the-dead a))
    """
    eq (Some 2) (duration "outerplane-defense-down" result.State.Units["a"])

[<Test>]
let burstTwoWorksAtBaseThreeStarAndOnlyHitsOne () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e eternal blue (gauge 100) (growth 3) (ap 120) (effectiveness 1000)
        (levels (fools-paradise 5)))
      (fighter a foe red (element earth)) (fighter b foe red (element water))
      (act e fools-paradise (burst 2) a))
    """
    eq 0 result.State.Units["e"].ActionPoints
    eq true (has "outerplane-effectiveness-up" result.State.Units["e"])
    eq (Some 2) (duration "eternal-burn-marker" result.State.Units["a"])
    eq true (has "outerplane-attack-down" result.State.Units["a"])
    eq false (has "eternal-burn-marker" result.State.Units["b"])

[<Test>]
let ultimateWithExclusiveGearGrantsExtraTurn () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter e eternal blue (gauge 100) (growth 6) (equipment eternal-ee eternal-ee-plus10)
        (effectiveness 1000) (levels (feast-of-the-dead 5) (cannot-live-forever 5)))
      (fighter a foe red (gauge 90))
      (act e cannot-live-forever a) (act e feast-of-the-dead a))
    """
    eq 2L result.State.Units["e"].TurnsConsumed
    eq 0L result.State.Units["a"].TurnsConsumed
    eq 25 result.State.Units["e"].ActionPoints
    eq true (has "eternal-growth-effectiveness" result.State.Units["e"])
    eq true (has "eternal-gear-effectiveness" result.State.Units["e"])
