module BattleLab.Dsl.ViellaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [
    read "units/viella.battle"
    read "statuses/viella-growth-speed.battle"
    read "statuses/viella-barrier.battle"
    read "statuses/laine-poison.battle"
    read "statuses/outerplane-debuff-immunity.battle"
]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("viella-test.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/viella.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 0, 3, 0, 7, 0)>]
[<TestCase(2, 1, 3, 70, 7, 0)>]
[<TestCase(3, 2, 3, 105, 10, 50)>]
[<TestCase(4, 2, 3, 105, 10, 50)>]
[<TestCase(1, 3, 5, 140, 32, 50)>]
[<TestCase(2, 3, 5, 140, 32, 50)>]
[<TestCase(3, 3, 5, 140, 35, 50)>]
[<TestCase(4, 3, 5, 140, 35, 50)>]
[<TestCase(5, 3, 5, 140, 38, 50)>]
let treatmentUsesLevelAndCumulativeBurst (level: int) burst (growth: int) (ap: int) percent teamAp =
    let suffix = if burst > 0 then $"(burst {burst})" else ""
    let result = run $"""
    (unit patient (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (max_hp 1000) (hp 800) (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
       (growth {growth}) (ap {ap}) (levels (time-for-treatment {level})))
      (fighter a patient blue (max_hp 200) (hp 100))
      (fighter b patient blue (hp 250))
      (fighter e patient red (element earth))
      (act v time-for-treatment {suffix} e))
    """
    let u = result.State.Units
    eq (if burst = 0 then 800 else min 1000 (800 + 10 * percent)) u["v"].Hp
    eq (if burst = 0 then 100 else 100 + 2 * percent) u["a"].Hp
    eq (250 + 10 * percent) u["b"].Hp
    let expectedDamage = [140;150;150;160;160][level-1]
    eq (1000 - expectedDamage) u["e"].Hp
    eq 0 u["v"].ActionPoints
    eq teamAp u["a"].ActionPoints
    eq teamAp u["b"].ActionPoints

[<TestCase(1, false, 10, 4)>]
[<TestCase(3, false, 10, 3)>]
[<TestCase(4, false, 20, 3)>]
[<TestCase(5, false, 20, 3)>]
[<TestCase(5, true, 0, 0)>]
let counterHealsOnlyWhenAllowed (level: int) protectedHit percent cooldown =
    let option = if protectedHit then "prevent_counter" else ""
    let result = run $"""
    (unit patient (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (unit attacker (stats (speed 1) (max_hp 1000)) (element earth)
      (skill strike (input_targets enemies 1) (effect touch (targets chosen (attack_contact {option})))))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (max_hp 2000) (hp 1000) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (effectiveness 999) (levels (frail-but-deadly {level})))
      (fighter a patient blue (hp 300))
      (fighter e attacker red (gauge 100))
      (fighter f attacker red)
      (act e strike v))
    """
    let u = result.State.Units
    let counters = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = Counter -> Some trace.Action.Choice.SkillId
        | _ -> None)
    let contacts = result.Events |> List.choose (function
        | AttackHit info when info.Result.Context.SourceId = "v" -> Some info.TargetId
        | _ -> None)
    eq (if protectedHit then [] else ["frail-but-deadly"]) counters
    eq (if protectedHit then [] else ["e"; "f"]) (List.sort contacts)
    eq (1000 + 20 * percent) u["v"].Hp
    eq (300 + 10 * percent) u["a"].Hp
    for id, cap in ["v", 300; "a", 150] do
        let barrier = Map.tryFind "viella-barrier" u[id].Statuses
        if protectedHit then eq None barrier
        else
            eq (Rational.ofInt cap) barrier.Value.Head.Value
            eq (Some 2) barrier.Value.Head.RemainingTurns
    for id in ["e"; "f"] do
        eq (if protectedHit then None else Some (if id = "e" then 1 else 2))
           (Map.tryFind "laine-poison" u[id].Statuses |> Option.bind (fun statuses -> statuses.Head.RemainingTurns))
    eq cooldown (Map.tryFind "frail-but-deadly" u["v"].Cooldowns |> Option.defaultValue 0)

[<TestCase(1, 15, 2, 4)>]
[<TestCase(2, 15, 3, 4)>]
[<TestCase(3, 15, 3, 3)>]
[<TestCase(4, 25, 3, 3)>]
[<TestCase(5, 35, 3, 3)>]
let truthCleansesBeforeHealingAndOnlyEarthGainsGauge (level: int) percent duration cooldown =
    let result = run $"""
    (status illness (category debuff) (duration owner_turn_end 3) (blocks_healing true))
    (unit patient (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))
      (passive (trigger enter entered_battle owner 1 (targets self (apply illness)))))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (max_hp 1000) (hp 400) (gauge 100) (levels (pain-is-truth {level})))
      (fighter a patient blue (element earth) (hp 300))
      (fighter b patient blue (element light) (hp 300))
      (fighter e patient red)
      (act v pain-is-truth))
    """
    let u = result.State.Units
    for id in ["a"; "b"] do
        eq (300 + 10 * percent) u[id].Hp
        eq false (Map.containsKey "illness" u[id].Statuses)
    for id in ["v"; "a"; "b"] do
        eq (Some duration) u[id].Statuses["outerplane-debuff-immunity"].Head.RemainingTurns
    eq (Rational.ofInt 15) u["a"].Gauge
    eq (Rational.ofInt 0) u["b"].Gauge
    eq (Rational.ofInt 15) u["v"].Gauge
    eq cooldown u["v"].Cooldowns["pain-is-truth"]

[<TestCase(3, false, 112, 80, 0)>]
[<TestCase(4, false, 117, 85, 0)>]
[<TestCase(6, false, 122, 90, 25)>]
[<TestCase(6, true, 122, 90, 25)>]
let entryGrowthDoesNotRepeatAssembledOwnerSpeed (growth: int) assembled ownSpeed allySpeed ap =
    let stats =
        if assembled then
            "(stat_source assembled) (max_hp 1000) (speed 122) (attack 0) (defense 0) (effectiveness 0) (resilience 0) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else ""
    let result = run $"""
    (unit patient (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (growth {growth}) {stats})
      (fighter a patient blue)
      (fighter e patient red (gauge 100))
      (act e wait))
    """
    let u = result.State.Units
    eq (Rational.ofInt ownSpeed) (EffectiveStats.value result.State u["v"] SpeedStat)
    eq (Rational.ofInt allySpeed) (EffectiveStats.value result.State u["a"] SpeedStat)
    eq ap u["v"].ActionPoints

[<TestCase(1,0,140)>]
[<TestCase(2,0,150)>]
[<TestCase(3,0,150)>]
[<TestCase(4,0,160)>]
[<TestCase(5,0,160)>]
[<TestCase(1,1,140)>]
[<TestCase(5,1,160)>]
[<TestCase(1,2,140)>]
[<TestCase(5,2,160)>]
[<TestCase(1,3,140)>]
[<TestCase(5,3,160)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor viella blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (time-for-treatment {level})))
      (fighter enemy coefficient-dummy red )
      (act actor time-for-treatment {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,90)>]
[<TestCase(2,0,100)>]
[<TestCase(3,0,100)>]
[<TestCase(4,0,100)>]
[<TestCase(5,0,100)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor viella blue  (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (frail-but-deadly {level})))
      (fighter enemy coefficient-dummy red (gauge 100))
      (act enemy tap actor))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(false, 0)>]
[<TestCase(true, 0)>]
[<TestCase(true, 3)>]
let poisonOnChosenEnemyEnablesAssist armed burst =
    let firstEffect = if armed then "(targets self (apply laine-poison))" else "(sequence)"
    let command = if burst > 0 then $" (burst {burst})" else ""
    let result = run $"""
    (unit patient (stats (speed 1) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
    (unit foe (stats (speed 1) (max_hp 1000))
      (skill idle (input_targets none))
      (passive (trigger enter entered_battle owner 1 {firstEffect})))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (gauge 100) (growth 5) (ap 140) (attack 100))
      (fighter a patient blue (attack 200))
      (fighter b patient blue (attack 100))
      (fighter e foe red)
      (act v time-for-treatment{command} e))
    """
    let assists =
        result.Events |> List.choose (function
            | UnquantifiedAttackHit(trace, target, _) when trace.Action.Kind = Assist -> Some(trace.Action.ActorId, target)
            | _ -> None)
    eq (if armed then [("a", "e")] else []) assists

[<Test>]
let counterPoisonTicksFromViellaAttackAtEnemyTurnStart () =
    let result = run """
    (unit attacker (stats (speed 170) (max_hp 1000) (attack 5))
      (skill strike (input_targets enemies 1)
        (effect hit (targets chosen (attack_contact)))
        (effect boost (targets self (gauge 150%p))))
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter v viella blue (attack 400) (levels (frail-but-deadly 5)))
      (fighter e attacker red (gauge 100) (resilience 999))
      (act e strike v)
      (act e wait))
    """
    // Rank 5: 400 direct damage and floor(400 × 755‰) poison damage.
    eq (1000 - 400 - 302) result.State.Units["e"].Hp
    eq false (Map.containsKey "laine-poison" result.State.Units["e"].Statuses)
