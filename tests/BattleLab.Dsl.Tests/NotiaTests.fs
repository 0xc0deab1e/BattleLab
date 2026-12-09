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
      "statuses/notia-growth-attack.battle"; "statuses/laine-poison.battle" ] |> List.map read
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("notia-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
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
        $" (fighter n notia blue (attack 100) (critical_rate 0%%) (gauge 50) (effectiveness 999) (levels (swift-support {level})) {equipment})"
        $" (fighter a actor {side} (gauge 100))"
        " (fighter h medic red) (fighter e foe red)"
        (if side = "blue" then " (act a mark h))" else " (act a mark n))") ]


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/notia.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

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
    for target in [h;e] do
        let poison = Map.tryFind "laine-poison" target.Statuses
        eq silences (Option.isSome poison)
        poison |> Option.iter (fun xs -> eq (Some turns) xs.Head.RemainingTurns)
    if silences then eq (Some turns) (duration "outerplane-silence" h)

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
        $" (fighter n notia blue (attack 100) (critical_rate 0%%) (gauge 100) (levels (nimble-dance {level})) {gear})"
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
        $" (fighter n notia blue (attack 100) (critical_rate 0%%) (gauge 100) (levels (crystalline-waltz {level})))"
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
        " (fighter n notia blue (attack 100) (critical_rate 0%) (growth 5) (gauge 100) (ap 160) (equipment notia-ee))"
        " (fighter x dummy red) (fighter y dummy red)"
        " (act n nimble-dance (burst 3)))" ]
    let result = run text
    let n = result.State.Units["n"]
    eq 0 n.ActionPoints
    eq (Some 1) (duration "notia-fierce-offensive" n)
    let hit id =
        result.Events |> List.exists (function
            | DamageResolved row ->
                (row.Context.Origin |> Option.exists (fun action -> action.Action.Choice.SkillId = "nimble-dance")) && row.Context.TargetId = id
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

[<TestCase(1,0,117)>]
[<TestCase(2,0,117)>]
[<TestCase(3,0,132)>]
[<TestCase(4,0,147)>]
[<TestCase(5,0,147)>]
[<TestCase(1,1,117)>]
[<TestCase(5,1,147)>]
[<TestCase(1,2,175)>]
[<TestCase(5,2,220)>]
[<TestCase(1,3,236)>]
[<TestCase(5,3,297)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (true && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor notia blue (gauge 100) (growth 5) (ap 300) (attack 100) (stat_source assembled) (speed 162) (max_hp 6526) (defense 1382) (effectiveness 999) (resilience 144) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%)
        (critical_rate 0%%) (damage_increase 0%%) (levels (nimble-dance {level})))
      (fighter enemy coefficient-dummy red )
       (act actor nimble-dance {burst}{target}))"""
    let result = runCoefficient scenario
    let direct =
        result.Events |> List.sumBy (function
            | DamageResolved row when row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "nimble-dance") -> row.HpLost
            | _ -> 0)
    eq damage direct
    eq (if tier > 0 then [FollowUp] else []) (crystalCasts result)

[<TestCase(1,0,94)>]
[<TestCase(2,0,94)>]
[<TestCase(3,0,94)>]
[<TestCase(4,0,109)>]
[<TestCase(5,0,129)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (status source-mark (category debuff) (duration owner_turn_end 1)) (unit caster-unit (stats (speed 100) (max_hp 1000)) (skill mark (input_targets enemies 1) (effect mark (targets chosen (apply source-mark)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor notia blue  (growth 3) (ap 300) (attack 100) (stat_source assembled) (speed 162) (max_hp 6526) (defense 1382) (effectiveness 999) (resilience 144) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%)
        (critical_rate 0%%) (damage_increase 0%%) (levels (swift-support {level})))
      (fighter enemy coefficient-dummy red )
      (fighter caster caster-unit blue (gauge 100)) (act caster mark enemy))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,121)>]
[<TestCase(2,0,121)>]
[<TestCase(3,0,131)>]
[<TestCase(4,0,146)>]
[<TestCase(5,0,161)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor notia blue (gauge 100) (growth 3) (ap 300) (attack 100) (stat_source assembled) (speed 162) (max_hp 6526) (defense 1382) (effectiveness 999) (resilience 144) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%)
        (critical_rate 0%%) (damage_increase 0%%) (levels (crystalline-waltz {level})))
      (fighter enemy coefficient-dummy red )
       (act actor crystalline-waltz {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", 871)>]
[<TestCase("(equipment notia-ee)", 833)>]
let followUpDamageChecksPreHitForm equipment hp =
    let source = reactionFixture 5 equipment "blue" "mark" |> fun s -> s.Replace("(critical_rate 0%)", "(critical_rate 0%) (damage_increase 0%)")
    eq hp (run source).State.Units["h"].Hp

[<TestCase(1,80,false)>]
[<TestCase(2,120,false)>]
[<TestCase(3,160,true)>]
let normalNotiaBurstPoisonPromotesFromOneTargetToAll tier cost all =
    let choice = if all then "" else " a"
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter n notia blue (growth 5) (ap {cost}) (gauge 100) (effectiveness 999) (attack 100))
      (fighter a foe red) (fighter b foe red)
      (act n nimble-dance (burst {tier}){choice}))
    """
    let primary = result.State.Units["a"].Statuses["laine-poison"]
    eq (Some 2) primary.Head.RemainingTurns
    eq 1 primary.Length
    eq all (result.State.Units["b"].Statuses.ContainsKey "laine-poison")
