module BattleLab.Dsl.TamamoNoMaeTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/tamamo-no-mae.battle"
      read "statuses/tamamo-defense-down-short.battle"
      read "statuses/tamamo-growth-effectiveness.battle"
      read "statuses/outerplane-resilience-down.battle"
      read "statuses/outerplane-sustained-recovery.battle" ]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("tamamo-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/tamamo-no-mae.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase("earth", 1, true, 3, false)>]
[<TestCase("earth", 4, true, 3, true)>]
[<TestCase("earth", 5, true, 2, true)>]
[<TestCase("water", 4, false, 3, false)>]
let counterTargetsAttackerAndBypassesResistanceOnlyForEarth element level bypass cooldown active =
    let source = read "scenarios/tamamo-earth-counter.battle" |> snd
    let result =
        source.Replace("element earth", "element " + element)
              .Replace("nirvanas-inferno 4", $"nirvanas-inferno {level}") |> run
    let actions =
        result.Events |> List.choose (function
            | SkillUsed trace when trace.Action.Choice.SkillId = "nirvanas-inferno" -> Some trace.Action
            | _ -> None)
    eq 1 actions.Length
    eq Counter actions.Head.Kind
    eq ["foe"] actions.Head.Choice.Targets
    let foe = result.State.Units["foe"]
    eq 900 result.State.Units["ally"].Hp
    eq cooldown result.State.Units["t"].Cooldowns["nirvanas-inferno"]
    let indexed = List.indexed result.Events
    let contact = indexed |> List.pick (function
        | index, DamageResolved row when row.Context.TargetId = "foe" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "nirvanas-inferno")) -> Some index
        | _ -> None)
    let checks = indexed |> List.choose (function
        | index, EffectApplicationChecked report -> Some(index, report)
        | _ -> None)
    eq 2 checks.Length
    eq [BuffDispel; StatusEffect "outerplane-resilience-down"] (checks |> List.map (fun (_, report) -> report.Kind))
    for (index, report) in checks do
        eq true (index < contact)
        eq (if bypass then PassedApplication else ResistedApplication) report.Result
    eq (not bypass) (Map.containsKey "tamamo-test-buff-a" foe.Statuses)
    eq (not bypass) (Map.containsKey "tamamo-test-buff-b" foe.Statuses)
    eq active (Map.containsKey "outerplane-resilience-down" foe.Statuses)
    if active then eq (Some 1) foe.Statuses["outerplane-resilience-down"].Head.RemainingTurns

let private dummy =
    "(unit tamamo-fixture-dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"

[<TestCase(1, 0, 0, 30)>]
[<TestCase(2, 1, 80, 80)>]
[<TestCase(3, 0, 0, 40)>]
[<TestCase(4, 2, 120, 90)>]
[<TestCase(5, 2, 120, 100)>]
let defenseChanceAndResistanceFollowLevelAndBurst level burst ap rate =
    let choice = if burst = 0 then "" else $"(burst {burst})"
    let source = $"""
    {dummy}
    (scenario (seed 17) (max_turns 1)
      (fighter t tamamo-no-mae blue (max_hp 500) (critical_rate 0%%) (growth 3) (gauge 100) (ap {ap}) (effectiveness 0) (levels (reign-of-terror {level})))
      (fighter foe tamamo-fixture-dummy red (resilience 999))
      (act t reign-of-terror {choice} foe))
    """
    let result = run source
    let attempt = result.Events |> List.pick (function
        | EffectApplicationChecked report when report.Kind = StatusEffect "tamamo-defense-down-short" -> Some report
        | _ -> None)
    eq (Some (Rational.ofDecimal (decimal rate / 100m))) attempt.ActivationRate
    eq 0 result.State.Units["t"].ActionPoints
    if burst = 2 then
        eq PassedApplication attempt.Result
        eq (Some 1) result.State.Units["foe"].Statuses["tamamo-defense-down-short"].Head.RemainingTurns

[<Test>]
let burstThreeClearsTheRemainingUltimateCooldown () =
    let source = $"""
    {dummy}
    (scenario (seed 17) (max_turns 2)
      (fighter t tamamo-no-mae blue (max_hp 500) (critical_rate 0%%) (growth 5) (gauge 100) (ap 160) (speed 200)
        (levels (eternal-enlightenment 3)))
      (fighter foe tamamo-fixture-dummy red (resilience 999))
      (act t eternal-enlightenment)
      (act t reign-of-terror (burst 3) foe))
    """
    let result = run source
    eq 0 (Map.tryFind "eternal-enlightenment" result.State.Units["t"].Cooldowns |> Option.defaultValue 0)
    eq 0 result.State.Units["t"].ActionPoints
    eq 694 result.State.Units["foe"].Hp

[<Test>]
let plusTenAddsAnIndependentFiftyPercentAttemptOnlyOnTamamosAssist () =
    let source = $"""
    {dummy}
    (unit tamamo-fixture-helper (stats (speed 1) (max_hp 1000)) (skill call (input_targets enemies 1)
      (effect call (targets other_allies (assist)))))
    (scenario (seed 17) (max_turns 1)
      (fighter t tamamo-no-mae blue (max_hp 500) (critical_rate 0%%) (growth 3) (equipment tamamo-no-mae-ee-plus10))
      (fighter h tamamo-fixture-helper blue (gauge 100))
      (fighter foe tamamo-fixture-dummy red)
      (act h call foe))
    """
    let result = run source
    let attempts = result.Events |> List.choose (function
        | EffectApplicationChecked report when report.Kind = StatusEffect "tamamo-defense-down-short" -> Some report.ActivationRate
        | _ -> None)
    eq [Some (Rational.ofDecimal 0.30m); Some (Rational.ofDecimal 0.50m)] attempts

[<TestCase("", true)>]
[<TestCase("(stat_source assembled) (speed 138) (attack 1819) (defense 1228) (effectiveness 190) (resilience 130) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)", false)>]
let teamRecoveryAndEntryGrowthRespectAssembledSelfStats input selfGrowth =
    let source = $"""
    {dummy}
    (scenario (seed 17) (max_turns 2)
      (fighter t tamamo-no-mae blue (growth 6) (gauge 105) (max_hp 1000) (hp 600) {input})
      (fighter ally tamamo-fixture-dummy blue (gauge 100) (hp 600))
      (fighter foe tamamo-fixture-dummy red)
      (act t eternal-enlightenment)
      (act ally wait))
    """
    let result = run source
    eq 750 result.State.Units["ally"].Hp
    eq 600 result.State.Units["t"].Hp
    eq 25 result.State.Units["t"].ActionPoints
    eq selfGrowth (Map.containsKey "tamamo-growth-effectiveness" result.State.Units["t"].Statuses)
    eq true (Map.containsKey "tamamo-growth-effectiveness" result.State.Units["ally"].Statuses)

[<TestCase(1,0,125)>]
[<TestCase(2,0,135)>]
[<TestCase(3,0,135)>]
[<TestCase(4,0,145)>]
[<TestCase(5,0,145)>]
[<TestCase(1,1,125)>]
[<TestCase(5,1,145)>]
[<TestCase(1,2,125)>]
[<TestCase(5,2,145)>]
[<TestCase(1,3,168)>]
[<TestCase(5,3,188)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tamamo-no-mae blue (gauge 100) (growth 5) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (reign-of-terror {level})))
      (fighter enemy coefficient-dummy red )
       (act actor reign-of-terror {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,180)>]
[<TestCase(2,0,190)>]
[<TestCase(3,0,200)>]
[<TestCase(4,0,200)>]
[<TestCase(5,0,200)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tamamo-no-mae blue  (growth 3) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (nirvanas-inferno {level})))
      (fighter enemy coefficient-dummy red (gauge 100))
      (fighter ally coefficient-dummy blue) (act enemy tap ally))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,118)>]
[<TestCase(2,0,128)>]
[<TestCase(3,0,138)>]
[<TestCase(4,0,138)>]
[<TestCase(5,0,148)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tamamo-no-mae blue (gauge 100) (growth 3) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (eternal-enlightenment {level})))
      (fighter enemy coefficient-dummy red )
       (act actor eternal-enlightenment {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1, false, 1)>]
[<TestCase(5, false, 2)>]
[<TestCase(5, true, 0)>]
let s3IncreasesEveryConfiguredBossCooldownButKeepsImmunity (rank:int) immune (increase:int) =
    let immunity = if immune then "(apply cooldown-guard)" else "(sequence)"
    let result = runCoefficient $"""
    (status cooldown-guard (category buff) (immunity cooldown_increase))
    (unit boss (stats (speed 1) (max_hp 10000) (resilience 99999)) (element earth) (combat_tags boss)
      (skill tap (slot 1) (input_targets none)) (skill aware (slot 2) (input_targets none) (cooldown 2))
      (skill recast (slot 3) (input_targets none) (cooldown 4))
      (passive (trigger prep entered_battle owner 1 (each self (set_cooldown recast 1) {immunity}))))
    (unit normal (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (slot 1) (input_targets none)) (skill aware (slot 2) (input_targets none) (cooldown 2)))
    (scenario (seed 17) (max_turns 1)
      (fighter t tamamo-no-mae blue (max_hp 1000) (attack 100) (critical_rate 0%%) (gauge 100)
        (levels (eternal-enlightenment {rank})))
      (fighter b boss red) (fighter n normal red)
      (act t eternal-enlightenment))
    """
    let ct id skill = result.State.Units[id].Cooldowns |> Map.tryFind skill |> Option.defaultValue 0
    eq increase (ct "b" "aware")
    eq (1+increase) (ct "b" "recast")
    eq 0 (ct "b" "tap")
    eq 0 (ct "n" "aware")

[<TestCase("fire", 0, 1200)>]
[<TestCase("fire", 1, 1700)>]
[<TestCase("fire", 2, 1700)>]
[<TestCase("fire", 3, 2200)>]
[<TestCase("water", 3, 1700)>]
[<TestCase("water", 2, 1200)>]
[<TestCase("fire", 4, 2200)>]
[<TestCase("fire", 5, 2200)>]
let teamBossEquipmentRespectsElementAndDeduplicatesAliases element mode expectedBoss =
    let files =
        ["units/mystic-sage-ame.battle"; "units/tamamo-no-mae.battle"] |> List.map read
    let statuses = Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle")
                   |> Array.toList |> List.map (fun path -> path, File.ReadAllText path)
    let gear slug enabled =
        if not enabled then ""
        elif mode = 5 then $"(equipment {slug}-ee-plus10)"
        elif mode = 4 then $"(equipment ({slug}-ee (enhancement 10)) {slug}-ee-plus10)"
        else $"(equipment ({slug}-ee (enhancement 0)))"
    let ame = gear "mystic-sage-ame" (mode = 1 || mode >= 3)
    let tamamo = gear "tamamo-no-mae" (mode >= 2)
    let fixture = $"""
    (unit striker (element {element}) (stats (speed 100) (max_hp 10000) (attack 1000))
      (skill strike (input_targets none) (damage_policy area allow_revival)
        (effect hit (targets enemies (integer_damage 1000 normal (damage_rate 200))))
        (effect fixed (targets enemies (additional_damage 7)))))
    (unit boss (combat_tags boss) (stats (speed 1) (max_hp 10000) (defense 0)) (element dark)
      (skill idle (input_targets none)))
    (unit normal (stats (speed 1) (max_hp 10000) (defense 0)) (element dark)
      (skill idle (input_targets none)))
    (scenario (seed 9) (max_turns 1)
      (fighter a striker blue (gauge 100))
      (fighter m mystic-sage-ame blue (growth 3) {ame})
      (fighter t tamamo-no-mae blue (growth 3) {tamamo})
      (fighter b boss red) (fighter n normal red)
      (act a strike))"""
    let result = BattleLab.Dsl.ChainPackFixtures.load (("team-boss-fixture.battle",fixture)::files @ statuses) |> ok |> Scenario.run |> ok
    eq (10000 - expectedBoss - 7) result.State.Units["b"].Hp
    eq 8793 result.State.Units["n"].Hp
    for id in ["m"; "t"] do
        eq (mode = 1 || mode >= 3) (result.State.Units[id].Statuses.ContainsKey "mystic-sage-ame-ee-boss-rate")
        eq (mode >= 2) (result.State.Units[id].Statuses.ContainsKey "tamamo-no-mae-ee-boss-rate")
