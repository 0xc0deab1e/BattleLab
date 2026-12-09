module BattleLab.Dsl.NaruKangTests

open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/naru-kang.battle" ::
    (["naru-kang-stun"; "naru-kang-reduction-24"; "naru-kang-reduction-48"
      "outerplane-defense-down"; "outerplane-invincibility"; "outerplane-debuff-immunity"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("naru-kang-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private opponents = """
(status trial-debuff (category debuff) (duration owner_turn_end 2))
(unit enemy (stats (speed 1) (max_hp 10000) (defense 0)) (element fire)
 (skill strike (input_targets enemies 1)
   (effect hit (targets chosen (damage 1000)))
   (effect debuff (each chosen (attempt trial-debuff skip ignore check (apply trial-debuff))))))
"""
let private remaining id result =
    result.State.Units["n"].Statuses |> Map.tryFind id |> Option.bind (List.head >> _.RemainingTurns)

[<TestCase(1, 1, 6, false)>]
[<TestCase(2, 2, 6, false)>]
[<TestCase(3, 2, 5, false)>]
[<TestCase(4, 3, 5, true)>]
[<TestCase(5, 3, 4, true)>]
let ultimatePaysHpAndProtectsAtTheRightMastery (level: int) (duration: int) (cooldown: int) (immune: bool) =
    let result = run (opponents + $"""
(scenario (seed 89) (max_turns 2)
 (fighter n naru-kang blue (growth 2) (max_hp 2000) (gauge 110) (levels (cyclone-change {level})))
 (fighter d enemy red (gauge 100)) (act n cyclone-change) (act d strike n))""")
    eq 20 result.State.Units["n"].Hp
    eq cooldown result.State.Units["n"].Cooldowns["cyclone-change"]
    eq (Some duration) (remaining "outerplane-invincibility" result)
    eq (if immune then Some 3 else None) (remaining "outerplane-debuff-immunity" result)
    eq (not immune) (Map.containsKey "trial-debuff" result.State.Units["n"].Statuses)

[<TestCase(300, 1)>]
[<TestCase(1, 1)>]
let ultimateIsNonLethalAtLowHp (hp: int) (expected: int) =
    let result = run (opponents + $"""
(scenario (seed 89) (max_turns 1)
 (fighter n naru-kang blue (growth 2) (max_hp 2000) (hp {hp}) (gauge 100))
 (fighter d enemy red) (act n cyclone-change))""")
    eq expected result.State.Units["n"].Hp

[<TestCase(2000, 1260)>]
[<TestCase(1000, 1890)>]
let basicDamageScalesWithLostHp (hp: int) (damage: int) =
    let result = run (opponents + $"""
(scenario (seed 89) (max_turns 1)
 (fighter n naru-kang blue (growth 2) (max_hp 2000) (hp {hp}) (gauge 100)
    (attack 1000) (critical_rate 0%%) (damage_increase 0%%) (levels (hurricane-combo 5)))
 (fighter d enemy red) (act n hurricane-combo d))""")
    eq (10000 - damage) result.State.Units["d"].Hp

[<TestCase(0, 0, 1850)>]
[<TestCase(1, 80, 2405)>]
[<TestCase(2, 120, 2775)>]
[<TestCase(3, 160, 2775)>]
let burstUsesOneDamageBonusAtATime (tier: int) (ap: int) (damage: int) =
    let burst = if tier = 0 then "" else $"(burst {tier})"
    let result = run (opponents + $"""
(scenario (seed 89) (max_turns 1)
 (fighter n naru-kang blue (growth 5) (gauge 100) (ap {ap})
    (attack 1000) (critical_rate 0%%) (damage_increase 0%%))
 (fighter d enemy red) (act n typhoon-kick {burst} d))""")
    eq (10000 - damage) result.State.Units["d"].Hp
    eq 0 result.State.Units["n"].ActionPoints

[<TestCase(2, 120, 5)>]
[<TestCase(3, 160, 3)>]
let onlyBurstThreeReducesUltimateCooldown (tier: int) (ap: int) (cooldown: int) =
    let result = run (opponents + $"""
(scenario (seed 89) (max_turns 2)
 (fighter n naru-kang blue (growth 5) (gauge 100) (ap {ap}) (max_hp 2000))
 (fighter d enemy red) (act n cyclone-change) (act n typhoon-kick (burst {tier}) d))""")
    eq cooldown result.State.Units["n"].Cooldowns["cyclone-change"]

[<TestCase("", 300, 500, 3)>]
[<TestCase("naru-kang-ee", 300, 500, 0)>]
[<TestCase("naru-kang-ee naru-kang-ee-plus10", 300, 1500, 0)>]
[<TestCase("naru-kang-ee naru-kang-ee-plus10", 10000, 500, 3)>]
let gearRewardsOnlyActualTyphoonKickDefeat (gear: string) (targetHp: int) (hp: int) (cooldown: int) =
    let gear = if gear = "" then "" else $"(equipment {gear})"
    let result = run (opponents + $"""
(scenario (seed 89) (max_turns 1)
 (fighter n naru-kang blue (growth 2) (gauge 100) (attack 1000) (max_hp 2000) (hp 500) {gear})
 (fighter d enemy red (hp {targetHp})) (fighter e enemy red) (act n typhoon-kick d))""")
    eq hp result.State.Units["n"].Hp
    eq cooldown (Map.tryFind "typhoon-kick" result.State.Units["n"].Cooldowns |> Option.defaultValue 0)

[<TestCase(3, false, false, 0)>]
[<TestCase(4, true, false, 0)>]
[<TestCase(5, true, false, 0)>]
[<TestCase(6, false, true, 25)>]
let growthReductionIsReplacedRatherThanStacked (growth: int) (first: bool) (second: bool) (ap: int) =
    let result = run (opponents + $"""
(scenario (seed 89) (max_turns 1)
 (fighter n naru-kang blue (growth {growth}) (gauge 100))
 (fighter d enemy red) (act n cyclone-change))""")
    eq first (Map.containsKey "naru-kang-reduction-24" result.State.Units["n"].Statuses)
    eq second (Map.containsKey "naru-kang-reduction-48" result.State.Units["n"].Statuses)
    eq ap result.State.Units["n"].ActionPoints

[<Test>]
let assembledGrowthDoesNotDuplicateDamageReduction () =
    let result = run (opponents + """
(scenario (seed 89) (max_turns 1)
 (fighter n naru-kang blue (growth 6) (gauge 100) (stat_source assembled)
   (speed 104) (max_hp 2000) (attack 1000) (defense 100)
   (effectiveness 80) (resilience 160) (critical_rate 0%) (critical_damage 150%)
   (penetration 0%) (damage_increase 0%) (damage_reduction 4.8%) (critical_damage_reduction 0%))
 (fighter d enemy red) (act n cyclone-change))""")
    eq false (Map.containsKey "naru-kang-reduction-48" result.State.Units["n"].Statuses)
    eq 25 result.State.Units["n"].ActionPoints
