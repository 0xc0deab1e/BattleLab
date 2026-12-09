module BattleLab.Dsl.FenrirTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/fenrir.battle" ::
    (["fenrir-burst-pierce"; "fenrir-growth-defense-4"; "fenrir-growth-defense-6"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("fenrir-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private testFoe = """
(status fixture-shield (category buff) (duration owner_turn_end 2) (interceptor incoming 10 (shield)))
(unit dummy (stats (speed 1) (max_hp 10000)) (element fire)
 (skill shield (input_targets none) (trigger fixture entered_battle owner 1 (targets self (apply fixture-shield 500)))))
(unit bare-dummy (stats (speed 1) (max_hp 10000)) (element fire) (skill wait (input_targets none)))
"""

[<TestCase(10000, false, 1260, 126)>]
[<TestCase(10000, true, 760, 76)>]
[<TestCase(100, false, 100, 10)>]
let lifestealUsesHpLostNotShieldLossOrOverkill (hp: int) (shield: bool) (lost: int) (heal: int) =
    let dummy = if shield then "dummy" else "bare-dummy"
    let result = run (testFoe + $"""
(scenario (seed 83) (max_turns 1)
 (fighter f fenrir blue (growth 2) (gauge 100) (hp 5000) (attack 1000) (critical_rate 0%%))
 (fighter d {dummy} red (hp {hp})) (act f wolf-kings-fangs d))""")
    eq (hp - lost) result.State.Units["d"].Hp
    eq (5000 + heal) result.State.Units["f"].Hp

[<TestCase("cowards-must-die", 1, false, 1600, 3)>]
[<TestCase("cowards-must-die", 1, true, 2220, 3)>]
[<TestCase("cowards-must-die", 5, true, 2900, 2)>]
[<TestCase("finish-them", 1, true, 2162, 4)>]
[<TestCase("finish-them", 5, true, 4238, 3)>]
let shieldBonusAppliesUsingTheShieldAtStartOfTheHitClip (skill: string) (lv: int) (shield: bool) (lost: int) (endCd: int) =
    let dummy = if shield then "dummy" else "bare-dummy"
    let result = run (testFoe + $"""
(scenario (seed 83) (max_turns 1)
 (fighter f fenrir blue (growth 2) (gauge 100) (max_hp 10000) (hp 5000)
   (attack 1000) (critical_rate 0%%) (levels ({skill} {lv})))
 (fighter d {dummy} red) (act f {skill} d))""")
    eq (10000 - lost) result.State.Units["d"].Hp
    eq endCd result.State.Units["f"].Cooldowns[skill]

[<TestCase(0, 0, 10000, 2430)>]
[<TestCase(0, 0, 5000, 3037)>]
[<TestCase(1, 80, 5000, 3766)>]
[<TestCase(2, 120, 5000, 4252)>]
let missingHealthAndBurstsApplyOnce (burst: int) (ap: int) (hp: int) (lost: int) =
    let arg = if burst = 0 then "" else $"(burst {burst})"
    let result = run (testFoe + $"""
(scenario (seed 83) (max_turns 1)
 (fighter f fenrir blue (growth 5) (gauge 100) (max_hp 10000) (hp {hp}) (attack 1000)
   (critical_rate 0%%) (levels (finish-them 5)) (ap {ap}))
 (fighter d bare-dummy red) (act f finish-them {arg} d))""")
    eq (10000 - lost) result.State.Units["d"].Hp
    eq 0 result.State.Units["f"].ActionPoints

[<Test>]
let registeredThirdBurstFixtureHasTemporaryPenetration () =
    let result = BattleLab.Dsl.ChainPackFixtures.load (read "scenarios/fenrir-low-health-burst.battle" :: pack) |> ok |> Scenario.run |> ok
    eq 7499 result.State.Units["d"].Hp
    eq 0 result.State.Units["f"].ActionPoints
    eq false (Map.containsKey "fenrir-burst-pierce" result.State.Units["f"].Statuses)

[<TestCase(4, false, true, 0)>]
[<TestCase(6, false, true, 25)>]
[<TestCase(6, true, false, 25)>]
let growthDefenseIsNotAddedAgainInAssembledMode (growth: int) (assembled: bool) (status: bool) (ap: int) =
    let stats =
        if assembled then
            "(stat_source assembled) (speed 97) (max_hp 8668) (attack 2193) (defense 2207) (effectiveness 120) (resilience 248) (critical_rate 20%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 2%) (critical_damage_reduction 0%)"
        else ""
    let result = run (testFoe + $"""
(scenario (seed 83) (max_turns 1)
 (fighter f fenrir blue (growth {growth}) {stats})
 (fighter d bare-dummy red (gauge 100)) (act d wait))""")
    eq status (Map.containsKey ($"fenrir-growth-defense-{growth}") result.State.Units["f"].Statuses)
    eq false (Map.containsKey "fenrir-growth-defense-4" result.State.Units["f"].Statuses && growth > 4)
    eq ap result.State.Units["f"].ActionPoints
