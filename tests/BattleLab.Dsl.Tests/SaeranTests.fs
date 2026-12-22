module BattleLab.Dsl.SaeranTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "saeran.battle", File.ReadAllText(Path.Combine(root, "units/saeran.battle"))
      yield "saeran-ee.battle", File.ReadAllText(Path.Combine(root, "equipment/saeran-ee.battle"))
      yield "saeran-ee-plus10.battle", File.ReadAllText(Path.Combine(root, "equipment/saeran-ee-plus10.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("saeran-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns

[<TestCase(17,1,100)>]
[<TestCase(17,5,300)>]
let basicHealsLowestRatioUsingTargetMaxHp seed level healing =
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply bruise)))))
    (scenario (seed {seed}) (max_turns 1)
      (fighter s saeran blue (gauge 100) (max_hp 1000) (levels (power-of-light {level})))
      (fighter a helper blue (max_hp 2000) (hp 200))
      (fighter b helper blue (hp 300))
      (fighter e helper red)
      (act s power-of-light e))
    """
    eq (200 + healing) result.State.Units["a"].Hp
    eq 300 result.State.Units["b"].Hp
    eq (has "bruise" result.State.Units["a"]) (has "bruise" result.State.Units["b"])

[<TestCase(1,150,3)>]
[<TestCase(2,200,3)>]
[<TestCase(3,250,3)>]
[<TestCase(4,350,3)>]
[<TestCase(5,350,2)>]
let teamRecoveryElementScopeAndCooldown level healing cooldown =
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 2000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply bruise)))))
    (scenario (seed 17) (max_turns 1)
      (fighter s saeran blue (gauge 100) (max_hp 1000) (levels (gaze-upon-us {level})))
      (fighter a helper blue (element earth) (hp 200))
      (fighter b helper blue (element water) (hp 200))
      (fighter e helper red)
      (act s gaze-upon-us))
    """
    for id in ["a";"b"] do
        eq (200 + healing) result.State.Units[id].Hp
        eq 25 result.State.Units[id].ActionPoints
    eq 0 result.State.Units["s"].ActionPoints
    eq false (has "bruise" result.State.Units["a"])
    eq true (has "bruise" result.State.Units["b"])
    eq (Some 1) (duration "outerplane-sustained-recovery" result.State.Units["a"])
    eq false (has "outerplane-sustained-recovery" result.State.Units["b"])
    eq (Some cooldown) (Map.tryFind "gaze-upon-us" result.State.Units["s"].Cooldowns)

[<Test>]
let sustainedRecoveryUsesHolderMaxHpAtNextTurn () =
    let result = run """
    (unit helper (stats (speed 80) (max_hp 2000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter s saeran blue (gauge 100) (max_hp 1000))
      (fighter a helper blue (element earth) (hp 200) (gauge 99))
      (fighter e helper red)
      (act s gaze-upon-us) (act a wait))
    """
    eq 650 result.State.Units["a"].Hp
    eq false (has "outerplane-sustained-recovery" result.State.Units["a"])

[<TestCase(1,1100,1,50,4)>]
[<TestCase(2,1400,1,50,4)>]
[<TestCase(3,1700,1,50,4)>]
[<TestCase(4,1800,1,50,3)>]
[<TestCase(5,1800,2,100,3)>]
let ultimateSupportRespectsElementAndUpgrade level healing reduction gauge cooldown =
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 2000))
      (skill wait (input_targets none) (cooldown 5))
      (passive (trigger entry entered_battle owner 1
        (each self (set_cooldown wait 5) (apply bruise)))))
    (scenario (seed 17) (max_turns 1)
      (fighter s saeran blue (gauge 100) (max_hp 1000) (levels (arise {level})))
      (fighter a helper blue (element earth) (hp 200))
      (fighter b helper blue (element water) (hp 200))
      (fighter e helper red)
      (act s arise a))
    """
    let a = result.State.Units["a"]
    eq (200 + healing) a.Hp
    eq (Some (5-reduction)) (Map.tryFind "wait" a.Cooldowns)
    eq false (has "bruise" a)
    eq (Rational.ofInt gauge) a.Gauge
    eq (Some 2) (duration "outerplane-invincibility" a)
    eq (Some 2) (duration "outerplane-attack-up" a)
    eq true (has "bruise" result.State.Units["b"])
    eq (Some cooldown) (Map.tryFind "arise" result.State.Units["s"].Cooldowns)

[<TestCase(3,1,80,false,false,1,200,300)>]
[<TestCase(3,2,120,true,false,2,200,350)>]
// The 4★ team HP bonus applies to both the ally's starting HP and Saeran's max HP.
[<TestCase(5,3,160,true,true,1,210,315)>]
[<TestCase(5,3,160,true,true,5,210,525)>]
let burstsReplaceHealingAndOnlyGrantApToOtherAllies growth burst cost cleanseAll revival level initialHp healing =
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 2000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply bruise)))))
    (scenario (seed 17) (max_turns 1)
      (fighter s saeran blue (gauge 100) (max_hp 1000) (growth {growth}) (ap {cost}) (levels (gaze-upon-us {level})))
      (fighter a helper blue (element water) (hp 200))
      (fighter e helper red)
      (act s gaze-upon-us (burst {burst})))
    """
    eq (initialHp + healing) result.State.Units["a"].Hp
    eq 0 result.State.Units["s"].ActionPoints
    eq 50 result.State.Units["a"].ActionPoints
    eq (not cleanseAll) (has "bruise" result.State.Units["a"])
    eq revival (has "outerplane-revival" result.State.Units["a"])

[<TestCase("saeran-ee",10)>]
[<TestCase("saeran-ee saeran-ee-plus10",20)>]
[<TestCase("(saeran-ee (enhancement 10))",20)>]
[<TestCase("saeran-ee-plus10",20)>]
let equipmentGaugeDoesNotStack equipment points =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s saeran blue (gauge 100) (equipment {equipment}))
      (fighter a helper blue)
      (fighter e helper red)
      (act s gaze-upon-us))
    """
    for id in ["s";"a"] do eq (Rational.ofInt points) result.State.Units[id].Gauge

[<TestCase(3,1000,0)>]
[<TestCase(4,1050,0)>]
[<TestCase(6,1100,25)>]
let growthHpIsCumulative growth hp ap =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s saeran blue (gauge 100) (max_hp 1000) (growth {growth}))
      (fighter a helper blue)
      (fighter e helper red)
      (act s gaze-upon-us))
    """
    eq hp result.State.Units["s"].MaxHp
    eq hp result.State.Units["a"].MaxHp
    eq 1000 result.State.Units["e"].MaxHp
    eq ap result.State.Units["s"].ActionPoints

[<TestCase(1,140)>]
[<TestCase(2,140)>]
[<TestCase(3,145)>]
[<TestCase(4,155)>]
[<TestCase(5,155)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a saeran blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (power-of-light {level})))
      (fighter d coefficient-dummy red) (act a power-of-light d))"""
    eq (10000-damage) result.State.Units["d"].Hp

let private relicDamage gear element mitigation =
    let result = run $"""
    (unit attacker (stats (speed 100) (max_hp 1000) (attack 1000))
      (skill strike (input_targets enemies 1)
        (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse))))
        (effect fixed (targets chosen (damage 50)))
        (effect dot (targets chosen (dot_damage 100 1000 0)))))
    (scenario (seed 17) (max_turns 1)
      (fighter e attacker red (element {element}) (gauge 100))
      (fighter s saeran blue (element neutral) (defense 0) (max_hp 5000) {mitigation} {gear})
      (act e strike s))"""
    5000 - result.State.Units["s"].Hp

[<TestCase(0, 800)>]
[<TestCase(1, 793)>]
[<TestCase(2, 786)>]
[<TestCase(3, 779)>]
[<TestCase(4, 772)>]
[<TestCase(5, 765)>]
[<TestCase(6, 758)>]
[<TestCase(7, 751)>]
[<TestCase(8, 744)>]
[<TestCase(9, 737)>]
[<TestCase(10, 730)>]
let cloudRelicEveryEnhancement (rank: int) (expected: int) =
    let gear = $"(equipment (saeran-ee (enhancement {rank})))"
    eq (expected + 150) (relicDamage gear "water" "(damage_reduction 0%)")

[<TestCase("", "water", 1000)>]
[<TestCase("(equipment saeran-ee)", "water", 800)>]
[<TestCase("(equipment saeran-ee saeran-ee-plus10)", "water", 730)>]
[<TestCase("(equipment saeran-ee-plus10)", "water", 730)>]
[<TestCase("(equipment saeran-ee saeran-ee-plus10)", "fire", 1000)>]
let cloudRelicRecipientControls gear element expected =
    eq (expected + 150) (relicDamage gear element "(damage_reduction 0%)")

[<Test>]
let cloudRelicAddsToGeneralReductionBeforeFinalReduction () =
    // Attack: 1000 × (1 - 0.10 - 0.27) × (1 - 0.20) = 504.
    // Fixed: 50. DoT: 100 × (1 - 0.10) = 90.
    eq 644 (relicDamage "(equipment (saeran-ee (enhancement 10)))" "water"
                "(damage_reduction 10%) (final_damage_reduction 20%)")
