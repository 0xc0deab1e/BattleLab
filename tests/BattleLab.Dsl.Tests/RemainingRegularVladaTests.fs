module BattleLab.Dsl.RemainingRegularVladaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/vlada.battle"; "statuses/outerplane-ee-target-damage-plus10.battle"; "statuses/vlada-static-ee-attack.battle"
      "statuses/vlada-burn.battle"
      "statuses/vlada-team-growth.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("vlada-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let ultimateAppliesTwoIndependentBurnsAndGainsPriority () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a vlada blue (gauge 100) (critical_rate 0%) (attack 100))
      (fighter e foe red )
      (act a apocalypse))
    """
    eq 2 result.State.Units["e"].Statuses["vlada-burn"].Length
    eq (Rational.ofInt 15) result.State.Units["a"].Gauge
