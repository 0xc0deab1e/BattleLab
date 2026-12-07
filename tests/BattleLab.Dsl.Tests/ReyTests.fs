module BattleLab.Dsl.ReyTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/rey.battle"; "statuses/rey-natural-talent.battle"; "statuses/rey-reset-pending.battle"
      "statuses/rey-growth-critical.battle" ]
    |> List.map read

let private run source = Dsl.loadMany (("rey-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private talent (unit: BattleUnit) = unit.Statuses["rey-natural-talent"].Head.Stacks
let private cooldown skill (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind skill |> Option.defaultValue 0

[<TestCase(3, "water", 1, 20)>]
[<TestCase(4, "earth", 2, 0)>]
let bladeDanceUsesRawLevelAndElement level element stacks ap =
    let source =
        [ "(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rey blue (growth 3) (gauge 100) (levels (blade-dance %d)))" level
          sprintf " (fighter e dummy red (element %s))" element
          " (act r blade-dance e))" ]
        |> String.concat "\n"
    let unit = (run source).State.Units["r"]
    eq stacks (talent unit)
    eq ap unit.ActionPoints

[<TestCase(1, 3, 80, 1)>]
[<TestCase(2, 3, 120, 1)>]
let pulseBurstKeepsTierOneCooldownEffect tier growth cost expected =
    let source =
        [ "(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rey blue (growth %d) (gauge 100) (ap %d))" growth cost
          " (fighter e dummy red)"
          sprintf " (act r pulse-release (burst %d) e))" tier ]
        |> String.concat "\n"
    let unit = (run source).State.Units["r"]
    eq 0 unit.ActionPoints
    eq expected (cooldown "pulse-release" unit)
    eq 1 (talent unit)

[<Test>]
let maxTalentClearsUltimateAndTheNextOwnTurnRebuilds () =
    let _, scenario = read "scenarios/rey-natural-talent.battle"
    let result = run scenario
    let unit = result.State.Units["r"]
    let consumed =
        result.Events |> List.choose (function
            | StatusRemoved ("r", "rey-natural-talent", status, _) -> Some status.Stacks
            | _ -> None)
    eq [ 5 ] consumed
    eq 4 (talent unit)
    eq 2 (cooldown "faster-than-bullets" unit)
    eq 65 unit.ActionPoints
    eq false (unit.Statuses.ContainsKey "rey-reset-pending")

[<Test>]
let burstThreeContactsBothEnemiesAndClearsUltimate () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 3)
 (fighter r rey blue (growth 5) (gauge 100) (ap 160) (levels (faster-than-bullets 2)))
 (fighter e dummy red)
 (fighter f dummy red)
 (act r faster-than-bullets e)
 (act r pulse-release (burst 3))
 (act r faster-than-bullets f))
"""
    let contacts =
        result.Events |> List.choose (function
            | UnquantifiedAttackHit (trace, id, _, _) when trace.Action.Choice.SkillId = "pulse-release" -> Some id
            | _ -> None)
    eq [ "e"; "f" ] (List.sort contacts)
    eq 0 result.State.Units["r"].ActionPoints

[<TestCase(false)>]
[<TestCase(true)>]
let growthKeepsAllyBonusWithoutReapplyingAssembledOwner assembled =
    let ownStats =
        if assembled then
            "(stat_source assembled) (speed 136) (max_hp 7618) (attack 2665) (defense 1326) (effectiveness 140) (resilience 144) (critical_rate 20%) (critical_damage 188%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else ""
    let source =
        [ "(unit dummy (stats (speed 1) (max_hp 1000) (critical_damage 180%)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rey blue (growth 6) (gauge 100) %s)" ownStats
          " (fighter a dummy blue) (fighter e dummy red)"
          " (act r blade-dance e))" ]
        |> String.concat "\n"
    let result = run source
    let value id = EffectiveStats.value result.State result.State.Units[id] CriticalDamageStat
    eq (Rational.ofDecimal 1.88m) (value "r")
    eq (Rational.ofDecimal 1.88m) (value "a")
    eq 25 result.State.Units["r"].ActionPoints
