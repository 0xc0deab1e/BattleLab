module BattleLab.Dsl.RemainingPoolsideTricksterReginaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/poolside-trickster-regina.battle"
      "statuses/outerplane-penetration-up.battle"
      "statuses/poolside-regina-fire-pierce.battle"
      "statuses/poolside-regina-gear.battle"
      "statuses/poolside-regina-gear-critical.battle"
      "statuses/poolside-regina-growth-critical.battle"
      "statuses/poolside-regina-growth-damage.battle"
      "statuses/poolside-regina-team-water-attack.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("poolside-trickster-regina-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let normalSandCastleGrantsTwentyPriorityAgainstAnEnemy () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a poolside-trickster-regina blue (gauge 100) (critical_rate 0%) (attack 100) (growth 3))
      (fighter e foe red )
      (act a surprise-sand-castle e))
    """
    eq (Rational.ofInt 20) result.State.Units["a"].Gauge
    eq 9630 result.State.Units["e"].Hp
