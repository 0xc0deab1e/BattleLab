module BattleLab.Dsl.MeneTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "mene.battle", File.ReadAllText(Path.Combine(root, "units/mene.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]
let private run source = Dsl.loadMany (("mene-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns
let private cd skill (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind skill |> Option.defaultValue 0

[<TestCase(1,130)>]
[<TestCase(3,160)>]
[<TestCase(5,190)>]
let basicHealsLowestHealthRatio level healing =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter m mene blue (gauge 100) (max_hp 1000) (levels (shark-attack {level})))
      (fighter a helper blue (hp 300))
      (fighter b helper blue (max_hp 2000) (hp 400))
      (fighter e helper red)
      (act m shark-attack e))
    """
    eq 300 result.State.Units["a"].Hp
    eq (400 + healing) result.State.Units["b"].Hp

[<TestCase(1,350,2)>]
[<TestCase(2,350,1)>]
[<TestCase(3,450,1)>]
[<TestCase(4,550,1)>]
[<TestCase(5,550,0)>]
let teamRecoveryShortensDebuffs level healing cooldown =
    let result = run $"""
    (status short (category debuff) (duration owner_turn_end 2))
    (status long (category debuff) (duration owner_turn_end 3) (dispellable false))
    (status blessing (category buff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1
        (each self (apply short) (apply long) (apply blessing)))))
    (scenario (seed 17) (max_turns 1)
      (fighter m mene blue (gauge 100) (max_hp 1000) (levels (sharks-are-friends {level})))
      (fighter a helper blue (hp 200))
      (fighter e helper red)
      (act m sharks-are-friends))
    """
    let a = result.State.Units["a"]
    eq (200 + healing) a.Hp
    eq false (has "short" a)
    eq (Some 1) (duration "long" a)
    eq (Some 3) (duration "blessing" a)
    eq cooldown (cd "sharks-are-friends" result.State.Units["m"])

[<TestCase(3,1,80,0)>]
[<TestCase(3,2,120,70)>]
[<TestCase(5,3,160,70)>]
let burstScopeCostsAndUnlock growth burst cost ap =
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply bruise)))))
    (scenario (seed 17) (max_turns 1)
      (fighter m mene blue (growth {growth}) (gauge 100) (max_hp 1000) (hp 400) (ap {cost}))
      (fighter a helper blue (hp 200))
      (fighter e helper red)
      (act m shark-attack (burst {burst}) e))
    """
    eq 530 result.State.Units["m"].Hp
    eq 330 result.State.Units["a"].Hp
    eq ap result.State.Units["m"].ActionPoints
    eq ap result.State.Units["a"].ActionPoints
    eq (Some (if burst = 3 then 1 else 3)) (duration "bruise" result.State.Units["a"])

[<Test>]
let ultimateBuffsLivingBeforeResurrectingAndHealing () =
    let result = run """
    (unit foe (stats (speed 200) (max_hp 1000))
      (skill kill (input_targets enemies 1) (effect kill (targets chosen (defeat test)))))
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter m mene blue (gauge 99) (max_hp 1000) (levels (wakey-wakey 5)))
      (fighter a helper blue)
      (fighter b helper blue (hp 200))
      (fighter e foe red (gauge 100))
      (act e kill a) (act m wakey-wakey))
    """
    eq 551 result.State.Units["a"].Hp
    eq 750 result.State.Units["b"].Hp
    eq false (has "outerplane-attack-up" result.State.Units["a"])
    eq (Some 2) (duration "outerplane-attack-up" result.State.Units["b"])
    eq true (result.Events |> List.exists (function Revived "a" -> true | _ -> false))

[<TestCase(3,0,0)>]
[<TestCase(4,5,0)>]
[<TestCase(6,10,25)>]
let growthSpeedAndEntryAp growth bonus ap =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter m mene blue (growth {growth}) (gauge 100))
      (fighter a helper blue)
      (fighter e helper red)
      (act m sharks-are-friends))
    """
    eq (Rational.ofInt (112 + bonus)) (EffectiveStats.value result.State result.State.Units["m"] SpeedStat)
    eq (Rational.ofInt (80 + bonus)) (EffectiveStats.value result.State result.State.Units["a"] SpeedStat)
    eq ap result.State.Units["m"].ActionPoints

[<TestCase(1,140)>]
[<TestCase(2,150)>]
[<TestCase(3,150)>]
[<TestCase(4,160)>]
[<TestCase(5,170)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a mene blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (shark-attack {level})))
      (fighter d coefficient-dummy red) (act a shark-attack d))"""
    eq (10000-damage) result.State.Units["d"].Hp
