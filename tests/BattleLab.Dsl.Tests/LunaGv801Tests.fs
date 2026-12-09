module BattleLab.Dsl.LunaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/luna.battle"; "statuses/luna-barrier.battle"; "statuses/luna-buff-lock.battle"; "statuses/luna-growth-resilience.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let emergenceShieldsEachAllyAndOnlyAdvancesOtherAlliesAtFive () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u luna blue (max_hp 1000) (gauge 100) (levels (heros-emergence 5)))
      (fighter a dummy blue) (fighter e dummy red)
      (act u heros-emergence a))
    
    """
    eq (Some 3) result.State.Units["a"].Statuses["luna-barrier"].Head.RemainingTurns
    eq (Rational.ofInt 150) result.State.Units["a"].Statuses["luna-barrier"].Head.Value
    eq (Rational.ofInt 30) result.State.Units["a"].Gauge
    eq (Rational.ofInt 0) result.State.Units["u"].Gauge
