module BattleLab.Dsl.StandardEvaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ read "units/eva.battle"; read "statuses/eva-boundary-shield.battle"; read "statuses/outerplane-attack-down.battle" ]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("standard-eva-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private cooldown (unit: BattleUnit) =
    Map.tryFind "healing" unit.Cooldowns |> Option.defaultValue 0

[<TestCase(0, 2, 0, 400, 0, 0, 2)>]
[<TestCase(1, 2, 80, 400, 0, 50, 2)>]
[<TestCase(2, 3, 160, 800, 50, 50, 2)>]
[<TestCase(3, 5, 200, 800, 50, 50, 0)>]
let healingTargetsBurstRecipientsAndReducesOwnCooldown burst growth ap selfHp selfAp allyAp expectedCooldown =
    let burstPlan = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1200)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e eva blue (growth {growth}) (gauge 100) (max_hp 1000) (hp 400) (ap {ap}) (levels (healing 5)))
      (fighter a dummy blue (hp 400))
      (fighter r dummy red)
      (act e healing {burstPlan} a))
    """
    let e = result.State.Units["e"]
    let a = result.State.Units["a"]
    eq selfHp e.Hp
    eq 880 a.Hp
    eq selfAp e.ActionPoints
    eq allyAp a.ActionPoints
    eq expectedCooldown (cooldown e)

[<TestCase("", 2)>]
[<TestCase("(equipment eva-ee)", 1)>]
[<TestCase("(equipment eva-ee-plus10)", 0)>]
let prismLensChangesOnlyHealingCooldown equipment expectedCooldown =
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1200)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter e eva blue (gauge 100) (max_hp 1000) {equipment})
      (fighter a dummy blue (hp 400))
      (fighter r dummy red)
      (act e healing a)
      (act e generating-boundary))
    """
    let e = result.State.Units["e"]
    eq expectedCooldown (cooldown e)
    eq 4 e.Cooldowns["generating-boundary"]
    eq 880 result.State.Units["a"].Hp

[<Test>]
let boundaryHealsAtLevelThreeAndAbsorbsFiveHundredDamage () =
    let result = read "scenarios/eva-boundary-absorption.battle" |> snd |> run
    let e = result.State.Units["e"]
    let a = result.State.Units["a"]
    eq 660 e.Hp
    eq 660 a.Hp
    eq 25 e.ActionPoints
    eq (Some 2) a.Statuses["eva-boundary-shield"].Head.RemainingTurns

[<TestCase(1,135)>]
[<TestCase(2,145)>]
[<TestCase(3,155)>]
[<TestCase(4,165)>]
[<TestCase(5,165)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a eva blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (firing-lens {level})))
      (fighter d coefficient-dummy red) (act a firing-lens d))"""
    eq (10000-damage) result.State.Units["d"].Hp
