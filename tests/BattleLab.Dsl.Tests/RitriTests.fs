module BattleLab.Dsl.RitriTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/ritri.battle"
      read "statuses/ritri-guard-minor.battle"
      read "statuses/ritri-guard-standard.battle"
      read "statuses/ritri-guard-strong.battle"
      read "statuses/ritri-guard-max.battle"
      read "statuses/ritri-growth-resilience.battle" ]

let private run source =
    Dsl.loadMany (("ritri-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 805)>]
[<TestCase(2, 805)>]
[<TestCase(3, 810)>]
[<TestCase(4, 815)>]
[<TestCase(5, 820)>]
let guardScalesRealDamageForAnAlly level expectedHp =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (unit striker (stats (speed 80) (max_hp 1000))
      (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 200)))))
    (scenario (seed 17) (max_turns 1)
      (fighter r ritri blue (levels (ritri-will-protect-you {level})))
      (fighter ally dummy blue)
      (fighter foe striker red (gauge 100))
      (act foe strike ally))
    """
    eq expectedHp result.State.Units["ally"].Hp

[<TestCase(1, 2, 80, 0)>]
[<TestCase(2, 3, 120, 0)>]
[<TestCase(3, 5, 160, 50)>]
let burstSpendsExactApAndOnlyB3AddsPriority burst growth ap expectedGauge =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r ritri blue (gauge 100) (growth {growth}) (ap {ap}) (levels (triple-thump-smash 3)))
      (fighter foe dummy red)
      (act r triple-thump-smash (burst {burst})))
    """
    let ritri = result.State.Units["r"]
    eq 0 ritri.ActionPoints
    eq (Rational.ofInt expectedGauge) ritri.Gauge
    eq 3 ritri.Cooldowns["triple-thump-smash"]
