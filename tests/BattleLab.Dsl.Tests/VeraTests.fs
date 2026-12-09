module BattleLab.Dsl.VeraTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/vera.battle" ::
    (["vera-crit-up"; "vera-extra-ready"; "vera-rulers-critical"; "vera-growth-critical"
      "vera-ee-critical"; "vera-ee-critical-plus10"] |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private enemy = """
(unit vera-test-foe (stats (speed 80) (max_hp 5000) (defense 0))
 (element dark) (skill wait (input_targets none)))
"""
let private run scenario =
    BattleLab.Dsl.ChainPackFixtures.load (("vera-test.battle", enemy + scenario) :: pack) |> ok |> Scenario.run |> ok
let private extras result =
    result.Events |> List.choose (function
        | SkillUsed row when row.Action.Choice.SkillId = "dark-devil-dance-extra" -> Some row.Action.Kind
        | _ -> None)

[<TestCase("dark-devil-dance", 1000, true)>]
[<TestCase("dark-devil-dance", 2000, false)>]
[<TestCase("dark-slash", 1000, false)>]
let followUpRequiresOnlyS2AttackDefeat skill hp activates =
    let r = run $"""
(scenario (seed 17) (max_turns 1)
 (fighter v vera blue (growth 2) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%))
 (fighter a vera-test-foe red (hp {hp})) (fighter b vera-test-foe red)
 (act v {skill} a))"""
    eq (if activates then [FollowUp] else []) (extras r)
    eq (if activates then 4026 else 5000) r.State.Units["b"].Hp
    eq false (Map.containsKey "vera-extra-ready" r.State.Units["v"].Statuses)

[<TestCase(0, 0, 2, 0, 1210)>]
[<TestCase(100, 0, 2, 0, 2541)>]
[<TestCase(100, 1, 2, 80, 2904)>]
[<TestCase(100, 2, 3, 120, 3146)>]
let ultimateCritModifierIsScopedAndBurstRateIsNotCumulative crit burst growth ap expected =
    let choice = if burst = 0 then "" else $"(burst {burst})"
    let r = run $"""
(scenario (seed 17) (max_turns 1)
 (fighter v vera blue (growth {growth}) (gauge 100) (ap {ap}) (attack 1000) (critical_rate {crit}%%) (damage_increase 0%%))
 (fighter a vera-test-foe red)
 (act v dark-rulers-slash {choice}))"""
    eq (5000 - expected) r.State.Units["a"].Hp
    eq 0 r.State.Units["v"].ActionPoints
    eq false (Map.containsKey "vera-rulers-critical" r.State.Units["v"].Statuses)

[<TestCase("vera-ee", "vera-ee-critical", 183)>]
[<TestCase("vera-ee-plus10", "vera-ee-critical-plus10", 185)>]
[<TestCase("vera-ee vera-ee-plus10", "vera-ee-critical-plus10", 185)>]
let equipmentCountsOneStackPerAttackThatDefeats gear status (criticalDamage: int) =
    let r = run $"""
(scenario (seed 17) (max_turns 1)
 (fighter v vera blue (growth 2) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%) (equipment {gear}))
 (fighter a vera-test-foe red (hp 500)) (fighter b vera-test-foe red (hp 500)) (fighter spare vera-test-foe red)
 (act v dark-rulers-slash))"""
    let owner = r.State.Units["v"]
    eq 1 owner.Statuses[status].Head.Stacks
    eq (Rational.ofDecimal (decimal criticalDamage / 100m)) (EffectiveStats.value r.State owner CriticalDamageStat)

[<Test>]
let registeredFixtureUsesOneFollowUpBeforeConsumingTheOnlyTurn () =
    let r = BattleLab.Dsl.ChainPackFixtures.load (read "scenarios/vera-kill-followup.battle" :: pack) |> ok |> Scenario.run |> ok
    let ending = r.Events |> List.findIndex (function TurnEnding _ -> true | _ -> false)
    let follow = r.Events |> List.findIndex (function SkillUsed row when row.Action.Kind = FollowUp -> true | _ -> false)
    let consumed = r.Events |> List.findIndex (function TurnConsumed _ -> true | _ -> false)
    eq true (ending < follow && follow < consumed)
    eq 1L r.State.TurnsConsumed
    eq 4026 r.State.Units["tough"].Hp
    eq 3 r.State.Units["v"].Cooldowns["dark-devil-dance"]
