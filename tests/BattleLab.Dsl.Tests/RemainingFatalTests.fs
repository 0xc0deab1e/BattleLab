module BattleLab.Dsl.RemainingFatalTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/fatal.battle"
      "statuses/fatal-boss-pierce-1.battle"
      "statuses/fatal-boss-pierce-3.battle"
      "statuses/fatal-boss-pierce-5.battle"
      "statuses/fatal-gear-speed-damage.battle"
      "statuses/fatal-stealth.battle"
      "statuses/fatal-team-growth.battle"
      "statuses/outerplane-attack-up.battle"
      "statuses/outerplane-speed-up.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("fatal-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let secondSkillLeavesOneTurnOfStealthAndTwoOfSpeed () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a fatal blue (gauge 100) (critical_rate 0%) (attack 100))
      (fighter e foe red )
      (act a veil-of-night e))
    """
    let self = result.State.Units["a"]
    eq (Some 1) self.Statuses["fatal-stealth"].Head.RemainingTurns
    eq (Some 2) self.Statuses["outerplane-speed-up"].Head.RemainingTurns
