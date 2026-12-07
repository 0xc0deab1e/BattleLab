module BattleLab.Dsl.NellaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "nella.battle", File.ReadAllText(Path.Combine(root, "units/nella.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]
let private run source = Dsl.loadMany (("nella-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns

[<TestCase(1,850,1000,200)>]
[<TestCase(1,851,851,350)>]
[<TestCase(5,600,850,200)>]
[<TestCase(5,900,900,450)>]
let basicHealUsesPreAttackHealthThreshold level hp expectedSelf expectedAlly =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter n nella blue (gauge 100) (max_hp 1000) (hp {hp})
        (levels (fiends-courtesy {level})))
      (fighter a helper blue (hp 200))
      (fighter e helper red)
      (act n fiends-courtesy e))
    """
    eq expectedSelf result.State.Units["n"].Hp
    eq expectedAlly result.State.Units["a"].Hp

[<TestCase(1,70,200)>]
[<TestCase(2,80,200)>]
[<TestCase(5,90,300)>]
let swiftResponseHealsAndGrantsApWithoutOwnTurn level gauge heal =
    let result = run $"""
    (unit striker (stats (speed 200) (max_hp 1000))
      (skill hit (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter e striker red (gauge 100))
      (fighter n nella blue (max_hp 1000) (levels (oath-of-darkness {level})))
      (fighter a helper blue (hp 400))
      (act e hit n))
    """
    eq (Rational.ofInt gauge) result.State.Units["n"].Gauge
    eq (400 + heal) result.State.Units["a"].Hp
    eq 25 result.State.Units["a"].ActionPoints
    eq 0 result.State.Units["n"].ActionPoints
    eq 0L result.State.Units["n"].TurnsConsumed

[<TestCase(3,1,80,0,false)>]
[<TestCase(3,2,120,50,false)>]
[<TestCase(5,3,160,50,true)>]
let burstCostsAndUnlock growth burst cost ap immunity =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter n nella blue (growth {growth}) (gauge 100) (max_hp 1000) (ap {cost}))
      (fighter a helper blue)
      (fighter e helper red)
      (act n fiends-courtesy (burst {burst}) e))
    """
    let a = result.State.Units["a"]
    eq ap a.ActionPoints
    eq 0 result.State.Units["n"].ActionPoints
    eq immunity (has "outerplane-debuff-immunity" a)
    if immunity then eq (Some 2) (duration "outerplane-debuff-immunity" a)

[<TestCase(1,20,200,2)>]
[<TestCase(5,30,300,3)>]
let coronationGrantsLivingAlliesGaugeAndImmunity level gauge heal turns =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter n nella blue (gauge 100) (max_hp 1000) (levels (coronation {level})))
      (fighter a helper blue (hp 400))
      (fighter e helper red)
      (act n coronation))
    """
    eq (400 + heal) result.State.Units["a"].Hp
    eq (Rational.ofInt gauge) result.State.Units["a"].Gauge
    eq (Some turns) (duration "outerplane-debuff-immunity" result.State.Units["a"])

[<Test>]
let coronationRevivesBeforeHealingAndImmunity () =
    let result = run """
    (unit executioner (stats (speed 200) (max_hp 1000))
      (skill kill (input_targets enemies 1) (effect kill (targets chosen (defeat test)))))
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter e executioner red (gauge 100))
      (fighter n nella blue (max_hp 1000) (gauge 99) (levels (coronation 5)))
      (fighter a helper blue)
      (act e kill a) (act n coronation))
    """
    let a = result.State.Units["a"]
    eq false a.IsDead
    eq 301 a.Hp
    eq (Some 3) (duration "outerplane-debuff-immunity" a)
    eq true (result.Events |> List.exists (function Revived "a" -> true | _ -> false))

[<TestCase("nella-ee")>]
[<TestCase("nella-ee-plus10")>]
[<TestCase("nella-ee nella-ee-plus10")>]
let equipmentEntryApDoesNotStack equipment =
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter n nella blue (growth 6) (gauge 100) (equipment {equipment}))
      (fighter e helper red)
      (act n fiends-courtesy e))
    """
    eq 85 result.State.Units["n"].ActionPoints

[<TestCase(1,140)>]
[<TestCase(2,150)>]
[<TestCase(3,150)>]
[<TestCase(4,160)>]
[<TestCase(5,160)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a nella blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (fiends-courtesy {level})))
      (fighter d coefficient-dummy red) (act a fiends-courtesy d))"""
    eq (10000-damage) result.State.Units["d"].Hp

[<TestCase(1,189)>]
[<TestCase(2,199)>]
[<TestCase(3,199)>]
[<TestCase(4,209)>]
[<TestCase(5,209)>]
let enhancedAttackUsesItsOwnPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a nella blue (gauge 100) (growth 5) (ap 160) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (fiends-courtesy {level})))
      (fighter d coefficient-dummy red) (act a fiends-courtesy (burst 3) d))"""
    eq (10000-damage) result.State.Units["d"].Hp
