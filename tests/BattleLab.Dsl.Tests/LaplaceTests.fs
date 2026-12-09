module BattleLab.Dsl.LaplaceTests

open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/laplace.battle" ::
    (["laplace-barrier"; "laplace-effectiveness"; "laplace-growth-critical"
      "outerplane-attack-down"; "outerplane-speed-down"] |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("laplace-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private units = """
(status marker-a (category debuff) (duration owner_turn_end 3))
(status marker-b (category debuff) (duration owner_turn_end 3))
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element water) (skill wait (input_targets none)))
(unit setup (stats (speed 1) (max_hp 10000) (defense 0)) (element water)
 (skill mark-one (input_targets enemies 1) (effect mark (targets chosen (apply marker-a))))
 (skill mark-two (input_targets enemies 1) (effect mark (each chosen (apply marker-a) (apply marker-b)))))
"""
let private status result id key = Map.tryFind key result.State.Units[id].Statuses
let private skills result =
    result.Events |> List.choose (function SkillUsed evt -> Some evt.Action.Choice.SkillId | _ -> None)

[<TestCase(0, 0, 2200, 300, true)>]
[<TestCase(1, 60, 2860, 600, true)>]
[<TestCase(2, 90, 3300, 600, true)>]
[<TestCase(3, 120, 3300, 600, false)>]
let burstChangesDamageShieldAndSelfCleanse (tier: int) (ap: int) (damage: int) (shield: int) (marked: bool) =
    let arg = if tier = 0 then "" else $"(burst {tier})"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter l laplace blue (growth 5) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%)
   (effectiveness 1000) (ap {ap}) (levels (waterspout 5)))
 (fighter a dummy blue) (fighter d setup red (gauge 110))
 (act d mark-one l) (act l waterspout {arg} d))""")
    eq (10000 - damage) r.State.Units["d"].Hp
    eq 0 r.State.Units["l"].ActionPoints
    eq (Some (Rational.ofInt shield)) (status r "a" "laplace-barrier" |> Option.map (List.head >> _.Value))
    eq (Some 2) (status r "a" "laplace-barrier" |> Option.bind (List.head >> _.RemainingTurns))
    eq (Some 2) (status r "d" "outerplane-attack-down" |> Option.bind (List.head >> _.RemainingTurns))
    eq marked (Option.isSome (status r "l" "marker-a"))

[<TestCase("mark-one", 4134)>]
[<TestCase("mark-two", 5088)>]
let ultimateReadsVictimsDebuffCountBeforeDamage (setupId: string) (damage: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter s setup blue (gauge 110))
 (fighter l laplace blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%)
   (levels (grand-bleu-punishment 5)))
 (fighter d dummy red) (act s {setupId} d) (act l grand-bleu-punishment d))""")
    eq (10000 - damage) r.State.Units["d"].Hp
    eq (Some 2) (status r "l" "laplace-effectiveness" |> Option.bind (List.head >> _.RemainingTurns))

[<TestCase(100, "aqua-sphere")>]
[<TestCase(9000, "wait")>]
let onlyUltimateAttackDefeatGrantsAnExtraTurn (hp: int) (second: string) =
    let choice = if second = "aqua-sphere" then "(act l aqua-sphere e)" else "(act e wait)"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter l laplace blue (growth 3) (gauge 110) (attack 1000) (critical_rate 0%%))
 (fighter d dummy red (hp {hp})) (fighter e dummy red (gauge 100))
 (act l grand-bleu-punishment d) {choice})""")
    eq ["grand-bleu-punishment"; second] (skills r)

[<TestCase("", 0)>]
[<TestCase("laplace-ee", 35)>]
[<TestCase("laplace-ee laplace-ee-plus10", 50)>]
let equipmentUpgradesInsteadOfDoublingAp (gear: string) (ap: int) =
    let gear = if gear = "" then "" else $"(equipment {gear})"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter l laplace blue (growth 3) (gauge 100) {gear})
 (fighter d dummy red) (act l grand-bleu-punishment d))""")
    eq ap r.State.Units["l"].ActionPoints

[<TestCase(3, 0, 0)>]
[<TestCase(4, 1, 0)>]
[<TestCase(5, 1, 0)>]
[<TestCase(6, 2, 25)>]
let teamGrowthAddsOnlyTheNewCriticalContribution (growth: int) (stacks: int) (ap: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter l laplace blue (growth {growth}) (gauge 100))
 (fighter a dummy blue) (fighter d dummy red) (act l grand-bleu-punishment d))""")
    for id in ["l"; "a"] do
        eq stacks (status r id "laplace-growth-critical" |> Option.defaultValue [] |> List.length)
    eq ap r.State.Units["l"].ActionPoints

[<Test>]
let assembledOwnerDoesNotReceiveDuplicateGrowthCriticalEffects () =
    let stats = "(stat_source assembled) (speed 124) (max_hp 5403) (attack 1399) (defense 326) (effectiveness 140) (resilience 130) (critical_rate 11%) (critical_damage 150%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter l laplace blue (growth 6) (gauge 100) {stats})
 (fighter a dummy blue) (fighter d dummy red) (act l grand-bleu-punishment d))""")
    eq None (status r "l" "laplace-growth-critical")
    eq 2 (status r "a" "laplace-growth-critical" |> Option.defaultValue [] |> List.length)
    eq 25 r.State.Units["l"].ActionPoints
