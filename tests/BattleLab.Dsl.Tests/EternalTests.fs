module BattleLab.Dsl.EternalTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "eternal.battle", File.ReadAllText(Path.Combine(root, "units/eternal.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]

let private load source = BattleLab.Dsl.ChainPackFixtures.load (("eternal-fixture.battle", source) :: pack) |> ok
let private run source = load source |> Scenario.run |> ok
let private has key (unit: BattleUnit) = Map.containsKey key unit.Statuses
let private duration key (unit: BattleUnit) = unit.Statuses[key].Head.RemainingTurns


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/eternal.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<Test>]
let ultimateWeakensUnselectedEnemiesToo () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e eternal blue (attack 100) (critical_rate 0%) (gauge 100) (effectiveness 1000) (levels (cannot-live-forever 5)))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act e cannot-live-forever a b))
    """
    for id in ["a"; "b"; "c"] do
        for effect in ["outerplane-defense-down"; "outerplane-speed-down"; "outerplane-heal-block"] do
            eq (Some 3) (duration effect result.State.Units[id])

[<Test>]
let basicCanTargetTheFinalEnemy () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e eternal blue (attack 100) (critical_rate 0%) (gauge 100) (effectiveness 1000) (levels (feast-of-the-dead 5)))
      (fighter a foe red)
      (act e feast-of-the-dead a))
    """
    eq (Some 2) (duration "outerplane-defense-down" result.State.Units["a"])

[<Test>]
let burstTwoWorksAtBaseThreeStarAndOnlyHitsOne () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e eternal blue (attack 100) (critical_rate 0%) (gauge 100) (growth 3) (ap 120) (effectiveness 1000)
        (levels (fools-paradise 5)))
      (fighter a foe red (element earth)) (fighter b foe red (element water))
      (act e fools-paradise (burst 2) a))
    """
    eq 0 result.State.Units["e"].ActionPoints
    eq true (has "outerplane-effectiveness-up" result.State.Units["e"])
    eq (Some 2) (duration "eternal-burn-marker" result.State.Units["a"])
    eq true (has "outerplane-attack-down" result.State.Units["a"])
    eq false (has "eternal-burn-marker" result.State.Units["b"])

[<Test>]
let ultimateWithExclusiveGearGrantsExtraTurn () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter e eternal blue (attack 100) (critical_rate 0%) (gauge 100) (growth 6) (equipment eternal-ee eternal-ee-plus10)
        (effectiveness 1000) (levels (feast-of-the-dead 5) (cannot-live-forever 5)))
      (fighter a foe red (gauge 90))
      (act e cannot-live-forever a) (act e feast-of-the-dead a))
    """
    eq 2L result.State.Units["e"].TurnsConsumed
    eq 0L result.State.Units["a"].TurnsConsumed
    eq 25 result.State.Units["e"].ActionPoints
    eq true (has "eternal-growth-effectiveness" result.State.Units["e"])
    eq true (has "eternal-gear-effectiveness" result.State.Units["e"])

[<TestCase(1,0,83)>]
[<TestCase(2,0,93)>]
[<TestCase(3,0,93)>]
[<TestCase(4,0,108)>]
[<TestCase(5,0,118)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor eternal blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (feast-of-the-dead {level})))
      (fighter enemy coefficient-dummy red )
       (act actor feast-of-the-dead {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,120)>]
[<TestCase(2,0,130)>]
[<TestCase(3,0,130)>]
[<TestCase(4,0,130)>]
[<TestCase(5,0,150)>]
[<TestCase(1,1,270)>]
[<TestCase(5,1,315)>]
[<TestCase(1,2,324)>]
[<TestCase(5,2,378)>]
[<TestCase(1,3,315)>]
[<TestCase(5,3,354)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor eternal blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (fools-paradise {level})))
      (fighter enemy coefficient-dummy red )
       (act actor fools-paradise {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,157)>]
[<TestCase(2,0,167)>]
[<TestCase(3,0,167)>]
[<TestCase(4,0,167)>]
[<TestCase(5,0,187)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor eternal blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (cannot-live-forever {level})))
      (fighter enemy coefficient-dummy red )
       (act actor cannot-live-forever {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(false, 100)>]
[<TestCase(true, 0)>]
let burnUsesSourceAttackAtTwoTargetTurnStarts immune totalBurn =
    let immunity = if immune then "(immunity eternal-burn-marker)" else ""
    let result = run $"""
    (unit foe (stats (speed 100) (max_hp 10000)) (element fire) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 3)
      (fighter a eternal blue (speed 1) (attack 100) (effectiveness 9999)
        (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (fools-paradise 5)))
      (fighter e foe red (gauge 90) {immunity})
      (act a fools-paradise e)
      (act e wait)
      (act e wait))
    """
    eq (10000-150-totalBurn) result.State.Units["e"].Hp
    eq false (Map.containsKey "eternal-burn-marker" result.State.Units["e"].Statuses)
