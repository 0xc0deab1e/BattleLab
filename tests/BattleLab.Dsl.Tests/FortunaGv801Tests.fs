module BattleLab.Dsl.FortunaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/fortuna.battle"; "statuses/fortuna-ee-bleeding-target-rate.battle"; "statuses/fortuna-ee-bleed-damage.battle"; "statuses/beth-bleed.battle"; "statuses/gnosis-beth-everlasting-bleed.battle"; "statuses/fortuna-bleed.battle"; "statuses/fortuna-growth-effectiveness.battle"; "statuses/outerplane-attack-up.battle"; "statuses/outerplane-defense-down.battle"; "statuses/outerplane-freeze.battle"; "statuses/outerplane-heal-block.battle"; "statuses/outerplane-penetration-up.battle"; "statuses/outerplane-speed-down.battle" ]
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

[<TestCase("", 100, 72)>]
[<TestCase("(equipment fortuna-ee)", 150, 72)>]
[<TestCase("(equipment (fortuna-ee (enhancement 9)))", 150, 72)>]
[<TestCase("(equipment (fortuna-ee (enhancement 10)))", 150, 108)>]
[<TestCase("(equipment fortuna-ee-plus10)", 150, 108)>]
[<TestCase("(equipment (fortuna-ee (enhancement 10)) fortuna-ee-plus10)", 150, 108)>]
let gearSeparatesBleedingTargetDamageFromTheAlliedBleedTick gear attack tick =
    let result = run $"""
(status d15-fixture-poison (category debuff) (duration owner_turn_end 1)
 (periodic_damage poison owner_turn_start source_attack 500 dynamic once))
(unit d15-striker (stats (speed 90) (max_hp 1000) (attack 100))
 (skill strike (input_targets none) (damage_policy area allow_revival)
   (effect open (targets (where enemies (element_is target fire)) (apply beth-bleed)))
   (effect everlasting (targets (where enemies (element_is target water)) (apply gnosis-beth-everlasting-bleed 50)))
   (effect poisoned (targets (where enemies (element_is target earth)) (apply d15-fixture-poison)))
   (effect hit (targets enemies (integer_damage 1000 normal)))))
(unit d15-target (stats (speed 20) (max_hp 1000)) (skill wait (input_targets none)))
(scenario (seed 29) (max_turns 4)
 (fighter a d15-striker blue (gauge 100))
 (fighter f fortuna blue (growth 3) (speed 100) {gear})
 (fighter b d15-target red (element fire) (gauge 99))
 (fighter x d15-target red (element water) (gauge 98))
 (fighter p d15-target red (element earth) (gauge 97))
 (act a strike)
 (act b wait)
 (act x wait)
 (act p wait))
"""
    eq (1000 - attack - tick) result.State.Units["b"].Hp
    eq 850 result.State.Units["x"].Hp
    eq 850 result.State.Units["p"].Hp
