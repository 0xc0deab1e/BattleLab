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
    BattleLab.Dsl.ChainPackFixtures.load (("rico-test.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/rico.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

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
        (effectiveness 999) (attack 100) (critical_rate 0%%) (levels (settling-the-balance 5)))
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
        | AttackHit info when info.Result.Context.SourceId = "r" -> true | _ -> false)
    eq pre (applied < contact)

[<TestCase(1,0,112)>]
[<TestCase(2,0,122)>]
[<TestCase(3,0,132)>]
[<TestCase(4,0,142)>]
[<TestCase(5,0,142)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor rico blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (investment-shot {level})))
      (fighter enemy coefficient-dummy red )
      (act actor investment-shot {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,217)>]
[<TestCase(2,0,227)>]
[<TestCase(3,0,227)>]
[<TestCase(4,0,247)>]
[<TestCase(5,0,247)>]
[<TestCase(1,1,217)>]
[<TestCase(5,1,247)>]
[<TestCase(1,2,217)>]
[<TestCase(5,2,247)>]
[<TestCase(1,3,217)>]
[<TestCase(5,3,247)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor rico blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (settling-the-balance {level})))
      (fighter enemy coefficient-dummy red )
      (act actor settling-the-balance {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp
