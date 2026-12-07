module BattleLab.Dsl.SnowTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [ read "units/snow.battle"; read "statuses/outerplane-freeze.battle" ]
let private run source =
    Dsl.loadMany (("snow-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase("fire", 60)>]
[<TestCase("water", 70)>]
let basicReducesOnlyFire element expected =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s snow blue (gauge 100) (effectiveness 999))
      (fighter d dummy red (gauge 70) (element {element}))
      (act s frigid-hail-fire d))
    """
    eq (Rational.ofInt expected) result.State.Units["d"].Gauge

[<TestCase(1, "", 0, 45, 55)>]
[<TestCase(3, "(equipment snow-ee)", 20, 40, 50)>]
[<TestCase(5, "(equipment snow-ee-plus10)", 40, 35, 45)>]
let frostblowUsesEffectiveLevelAndEquipment level equipment selfPoints firePoints waterPoints =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (status priority-ward (immunity gauge_reduction))
    (unit immune-dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none))
      (passive (trigger ward entered_battle owner 1 (targets self (apply priority-ward)))))
    (scenario (seed 17) (max_turns 1)
      (fighter s snow blue (growth 6) (gauge 100) (levels (frostblow {level})) (effectiveness 999) {equipment})
      (fighter f dummy red (gauge 70) (element fire))
      (fighter w dummy red (gauge 70) (element water))
      (fighter i immune-dummy red (gauge 70) (element fire))
      (act s frostblow))
    """
    eq (Rational.ofInt selfPoints) result.State.Units["s"].Gauge
    eq (Rational.ofInt firePoints) result.State.Units["f"].Gauge
    eq (Rational.ofInt waterPoints) result.State.Units["w"].Gauge
    eq (Rational.ofInt 70) result.State.Units["i"].Gauge
    eq 25 result.State.Units["s"].ActionPoints
    eq 3 result.State.Units["s"].Cooldowns["frostblow"]

[<TestCase(1, 2, 100, 1)>]
[<TestCase(2, 3, 150, 2)>]
[<TestCase(3, 5, 200, 2)>]
let iceChunkBurstConsumesExactAPAndKeepsLongerFreeze burst growth ap duration =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s snow blue (growth {growth}) (gauge 100) (levels (ice-chunk 5)) (effectiveness 999) (ap {ap}))
      (fighter e dummy red)
      (act s ice-chunk (burst {burst}) e))
    """
    eq 0 result.State.Units["s"].ActionPoints
    eq 2 result.State.Units["s"].Cooldowns["ice-chunk"]
    eq (Some duration) result.State.Units["e"].Statuses["outerplane-freeze"].Head.RemainingTurns
