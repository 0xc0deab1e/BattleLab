module BattleLab.Dsl.LambdaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/lambda.battle"
      read "statuses/lambda-water-attack.battle"
      read "statuses/lambda-water-attack-max.battle"
      read "statuses/lambda-barrier.battle"
      read "statuses/lambda-growth-crit.battle"
      read "statuses/outerplane-attack-up.battle" ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("lambda-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private probe =
    "(unit probe (stats (speed 20) (max_hp 1000)) (skill wait (input_targets none) (cooldown 4)))"
let private cooldown id (unit: BattleUnit) = Map.tryFind id unit.Cooldowns |> Option.defaultValue 0
let private team (last: string) = String.concat "\n" [
    "(fighter a probe blue (element water) (attack 1700) (gauge 110))"
    "(fighter b probe blue (element water) (attack 1600) (gauge 105))"
    $"(fighter c probe blue (element {last}))"
    "(fighter e probe red (max_hp 100000))" ]


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/lambda.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase("water", 1, 2, 3, 1734)>]
[<TestCase("fire", 1, 3, 3, 1734)>]
[<TestCase("water", 5, 2, 2, 1785)>]
let waterFormationReducesOnlyHighestAttackAlly (last: string) (level: int) expectedAlly own attack =
    let result = run (String.concat "\n" [
        probe; "(scenario (seed 17) (max_turns 3)"
        $"(fighter l lambda blue (growth 3) (attack 1000) (gauge 100) (levels (tidal-wave-incoming {level})))"
        team last
        "(act a wait) (act b wait) (act l tidal-wave-incoming))" ])
    let units = result.State.Units
    eq expectedAlly (cooldown "wait" units["a"])
    eq 3 (cooldown "wait" units["b"])
    eq own (cooldown "tidal-wave-incoming" units["l"])
    eq (Rational.ofInt attack) (EffectiveStats.value result.State units["a"] AttackStat)
    eq (if last = "water" then 1 else 0) units["c"].Statuses.Count
    eq 0 units["e"].Statuses.Count

[<TestCase("water", 1, 0, 4, 1, 2)>]
[<TestCase("fire", 1, 2, 4, 1, 2)>]
[<TestCase("water", 5, 0, 3, 2, 3)>]
let neptuneShieldsTeamAndResetsOnlyWithFourWater (last: string) (level: int) expectedS2 expectedS3 ownDuration otherDuration =
    let result = run (String.concat "\n" [
        probe; "(scenario (seed 17) (max_turns 2)"
        $"(fighter l lambda blue (growth 3) (attack 1000) (gauge 100) (speed 2000) (levels (neptune-deploy {level})))"
        "(fighter a probe blue (element water)) (fighter b probe blue (element water))"
        $"(fighter c probe blue (element {last})) (fighter e probe red (max_hp 100000))"
        "(act l tidal-wave-incoming) (act l neptune-deploy))" ])
    let units = result.State.Units
    eq expectedS2 (cooldown "tidal-wave-incoming" units["l"])
    eq expectedS3 (cooldown "neptune-deploy" units["l"])
    for id in ["l"; "a"; "b"; "c"] do
        let barrier = units[id].Statuses["lambda-barrier"].Head
        eq (Rational.ofInt 408) barrier.Value
        eq (Some (if id = "l" then ownDuration else otherDuration)) barrier.RemainingTurns
    eq 0 units["e"].Statuses.Count

[<TestCase(1, 80, 2)>]
[<TestCase(2, 120, 2)>]
[<TestCase(3, 160, 0)>]
let burstRetainsPreAttackBuffAndThirdStageResetsWithoutWater (burst: int) (ap: int) expectedCooldown =
    let result = run (String.concat "\n" [
        probe; "(scenario (seed 17) (max_turns 2)"
        $"(fighter l lambda blue (growth 5) (attack 1000) (gauge 100) (speed 2000) (ap {ap}) (levels (cool-off-please 5)))"
        "(fighter e probe red (max_hp 100000))"
        $"(act l tidal-wave-incoming) (act l cool-off-please (burst {burst}) e))" ])
    let l = result.State.Units["l"]
    eq 0 l.ActionPoints
    eq expectedCooldown (cooldown "tidal-wave-incoming" l)
    eq (Some 2) l.Statuses["outerplane-attack-up"].Head.RemainingTurns
    eq (Rational.ofInt 528) l.Statuses["lambda-barrier"].Head.Value

[<TestCase(3, "", 0, 0)>]
[<TestCase(4, "", 3, 0)>]
[<TestCase(6, "", 6, 25)>]
[<TestCase(6, "(stat_source assembled) (speed 124) (max_hp 7597) (attack 2683) (defense 1224) (effectiveness 140) (resilience 130) (critical_damage 180%) (penetration 0) (damage_increase 6%) (damage_reduction 0) (critical_damage_reduction 0)", 6, 25)>]
let growthDoesNotDuplicateAssembledOwnerCrit (growth: int) assembled expectedAlly ap =
    let crit = if assembled = "" then 15 else 21
    let result = run (String.concat "\n" [
        probe; "(scenario (seed 17) (max_turns 1)"
        $"(fighter l lambda blue (growth {growth}) (critical_rate {crit}%%) {assembled} (gauge 100))"
        "(fighter a probe blue) (fighter e probe red (max_hp 100000))"
        "(act l tidal-wave-incoming))" ])
    let units = result.State.Units
    let rate id = EffectiveStats.value result.State units[id] CriticalRateStat
    eq (Rational.ofDecimal (decimal (15 + expectedAlly) / 100M)) (rate "l")
    eq (Rational.ofDecimal (decimal expectedAlly / 100M)) (rate "a")
    eq ap units["l"].ActionPoints

[<TestCase(1, 1060)>]
[<TestCase(5, 1150)>]
let waterAttackStacksCapAtThree (level: int) expected =
    let result = run (String.concat "\n" [
        probe; "(scenario (seed 17) (max_turns 7)"
        $"(fighter l lambda blue (growth 5) (gauge 100) (speed 2000) (ap 480) (levels (tidal-wave-incoming {level})))"
        "(fighter a probe blue (element water) (attack 1000)) (fighter f probe blue (element fire) (attack 1000))"
        "(fighter e probe red (max_hp 100000))"
        "(act l tidal-wave-incoming) (act l cool-off-please (burst 3) e)"
        "(act l tidal-wave-incoming) (act l cool-off-please (burst 3) e)"
        "(act l tidal-wave-incoming) (act l cool-off-please (burst 3) e)"
        "(act l tidal-wave-incoming))" ])
    let units = result.State.Units
    let status = if level = 5 then "lambda-water-attack-max" else "lambda-water-attack"
    eq 3 units["a"].Statuses[status].Head.Stacks
    eq (Rational.ofInt expected) (EffectiveStats.value result.State units["a"] AttackStat)
    eq (Rational.ofInt 1000) (EffectiveStats.value result.State units["f"] AttackStat)
    eq false (units["f"].Statuses.ContainsKey status)
    eq 0 units["l"].ActionPoints

[<TestCase(1,0,150)>]
[<TestCase(2,0,160)>]
[<TestCase(3,0,160)>]
[<TestCase(4,0,170)>]
[<TestCase(5,0,180)>]
[<TestCase(1,1,195)>]
[<TestCase(5,1,234)>]
[<TestCase(1,2,253)>]
[<TestCase(5,2,304)>]
[<TestCase(1,3,342)>]
[<TestCase(5,3,393)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lambda blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (cool-off-please {level})))
      (fighter enemy coefficient-dummy red )
       (act actor cool-off-please {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,140)>]
[<TestCase(2,0,150)>]
[<TestCase(3,0,150)>]
[<TestCase(4,0,160)>]
[<TestCase(5,0,170)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lambda blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (tidal-wave-incoming {level})))
      (fighter enemy coefficient-dummy red )
       (act actor tidal-wave-incoming {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,145)>]
[<TestCase(2,0,155)>]
[<TestCase(3,0,155)>]
[<TestCase(4,0,165)>]
[<TestCase(5,0,185)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lambda blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (neptune-deploy {level})))
      (fighter enemy coefficient-dummy red )
       (act actor neptune-deploy {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp
