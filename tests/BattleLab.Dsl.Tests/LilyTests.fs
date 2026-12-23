module BattleLab.Dsl.LilyTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/lily.battle"
      read "statuses/outerplane-chain-marked.battle"
      read "statuses/lily-growth-damage.battle"
      read "statuses/outerplane-speed-down.battle"
      read "statuses/outerplane-attack-down.battle" ]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("lily-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/lily.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 1, 80, 0)>]
[<TestCase(2, 3, 120, 0)>]
[<TestCase(3, 5, 160, 50)>]
let burstRetainsAssistAndAddsPriorityAtB3 burst growth ap gauge =
    let source = File.ReadAllText(Path.Combine(root, "scenarios/lily-fox-hunt.battle"))
    let result =
        run (source.Replace("(growth 5)", $"(growth {growth})")
                   .Replace("(ap 160)", $"(ap {ap})")
                   .Replace("(burst 3)", $"(burst {burst})"))
    eq (Rational.ofInt gauge) result.State.Units["l"].Gauge
    eq (Rational.ofInt 40) result.State.Units["partner"].Gauge
    eq 0 result.State.Units["l"].ActionPoints
    eq 2 result.State.Units["l"].Cooldowns["fox-hunt"]

[<TestCase("", false, false)>]
[<TestCase("(equipment lily-ee)", false, false)>]
[<TestCase("(equipment lily-ee-plus10)", true, true)>]
let bearHuntUsesOneTurnEquipmentAndTwoTurnAttackDown equipment firstSlow secondSlow =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 27) (max_turns 1)
      (fighter l lily blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (effectiveness 999) (levels (bear-hunt 5)) {equipment})
      (fighter d dummy red (gauge 70))
      (fighter e dummy red (gauge 60))
      (act l bear-hunt))
    """
    eq 3 result.State.Units["l"].Cooldowns["bear-hunt"]
    for id, expectedSlow in [ "d", firstSlow; "e", secondSlow ] do
        let statuses = result.State.Units[id].Statuses
        eq (Some 2) statuses["outerplane-attack-down"].Head.RemainingTurns
        eq expectedSlow (Map.containsKey "outerplane-speed-down" statuses)
        if expectedSlow then eq (Some 1) statuses["outerplane-speed-down"].Head.RemainingTurns

[<TestCase(1,0,112)>]
[<TestCase(2,0,122)>]
[<TestCase(3,0,122)>]
[<TestCase(4,0,132)>]
[<TestCase(5,0,142)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lily blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (snow-rabbit-pursuit {level})))
      (fighter enemy coefficient-dummy red )
       (act actor snow-rabbit-pursuit {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,140)>]
[<TestCase(2,0,150)>]
[<TestCase(3,0,150)>]
[<TestCase(4,0,160)>]
[<TestCase(5,0,175)>]
[<TestCase(1,1,140)>]
[<TestCase(5,1,175)>]
[<TestCase(1,2,210)>]
[<TestCase(5,2,262)>]
[<TestCase(1,3,142)>]
[<TestCase(5,3,178)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lily blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (fox-hunt {level})))
      (fighter enemy coefficient-dummy red )
       (act actor fox-hunt {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,94)>]
[<TestCase(2,0,104)>]
[<TestCase(3,0,104)>]
[<TestCase(4,0,114)>]
[<TestCase(5,0,129)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lily blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (bear-hunt {level})))
      (fighter enemy coefficient-dummy red )
       (act actor bear-hunt {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp
