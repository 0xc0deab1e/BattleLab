module BattleLab.Dsl.NotiaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root,name))
let private pack =
    [ "units/notia.battle"; "statuses/outerplane-attack-down.battle"; "statuses/outerplane-silence.battle"
      "statuses/notia-fierce-offensive.battle"; "statuses/notia-attack-down-short.battle"
      "statuses/notia-growth-attack.battle" ] |> List.map read
let private run source =
    Dsl.loadMany (("notia-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private duration key (unit: BattleUnit) = unit.Statuses[key].Head.RemainingTurns
let private gauge n = Rational.ofInt n
let private crystalCasts (result: ScenarioResult) =
    result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "swift-support" -> Some trace.Action.Kind
        | _ -> None)

let private reactionFixture level equipment side mark =
    String.concat "\n" [
        "(status mark (category debuff) (duration owner_turn_end 1))"
        "(status second-mark (category debuff) (duration owner_turn_end 1))"
        "(status harmless (category unique) (duration owner_turn_end 1))"
        "(unit actor (stats (speed 80) (max_hp 1000)) (skill mark (input_targets enemies 1)"
        $"  (effect first (targets chosen (apply {mark}))) (effect second (targets chosen (apply {mark})))))"
        "(unit medic (stats (speed 10) (max_hp 1000)) (battle_type healer) (skill wait (input_targets none)))"
        "(unit foe (stats (speed 10) (max_hp 1000)) (battle_type ranger) (skill wait (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter n notia blue (gauge 50) (effectiveness 999) (levels (swift-support {level})) {equipment})"
        $" (fighter a actor {side} (gauge 100))"
        " (fighter h medic red) (fighter e foe red)"
        (if side = "blue" then " (act a mark h))" else " (act a mark n))") ]

[<TestCase(1, "", 4, 1, 50, false)>]
[<TestCase(2, "(equipment notia-ee)", 3, 1, 50, true)>]
[<TestCase(3, "", 3, 2, 50, false)>]
[<TestCase(5, "(equipment notia-ee-plus10)", 2, 2, 70, true)>]
let successfulAllyDebuffQueuesOneFollowUp level gear cooldown turns priority silences =
    let result = reactionFixture level gear "blue" "mark" |> run
    eq [FollowUp] (crystalCasts result)
    let n = result.State.Units["n"]
    let h = result.State.Units["h"]
    let e = result.State.Units["e"]
    let down = if turns = 1 then "notia-attack-down-short" else "outerplane-attack-down"
    eq cooldown n.Cooldowns["swift-support"]
    eq (gauge priority) n.Gauge
    eq (Some turns) (duration down h)
    eq (Some turns) (duration down e)
    eq silences (h.Statuses.ContainsKey "outerplane-silence")
    eq false (e.Statuses.ContainsKey "outerplane-silence")

[<TestCase("blue", "harmless")>]
[<TestCase("red", "mark")>]
let onlyAllyDebuffsOnEnemiesTrigger side mark =
    let result = reactionFixture 5 "(equipment notia-ee-plus10)" side mark |> run
    eq [] (crystalCasts result)
    eq None (Map.tryFind "swift-support" result.State.Units["n"].Cooldowns)

[<TestCase(1, "", 10, 0)>]
[<TestCase(2, "(equipment notia-ee)", 15, 15)>]
[<TestCase(4, "", 15, 0)>]
[<TestCase(5, "(equipment notia-ee)", 20, 20)>]
let fierceOffensiveSwitchesGaugeFromSelfToWholeTeam level gear own ally =
    let text = String.concat "\n" [
        "(unit dummy (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter n notia blue (gauge 100) (levels (nimble-dance {level})) {gear})"
        " (fighter a dummy blue) (fighter e dummy red) (act n nimble-dance e))" ]
    let result = run text
    eq (gauge own) result.State.Units["n"].Gauge
    eq (gauge ally) result.State.Units["a"].Gauge

[<TestCase(1, 4, 1)>]
[<TestCase(5, 3, 2)>]
let waltzFormAndCooldownScaleSeparately level cooldown form =
    let text = String.concat "\n" [
        "(unit dummy (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter n notia blue (gauge 100) (levels (crystalline-waltz {level})))"
        " (fighter e dummy red) (act n crystalline-waltz))" ]
    let n = (run text).State.Units["n"]
    eq cooldown n.Cooldowns["crystalline-waltz"]
    eq (Some form) (duration "notia-fierce-offensive" n)
    eq (gauge 30) n.Gauge

[<Test>]
let burstThreeExtendsExistingFormAndReachesEveryEnemy () =
    let text = String.concat "\n" [
        "(unit dummy (stats (speed 10) (max_hp 1000)) (skill wait (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        " (fighter n notia blue (growth 5) (gauge 100) (ap 160) (equipment notia-ee))"
        " (fighter x dummy red) (fighter y dummy red)"
        " (act n nimble-dance (burst 3)))" ]
    let result = run text
    let n = result.State.Units["n"]
    eq 0 n.ActionPoints
    eq (Some 1) (duration "notia-fierce-offensive" n)
    let hit id =
        result.Events |> List.exists (function
            | UnquantifiedAttackHit (trace, target, _) ->
                trace.Action.Choice.SkillId = "nimble-dance" && target = id
            | _ -> false)
    eq true (hit "x")
    eq true (hit "y")

[<TestCase("", 1100)>]
[<TestCase("(stat_source assembled)", 1000)>]
let growthDoesNotDuplicateAssembledAttack assembly expected =
    let text = String.concat "\n" [
        "(unit dummy (stats (speed 10) (max_hp 1000) (attack 1000)) (skill wait (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        (" (fighter n notia blue (growth 6) (gauge 100) (attack 1000) (speed 162) (max_hp 6526) (defense 1382) (effectiveness 190) (resilience 144) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%) " + assembly + ")")
        " (fighter a dummy blue) (fighter e dummy red) (act n nimble-dance e))" ]
    let result = run text
    eq 25 result.State.Units["n"].ActionPoints
    eq (gauge expected) (EffectiveStats.value result.State result.State.Units["n"] AttackStat)
    eq (gauge 1100) (EffectiveStats.value result.State result.State.Units["a"] AttackStat)
