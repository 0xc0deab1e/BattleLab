module BattleLab.Dsl.TamaraTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/tamara.battle"; "statuses/tamara-growth-damage.battle"
      "statuses/outerplane-critical-up.battle"; "statuses/outerplane-critical-damage-up.battle"
      "statuses/outerplane-effectiveness-up.battle"; "statuses/outerplane-silence.battle"
      "statuses/outerplane-defense-down.battle" ] |> List.map read
let private run code =
    Dsl.loadMany (("tamara-fixture.battle", code) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit dummy (stats (speed 1) (max_hp 5000)) (skill wait (input_targets none)))"
let private helper = "(unit helper (stats (speed 1) (max_hp 5000)) (skill help (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))"
let private duration id (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind id |> Option.bind (fun rows -> rows.Head.RemainingTurns)

[<TestCase(0, false)>]
[<TestCase(100, true)>]
let onlyCriticalBasicQueuesHighestAttackAlly crit assists =
    let source =
        [ dummy; helper; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter t tamara blue (gauge 100) (critical_rate %d%%) (levels (fire-and-reposition 5)))" crit
          " (fighter lo helper blue (attack 100)) (fighter hi helper blue (attack 200))"
          " (fighter e dummy red) (act t fire-and-reposition e))" ]
        |> String.concat "\n"
    let sim = run source
    let actorIds =
        sim.Events |> List.choose (function
            | SkillUsed row when row.Action.Kind = Assist -> Some row.Action.ActorId
            | _ -> None)
    eq (if assists then ["hi"] else []) actorIds
    eq 5000 sim.State.Units["e"].Hp

[<Test>]
let smokeAppliesTeamCritBeforeRollingContactAndSilences () =
    let _, scenario = read "scenarios/tamara-precision-control.battle"
    let sim = run scenario
    eq (Some 3) (duration "outerplane-critical-up" sim.State.Units["t"])
    eq (Some 3) (duration "outerplane-critical-up" sim.State.Units["a"])
    eq (Some 2) (duration "outerplane-silence" sim.State.Units["e"])
    eq 3 sim.State.Units["t"].Cooldowns["smoke-screen"]
    eq 5000 sim.State.Units["e"].Hp

[<TestCase(1, 3, 60, false)>]
[<TestCase(2, 3, 90, true)>]
[<TestCase(3, 5, 120, true)>]
let smokeBurstsRetainLowerTierTeamBuffs tier growth ap effectiveness =
    let actions = if tier = 3 then " (act t fire-and-reposition e)" else ""
    let source =
        [ dummy
          sprintf "(scenario (seed 17) (max_turns %d)" (if tier = 3 then 2 else 1)
          sprintf " (fighter t tamara blue (growth %d) (gauge 100) (ap %d) (critical_rate 50%%) (effectiveness 999) (levels (smoke-screen 5)))" growth ap
          " (fighter a dummy blue) (fighter e dummy red (gauge 99))"
          sprintf " (act t smoke-screen (burst %d) e)%s)" tier actions ]
        |> String.concat "\n"
    let sim = run source
    let ally = sim.State.Units["a"]
    eq (Some 3) (duration "outerplane-critical-damage-up" ally)
    eq (if effectiveness then Some 3 else None) (duration "outerplane-effectiveness-up" ally)
    eq 0 sim.State.Units["t"].ActionPoints
    let selected =
        sim.Events |> List.choose (function
            | SkillUsed row when row.Action.Kind = Selected -> Some (row.Action.ActorId, row.Action.Choice.SkillId)
            | _ -> None)
    eq (if tier = 3 then [("t", "smoke-screen"); ("t", "fire-and-reposition")] else [("t", "smoke-screen")]) selected

[<Test>]
let maxLevelUltimateContactsAndLowersBothDefenses () =
    let source =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          " (fighter t tamara blue (gauge 100) (effectiveness 999) (levels (maximum-range-fire 5)))"
          " (fighter e dummy red) (fighter f dummy red) (act t maximum-range-fire))" ]
        |> String.concat "\n"
    let sim = run source
    let contacts =
        sim.Events |> List.choose (function UnquantifiedAttackHit (_, id, _) -> Some id | _ -> None)
    eq ["e"; "f"] (List.sort contacts)
    for id in ["e"; "f"] do
        eq (Some 2) (duration "outerplane-defense-down" sim.State.Units[id])
        eq 5000 sim.State.Units[id].Hp
    eq 3 sim.State.Units["t"].Cooldowns["maximum-range-fire"]

[<TestCase(3, "", 0, 6)>]
[<TestCase(4, "(equipment tamara-ee)", 60, 8)>]
[<TestCase(6, "(equipment tamara-ee-plus10)", 85, 10)>]
let growthAndGearEntryAp growth gear ap damage =
    let source =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter t tamara blue (growth %d) (gauge 100) (effectiveness 999) %s (levels (maximum-range-fire 5)))" growth gear
          " (fighter e dummy red) (act t maximum-range-fire))" ]
        |> String.concat "\n"
    let sim = run source
    let self = sim.State.Units["t"]
    eq ap self.ActionPoints
    eq (Rational.ofDecimal (decimal damage / 100m)) (EffectiveStats.value sim.State self DamageIncreaseStat)
