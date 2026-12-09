module BattleLab.Dsl.MarianTests

open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/marian.battle" ::
    (["marian-curse"; "marian-growth-effectiveness-3"; "marian-growth-effectiveness-6"; "outerplane-defense-down"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("marian-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private units = """
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element water) (skill wait (input_targets none)))
(unit killer (stats (speed 1) (max_hp 10000) (defense 0)) (element water)
 (skill execute (input_targets enemies 1) (effect hit (targets chosen (damage 10000)))))
"""
let private status id key result = Map.tryFind key result.State.Units[id].Statuses |> Option.defaultValue []
let private curses id result = status id "marian-curse" result

[<TestCase(0, 0, false, 0)>]
[<TestCase(1, 80, false, 0)>]
[<TestCase(2, 120, false, 1)>]
[<TestCase(3, 160, false, 2)>]
[<TestCase(0, 0, true, 2)>]
[<TestCase(1, 80, true, 2)>]
[<TestCase(2, 120, true, 3)>]
[<TestCase(3, 160, true, 4)>]
let burstAndGearContributeSeparateCurseInstances (tier: int) (ap: int) (gear: bool) (count: int) =
    let arg = if tier = 0 then "" else $"(burst {tier})"
    let equip = if gear then "(equipment marian-ee)" else ""
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter m marian blue (growth 5) (gauge 100) (attack 1000) (critical_rate 0%%)
   (effectiveness 1000) (ap {ap}) (levels (welcome 5)) {equip})
 (fighter d dummy red) (act m welcome {arg} d))""")
    eq (List.replicate count (Some 2)) (curses "d" r |> List.map _.RemainingTurns)
    eq 0 r.State.Units["m"].ActionPoints
    eq 2 r.State.Units["m"].Cooldowns["welcome"]

[<TestCase(false, 1, 8460)>]
[<TestCase(true, 3, 7860)>]
let areaCursesTickAtVictimTurnStart (gear: bool) (count: int) (hp: int) =
    let equip = if gear then "(equipment marian-ee marian-ee-plus10)" else ""
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter m marian blue (growth 2) (gauge 110) (attack 1000) (critical_rate 0%%)
    (effectiveness 1000) (levels (tea-service 3)) {equip})
 (fighter d dummy red (gauge 100)) (fighter e dummy red)
 (act m tea-service) (act d wait))""")
    eq hp r.State.Units["d"].Hp
    eq 8760 r.State.Units["e"].Hp
    eq (List.replicate count (Some 1)) (curses "d" r |> List.map _.RemainingTurns)
    eq (List.replicate count (Some 2)) (curses "e" r |> List.map _.RemainingTurns)

[<Test>]
let eachCurseRespectsImmunity () =
    let r = run (units + """
(scenario (seed 89) (max_turns 1)
 (fighter m marian blue (growth 2) (gauge 100) (effectiveness 1000)
    (levels (tea-service 5)) (equipment marian-ee-plus10))
 (fighter d dummy red (immunity marian-curse)) (fighter e dummy red)
 (act m tea-service))""")
    eq 0 (curses "d" r).Length
    eq 3 (curses "e" r).Length

[<Test>]
let sourceDeathClearsEveryCurseBeforeOtherTargetsAct () =
    let r = run (units + """
(scenario (seed 89) (max_turns 2)
 (fighter m marian blue (growth 2) (gauge 110) (attack 1000) (critical_rate 0%) (effectiveness 1000)
    (levels (tea-service 3)) (equipment marian-ee-plus10))
 (fighter a dummy blue)
 (fighter d killer red (gauge 100)) (fighter e dummy red)
 (act m tea-service) (act d execute m))""")
    eq 0 r.State.Units["m"].Hp
    eq 0 (curses "d" r).Length
    eq 0 (curses "e" r).Length
    eq 8760 r.State.Units["e"].Hp

[<TestCase(2, false, false, 0)>]
[<TestCase(4, true, false, 0)>]
[<TestCase(5, true, false, 0)>]
[<TestCase(6, false, true, 25)>]
let growthEffectivenessUsesTheHighestValue (growth: int) (first: bool) (second: bool) (ap: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter m marian blue (growth {growth}) (gauge 100))
 (fighter d dummy red) (act m passing-through d))""")
    eq first (not (status "m" "marian-growth-effectiveness-3" r).IsEmpty)
    eq second (not (status "m" "marian-growth-effectiveness-6" r).IsEmpty)
    eq ap r.State.Units["m"].ActionPoints

[<Test>]
let assembledStatsExcludeDuplicateEffectivenessButKeepEntryAp () =
    let stats = "(stat_source assembled) (speed 133) (max_hp 6624) (attack 1622) (defense 1171) (effectiveness 191) (resilience 130) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter m marian blue (growth 6) (gauge 100) {stats})
 (fighter d dummy red) (act m passing-through d))""")
    eq true (status "m" "marian-growth-effectiveness-6" r).IsEmpty
    eq 25 r.State.Units["m"].ActionPoints

[<TestCase("(equipment marian-ee)", 2)>]
[<TestCase("(equipment marian-ee-plus10)", 2)>]
[<TestCase("(equipment marian-ee marian-ee-plus10)", 2)>]
let upgradedGearKeepsTwoBaseSecondSkillCurses equipment expected =
    let result = run $"""
    (unit target (stats (speed 1) (max_hp 10000)) (element dark) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter m marian blue (growth 3) (gauge 100) (attack 100) (effectiveness 9999) {equipment})
      (fighter e target red) (act m welcome e))
    """
    eq expected result.State.Units["e"].Statuses["marian-curse"].Length
