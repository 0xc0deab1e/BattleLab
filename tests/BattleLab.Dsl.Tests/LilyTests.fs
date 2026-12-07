module BattleLab.Dsl.LilyTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/lily.battle"
      read "statuses/lily-marked-marker.battle"
      read "statuses/lily-growth-damage.battle"
      read "statuses/lily-ee-speed-down.battle"
      read "statuses/outerplane-attack-down.battle" ]
let private run source =
    Dsl.loadMany (("lily-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 1, 80, 0)>]
[<TestCase(2, 3, 120, 0)>]
[<TestCase(3, 5, 160, 50)>]
let burstRetainsAssistAndAddsPriorityAtB3 burst growth ap gauge =
    let source = File.ReadAllText(Path.Combine(root, "scenarios/lily-fox-hunt.battle"))
    let result =
        run (source.Replace("(growth 5)", $"(growth {growth})")
                   .Replace("(ap 160)", $"(ap {ap})")
                   .Replace("(burst 3)", $"(burst {burst})"))
    eq (Rational.ofInt gauge) result.State.Units["l"].Gauge
    eq (Rational.ofInt 40) result.State.Units["partner"].Gauge
    eq 0 result.State.Units["l"].ActionPoints
    eq 2 result.State.Units["l"].Cooldowns["fox-hunt"]

[<TestCase("", false, false)>]
[<TestCase("(equipment lily-ee)", false, false)>]
[<TestCase("(equipment lily-ee-plus10)", true, true)>]
let bearHuntUsesOneTurnEquipmentAndTwoTurnAttackDown equipment firstSlow secondSlow =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 27) (max_turns 1)
      (fighter l lily blue (gauge 100) (effectiveness 999) (levels (bear-hunt 5)) {equipment})
      (fighter d dummy red (gauge 70))
      (fighter e dummy red (gauge 60))
      (act l bear-hunt))
    """
    eq 3 result.State.Units["l"].Cooldowns["bear-hunt"]
    for id, expectedSlow in [ "d", firstSlow; "e", secondSlow ] do
        let statuses = result.State.Units[id].Statuses
        eq (Some 2) statuses["outerplane-attack-down"].Head.RemainingTurns
        eq expectedSlow (Map.containsKey "lily-ee-speed-down" statuses)
        if expectedSlow then eq (Some 1) statuses["lily-ee-speed-down"].Head.RemainingTurns
