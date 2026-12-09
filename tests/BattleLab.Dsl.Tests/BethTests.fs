module BattleLab.Dsl.BethTests

open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/beth.battle" ::
    (["beth-bleed"; "beth-team-crit-4"; "beth-team-crit-8"; "outerplane-penetration-up"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private units = """
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element water)
 (skill wait (input_targets none))
 (skill seed (input_targets none) (effect apply (targets enemies (apply beth-bleed))))
 (skill poison-self (input_targets none) (effect apply (targets self (apply beth-bleed))))
 (skill pen (input_targets none) (effect apply (targets allies (apply outerplane-penetration-up)))))
"""
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("beth-test.battle", units + scenario) :: pack) |> ok |> Scenario.run |> ok
let private status id key r = Map.tryFind key r.State.Units[id].Statuses |> Option.defaultValue []
let private hp id r = r.State.Units[id].Hp
let private dur id key r = status id key r |> List.map _.RemainingTurns

[<TestCase(0, 0, 1200, false)>]
[<TestCase(1, 80, 2060, false)>]
[<TestCase(2, 120, 2300, false)>]
[<TestCase(3, 160, 2300, true)>]
let burstsKeepFixedDamageAndDontStackMutuallyExclusiveDamage (tier:int) (ap:int) (damage:int) (guaranteed:bool) =
    let burst = if tier = 0 then "" else $"(burst {tier})"
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter b beth blue (growth 5) (gauge 100) (ap {ap}) (attack 1000) (critical_rate 0%%)
  (damage_increase 0%%) (levels (surprise 5)))
 (fighter d dummy red) (fighter e dummy red)
 (act b surprise {burst}))"""
    eq (10000-damage) (hp "d" r)
    eq (10000-damage) (hp "e" r)
    eq 0 r.State.Units["b"].ActionPoints
    if guaranteed then
        eq [Some 2] (dur "d" "beth-bleed" r)
        eq [Some 2] (dur "e" "beth-bleed" r)
    elif tier <> 0 then
        eq [] (dur "d" "beth-bleed" r)
        eq [] (dur "e" "beth-bleed" r)

[<TestCase(1, 2500, 5)>]
[<TestCase(2, 2500, 4)>]
[<TestCase(3, 2600, 4)>]
[<TestCase(4, 2600, 4)>]
[<TestCase(5, 2800, 3)>]
let ultimateMastersCooldownAndDoesNotCountOwnNewBleed (level:int) (damage:int) (cooldown:int) =
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter b beth blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%)
  (levels (gift-for-you {level})))
 (fighter d dummy red)
 (act b gift-for-you d))"""
    eq (10000-damage) (hp "d" r)
    eq (cooldown-1) r.State.Units["b"].Cooldowns["gift-for-you"]
    if level >= 4 then
        eq [Some 2] (dur "b" "outerplane-penetration-up" r)
        eq [Some 2] (dur "d" "beth-bleed" r)

[<TestCase("scissor-alert", 1800, 300)>]
[<TestCase("gift-for-you", 2800, 500)>]
let fixedDamageNeedsAnExistingBleed (skill:string) (baseDamage:int) (extra:int) =
    let r = run $"""
(scenario (seed 89) (max_turns 2)
 (fighter d dummy red (gauge 100) (speed 300))
 (fighter b beth blue (growth 3) (gauge 100) (speed 200) (attack 1000) (critical_rate 0%%)
   (damage_increase 0%%) (levels ({skill} 5)))
 (act d poison-self) (act b {skill} d))"""
    eq (10000-baseDamage-extra) (hp "d" r)

[<TestCase(3, false, "", 0)>]
[<TestCase(4, false, "beth-team-crit-4", 0)>]
[<TestCase(6, false, "beth-team-crit-8", 25)>]
[<TestCase(6, true, "beth-team-crit-8", 25)>]
let growthReplacesCritAndKeepsAssembledOwnerSeparate (growth:int) (assembled:bool) (statusId:string) (ap:int) =
    let mode = if assembled then "(stat_source assembled) (max_hp 4286) (attack 1216) (defense 320) (effectiveness 140) (resilience 110) (critical_rate 5%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)" else ""
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter b beth blue (growth {growth}) (gauge 100) (speed 200) {mode})
 (fighter a dummy blue) (fighter d dummy red)
 (act b scissor-alert d))"""
    let names id = r.State.Units[id].Statuses |> Map.toList |> List.map fst |> List.filter (fun x -> x.StartsWith("beth-team-crit-"))
    let expected = if statusId = "" then [] else [statusId]
    eq expected (names "a")
    eq (if assembled then [] else expected) (names "b")
    eq ap r.State.Units["b"].ActionPoints

[<TestCase("", 0)>]
[<TestCase("(equipment beth-ee)", 70)>]
[<TestCase("(equipment beth-ee-plus10)", 70)>]
[<TestCase("(equipment beth-ee beth-ee-plus10)", 70)>]
let gearAdvancesOnEnemyActionWithBleeding (gear:string) (gauge:int) =
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter b beth blue (growth 3) {gear})
 (fighter d dummy red (gauge 100)) (act d poison-self))"""
    eq (Rational.ofInt gauge) r.State.Units["b"].Gauge

[<Test>]
let penetrationBuffIsCheckedForUltimateBeforeNewBuff () =
    let r = run """
(scenario (seed 89) (max_turns 2)
 (fighter a dummy blue (gauge 100) (speed 300))
 (fighter b beth blue (growth 3) (gauge 100) (speed 200) (attack 1000) (critical_rate 0%)
   (damage_increase 0%) (levels (gift-for-you 5)))
 (fighter d dummy red) (act a pen) (act b gift-for-you d))"""
    eq 5800 (hp "d" r)

[<Test>]
let burstBleedTicksAtOwnersNextTurnFromSourceAttack () =
    let r = run """
(scenario (seed 89) (max_turns 2)
 (fighter b beth blue (growth 5) (gauge 100) (speed 200) (attack 1000) (ap 160) (critical_rate 0%)
  (damage_increase 0%) (levels (surprise 5)))
 (fighter d dummy red (gauge 100))
 (act b surprise (burst 3)) (act d wait))"""
    eq 6975 (hp "d" r)
    eq [Some 1] (dur "d" "beth-bleed" r)
