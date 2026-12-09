module BattleLab.Dsl.ClaireTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/claire.battle" ::
    (["claire-barrier"; "claire-prayer-5"; "claire-prayer-75"; "claire-prayer-10"; "claire-speed-5"; "claire-speed-10"
      "outerplane-attack-up"; "outerplane-critical-up"; "outerplane-sustained-recovery"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("claire-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private dummy = """
(unit dummy (stats (speed 1) (max_hp 10000)) (element fire) (skill wait (input_targets none)))
"""
let private has id status result = Map.containsKey status result.State.Units[id].Statuses

[<TestCase(1, 1, 800, false)>]
[<TestCase(2, 3, 840, false)>]
[<TestCase(3, 4, 1290, false)>]
[<TestCase(4, 5, 1320, true)>]
let prayerMasteryAndUltimateLevelDetermineBarrier (s2: int) (s3: int) (shield: int) (recovery: bool) =
    let result = run (dummy + $"""
(scenario (seed 89) (max_turns 1)
 (fighter c claire blue (growth 1) (gauge 100) (attack 1000) (critical_rate 0%%) (levels (prayer {s2}) (quo-vadis {s3})))
 (fighter a dummy blue) (fighter d dummy red) (act c quo-vadis))""")
    eq (Rational.ofInt shield) result.State.Units["a"].Statuses["claire-barrier"].Head.Value
    eq recovery (has "a" "outerplane-sustained-recovery" result)

[<TestCase(0, 0, false, 0)>]
[<TestCase(1, 120, true, 0)>]
[<TestCase(2, 160, true, 25)>]
[<TestCase(3, 200, true, 25)>]
let prayerSelectsLowestHpRatioAndBurstExpandsItsRecipients (burst: int) (ap: int) (all: bool) (granted: int) =
    let arg = if burst = 0 then "" else $"(burst {burst})"
    let result = run (dummy + $"""
(status trial-debuff (category debuff) (duration owner_turn_end 2))
(unit starter (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)
 (trigger mark entered_battle owner 1 (targets enemies (apply trial-debuff)))))
(scenario (seed 89) (max_turns 1)
 (fighter c claire blue (growth 5) (gauge 100) (hp 1000) (ap {ap}))
 (fighter a dummy blue (max_hp 1000) (hp 900))
 (fighter b dummy blue (hp 2000)) (fighter d starter red) (act c prayer {arg}))""")
    eq true (has "c" "outerplane-sustained-recovery" result)
    eq true (has "b" "outerplane-sustained-recovery" result)
    eq all (has "a" "outerplane-sustained-recovery" result)
    eq (burst < 3) (has "a" "trial-debuff" result)
    eq granted result.State.Units["a"].ActionPoints

[<TestCase("claire-ee", 0, 3, false)>]
[<TestCase("claire-ee", 100, 2, false)>]
[<TestCase("claire-ee claire-ee-plus10", 100, 2, true)>]
let gearRefundOccursOnceAcrossAllCriticalContacts (gear: string) (crit: int) (cd: int) (buff: bool) =
    let result = run (dummy + $"""
(scenario (seed 89) (max_turns 1)
 (fighter c claire blue (growth 1) (gauge 100) (critical_rate {crit}%%) (equipment {gear}))
 (fighter d dummy red) (fighter e dummy red) (act c quo-vadis))""")
    eq cd result.State.Units["c"].Cooldowns["quo-vadis"]
    eq buff (has "c" "outerplane-critical-up" result)

[<Test>]
let assembledStatsDoNotReapplyPrayerAttack () =
    let stats = "(stat_source assembled) (speed 114) (max_hp 6712) (attack 1000) (defense 1923) (effectiveness 120) (resilience 246) (critical_rate 0%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 7.5%) (critical_damage_reduction 0%)"
    let result = run (dummy + $"""
(scenario (seed 89) (max_turns 1)
 (fighter c claire blue (growth 6) (gauge 100) {stats} (levels (prayer 5) (quo-vadis 4)))
 (fighter d dummy red) (act c quo-vadis))""")
    eq false (has "c" "claire-prayer-10" result)
    eq false (has "c" "claire-speed-10" result)
    eq 25 result.State.Units["c"].ActionPoints
    eq (Rational.ofInt 1200) result.State.Units["c"].Statuses["claire-barrier"].Head.Value

[<Test>]
let fixtureMatchesAttackBasedBarrierAndAllActiveStatuses () =
    let result = BattleLab.Dsl.ChainPackFixtures.load (read "scenarios/claire-quo-vadis.battle" :: pack) |> ok |> Scenario.run |> ok
    eq 4317 result.State.Units["d"].Hp
    eq (Rational.ofInt 1320) result.State.Units["a"].Statuses["claire-barrier"].Head.Value
    eq ["claire-barrier"; "claire-prayer-10"; "outerplane-sustained-recovery"] (result.State.Units["c"].Statuses |> Map.keys |> List.ofSeq)

[<Test>]
let recoveryUsesHolderMaxHpOnTheirTurn () =
    let result = run (dummy + """
(scenario (seed 89) (max_turns 2)
 (fighter c claire blue (growth 1) (gauge 110))
 (fighter a dummy blue (gauge 100) (max_hp 2000) (hp 500))
 (fighter d dummy red) (act c prayer) (act a wait))""")
    eq 800 result.State.Units["a"].Hp
    eq (Some 1) result.State.Units["a"].Statuses["outerplane-sustained-recovery"].Head.RemainingTurns

[<Test>]
let plusTenCriticalBuffStartsAfterUltimateAttack () =
    let result = run (dummy + """
(scenario (seed 89) (max_turns 1)
 (fighter c claire blue (growth 1) (gauge 100) (critical_rate 0%) (equipment claire-ee claire-ee-plus10))
 (fighter d dummy red) (act c quo-vadis))""")
    eq 3 result.State.Units["c"].Cooldowns["quo-vadis"]
    eq (Some 1) result.State.Units["c"].Statuses["outerplane-critical-up"].Head.RemainingTurns
