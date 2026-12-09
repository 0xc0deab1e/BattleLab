module BattleLab.Dsl.SnowTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [ read "units/snow.battle"; read "statuses/outerplane-freeze.battle" ]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("snow-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/snow.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase("fire", 60)>]
[<TestCase("water", 70)>]
let basicReducesOnlyFire element expected =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s snow blue (attack 100) (speed 100) (critical_rate 0%%) (gauge 100) (effectiveness 999))
      (fighter d dummy red (gauge 70) (element {element}))
      (act s frigid-hail-fire d))
    """
    eq (Rational.ofInt expected) result.State.Units["d"].Gauge

[<TestCase(1, "", 0, 45, 55)>]
[<TestCase(3, "(equipment snow-ee)", 20, 40, 50)>]
[<TestCase(5, "(equipment snow-ee-plus10)", 40, 35, 45)>]
let frostblowUsesEffectiveLevelAndEquipment level equipment selfPoints firePoints waterPoints =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (status priority-ward (immunity gauge_reduction))
    (unit immune-dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none))
      (passive (trigger ward entered_battle owner 1 (targets self (apply priority-ward)))))
    (scenario (seed 17) (max_turns 1)
      (fighter s snow blue (attack 100) (speed 100) (critical_rate 0%%) (growth 6) (gauge 100) (levels (frostblow {level})) (effectiveness 999) {equipment})
      (fighter f dummy red (gauge 70) (element fire))
      (fighter w dummy red (gauge 70) (element water))
      (fighter i immune-dummy red (gauge 70) (element fire))
      (act s frostblow))
    """
    eq (Rational.ofInt selfPoints) result.State.Units["s"].Gauge
    eq (Rational.ofInt firePoints) result.State.Units["f"].Gauge
    eq (Rational.ofInt waterPoints) result.State.Units["w"].Gauge
    eq (Rational.ofInt 70) result.State.Units["i"].Gauge
    eq 25 result.State.Units["s"].ActionPoints
    eq 3 result.State.Units["s"].Cooldowns["frostblow"]

[<TestCase(1, 2, 100, 1)>]
[<TestCase(2, 3, 150, 2)>]
[<TestCase(3, 5, 200, 2)>]
let iceChunkBurstConsumesExactAPAndKeepsLongerFreeze burst growth ap duration =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s snow blue (attack 100) (speed 100) (critical_rate 0%%) (growth {growth}) (gauge 100) (levels (ice-chunk 5)) (effectiveness 999) (ap {ap}))
      (fighter e dummy red)
      (act s ice-chunk (burst {burst}) e))
    """
    eq 0 result.State.Units["s"].ActionPoints
    eq 2 result.State.Units["s"].Cooldowns["ice-chunk"]
    eq (Some duration) result.State.Units["e"].Statuses["outerplane-freeze"].Head.RemainingTurns

[<TestCase(1,0,127)>]
[<TestCase(2,0,138)>]
[<TestCase(3,0,155)>]
[<TestCase(4,0,166)>]
[<TestCase(5,0,182)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor snow blue (gauge 100) (growth 3) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (frigid-hail-fire {level})))
      (fighter enemy coefficient-dummy red )
       (act actor frigid-hail-fire {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,159)>]
[<TestCase(2,0,159)>]
[<TestCase(3,0,170)>]
[<TestCase(4,0,181)>]
[<TestCase(5,0,192)>]
[<TestCase(1,1,159)>]
[<TestCase(5,1,192)>]
[<TestCase(1,2,159)>]
[<TestCase(5,2,192)>]
[<TestCase(1,3,261)>]
[<TestCase(5,3,315)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor snow blue (gauge 100) (growth 5) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (ice-chunk {level})))
      (fighter enemy coefficient-dummy red )
       (act actor ice-chunk {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,117)>]
[<TestCase(2,0,128)>]
[<TestCase(3,0,128)>]
[<TestCase(4,0,139)>]
[<TestCase(5,0,139)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor snow blue (gauge 100) (growth 3) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (frostblow {level})))
      (fighter enemy coefficient-dummy red )
       (act actor frostblow {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp
