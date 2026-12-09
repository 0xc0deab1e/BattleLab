module BattleLab.Dsl.ShuTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [read "units/shu.battle"; read "statuses/shu-growth-speed.battle"; read "statuses/outerplane-ee-wg-bonus.battle"]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("shu-case.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(0, 0, 3, 3, 200, 580, 0)>]
[<TestCase(1, 100, 3, 3, 270, 580, 0)>]
[<TestCase(2, 150, 3, 3, 270, 580, 25)>]
[<TestCase(3, 200, 5, 1, 350, 900, 25)>]
[<TestCase(3, 200, 5, 3, 370, 980, 25)>]
[<TestCase(3, 200, 5, 5, 400, 1100, 25)>]
let basicUsesLowestHpRatioAndBurstThreeReplacesRecovery burst ap growth level selfHp allyHp expectedAp =
    let selection = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
    (unit case-dummy (stats (speed 80) (max_hp 2000)) (element water) (skill idle (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s shu blue (gauge 100) (growth {growth}) (ap {ap}) (max_hp 1000) (hp 200) (attack 100) (critical_rate 0%%)
        (levels (dropping-the-beat {level})))
      (fighter a case-dummy blue (max_hp 4000) (hp 300))
      (fighter e case-dummy red)
      (act s dropping-the-beat {selection} e))
    """
    eq selfHp result.State.Units["s"].Hp
    eq allyHp result.State.Units["a"].Hp
    let damage = match level with 1 -> 131 | 5 -> 151 | _ -> 141
    eq (2000 - damage) result.State.Units["e"].Hp
    eq expectedAp result.State.Units["s"].ActionPoints
    eq expectedAp result.State.Units["a"].ActionPoints

[<TestCase(1, 3, 4)>]
[<TestCase(3, 2, 3)>]
[<TestCase(5, 1, 2)>]
let stripUsesLevelQuantityPreservesUndispellableAndDoesNotAttack level left cooldown =
    let result = run $"""
    (status one (category buff) (duration owner_turn_end 4))
    (status two (category buff) (duration owner_turn_end 4))
    (status three (category buff) (duration owner_turn_end 4))
    (status locked (category buff) (dispellable false))
    (unit enemy (stats (speed 80) (max_hp 1000))
      (passive (trigger setup entered_battle owner 1 (each self (apply locked) (apply one) (apply two) (apply three))))
      (skill idle (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s shu blue (gauge 100) (effectiveness 999) (levels (lets-get-the-party-started {level})))
      (fighter e enemy red)
      (act s lets-get-the-party-started e))
    """
    let enemy = result.State.Units["e"]
    eq left enemy.Statuses.Count
    eq true (enemy.Statuses.ContainsKey "locked")
    eq 1000 enemy.Hp
    eq cooldown result.State.Units["s"].Cooldowns["lets-get-the-party-started"]

[<TestCase(1, 450, 600, 1, 5)>]
[<TestCase(3, 550, 800, 1, 4)>]
[<TestCase(5, 550, 800, 0, 3)>]
let teamHealTestsDebuffBeforeRemovingIt level cleanHp debuffedHp left cooldown =
    let result = run $"""
    (status lab-party-debuff (category debuff) (duration owner_turn_end 4))
    (status lab-party-other (category debuff) (duration owner_turn_end 4))
    (unit ally (stats (speed 80) (max_hp 2000)) (skill idle (input_targets none)))
    (unit enemy (stats (speed 80) (max_hp 1000))
      (passive (trigger setup entered_battle owner 1 (each (highest enemies max_hp)
        (apply lab-party-debuff) (apply lab-party-other))))
      (skill idle (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s shu blue (gauge 100) (max_hp 1000) (hp 400) (levels (its-party-time {level})))
      (fighter a ally blue (hp 400))
      (fighter e enemy red)
      (act s its-party-time))
    """
    eq cleanHp result.State.Units["s"].Hp
    eq debuffedHp result.State.Units["a"].Hp
    eq left result.State.Units["a"].Statuses.Count
    eq cooldown result.State.Units["s"].Cooldowns["its-party-time"]

[<TestCase(1,131)>]
[<TestCase(2,141)>]
[<TestCase(3,141)>]
[<TestCase(4,151)>]
[<TestCase(5,151)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a shu blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (dropping-the-beat {level})))
      (fighter d coefficient-dummy red) (act a dropping-the-beat d))"""
    eq (10000-damage) result.State.Units["d"].Hp
