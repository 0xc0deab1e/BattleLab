module BattleLab.Dsl.AislaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/aisla.battle" ::
    (["aisla-fire-pierce"; "aisla-counter"; "aisla-mitigation"; "aisla-berg-penetration"
      "aisla-growth-mitigation-4"; "aisla-growth-mitigation-6"; "outerplane-defense-down"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("aisla-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private counters result =
    result.Events |> List.choose (function
        | SkillUsed row when row.Action.Kind = Counter -> Some(row.Action.ActorId, row.Action.Choice.SkillId)
        | _ -> None)

[<TestCase(1, 0, 0, 1820)>]
[<TestCase(1, 1, 70, 2020)>]
[<TestCase(1, 2, 105, 2506)>]
[<TestCase(1, 3, 140, 3247)>]
[<TestCase(5, 0, 0, 2280)>]
[<TestCase(5, 3, 140, 3815)>]
let firstSkillUsesDefenseBasisAndBurstFixedDamage (level: int) (burst: int) (ap: int) (damage: int) =
    let action = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
(unit dummy (stats (speed 1) (max_hp 10000)) (element water) (skill wait (input_targets none)))
(scenario (seed 71) (max_turns 1)
 (fighter i aisla blue (gauge 100) (growth 5) (attack 1) (defense 1000)
   (critical_rate 0%%) (damage_increase 0%%) (ap {ap}) (levels (fierce-introduction {level})))
 (fighter d dummy red)
 (act i fierce-introduction {action} d))"""
    eq (10000 - damage) result.State.Units["d"].Hp
    eq 0 result.State.Units["i"].ActionPoints

[<Test>]
let pierceAppliesOnlyAgainstFireAndIsCleanedUp () =
    let target element = run $"""
(unit dummy (stats (speed 1) (max_hp 10000) (defense 1000)) (element {element}) (skill wait (input_targets none)))
(scenario (seed 71) (max_turns 1)
 (fighter i aisla blue (gauge 100) (growth 3) (defense 1000) (critical_rate 0%%) (damage_increase 0%%))
 (fighter d dummy red) (act i fierce-introduction d))"""
    let water = target "water"
    let fire = target "fire"
    // Water: 1620 / 2 + 200. Fire: 1620 / 1.5, then 1.2 elemental advantage, plus 200 fixed.
    eq 8990 water.State.Units["d"].Hp
    eq 8504 fire.State.Units["d"].Hp
    eq false (Map.containsKey "aisla-fire-pierce" fire.State.Units["i"].Statuses)

[<TestCase(1, 2, 3)>]
[<TestCase(5, 3, 2)>]
let ultimateBypassesResilienceAndRefundsOwnCooldown (level: int) (duration: int) (cooldown: int) =
    let result = run $"""
(unit dummy (stats (speed 1) (max_hp 10000) (resilience 9999)) (skill wait (input_targets none)))
(scenario (seed 71) (max_turns 1)
 (fighter i aisla blue (gauge 100) (growth 3) (levels (temnein-ton-desmon {level})))
 (fighter d dummy red)
 (fighter p dummy red (immunity outerplane-defense-down))
 (act i temnein-ton-desmon))"""
    eq (Some duration) result.State.Units["d"].Statuses["outerplane-defense-down"].Head.RemainingTurns
    eq false (Map.containsKey "outerplane-defense-down" result.State.Units["p"].Statuses)
    eq cooldown result.State.Units["i"].Cooldowns["temnein-ton-desmon"]

[<Test>]
let thirdBurstClearsUltimateAfterSpendingAP () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 10000)) (element water) (skill wait (input_targets none)))
(scenario (seed 71) (max_turns 2)
 (fighter i aisla blue (gauge 100) (growth 5) (defense 100) (attack 0) (ap 140))
 (fighter d dummy red)
 (act i temnein-ton-desmon) (act i fierce-introduction (burst 3) d))"""
    eq false (Map.containsKey "temnein-ton-desmon" result.State.Units["i"].Cooldowns)
    eq 0 result.State.Units["i"].ActionPoints

[<Test>]
let grantedCounterUsesRecipientBasicAndNotAislaSkill () =
    let result = BattleLab.Dsl.ChainPackFixtures.load (read "scenarios/aisla-granted-counter.battle" :: pack) |> ok |> Scenario.run |> ok
    eq [("a", "retaliation")] (counters result)
    eq (1150, 986) (result.State.Units["a"].Hp, result.State.Units["f"].Hp)
    eq (Some 2) result.State.Units["a"].Statuses["aisla-counter"].Head.RemainingTurns
    eq 2 result.State.Units["i"].Cooldowns["simple-solution"]

[<TestCase("aisla-ee", false, 0)>]
[<TestCase("aisla-ee aisla-ee-plus10", false, 1)>]
[<TestCase("aisla-ee aisla-ee-plus10", true, 0)>]
let exclusiveCounterFiresOncePerTurnAndRespectsResponseBlock (equipment: string) (blocked: bool) (count: int) =
    let rule = if blocked then "(prevents_enemy_responses true)" else ""
    let result = run $"""
(unit foe (stats (speed 90) (max_hp 10000)) (element fire)
 (skill double (input_targets enemies 1) (skill_class attack) {rule}
   (effect first (targets chosen (integer_damage 100 normal)))
   (effect second (targets chosen (integer_damage 100 normal)))))
(unit water-foe (stats (speed 1) (max_hp 10000)) (element water) (skill wait (input_targets none)))
(scenario (seed 71) (max_turns 1)
 (fighter f foe red (gauge 100))
 (fighter i aisla blue (growth 3) (equipment {equipment}))
 (fighter w water-foe red) (act f double i))"""
    eq (List.replicate count ("i", "fierce-introduction")) (counters result)
    eq true (Map.containsKey "aisla-berg-penetration" result.State.Units["f"].Statuses)
    eq false (Map.containsKey "aisla-berg-penetration" result.State.Units["w"].Statuses)

[<TestCase(4, "manual", true, 0)>]
[<TestCase(6, "manual", true, 25)>]
[<TestCase(6, "assembled", false, 25)>]
let growthDoesNotReapplyAssembledSelfReduction (growth: int) (mode: string) (self: bool) (ap: int) =
    let assembled =
        if mode = "assembled" then
            "(stat_source assembled) (speed 111) (max_hp 9406) (attack 2033) (defense 1764) (effectiveness 80) (resilience 209) (critical_rate 0%) (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 4.8%) (critical_damage_reduction 0%)"
        else ""
    let result = run $"""
(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
(scenario (seed 71) (max_turns 1)
 (fighter i aisla blue (growth {growth}) {assembled})
 (fighter a dummy blue (gauge 100)) (fighter d dummy red) (act a wait))"""
    let id = $"aisla-growth-mitigation-{growth}"
    eq self (Map.containsKey id result.State.Units["i"].Statuses)
    eq true (Map.containsKey id result.State.Units["a"].Statuses)
    eq ap result.State.Units["i"].ActionPoints

[<Test>]
let mitigationStacksAtMostFourTimes () =
    let intro = """
(unit dummy (stats (speed 1) (max_hp 100000)) (element water) (skill wait (input_targets none)))
(scenario (seed 71) (max_turns 13)
 (fighter i aisla blue (gauge 100) (growth 3) (defense 0) (critical_rate 0%) (levels (simple-solution 3)))
 (fighter a dummy blue) (fighter d dummy red)
 """
    let cycle = " (act i simple-solution) (act i fierce-introduction d) (act i fierce-introduction d)"
    let result = run (intro + String.replicate 4 cycle + " (act i simple-solution))")
    eq 4 result.State.Units["i"].Statuses["aisla-mitigation"].Head.Stacks
    eq 4 result.State.Units["a"].Statuses["aisla-mitigation"].Head.Stacks
    let count = result.Events |> List.filter (function SkillUsed row -> row.Action.Choice.SkillId = "simple-solution" | _ -> false) |> List.length
    eq 5 count

[<Test>]
let onlyWaterAlliesReceiveCooldownReduction () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none) (cooldown 4)))
(scenario (seed 71) (max_turns 3)
 (fighter w dummy blue (element water) (gauge 120))
 (fighter l dummy blue (element light) (gauge 110))
 (fighter i aisla blue (growth 3) (gauge 100))
 (fighter d dummy red) (act w wait) (act l wait) (act i temnein-ton-desmon))"""
    eq 2 result.State.Units["w"].Cooldowns["wait"]
    eq 3 result.State.Units["l"].Cooldowns["wait"]

[<Test>]
let overlappingGearAndGrantedCounterDoNotDoubleCounter () =
    let result = run """
(unit foe (stats (speed 90) (max_hp 10000)) (element water)
 (skill poke (input_targets enemies 1) (skill_class attack)
   (effect first (targets chosen (integer_damage 100 normal)))
   (effect second (targets chosen (integer_damage 100 normal)))))
(scenario (seed 71) (max_turns 2)
 (fighter i aisla blue (gauge 110) (growth 3) (equipment aisla-ee aisla-ee-plus10))
 (fighter f foe red (gauge 100))
 (act i simple-solution) (act f poke i))"""
    eq [("i", "fierce-introduction")] (counters result)
