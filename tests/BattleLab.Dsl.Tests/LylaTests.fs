module BattleLab.Dsl.LylaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/lyla.battle" ::
    (["lyla-area-guard-5"; "lyla-area-guard-10"; "lyla-area-guard-15"; "lyla-recovery"; "lyla-shield"; "lyla-resilience-up"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private source = """
(unit lyla-test-ally (stats (speed 80) (max_hp 2000))
 (element water) (skill wait (input_targets none)))
"""
let private run scenario =
    BattleLab.Dsl.ChainPackFixtures.load (("lyla-test.battle", source + scenario) :: pack) |> ok |> Scenario.run |> ok
let private swift result =
    result.Events |> List.choose (function
        | SkillUsed row when row.Action.Kind = SwiftResponse -> Some row.Action.Choice.SkillId
        | _ -> None)

[<TestCase("area", false, 1, 1050, 3, 1, 1)>]
[<TestCase("area", false, 3, 1100, 2, 1, 1)>]
[<TestCase("area", false, 5, 1150, 1, 2, 1)>]
[<TestCase("single", false, 5, 1000, 0, 0, 0)>]
[<TestCase("area", true, 5, 1150, 0, 0, 0)>]
let declaredAreaNotTargetCountControlsRecoveryAndMitigation scope prevents level allyHp cd turns reactions =
    let protection = if prevents then "(prevents_enemy_responses true)" else ""
    let result = run $"""
(unit f-foe (stats (speed 120) (max_hp 1000)) (element water)
 (skill sweep (input_targets enemies 1) (skill_class attack) {protection} (damage_policy {scope} allow_revival)
   (effect hit (targets chosen (integer_damage 1000 normal)))))
(scenario (seed 17) (max_turns 1)
 (fighter f f-foe red (gauge 100) (attack 1000))
 (fighter l lyla blue (growth 2) (levels (united-hearts {level})))
 (fighter a lyla-test-ally blue)
 (act f sweep a))"""
    eq allyHp result.State.Units["a"].Hp
    eq (List.replicate reactions "united-hearts") (swift result)
    eq (if cd = 0 then None else Some cd) (Map.tryFind "united-hearts" result.State.Units["l"].Cooldowns)
    let actual = Map.tryFind "lyla-recovery" result.State.Units["a"].Statuses |> Option.bind (List.head >> _.RemainingTurns)
    eq (if turns = 0 then None else Some turns) actual

[<TestCase(1, 2, 80, 200, 0)>]
[<TestCase(2, 3, 120, 400, 0)>]
[<TestCase(3, 5, 160, 400, 50)>]
let burstShieldUsesTargetMaxHpAndB3GrantsAP burst growth ap shield endAp =
    let result = run $"""
(scenario (seed 17) (max_turns 1)
 (fighter l lyla blue (growth {growth}) (gauge 100) (ap {ap}) (levels (guiding-light 5)))
 (fighter a lyla-test-ally blue) (fighter f lyla-test-ally red)
 (act l guiding-light (burst {burst})))"""
    eq (Rational.ofInt shield) result.State.Units["a"].Statuses["lyla-shield"].Head.Value
    eq endAp result.State.Units["a"].ActionPoints
    eq endAp result.State.Units["l"].ActionPoints
    eq (Some 1) result.State.Units["a"].Statuses["lyla-recovery"].Head.RemainingTurns

[<Test>]
let recoveryTicksAtRecipientsNextTurnStart () =
    let result = run """
(unit f-foe (stats (speed 120) (max_hp 1000)) (element water)
 (skill sweep (input_targets enemies 1) (skill_class attack) (damage_policy area allow_revival)
   (effect hit (targets chosen (integer_damage 1000 normal)))))
(scenario (seed 17) (max_turns 2)
 (fighter f f-foe red (gauge 100) (attack 1000))
 (fighter l lyla blue (growth 2) (levels (united-hearts 5)))
 (fighter a lyla-test-ally blue (gauge 100))
 (act f sweep a) (act a wait))"""
    eq 1450 result.State.Units["a"].Hp
    eq (Some 1) result.State.Units["a"].Statuses["lyla-recovery"].Head.RemainingTurns

[<Test>]
let registeredFixtureUsesOneAfterTurnReactionForTwoHits () =
    let result = BattleLab.Dsl.ChainPackFixtures.load (read "scenarios/lyla-area-response.battle" :: pack) |> ok |> Scenario.run |> ok
    let ends = result.Events |> List.findIndex (function TurnEnded _ -> true | _ -> false)
    let reacts = result.Events |> List.findIndex (function SkillUsed row when row.Action.Kind = SwiftResponse -> true | _ -> false)
    eq true (ends < reacts)
    eq ["united-hearts"] (swift result)
    eq (9140, 1150) (result.State.Units["l"].Hp, result.State.Units["a"].Hp)

[<TestCase("lyla-ee", 300)>]
[<TestCase("lyla-ee lyla-ee-plus10", 400)>]
let exclusiveGearAddsOneTierOfShieldToSwiftResponse gear shield =
    let result = run $"""
(unit f-foe (stats (speed 120) (max_hp 1000)) (element water)
 (skill sweep (input_targets enemies 1) (damage_policy area allow_revival)
   (effect hit (targets chosen (integer_damage 1000 normal)))))
(scenario (seed 17) (max_turns 1)
 (fighter f f-foe red (gauge 100) (attack 1000))
 (fighter l lyla blue (growth 2) (equipment {gear}))
 (fighter a lyla-test-ally blue)
 (act f sweep a))"""
    let shields = result.State.Units["a"].Statuses["lyla-shield"]
    eq 1 shields.Length
    eq (Rational.ofInt shield) shields.Head.Value

[<Test>]
let stardustUsesCasterMaxHpAndLowestHealthRatio () =
    let result = run """
(scenario (seed 17) (max_turns 1)
 (fighter l lyla blue (growth 2) (gauge 100) (max_hp 10000) (attack 1000) (critical_rate 0%) (levels (stardust 5)))
 (fighter a lyla-test-ally blue (hp 1000))
 (fighter b lyla-test-ally blue (max_hp 4000) (hp 1600))
 (fighter f lyla-test-ally red)
 (act l stardust f))"""
    eq 1000 result.State.Units["a"].Hp
    eq 1950 result.State.Units["b"].Hp
    eq 350 result.State.Units["f"].Hp
