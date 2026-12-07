module BattleLab.Dsl.RicoTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ "units/rico.battle"; "statuses/outerplane-stun.battle"; "statuses/outerplane-effectiveness-up.battle"; "statuses/rico-short-effectiveness.battle" ]
    |> List.map read
let private run source =
    Dsl.loadMany (("rico-test.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 10)>]
[<TestCase(5, 20)>]
let investmentChecksTheLevelSpecificUltimateDelay level probability =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (ultimate ultimate)
      (skill ultimate (input_targets none)) (skill other (input_targets none))
      (passive (trigger prep entered_battle owner 1
        (each self (set_cooldown ultimate 2) (set_cooldown other 2)))))
    (scenario (seed 17) (max_turns 1)
      (fighter r rico blue (gauge 100) (effectiveness 999) (levels (investment-shot {level})))
      (fighter e dummy red)
      (act r investment-shot e))
    """
    let rates = result.Events |> List.choose (function
        | EffectApplicationChecked check when check.Kind = CooldownIncrease -> Some check.ActivationRate
        | _ -> None)
    eq [Some (Rational.ofDecimal (decimal probability / 100m))] rates
    eq 2 result.State.Units["e"].Cooldowns["other"]

[<TestCase(1, "", 0, 3)>]
[<TestCase(5, "(equipment rico-ee)", 50, 2)>]
[<TestCase(5, "(equipment rico-ee-plus10)", 50, 2)>]
let therapyHealsAndAppliesEquipmentGaugeWithoutDoubleCounting level gear gauge cooldown =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r rico blue (growth 6) (gauge 100) (hp 2000) (levels (financial-therapy {level})) {gear})
      (fighter e dummy red)
      (act r financial-therapy))
    """
    let rico = result.State.Units["r"]
    eq 5283 rico.Hp
    eq 25 rico.ActionPoints
    eq (Rational.ofInt gauge) rico.Gauge
    eq cooldown rico.Cooldowns["financial-therapy"]
    eq (level = 5) (rico.Statuses.ContainsKey "outerplane-effectiveness-up")

[<TestCase(1, 1, 60, "rico-short-effectiveness", 1, false)>]
[<TestCase(2, 3, 90, "outerplane-effectiveness-up", 2, false)>]
[<TestCase(3, 5, 120, "outerplane-effectiveness-up", 2, true)>]
let burstUsesCumulativeDurationAndTierThreeMovesApplicationBeforeContact tier growth cost status duration pre =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r rico blue (growth {growth}) (gauge 100) (ap {cost})
        (effectiveness 999) (levels (settling-the-balance 5)))
      (fighter e dummy red)
      (act r settling-the-balance (burst {tier}) e))
    """
    let rico = result.State.Units["r"]
    eq 0 rico.ActionPoints
    eq 2 rico.Cooldowns["settling-the-balance"]
    eq (Some duration) rico.Statuses[status].Head.RemainingTurns
    eq (Some 1) result.State.Units["e"].Statuses["outerplane-stun"].Head.RemainingTurns
    let applied = result.Events |> List.findIndex (function
        | StatusApplied ("r", id, _) when id = status -> true | _ -> false)
    let contact = result.Events |> List.findIndex (function
        | UnquantifiedAttackHit _ -> true | _ -> false)
    eq pre (applied < contact)
