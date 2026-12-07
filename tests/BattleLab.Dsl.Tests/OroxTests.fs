module BattleLab.Dsl.OroxTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/orox.battle"
      read "statuses/outerplane-effect-resistance.battle"
      read "statuses/leo-resilience-up-short.battle" ]

let private run source = Dsl.loadMany (("orox-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 21, 2)>]
[<TestCase(17, 1, 3)>]
let oneHitCheckControlsBothGaugeAndCooldown seed gauge cooldown =
    let result = run $"""
    (unit striker (stats (speed 94) (max_hp 1000))
      (skill jab (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
    (scenario (seed {seed}) (max_turns 2)
      (fighter o orox blue (growth 6) (gauge 100) (levels (sturdy-body 5) (pressure-festival 5)))
      (fighter e striker red (gauge 99))
      (act o pressure-festival)
      (act e jab o))
    """
    let orox = result.State.Units["o"]
    eq (Rational.ofInt gauge) orox.Gauge
    eq cooldown orox.Cooldowns["pressure-festival"]
    eq 25 orox.ActionPoints

[<TestCase(3, 4, "leo-resilience-up-short")>]
[<TestCase(4, 3, "leo-resilience-up-short")>]
[<TestCase(5, 3, "outerplane-effect-resistance")>]
let ultimateCooldownAndStatusFollowTheRawLevel level cooldown buff =
    let result = run $"""
    (unit enemy (stats (speed 94) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 1) (max_turns 1)
      (fighter o orox blue (gauge 100) (levels (pressure-festival {level})))
      (fighter e enemy red)
      (act o pressure-festival))
    """
    let orox = result.State.Units["o"]
    eq cooldown orox.Cooldowns["pressure-festival"]
    Assert.That(orox.Statuses.ContainsKey buff, Is.True)

[<TestCase(1, 1, 80)>]
[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let tackleBurstCostsExactApAndKeepsFirstBuff burst growth ap =
    let result = run $"""
    (unit enemy (stats (speed 94) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 1) (max_turns 1)
      (fighter o orox blue (growth {growth}) (gauge 100) (ap {ap}))
      (fighter e enemy red)
      (act o shoulder-tackle (burst {burst})))
    """
    let orox = result.State.Units["o"]
    eq 0 orox.ActionPoints
    Assert.That(orox.Statuses.ContainsKey "leo-resilience-up-short", Is.True)
