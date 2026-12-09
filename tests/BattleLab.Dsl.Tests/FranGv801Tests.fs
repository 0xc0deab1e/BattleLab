module BattleLab.Dsl.FranGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/fran.battle"; "statuses/outerplane-ee-target-damage-plus10.battle"; "statuses/fran-barrier.battle"; "statuses/fran-counter.battle"; "statuses/fran-equipment-duration.battle"; "statuses/fran-growth-team-damage.battle"; "statuses/outerplane-defense-down.battle"; "statuses/outerplane-effectiveness-up.battle"; "statuses/outerplane-speed-up.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let hiddenEventUsesRecipientHealthForBarrier () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u fran blue (max_hp 1000) (gauge 100) (levels (hidden-event 5)))
      (fighter a dummy blue (max_hp 2000)) (fighter e dummy red)
      (act u hidden-event e))
    
    """
    eq (Some 2) result.State.Units["a"].Statuses["fran-counter"].Head.RemainingTurns
    eq (Rational.ofInt 400) result.State.Units["a"].Statuses["fran-barrier"].Head.Value
    eq (Rational.ofInt 200) result.State.Units["u"].Statuses["fran-barrier"].Head.Value
