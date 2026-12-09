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
    [ "units/tamara.battle"; "statuses/tamara-growth-damage.battle"; "statuses/tamara-irregular-penetration.battle"
      "statuses/outerplane-critical-up.battle"; "statuses/outerplane-critical-damage-up.battle"
      "statuses/outerplane-effectiveness-up.battle"; "statuses/outerplane-silence.battle"
      "statuses/outerplane-defense-down.battle" ] |> List.map read
let private run code =
    BattleLab.Dsl.ChainPackFixtures.load (("tamara-fixture.battle", code) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit dummy (stats (speed 1) (max_hp 5000)) (skill wait (input_targets none)))"
let private helper = "(unit helper (stats (speed 1) (max_hp 5000)) (skill help (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))"
let private duration id (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind id |> Option.bind (fun rows -> rows.Head.RemainingTurns)


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/tamara.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(0, false)>]
[<TestCase(100, true)>]
let onlyCriticalBasicQueuesHighestAttackAlly crit assists =
    let source =
        [ dummy; helper; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter t tamara blue (attack 100) (damage_increase 0%%) (gauge 100) (critical_rate %d%%) (levels (fire-and-reposition 5)))" crit
          " (fighter lo helper blue (attack 100)) (fighter hi helper blue (attack 200))"
          " (fighter e dummy red) (act t fire-and-reposition e))" ]
        |> String.concat "\n"
    let sim = run source
    let actorIds =
        sim.Events |> List.choose (function
            | SkillUsed row when row.Action.Kind = Assist -> Some row.Action.ActorId
            | _ -> None)
    eq (if assists then ["hi"] else []) actorIds
    eq (5000 - (if crit = 100 then 204 else 113)) sim.State.Units["e"].Hp

[<Test>]
let smokeAppliesTeamCritBeforeRollingContactAndSilences () =
    let _, scenario = read "scenarios/tamara-precision-control.battle"
    let sim = run scenario
    eq (Some 3) (duration "outerplane-critical-up" sim.State.Units["t"])
    eq (Some 3) (duration "outerplane-critical-up" sim.State.Units["a"])
    eq (Some 2) (duration "outerplane-silence" sim.State.Units["e"])
    eq 3 sim.State.Units["t"].Cooldowns["smoke-screen"]
    eq 4757 sim.State.Units["e"].Hp

[<TestCase(1, 3, 60, false)>]
[<TestCase(2, 3, 90, true)>]
[<TestCase(3, 5, 120, true)>]
let smokeBurstsRetainLowerTierTeamBuffs tier growth ap effectiveness =
    let actions = if tier = 3 then " (act t fire-and-reposition e)" else ""
    let source =
        [ dummy
          sprintf "(scenario (seed 17) (max_turns %d)" (if tier = 3 then 2 else 1)
          sprintf " (fighter t tamara blue (attack 100) (damage_increase 0%%) (growth %d) (gauge 100) (ap %d) (critical_rate 50%%) (effectiveness 999) (levels (smoke-screen 5)))" growth ap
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
          " (fighter t tamara blue (attack 100) (damage_increase 0%) (gauge 100) (critical_rate 0%) (effectiveness 999) (levels (maximum-range-fire 5)))"
          " (fighter e dummy red) (fighter f dummy red) (act t maximum-range-fire))" ]
        |> String.concat "\n"
    let sim = run source
    let contacts =
        sim.Events |> List.choose (function AttackHit hit -> Some hit.TargetId | _ -> None)
    eq ["e"; "f"] (List.sort contacts)
    for id in ["e"; "f"] do
        eq (Some 2) (duration "outerplane-defense-down" sim.State.Units[id])
        eq 4892 sim.State.Units[id].Hp
    eq 3 sim.State.Units["t"].Cooldowns["maximum-range-fire"]

[<TestCase(3, "", 0, 6)>]
[<TestCase(4, "(equipment tamara-ee)", 60, 8)>]
[<TestCase(6, "(equipment tamara-ee-plus10)", 85, 10)>]
let growthAndGearEntryAp growth gear ap damage =
    let source =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter t tamara blue (attack 100) (growth %d) (gauge 100) (effectiveness 999) %s (levels (maximum-range-fire 5)))" growth gear
          " (fighter e dummy red) (act t maximum-range-fire))" ]
        |> String.concat "\n"
    let sim = run source
    let self = sim.State.Units["t"]
    eq ap self.ActionPoints
    eq (Rational.ofDecimal (decimal damage / 100m)) (EffectiveStats.value sim.State self DamageIncreaseStat)

[<TestCase(1,0,83)>]
[<TestCase(2,0,93)>]
[<TestCase(3,0,93)>]
[<TestCase(4,0,103)>]
[<TestCase(5,0,113)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tamara blue (gauge 100) (growth 3) (ap 300) (attack 100) (stat_source assembled) (speed 100) (max_hp 8000) (defense 0) (effectiveness 0) (resilience 0) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%)
        (critical_rate 0%%) (damage_increase 0%%) (levels (fire-and-reposition {level})))
      (fighter enemy coefficient-dummy red )
      (act actor fire-and-reposition {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,105)>]
[<TestCase(2,0,115)>]
[<TestCase(3,0,115)>]
[<TestCase(4,0,135)>]
[<TestCase(5,0,135)>]
[<TestCase(1,1,105)>]
[<TestCase(5,1,135)>]
[<TestCase(1,2,105)>]
[<TestCase(5,2,135)>]
[<TestCase(1,3,105)>]
[<TestCase(5,3,135)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tamara blue (gauge 100) (growth 5) (ap 300) (attack 100) (stat_source assembled) (speed 100) (max_hp 8000) (defense 0) (effectiveness 0) (resilience 0) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%)
        (critical_rate 0%%) (damage_increase 0%%) (levels (smoke-screen {level})))
      (fighter enemy coefficient-dummy red )
      (act actor smoke-screen {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,98)>]
[<TestCase(2,0,108)>]
[<TestCase(3,0,108)>]
[<TestCase(4,0,108)>]
[<TestCase(5,0,108)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tamara blue (gauge 100) (growth 3) (ap 300) (attack 100) (stat_source assembled) (speed 100) (max_hp 8000) (defense 0) (effectiveness 0) (resilience 0) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%)
        (critical_rate 0%%) (damage_increase 0%%) (levels (maximum-range-fire {level})))
      (fighter enemy coefficient-dummy red )
      (act actor maximum-range-fire {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(17,0,5,0)>]
[<TestCase(17,100,1,1)>]
[<TestCase(17,100,3,0)>]
[<TestCase(89,100,3,1)>]
[<TestCase(89,100,4,1)>]
[<TestCase(17,100,5,2)>]
let ultimateRaisesOnlyCooldownBearingSkillsOnceAndRespectsImmunity seed crit level increase =
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 100000))
      (skill basic (slot 1) (input_targets none))
      (skill special (slot 2) (input_targets none) (cooldown 3)))
    (unit irregular (stats (speed 1) (max_hp 100000)) (combat_tags irregular)
      (skill basic (slot 1) (input_targets none))
      (skill special (slot 2) (input_targets none) (cooldown 3)))
    (status ct-guard (category buff) (immunity cooldown_increase))
    (unit guarded (stats (speed 1) (max_hp 100000))
      (skill basic (slot 1) (input_targets none))
      (skill special (slot 2) (input_targets none) (cooldown 3))
      (passive (trigger add-guard entered_battle owner 1 (targets self (apply ct-guard)))))
    (scenario (seed {seed}) (max_turns 1)
      (fighter t tamara blue (growth 3) (attack 100) (gauge 100) (effectiveness 999)
        (critical_rate {crit}%%) (levels (maximum-range-fire {level})))
      (fighter a foe blue)
      (fighter e foe red)
      (fighter f irregular red)
      (fighter i guarded red)
      (act t maximum-range-fire))
    """
    for id, expected in ["e",increase;"f",increase;"i",0] do
        eq expected (result.State.Units[id].Cooldowns |> Map.tryFind "special" |> Option.defaultValue 0)
        eq false (Map.containsKey "basic" result.State.Units[id].Cooldowns)
    for id in ["t";"a"] do
        let u = result.State.Units[id]
        eq 1 u.Statuses["tamara-irregular-penetration"].Head.Stacks
        let actual = EffectiveStats.value result.State u PenetrationStat
        eq (3I,100I) (actual.Numerator,actual.Denominator)

[<TestCase("",0)>]
[<TestCase("(combat_tags irregular)",5)>]
let irregularPenetrationCapsAtFiveOnlyForTaggedTargets tag expected =
    let unitText = $"(unit target (stats (speed 1) (max_hp 100000)) {tag} (skill wait (input_targets none)))"
    let casters =
        [ for i in 1..6 ->
            $"(fighter t{i} tamara blue (growth 3) (gauge 100) (speed {200-i}) (critical_rate 0%%) (attack 1))" ]
    let actions = [ for i in 1..6 -> $"(act t{i} maximum-range-fire)" ]
    let result =
        [ yield unitText
          yield "(scenario (seed 17) (max_turns 6) (fighter enemy target red)"
          yield! casters
          yield! actions
          yield ")" ] |> String.concat "\n" |> run
    let unit = result.State.Units["t1"]
    let stacks =
        unit.Statuses |> Map.tryFind "tamara-irregular-penetration"
        |> Option.map (fun xs -> xs.Head.Stacks) |> Option.defaultValue 0
    eq expected stacks
