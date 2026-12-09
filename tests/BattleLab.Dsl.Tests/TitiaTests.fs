module BattleLab.Dsl.TitiaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "titia.battle", File.ReadAllText(Path.Combine(root, "units/titia.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("titia-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns
let private cd skill (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind skill |> Option.defaultValue 0

[<Test>]
let basicIgnoresResistanceButNotImmunity () =
    let result = run """
    (unit helper (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (unit ward (stats (speed 1) (max_hp 1000)) (innate_immunity outerplane-defense-down)
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter t titia blue (attack 10) (gauge 100) (levels (perfect-rebuttal 5)))
      (fighter a helper red (resilience 99999))
      (fighter b ward red)
      (act t perfect-rebuttal a) (act t perfect-rebuttal b))
    """
    eq (Some 2) (duration "outerplane-defense-down" result.State.Units["a"])
    eq false (has "outerplane-defense-down" result.State.Units["b"])


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/titia.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1,"earth",2,20,3)>]
[<TestCase(2,"earth",2,20,3)>]
[<TestCase(3,"earth",2,20,2)>]
[<TestCase(4,"earth",2,20,2)>]
[<TestCase(5,"earth",3,20,2)>]
[<TestCase(5,"water",3,0,2)>]
let s2ElementAndDuration level element turns gauge cooldown =
    let result = run $"""
    (unit helper (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t titia blue (attack 10) (gauge 100) (levels (incisive-reasoning {level})))
      (fighter a helper blue) (fighter e helper red (element {element}))
      (act t incisive-reasoning e))
    """
    eq (Some turns) (duration "outerplane-penetration-up" result.State.Units["a"])
    eq (Rational.ofInt gauge) result.State.Units["t"].Gauge
    eq cooldown (cd "incisive-reasoning" result.State.Units["t"])

[<TestCase(3,1,70,20)>]
[<TestCase(3,2,105,30)>]
[<TestCase(5,3,140,30)>]
let burstUnlockAndReset growth burst cost gauge =
    let result = run $"""
    (unit helper (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter t titia blue (attack 10) (growth {growth}) (gauge 100) (ap {cost}))
      (fighter e helper red (element earth))
      (act t closing-argument e)
      (act t incisive-reasoning (burst {burst}) e))
    """
    eq 0 result.State.Units["t"].ActionPoints
    eq (Rational.ofInt gauge) result.State.Units["t"].Gauge
    eq (if burst = 3 then 0 else 3) (cd "closing-argument" result.State.Units["t"])

[<TestCase(1,"fire",3,5)>]
[<TestCase(5,"fire",3,15)>]
[<TestCase(5,"water",4,15)>]
let s3FireTeamConditionAndReduction level element expectedCd reduction =
    let result = run $"""
    (unit helper (stats (speed 1) (max_hp 1000))
      (skill wait (input_targets none) (cooldown 4))
      (passive (trigger entry entered_battle owner 1 (targets self (set_cooldown wait 4)))))
    (scenario (seed 17) (max_turns 1)
      (fighter t titia blue (attack 10) (gauge 100) (levels (closing-argument {level})))
      (fighter a helper blue (element fire)) (fighter b helper blue (element fire))
      (fighter c helper blue (element {element})) (fighter e helper red (resilience 99999))
      (act t closing-argument e))
    """
    eq expectedCd (cd "wait" result.State.Units["a"])
    eq (Rational.ofDecimal (-decimal reduction / 100m))
        (EffectiveStats.value result.State result.State.Units["e"] DamageReductionStat)

[<TestCase(3,0,0)>]
[<TestCase(4,3,0)>]
[<TestCase(6,6,25)>]
let growthCriticalAndAp growth bonus ap =
    let criticalRate = "10%"
    let result = run $"""
    (unit helper (stats (speed 1) (max_hp 1000) (critical_rate {criticalRate})) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t titia blue (attack 10) (gauge 100) (growth {growth}))
      (fighter a helper blue) (fighter e helper red)
      (act t perfect-rebuttal e))
    """
    eq (Rational.ofDecimal (decimal (15+bonus)/100m)) (EffectiveStats.value result.State result.State.Units["t"] CriticalRateStat)
    eq (Rational.ofDecimal (decimal (10+bonus)/100m)) (EffectiveStats.value result.State result.State.Units["a"] CriticalRateStat)
    eq ap result.State.Units["t"].ActionPoints

[<TestCase(1,1)>]
[<TestCase(5,4)>]
let equipmentDamageStacksCapAtFourAndOnlyFire actions expectedStacks =
    let commands = List.replicate actions "(act t perfect-rebuttal e)" |> String.concat "\n"
    let result = run $"""
    (unit helper (stats (speed 1) (max_hp 1000) (damage_increase 0)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns {actions})
      (fighter t titia blue (attack 10) (gauge 100) (equipment titia-ee-plus10))
      (fighter a helper blue (element fire)) (fighter b helper blue (element water))
      (fighter e helper red)
      {commands})
    """
    eq expectedStacks result.State.Units["a"].Statuses["titia-ee-damage"].Head.Stacks
    eq (Rational.ofDecimal (decimal expectedStacks * 0.15m))
        (EffectiveStats.value result.State result.State.Units["a"] DamageIncreaseStat)
    eq false (has "titia-ee-damage" result.State.Units["b"])

[<TestCase(1,0,125)>]
[<TestCase(2,0,135)>]
[<TestCase(3,0,135)>]
[<TestCase(4,0,145)>]
[<TestCase(5,0,155)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor titia blue (stat_source assembled) (speed 100) (max_hp 8000) (defense 0) (effectiveness 0) (resilience 0) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%) (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (perfect-rebuttal {level})))
      (fighter enemy coefficient-dummy red )
      (act actor perfect-rebuttal {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,135)>]
[<TestCase(2,0,145)>]
[<TestCase(3,0,145)>]
[<TestCase(4,0,155)>]
[<TestCase(5,0,165)>]
[<TestCase(1,1,135)>]
[<TestCase(5,1,165)>]
[<TestCase(1,2,135)>]
[<TestCase(5,2,165)>]
[<TestCase(1,3,135)>]
[<TestCase(5,3,165)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor titia blue (stat_source assembled) (speed 100) (max_hp 8000) (defense 0) (effectiveness 0) (resilience 0) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%) (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (incisive-reasoning {level})))
      (fighter enemy coefficient-dummy red )
      (act actor incisive-reasoning {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,245)>]
[<TestCase(2,0,255)>]
[<TestCase(3,0,255)>]
[<TestCase(4,0,270)>]
[<TestCase(5,0,280)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor titia blue (stat_source assembled) (speed 100) (max_hp 8000) (defense 0) (effectiveness 0) (resilience 0) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%) (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (closing-argument {level})))
      (fighter enemy coefficient-dummy red )
      (act actor closing-argument {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1, 70)>]
[<TestCase(2, 70)>]
[<TestCase(3, 85)>]
[<TestCase(4, 85)>]
[<TestCase(5, 100)>]
let s1ReportsRankSpecificProcRate level rate =
    let result = run $"""
    (unit helper (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t titia blue (gauge 100) (levels (perfect-rebuttal {level})))
      (fighter e helper red)
      (act t perfect-rebuttal e))
    """
    let rates =
        result.Events |> List.choose (function
            | EffectApplicationChecked report when report.Kind = StatusEffect "outerplane-defense-down" -> Some report.ActivationRate
            | _ -> None)
    eq [Some (Rational.ofDecimal (decimal rate / 100m))] rates

[<TestCase("perfect-rebuttal", "", "earth", "", 125)>]
[<TestCase("perfect-rebuttal", "", "earth", "(equipment titia-ee)", 187)>]
[<TestCase("perfect-rebuttal", "", "earth", "(equipment titia-ee-plus10)", 187)>]
[<TestCase("perfect-rebuttal", "", "earth", "(equipment titia-ee titia-ee-plus10)", 187)>]
[<TestCase("perfect-rebuttal", "", "water", "(equipment titia-ee)", 125)>]
[<TestCase("incisive-reasoning", "(burst 3)", "earth", "(equipment titia-ee)", 202)>]
[<TestCase("incisive-reasoning", "(burst 3)", "water", "(equipment titia-ee-plus10)", 135)>]
[<TestCase("closing-argument", "", "earth", "(equipment titia-ee)", 367)>]
let exclusiveEarthIncreaseChangesActualSkillDamageOnlyOnce skill burst affinity gear damage =
    let result = runCoefficient $"""
    (unit helper (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t titia blue (attack 100) (element light) (critical_rate 0%%) (damage_increase 0%%)
        (growth 5) (ap 140) (gauge 100) {gear})
      (fighter e helper red (element {affinity}))
      (act t {skill} {burst} e))
    """
    eq (1000 - damage) result.State.Units["e"].Hp

[<TestCase(false, 0)>]
[<TestCase(true, 300)>]
let s3BossOnlyPierceUsesRateNotFlatDefensePoints boss pierce =
    let tags = if boss then "(combat_tags boss)" else ""
    let result = runCoefficient $"""
    (unit target (stats (speed 1) (max_hp 1000) (defense 1800)) {tags}
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter t titia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100))
      (fighter e target red)
      (act t closing-argument e))
    """
    let damage =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = 2450I; HitFactor = 1000I; Defense = 1800I
              PiercePowerRate = bigint (pierce: int); FlatPiercePower = 0I; DamageRate = 1000I
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq (1000 - int damage) result.State.Units["e"].Hp
