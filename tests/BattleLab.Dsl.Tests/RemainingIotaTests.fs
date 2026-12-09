module BattleLab.Dsl.RemainingIotaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/iota.battle"; "statuses/iota-static-ee-effectiveness.battle"
      "statuses/iota-team-growth.battle"
      "statuses/outerplane-immortality.battle"
      "statuses/outerplane-invincibility.battle"
      "statuses/outerplane-speed-up.battle"
      "statuses/outerplane-stun.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("iota-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let hpCostIsNonlethalAndMaxRankPriorityReductionUsesItsOwnRoll () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a iota blue (gauge 100) (critical_rate 0%) (hp 1) (max_hp 1000) (attack 100) (effectiveness 200) (levels (code-khepri 5)))
      (fighter e foe red (gauge 80))
      (act a code-khepri e))
    """
    eq 1 result.State.Units["a"].Hp
    eq (Rational.ofInt 60) result.State.Units["e"].Gauge
