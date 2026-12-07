module BattleLab.Dsl.LeoTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    read "units/leo.battle" ::
    (["leo-defense-up-short"; "leo-resilience-up-short"; "leo-barrier"; "leo-growth-resilience";
      "outerplane-defense-up"; "outerplane-effect-resistance"; "outerplane-invincibility"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run source =
    Dsl.loadMany (("leo-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 3, 1, 0)>]
[<TestCase(2, 3, 1, 150)>]
[<TestCase(3, 2, 1, 150)>]
[<TestCase(4, 2, 1, 300)>]
[<TestCase(5, 2, 2, 300)>]
let protectionUsesSkillLevelAndEffectiveDefense level cooldown duration amount =
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l leo blue (growth 3) (defense 200) (gauge 100) (levels (courageous-protection {level})))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act l courageous-protection))
    """
    let id = if level = 5 then "outerplane-defense-up" else "leo-defense-up-short"
    for holder in ["l"; "a"] do
        let statuses = result.State.Units[holder].Statuses
        eq (Some duration) statuses[id].Head.RemainingTurns
        if amount = 0 then
            eq false (statuses.ContainsKey "leo-barrier")
        else
            eq (Rational.ofInt amount) statuses["leo-barrier"].Head.Value
            eq (Some duration) statuses["leo-barrier"].Head.RemainingTurns
    eq 0 result.State.Units["e"].Statuses.Count
    eq cooldown result.State.Units["l"].Cooldowns["courageous-protection"]

[<Test>]
let diveProtectsBothAlliesAndLeavesEnemiesUnchanged () =
    let result = read "scenarios/leo-team-protection.battle" |> snd |> run
    for holder in ["l"; "a"] do
        for id in ["leo-resilience-up-short"; "outerplane-invincibility"] do
            eq (Some 1) result.State.Units[holder].Statuses[id].Head.RemainingTurns
    eq 0 result.State.Units["e"].Statuses.Count

[<TestCase("leo-ee", 1, 0)>]
[<TestCase("leo-ee-plus10", 1, 150)>]
[<TestCase("leo-ee-plus10", 2, 0)>]
let plusTenRevivesOnceAtFifteenPercent equipment turns expected =
    let second = if turns > 1 then "(act e execute l)" else ""
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (unit executioner (stats (speed 200) (max_hp 1000)) (skill execute (input_targets enemies 1)
      (effect attack (targets chosen (profile_damage attack true false true 5000)))))
    (scenario (seed 17) (max_turns {turns})
      (fighter l leo blue (growth 3) (max_hp 1000) (equipment {equipment}))
      (fighter a dummy blue)
      (fighter e executioner red (gauge 100))
      (act e execute l)
      {second})
    """
    eq expected result.State.Units["l"].Hp
