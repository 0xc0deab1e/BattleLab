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
      read "statuses/ritri-growth-resilience.battle"
      read "statuses/ritri-barrier.battle" ]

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

[<TestCase(1, 0, 150)>]
[<TestCase(2, 1, 150)>]
[<TestCase(3, 2, 150)>]
[<TestCase(4, 3, 300)>]
[<TestCase(5, 0, 450)>]
[<TestCase(5, 3, 450)>]
let barrierUsesCasterMaxHpAndLowestAllyHpRatio level burst amount =
    let command = if burst = 0 then "" else $" (burst {burst})"
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r ritri blue (gauge 100) (growth 5) (max_hp 1000) (ap 160)
        (levels (triple-thump-smash {level})))
      (fighter low-ratio dummy blue (max_hp 2000) (hp 800))
      (fighter low-hp dummy blue (max_hp 1000) (hp 600))
      (fighter foe dummy red)
      (act r triple-thump-smash{command}))
    """
    let barrier = result.State.Units["low-ratio"].Statuses["ritri-barrier"].Head
    eq (Rational.ofInt amount) barrier.Value
    eq (Some 2) barrier.RemainingTurns
    for id in ["r"; "low-hp"; "foe"] do
        eq false (Map.containsKey "ritri-barrier" result.State.Units[id].Statuses)
