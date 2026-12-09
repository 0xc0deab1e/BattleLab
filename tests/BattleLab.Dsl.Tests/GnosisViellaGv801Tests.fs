module BattleLab.Dsl.GnosisViellaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/gnosis-viella.battle"; "statuses/outerplane-ee-target-damage-plus10.battle"; "statuses/gnosis-viella-acid-focus-100.battle"; "statuses/gnosis-viella-acid-focus-75.battle"; "statuses/gnosis-viella-acid-poison.battle"; "statuses/gnosis-viella-equipment-pierce.battle"; "statuses/gnosis-viella-growth-defense.battle"; "statuses/gnosis-viella-growth-effectiveness.battle"; "statuses/gnosis-viella-venom-field-defense.battle"; "statuses/gnosis-viella-venom-field-mage.battle"; "statuses/gnosis-viella-venom-field-team.battle"; "statuses/outerplane-defense-down.battle"; "statuses/outerplane-stun.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let cocoonAppliesFieldToMageButNotStrikerAndGivesExtraTurn () =
    let result = run """

    (unit dummy (battle_type mage) (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (unit striker (battle_type striker) (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u gnosis-viella blue (gauge 100) (levels (cocoon-of-rebirth 4)))
      (fighter m dummy red) (fighter e striker red)
      (act u cocoon-of-rebirth))
    
    """
    eq (Some 2) result.State.Units["m"].Statuses["gnosis-viella-venom-field-mage"].Head.RemainingTurns
    eq false (Map.containsKey "gnosis-viella-venom-field-mage" result.State.Units["e"].Statuses)
    eq (Some 2) result.State.Units["u"].Statuses["gnosis-viella-venom-field-team"].Head.RemainingTurns
