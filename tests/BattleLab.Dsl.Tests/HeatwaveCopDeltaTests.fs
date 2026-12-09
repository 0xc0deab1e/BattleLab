module BattleLab.Dsl.HeatwaveCopDeltaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/heatwave-cop-delta.battle"
      read "statuses/heatwave-delta-periodic-protection.battle"
      read "statuses/heatwave-delta-action-penetration.battle"
      read "statuses/heatwave-delta-earned-attack.battle"
      read "statuses/heatwave-delta-buff-lock.battle"
      read "statuses/mystic-sage-ame-growth-speed.battle"
      read "statuses/outerplane-speed-up.battle"
      read "statuses/outerplane-attack-up.battle" ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("heatwave-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private dummy = "(unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"
let private used (result: ScenarioResult) =
    result.Events |> List.choose (function
        | SkillUsed trace -> Some(trace.Action.Choice.SkillId, trace.Action.Kind, trace.Action.Choice.Targets)
        | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/heatwave-cop-delta.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<Test>]
let thirdBurstUsesIndependentFastestEnemyFollowUpAndEarthOnlyBuff () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/heatwave-delta-turn-loop.battle")) |> run
    eq [("delta-wave", Selected, ["slow"]); ("freeze", FollowUp, ["fast"]); ("ride-or-die", Selected, ["slow"])] (used result)
    let units = result.State.Units
    eq 5 units["d"].ActionPoints
    eq 3 units["d"].Cooldowns["ride-or-die"]
    for id in ["d"; "a"; "w"] do
        eq (Rational.ofInt 20) units[id].Gauge
        eq 2 units[id].Statuses["mystic-sage-ame-growth-speed"].Head.Stacks
    eq (Some 2) units["a"].Statuses["outerplane-attack-up"].Head.RemainingTurns
    eq (Some 1) units["w"].Statuses["outerplane-speed-up"].Head.RemainingTurns
    eq false (units["w"].Statuses.ContainsKey "outerplane-attack-up")
    eq 205 units["slow"].Hp
    eq 734 units["fast"].Hp

[<TestCase(1, 4, 10)>]
[<TestCase(2, 4, 10)>]
[<TestCase(3, 3, 10)>]
[<TestCase(4, 3, 10)>]
[<TestCase(5, 3, 20)>]
let rideOrDieCooldownAndGaugeFollowSkillLevel level cooldown gauge =
    let result = run (String.concat "\n" [
        dummy
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter d heatwave-cop-delta blue (attack 10) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (ride-or-die {level})))"
        " (fighter a dummy blue) (fighter e dummy red)"
        " (act d ride-or-die e))" ])
    eq cooldown result.State.Units["d"].Cooldowns["ride-or-die"]
    eq (Rational.ofInt gauge) result.State.Units["a"].Gauge

[<TestCase(1, 2)>]
[<TestCase(2, 2)>]
[<TestCase(3, 1)>]
[<TestCase(4, 0)>]
[<TestCase(5, 0)>]
let freezeCooldownUsesItsOwnLevel level cooldown =
    let result = run (String.concat "\n" [
        dummy
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter d heatwave-cop-delta blue (attack 10) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (freeze {level})))"
        " (fighter e dummy red)"
        " (act d delta-wave e))" ])
    eq [("delta-wave", Selected, ["e"]); ("freeze", FollowUp, ["e"])] (used result)
    eq cooldown (Map.tryFind "freeze" result.State.Units["d"].Cooldowns |> Option.defaultValue 0)

[<Test>]
let deltaWaveMaximumLevelLowersAnAlreadyRunningThirdSkill () =
    let result = run (String.concat "\n" [
        dummy
        "(scenario (seed 17) (max_turns 2)"
        " (fighter d heatwave-cop-delta blue (attack 10) (critical_rate 0%) (damage_increase 0%) (speed 400) (gauge 100) (levels (delta-wave 5)))"
        " (fighter e dummy red)"
        " (act d ride-or-die e) (act d delta-wave e))" ])
    eq 2 result.State.Units["d"].Cooldowns["ride-or-die"]

[<TestCase(4, "periodic", "false", 900)>]
[<TestCase(5, "periodic", "false", 950)>]
[<TestCase(5, "attack", "true", 900)>]
let periodicProtectionDoesNotMitigateDirectDamage growth (kind: string) (hit: string) hp =
    let result = run (String.concat "\n" [
        "(unit foe (stats (speed 80) (max_hp 1000)) (skill strike (input_targets enemies 1)"
        $" (effect hit (targets chosen (profile_damage {kind} {hit} false true 100)))))"
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter d heatwave-cop-delta blue (attack 10) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (max_hp 1000) (damage_reduction 0%%))"
        " (fighter e foe red (gauge 100)) (act e strike d))" ])
    eq hp result.State.Units["d"].Hp

[<TestCase(1,0,162)>]
[<TestCase(2,0,175)>]
[<TestCase(3,0,175)>]
[<TestCase(4,0,187)>]
[<TestCase(5,0,212)>]
[<TestCase(1,1,162)>]
[<TestCase(5,1,212)>]
[<TestCase(1,2,227)>]
[<TestCase(5,2,297)>]
[<TestCase(1,3,321)>]
[<TestCase(5,3,394)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor heatwave-cop-delta blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (delta-wave {level})))
      (fighter enemy coefficient-dummy red )
       (act actor delta-wave {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "delta-wave")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,212)>]
[<TestCase(2,0,225)>]
[<TestCase(3,0,225)>]
[<TestCase(4,0,225)>]
[<TestCase(5,0,250)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor heatwave-cop-delta blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (freeze {level})))
      (fighter enemy coefficient-dummy red )
       (act actor delta-wave enemy))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "freeze")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,337)>]
[<TestCase(2,0,350)>]
[<TestCase(3,0,350)>]
[<TestCase(4,0,350)>]
[<TestCase(5,0,375)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor heatwave-cop-delta blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (ride-or-die {level})))
      (fighter enemy coefficient-dummy red )
       (act actor ride-or-die {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(0,0,false)>]
[<TestCase(1,60,true)>]
[<TestCase(2,90,true)>]
[<TestCase(3,120,true)>]
let everyBurstInheritsResistanceIgnoringBuffLock burst cost expected =
    let choice = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
    (unit enemy (stats (speed 1) (max_hp 10000) (resilience 999999))
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s heatwave-cop-delta blue (gauge 100) (growth 5) (ap {cost}) (attack 10))
      (fighter e enemy red)
      (act s delta-wave {choice} e))
    """
    let lock = result.State.Units["e"].Statuses |> Map.tryFind "heatwave-delta-buff-lock"
    eq expected (Option.isSome lock)
    lock |> Option.iter (fun xs -> eq (Some 2) xs.Head.RemainingTurns)

[<TestCase(0,true)>]
[<TestCase(60,false)>]
let burstBlockPreventsNewBuffRatherThanOnlyMarkingTheTarget cost buffApplies =
    let choice = if cost = 0 then "" else "(burst 1)"
    let result = run $"""
    (status guard (category buff))
    (unit enemy (stats (speed 1) (max_hp 10000))
      (skill armor (input_targets none) (effect guard (targets self (apply guard)))))
    (scenario (seed 17) (max_turns 2)
      (fighter s heatwave-cop-delta blue (gauge 100) (growth 3) (ap {cost}) (attack 10))
      (fighter e enemy red (gauge 100))
      (act s delta-wave {choice} e) (act e armor))
    """
    eq buffApplies (Map.containsKey "guard" result.State.Units["e"].Statuses)

[<TestCase("delta-wave","",10000,false,5,0)>]
[<TestCase("delta-wave","(combat_tags boss)",10000,true,5,0)>]
[<TestCase("delta-wave","",40,true,5,0)>]
[<TestCase("delta-wave","(combat_tags boss)",40,true,5,0)>]
[<TestCase("ride-or-die","(combat_tags boss)",10000,true,1,20)>]
[<TestCase("ride-or-die","",40,true,5,40)>]
[<TestCase("ride-or-die","(combat_tags boss)",40,true,5,40)>]
[<TestCase("ride-or-die","",10000,false,5,20)>]
let bossOrDefeatGrantsExactlyOneSkillSpecificBonus skill tag hp qualifies level allyGauge =
    let result = run $"""
    (unit enemy (stats (speed 1) (max_hp 10000)) {tag} (element light) (skill wait (input_targets none)))
    (unit ally (stats (speed 1) (max_hp 10000) (attack 5000)) (element water) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s heatwave-cop-delta blue (gauge 100) (growth 3) (attack 100) (critical_rate 0%%)
        (levels ({skill} {level})))
      (fighter a ally blue)
      (fighter e enemy red (hp {hp}))
      (fighter other ally red (speed 80))
      (act s {skill} e))
    """
    let caster = result.State.Units["s"]
    let stacks =
        caster.Statuses |> Map.tryFind "heatwave-delta-earned-attack"
        |> Option.map (fun xs -> xs.Head.Stacks) |> Option.defaultValue 0
    eq (if skill = "delta-wave" && qualifies then 1 else 0) stacks
    eq (Rational.ofInt allyGauge) result.State.Units["a"].Gauge
    eq false (Map.containsKey "heatwave-delta-action-penetration" caster.Statuses)

[<TestCase("delta-wave",1,1300,300)>]
[<TestCase("ride-or-die",3,2800,0)>]
[<TestCase("ride-or-die",4,2800,300)>]
[<TestCase("ride-or-die",5,3000,300)>]
let temporaryPenetrationAppliesOnlyToTheDocumentedSkillRanks skill level (factor:int) (pierce:int) =
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element light)
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s heatwave-cop-delta blue (gauge 100) (growth 3) (speed 100) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels ({skill} {level})))
      (fighter e foe red)
      (act s {skill} e))
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = bigint factor; HitFactor = 1000I
              Defense = 900I; PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1250I
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    let actual =
        result.Events |> List.sumBy (function
            | DamageResolved row when row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = skill) ->
                bigint row.HpLost
            | _ -> 0I)
    eq expected actual
