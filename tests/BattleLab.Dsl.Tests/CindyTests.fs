module BattleLab.Dsl.CindyTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [ read "units/cindy.battle"; read "statuses/cindy-gear-speed-damage.battle"; read "statuses/outerplane-attack-up.battle"; read "statuses/outerplane-speed-up.battle" ]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("cindy-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private duration id (unit: BattleUnit) = unit.Statuses[id].Head.RemainingTurns


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/cindy.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 5, 1)>]
[<TestCase(4, 3, 2)>]
[<TestCase(5, 2, 2)>]
let shineAppliesBuffsAndUsesLevelData level cooldown turns =
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter c cindy blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (shine-crystal {level})))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act c shine-crystal))
    """
    for id in ["c"; "a"] do
        eq (Some turns) (duration "outerplane-attack-up" result.State.Units[id])
        eq (Some turns) (duration "outerplane-speed-up" result.State.Units[id])
    eq 0 result.State.Units["e"].Statuses.Count
    eq cooldown result.State.Units["c"].Cooldowns["shine-crystal"]

[<TestCase(1, 2, 60, 1)>]
[<TestCase(2, 3, 90, 1)>]
[<TestCase(3, 5, 120, 2)>]
let stormBurstKeepsSpeedAndConsumesExactAP burst growth ap turns =
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter c cindy blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (gauge 100) (ap {ap}) (levels (storm-crystal 5)) (equipment cindy-ee-plus10))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act c storm-crystal (burst {burst})))
    """
    eq 0 result.State.Units["c"].ActionPoints
    eq (Some turns) (duration "outerplane-speed-up" result.State.Units["c"])
    eq (Rational.ofInt 15) result.State.Units["c"].Gauge
    eq 0 result.State.Units["a"].Statuses.Count

[<Test>]
let stormExtendsBothBuffsOnTeamWithoutExtendingEnemies () =
    let result = read "scenarios/cindy-buff-cycle.battle" |> snd |> run
    for effect in ["outerplane-attack-up"; "outerplane-speed-up"] do
        eq (Some 2) (duration effect result.State.Units["c"])
        eq (Some 3) (duration effect result.State.Units["a"])
    eq 0 result.State.Units["e"].Statuses.Count
    eq 25 result.State.Units["c"].ActionPoints
    eq (Rational.ofInt 15) result.State.Units["c"].Gauge

[<TestCase(1,0,127)>]
[<TestCase(2,0,133)>]
[<TestCase(3,0,144)>]
[<TestCase(4,0,155)>]
[<TestCase(5,0,171)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor cindy blue (gauge 100) (growth 3) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (shooting-crystal {level})))
      (fighter enemy coefficient-dummy red )
       (act actor shooting-crystal {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,116)>]
[<TestCase(2,0,121)>]
[<TestCase(3,0,121)>]
[<TestCase(4,0,121)>]
[<TestCase(5,0,136)>]
[<TestCase(1,1,116)>]
[<TestCase(5,1,136)>]
[<TestCase(1,2,174)>]
[<TestCase(5,2,204)>]
[<TestCase(1,3,116)>]
[<TestCase(5,3,136)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor cindy blue (gauge 100) (growth 5) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (storm-crystal {level})))
      (fighter enemy coefficient-dummy red )
       (act actor storm-crystal {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("(equipment cindy-ee)", 200, 0, 116)>]
[<TestCase("(equipment cindy-ee-plus10)", 200, 0, 150)>]
[<TestCase("(equipment cindy-ee-plus10)", 200, 1, 150)>]
[<TestCase("(equipment cindy-ee-plus10)", 200, 2, 208)>]
[<TestCase("(equipment cindy-ee-plus10)", 200, 3, 150)>]
[<TestCase("(equipment cindy-ee-plus10)", 900, 0, 232)>]
let extraEquipmentDamageIsSpeedScaledAndCappedForEveryTier equipment (speed:int) tier expected =
    let burst = if tier=0 then "" else $" (burst {tier})"
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 10000)) (element water) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter c cindy blue (speed {speed}) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
        (gauge 100) (ap 120) (growth 5) {equipment})
      (fighter e dummy red)
      (act c storm-crystal{burst}))
    """
    eq expected (10000-result.State.Units["e"].Hp)
    eq false (Map.containsKey "cindy-gear-speed-damage" result.State.Units["c"].Statuses)
