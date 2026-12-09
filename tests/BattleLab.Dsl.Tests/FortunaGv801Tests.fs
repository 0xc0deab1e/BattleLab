module BattleLab.Dsl.FortunaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/fortuna.battle"; "statuses/fortuna-bleed.battle"; "statuses/fortuna-growth-effectiveness.battle"; "statuses/outerplane-attack-up.battle"; "statuses/outerplane-defense-down.battle"; "statuses/outerplane-freeze.battle"; "statuses/outerplane-heal-block.battle"; "statuses/outerplane-penetration-up.battle"; "statuses/outerplane-speed-down.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let virtusDueGivesOnlyWaterAlliesPenetrationAndChecksTwoDebuffs () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u fortuna blue (gauge 100) (effectiveness 9999) (levels (virtuss-due 5)))
      (fighter a dummy blue (element fire)) (fighter e dummy red)
      (act u virtuss-due e))
    
    """
    eq true (Map.containsKey "outerplane-penetration-up" result.State.Units["u"].Statuses)
    eq false (Map.containsKey "outerplane-penetration-up" result.State.Units["a"].Statuses)
    eq (Some 2) result.State.Units["e"].Statuses["outerplane-speed-down"].Head.RemainingTurns
    eq (Some 2) result.State.Units["e"].Statuses["outerplane-heal-block"].Head.RemainingTurns
