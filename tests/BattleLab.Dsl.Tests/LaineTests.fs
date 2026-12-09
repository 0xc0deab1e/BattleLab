module BattleLab.Dsl.LaineTests

open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/laine.battle" ::
    (["laine-poison"; "laine-gear-scaling"; "laine-growth-damage-2"; "laine-growth-damage-4"; "outerplane-attack-up"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("laine-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private units = """
(status existing-buff (category buff) (duration owner_turn_end 2) (duration_tick skip_holder_grant_turn))
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element earth)
 (skill wait (input_targets none))
 (skill charge (input_targets none) (effect gain (targets self (gauge 50%p))))
 (skill seed (input_targets none) (effect seed (targets allies (apply existing-buff)))))
"""
let private status id key r = Map.tryFind key r.State.Units[id].Statuses |> Option.defaultValue []
let private duration id key r = status id key r |> List.tryHead |> Option.bind _.RemainingTurns
let private poison id r = status id "laine-poison" r

[<TestCase(1, false, 1160, 10)>]
[<TestCase(2, false, 1160, 15)>]
[<TestCase(5, false, 1360, 20)>]
[<TestCase(5, true, 1632, 20)>]
let basicMasteryAndEquipmentHaveIndependentEffects (level: int) (gear: bool) (damage: int) (gauge: int) =
    let gear = if gear then "(equipment laine-ee)" else ""
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter l laine blue (growth 2) (gauge 100) (attack 1000) (speed 200) (critical_rate 0%%) (damage_increase 0%%)
   (levels (hail-mother-nature {level})) {gear})
 (fighter d dummy red) (act l hail-mother-nature d))""")
    eq (10000 - damage) r.State.Units["d"].Hp
    eq (Rational.ofInt gauge) r.State.Units["l"].Gauge

// Growth 5 adds 20 permille to each case; B2 and B3 add another 500.
[<TestCase(0, 0, 1734, 2, false)>]
[<TestCase(1, 60, 1734, 2, true)>]
[<TestCase(2, 90, 2584, 2, true)>]
[<TestCase(3, 120, 2584, 3, true)>]
let burstChangesRecipientsDamageAndDuration (tier: int) (ap: int) (damage: int) (turns: int) (team: bool) =
    let arg = if tier = 0 then "" else $"(burst {tier})"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter l laine blue (growth 5) (gauge 100) (ap {ap}) (attack 1000) (critical_rate 0%%) (damage_increase 0%%)
   (levels (destroy-civilization 5)))
 (fighter a dummy blue) (fighter d dummy red) (act l destroy-civilization {arg} d))""")
    eq (10000 - damage) r.State.Units["d"].Hp
    eq (Some turns) (duration "l" "outerplane-attack-up" r)
    eq (if team then Some turns else None) (duration "a" "outerplane-attack-up" r)
    eq 0 r.State.Units["l"].ActionPoints

[<TestCase(1, 1, 0, 40, 8275)>]
[<TestCase(5, 2, 1, 30, 7220)>]
let selectedTargetPoisonTicksAndMasteryAddsSeparateAreaApplication (level: int) (own: int) (other: int) (gauge: int) (hp: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter l laine blue (growth 2) (gauge 110) (attack 1000) (critical_rate 0%%) (damage_increase 0%%)
   (effectiveness 1000) (levels (blooming-poison {level})))
 (fighter d dummy red (gauge 100)) (fighter e dummy red)
 (act l blooming-poison d) (act d charge))""")
    eq own (poison "d" r).Length
    eq other (poison "e" r).Length
    eq (Rational.ofInt gauge) r.State.Units["d"].Gauge
    eq hp r.State.Units["d"].Hp

[<TestCase("d", true, 3)>]
[<TestCase("e", true, 2)>]
[<TestCase("d", false, 2)>]
let plusTenExtendsOnlyWhenAttackingPoisonedTarget (target: string) (gear: bool) (durationLeft: int) =
    let equip = if gear then "(equipment laine-ee laine-ee-plus10)" else ""
    let r = run (units + $"""
(scenario (seed 89) (max_turns 3)
 (fighter l laine blue (growth 2) (gauge 110) (attack 1000) (effectiveness 1000) {equip})
 (fighter a dummy blue (gauge 100)) (fighter d dummy red) (fighter e dummy red)
 (act l blooming-poison d) (act a seed) (act l destroy-civilization {target}))""")
    eq (Some durationLeft) (duration "a" "existing-buff" r)
    eq (Some (if gear && target = "d" then 2 else 1)) (duration "l" "outerplane-attack-up" r)

[<TestCase(4, "laine-growth-damage-2", 0)>]
[<TestCase(6, "laine-growth-damage-4", 25)>]
let growthDamageIsReplacedRatherThanAccumulating (growth: int) (id: string) (ap: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter l laine blue (growth {growth}) (gauge 100))
 (fighter d dummy red) (act l hail-mother-nature d))""")
    eq [id] (r.State.Units["l"].Statuses |> Map.keys |> List.ofSeq)
    eq ap r.State.Units["l"].ActionPoints

[<TestCase("", 116)>]
[<TestCase("(equipment laine-ee)", 139)>]
[<TestCase("(equipment laine-ee-plus10)", 139)>]
[<TestCase("(equipment laine-ee laine-ee-plus10)", 139)>]
let upgradedGearStillGrantsOneSpeedDamageBonus equipment (damage:int) =
    let result = run (units + $"""
    (scenario (seed 17) (max_turns 1)
      (fighter l laine blue (growth 2) (speed 200) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) {equipment})
      (fighter e dummy red) (act l hail-mother-nature e))
    """)
    eq damage (10000-result.State.Units["e"].Hp)
