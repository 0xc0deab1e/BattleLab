module BattleLab.Dsl.LishaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in ["units/lisha.battle"; "statuses/outerplane-attack-up.battle"
                   "statuses/outerplane-critical-up.battle"; "statuses/lisha-critical-up-one-turn.battle"
                   "statuses/lisha-growth-critical.battle"] do
        yield file, File.ReadAllText(Path.Combine(root, file)) ]

let private run source = BattleLab.Dsl.ChainPackFixtures.load (("lisha-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private hits events =
    events |> List.choose (function UnquantifiedAttackHit(_, target, _) | PolicyAttackContact(_, target, _, _, _) -> Some target | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> Some row.Context.TargetId | _ -> None)
let private duration key (unit: BattleUnit) = unit.Statuses[key].Head.RemainingTurns


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/lisha.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 3)>]
[<TestCase(3, 2)>]
[<TestCase(5, 1)>]
let normalLightningContactsExactlyTwoSelectedTargets level cooldown =
    let result = run $"""
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l lisha blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (lightning-bolt {level})))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act l lightning-bolt a c))
    """
    eq ["a"; "c"] (hits result.Events)
    eq cooldown result.State.Units["l"].Cooldowns["lightning-bolt"]

[<Test>]
let ultimateBuffEnablesInputFreeAreaOnNextTurn () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/lisha-attack-up-cycle.battle")) |> run
    eq ["a"; "b"; "c"; "a"; "b"; "c"] (hits result.Events)
    eq (Some 1) (duration "outerplane-attack-up" result.State.Units["l"])
    eq 25 result.State.Units["l"].ActionPoints
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State result.State.Units["l"] CriticalRateStat)

[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let lightningBurstPaysExactCostAndThirdTierUsesAllTargets burst growth ap =
    let args = if burst = 3 then "" else "a c"
    let expected = if burst = 3 then ["a"; "b"; "c"] else ["a"; "c"]
    let result = run $"""
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l lisha blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (growth {growth}) (ap {ap}))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act l lightning-bolt (burst {burst}) {args}))
    """
    eq expected (hits result.Events)
    eq 0 result.State.Units["l"].ActionPoints

[<Test>]
let masteredBasicGrantsOneTurnOfCriticalButNotAssistAttackBuff () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l lisha blue (attack 100) (critical_rate 0%) (damage_increase 0%) (gauge 100) (growth 2) (levels (meow-meow-zap 5)))
      (fighter e foe red) (act l meow-meow-zap e))
    """
    eq ["e"] (hits result.Events)
    eq (Some 1) (duration "lisha-critical-up-one-turn" result.State.Units["l"])
    eq false (Map.containsKey "outerplane-attack-up" result.State.Units["l"].Statuses)

[<Test>]
let requestedAssistGrantsTheSameOneTurnAttackBuff () =
    let result = run """
    (unit helper (stats (speed 150) (max_hp 1000))
      (skill call (input_targets enemies 1)
        (effect hit (targets chosen (attack_contact)))
        (effect partner (targets other_allies (assist)))))
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter h helper blue (gauge 100)) (fighter l lisha blue (attack 100) (critical_rate 0%) (damage_increase 0%) (growth 2))
      (fighter e foe red) (act h call e))
    """
    eq ["e"; "e"] (hits result.Events)
    eq (Some 1) (duration "outerplane-attack-up" result.State.Units["l"])

[<Test>]
let manualFourStarAndAssembledSixStarDoNotDoubleCountCritical () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter m lisha blue (growth 4))
      (fighter i lisha blue (growth 6) (stat_source assembled)
        (speed 119) (max_hp 6857) (attack 2460) (defense 1186) (critical_rate 21%)
        (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%)
        (critical_damage_reduction 0%) (final_damage_increase 0%) (final_damage_reduction 0%)
        (effectiveness 140) (resilience 130))
      (fighter e foe red (gauge 100)) (act e wait))
    """
    eq (Rational.ofDecimal 0.18m) (EffectiveStats.value result.State result.State.Units["m"] CriticalRateStat)
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State result.State.Units["i"] CriticalRateStat)
    eq 25 result.State.Units["i"].ActionPoints

[<TestCase(1,0,124)>]
[<TestCase(2,0,134)>]
[<TestCase(3,0,134)>]
[<TestCase(4,0,144)>]
[<TestCase(5,0,154)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lisha blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (meow-meow-zap {level})))
      (fighter enemy coefficient-dummy red )
       (act actor meow-meow-zap {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,128)>]
[<TestCase(2,0,138)>]
[<TestCase(3,0,138)>]
[<TestCase(4,0,148)>]
[<TestCase(5,0,163)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor lisha blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (meowteor-shower {level})))
      (fighter enemy coefficient-dummy red )
       (act actor meowteor-shower {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1, 116)>]
[<TestCase(3, 131)>]
[<TestCase(5, 146)>]
let thirdBurstHasItsOwnCompleteClip level damage =
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element fire) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor lisha blue (growth 5) (gauge 100) (ap 160) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (lightning-bolt {level})))
      (fighter enemy dummy red)
      (act actor lightning-bolt (burst 3)))"""
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(3,160,30)>]
let auditBurstPenetrationAttachesOnlyToEnhancedDamage tier cost (percent:int) =
    let target = if tier=2 then " e" else ""
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element light) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter actor lisha blue (growth 5) (gauge 100) (attack 100) (max_hp 1000)
        (ap {cost}) (critical_rate 0%%) (damage_increase 0%%))
      (fighter e foe red)
      (act actor lightning-bolt (burst {tier}){target}))
    """
    let found =
        result.Events
        |> List.choose (function
            | DamageResolved row when row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "lightning-bolt") ->
                Some row.Context.Profile.Policy.PenetrationBonus
            | _ -> None)
    eq false (List.isEmpty found)
    for value in found do
        eq (bigint percent * value.Denominator) (100I * value.Numerator)

[<TestCase("", 1, 0)>]
[<TestCase("(equipment lisha-ee)", 1, 0)>]
[<TestCase("(equipment lisha-ee-plus10)", 1, 300)>]
[<TestCase("(equipment lisha-ee-plus10)", 2, 0)>]
[<TestCase("(equipment (lisha-ee (enhancement 10)))", 1, 300)>]
[<TestCase("(equipment (lisha-ee (enhancement 10)) lisha-ee-plus10)", 1, 300)>]
[<TestCase("(equipment (lisha-ee (enhancement 10)))", 2, 0)>]
let brushPlusTenPiercesOnlyWhenMeteorHasExactlyOneLivingTarget gear enemies (pierce: int) =
    let extra = if enemies = 2 then "(fighter y foe red (weakness_gauge 10))" else ""
    let result = run $"""
      (unit foe (element fire) (stats (speed 1) (max_hp 10000) (defense 900)) (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter l lisha blue (growth 2) (element fire) (attack 100) (critical_rate 0%%)
          (damage_increase 0%%) (gauge 100) {gear})
        (fighter x foe red (weakness_gauge 10)) {extra}
        (act l meowteor-shower))"""
    let hit =
        { AttackStat = 100I; SkillFactor = 1280I; HitFactor = 1000I; Defense = 900I
          PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1000I
          ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    let expected = QuantifiedDamage.calculateClip hit [({hit with HitFactor=100I},4);({hit with HitFactor=150I},4)]
    for id in (if enemies = 2 then ["x";"y"] else ["x"]) do
        eq (10000 - int expected.RequestedDamage) result.State.Units[id].Hp
        eq 8 result.State.Units[id].WeaknessGauge.Value.Current
    eq [true] (result.Events |> List.choose (function SkillUsed trace when trace.Action.Choice.SkillId="meowteor-shower" -> Some trace.IsArea | _ -> None))
