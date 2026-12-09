module BattleLab.Dsl.GnosisDomineGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/gnosis-domine.battle"; "statuses/gnosis-domine-damage-stacks.battle"; "statuses/gnosis-domine-defense-stacks.battle"; "statuses/gnosis-domine-growth-effectiveness.battle"; "statuses/gnosis-domine-growth-gauge-efficiency.battle"; "statuses/gnosis-domine-spatial-distortion-enemy.battle"; "statuses/gnosis-domine-speed-target-damage.battle"; "statuses/outerplane-defense-down.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let originAppliesRankFiveFixedDamageAndDistortion () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u gnosis-domine blue (gauge 100) (defense 0) (levels (return-to-origin 5)))
      (fighter e dummy red (max_hp 10000) (penetration 50%))
      (act u return-to-origin))
    
    """
    let fixedDamage = result.Events |> List.choose (function DamageResolved row when row.Context.Profile.Kind = AdditionalDamage -> Some row.HpLost | _ -> None)
    eq [500] fixedDamage
    eq (Some 2) result.State.Units["e"].Statuses["gnosis-domine-spatial-distortion-enemy"].Head.RemainingTurns
