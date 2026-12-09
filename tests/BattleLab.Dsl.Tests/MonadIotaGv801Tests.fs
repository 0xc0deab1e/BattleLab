module BattleLab.Dsl.MonadIotaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/monad-iota.battle"; "statuses/monad-iota-black-sun.battle"; "statuses/monad-iota-code-ra-power.battle"; "statuses/monad-iota-dark-entry-speed.battle"; "statuses/monad-iota-gear-crit.battle"; "statuses/monad-iota-golden-curse.battle"; "statuses/monad-iota-second-assist.battle"; "statuses/outerplane-attack-up.battle"; "statuses/outerplane-critical-damage-up.battle"; "statuses/outerplane-defense-down.battle"; "statuses/outerplane-penetration-up.battle"; "statuses/outerplane-speed-up.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let codeRaUsesEntrySunsAndAppliesGoldenCurse () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u monad-iota blue (gauge 100) (growth 6) (effectiveness 9999))
      (fighter e dummy red)
      (act u code-ra))
    
    """
    eq false (Map.containsKey "monad-iota-black-sun" result.State.Units["u"].Statuses)
    eq 1 result.State.Units["u"].Statuses["monad-iota-code-ra-power"].Head.Stacks
    eq (Some 1) result.State.Units["e"].Statuses["monad-iota-golden-curse"].Head.RemainingTurns
    eq 50 result.State.Units["u"].ActionPoints
