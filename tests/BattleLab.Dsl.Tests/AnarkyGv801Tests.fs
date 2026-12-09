module BattleLab.Dsl.AnarkyGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/anarky.battle"; "statuses/anarky-barrier.battle"; "statuses/anarky-counter.battle"; "statuses/anarky-defense-stacks-10.battle"; "statuses/anarky-defense-stacks-5.battle"; "statuses/anarky-gear-conditional-penetration.battle"; "statuses/anarky-gear-defense.battle"; "statuses/anarky-growth-reduction.battle"; "statuses/anarky-penetration-aura.battle"; "statuses/outerplane-taunt.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let ultimateUsesDefenseBarrierAndTauntsAtRankFive () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u anarky blue (defense 1000) (gauge 100) (levels (love-and-freedom 5)))
      (fighter a dummy blue) (fighter e dummy red (resilience 9999))
      (act u love-and-freedom))
    
    """
    eq (Rational.ofInt 400) result.State.Units["a"].Statuses["anarky-barrier"].Head.Value
    eq (Some 2) result.State.Units["a"].Statuses["anarky-counter"].Head.RemainingTurns
    eq (Some 2) result.State.Units["e"].Statuses["outerplane-taunt"].Head.RemainingTurns
    eq (Rational.ofInt 30) result.State.Units["a"].Gauge
