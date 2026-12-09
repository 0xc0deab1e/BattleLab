module BattleLab.Dsl.CoreFusionEternalTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in [ "units/core-fusion-eternal.battle"; "statuses/outerplane-defense-down.battle"
                    "statuses/outerplane-speed-down.battle"; "statuses/outerplane-heal-block.battle"
                    "statuses/outerplane-attack-down.battle"; "statuses/outerplane-attack-up.battle"
                    "statuses/outerplane-speed-up.battle"; "statuses/fusion-eternal-burst-shield.battle" ] do
          yield file, File.ReadAllText(Path.Combine(root, file)) ]

let private dummy = """
(status fixture-buff-one (category buff) (duration permanent))
(status fixture-buff-two (category buff) (duration permanent))
(unit dummy
 (stats (speed 50) (max_hp 1000))
 (skill wait (input_targets none))
 (passive (trigger buffs entered_battle owner 1 (each self (apply fixture-buff-one) (apply fixture-buff-two)))))
"""
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("fixture.battle", dummy + source) :: pack) |> ok |> Scenario.run |> ok
let private statuses (result: ScenarioResult) target = result.State.Units[target].Statuses
let private duration result target id = (statuses result target |> Map.find id).Head.RemainingTurns
let private contacts (result: ScenarioResult) =
    result.Events |> List.choose (function UnquantifiedAttackHit (_, id, _) -> Some id | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> Some row.Context.TargetId | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/core-fusion-eternal.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(3, 4, 2)>]
[<TestCase(4, 3, 2)>]
[<TestCase(5, 3, 3)>]
let deathSentenceUsesSeparateAttackAndDebuffScopes (level: int) cooldown remaining =
    let source = String.concat "\n" [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e core-fusion-eternal blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth 6) (gauge 100) (effectiveness 500) (levels (death-sentence {level})))"
        " (fighter a dummy red (attack 100) (gauge 30))"
        " (fighter b dummy red (attack 200) (gauge 90))"
        " (fighter c dummy red (attack 300) (gauge 80))"
        " (act e death-sentence a b))" ]
    let result = run source
    eq ["a"; "b"] (contacts result)
    for enemy in ["a"; "b"; "c"] do
        eq (Some remaining) (duration result enemy "outerplane-defense-down")
        eq (Some remaining) (duration result enemy "outerplane-speed-down")
        eq (Some remaining) (duration result enemy "outerplane-heal-block")
    eq (Rational.ofInt 90) result.State.Units["b"].Gauge
    eq (Rational.ofInt 60) result.State.Units["c"].Gauge
    eq 25 result.State.Units["e"].ActionPoints
    eq cooldown result.State.Units["e"].Cooldowns["death-sentence"]
    eq (Some 2) (duration result "e" "outerplane-attack-up")
    eq None result.State.ExtraTurn

[<Test>]
let fusionPassiveLevelTwoAllowsImmediateSecondSelection () =
    let scenario = String.concat "\n" [
        "(scenario (seed 17) (max_turns 2)"
        " (fighter e core-fusion-eternal blue (attack 100) (critical_rate 0%) (damage_increase 0%) (growth 5) (gauge 100) (effectiveness 500)"
        "   (levels (death-sentence 5) (peaceful-death 5) (eternal-fusion-passive 2)))"
        " (fighter a dummy red (gauge 99))"
        " (fighter b dummy red)"
        " (act e death-sentence a b)"
        " (act e peaceful-death a b))" ]
    let result = run scenario
    eq ["a"; "b"; "a"; "b"] (contacts result)
    eq 2 result.State.Units["e"].Cooldowns["death-sentence"]
    eq (Some 1) (duration result "e" "outerplane-attack-up")

[<TestCase(1, 70, 0)>]
[<TestCase(2, 105, 0)>]
[<TestCase(3, 140, 2)>]
let guidingLanternBurstTargetsOneAndDoesNotFakeTheft (burst: int) (ap: int) expectedBuffs =
    let source = String.concat "\n" [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e core-fusion-eternal blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth 5) (gauge 100) (ap {ap}) (effectiveness 500) (levels (guiding-lantern 5)))"
        " (fighter a dummy red (element earth))"
        " (fighter b dummy red)"
        $" (act e guiding-lantern (burst {burst}) a))" ]
    let result = run source
    let buffs target =
        statuses result target |> Map.toList |> List.filter (fun (id, _) -> id.StartsWith("fixture-buff-")) |> List.length
    eq ["a"] (contacts result)
    eq expectedBuffs (buffs "a")
    eq 2 (buffs "b")
    eq (Some 2) (duration result "a" "outerplane-attack-down")
    eq 0 result.State.Units["e"].ActionPoints

[<TestCase("", false)>]
[<TestCase("(equipment core-fusion-eternal-ee-plus10)", true)>]
let equipmentPlusTenProtectsActualDeathSentenceContacts (equipment: string) protectedContact =
    let source = String.concat "\n" [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e core-fusion-eternal blue (gauge 100) (effectiveness 500) (speed 138) (max_hp 1000) (attack 1800) (defense 1200) (resilience 130) (critical_rate 15%%) (critical_damage 180%%) (penetration 0%%) (damage_increase 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%) (stat_source assembled) {equipment})"
        " (fighter a dummy red)"
        " (act e death-sentence a))" ]
    let result = run source
    let policies =
        result.Events
        |> List.choose (function
            | DamageResolved row when row.Context.TargetId = "a" && row.Context.Profile.Kind = AttackDamageKind ->
                Some (row.Context.Profile.Policy.SuppressedResponses = set [SuppressCounter; SuppressRevenge; SuppressSwiftResponse])
            | _ -> None)
        |> List.distinct
    eq [protectedContact] policies
    eq (Rational.ofInt 500) (EffectiveStats.value result.State result.State.Units["e"] EffectivenessStat)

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
      (fighter actor core-fusion-eternal blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (peaceful-death {level})))
      (fighter enemy coefficient-dummy red )
       (act actor peaceful-death {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,120)>]
[<TestCase(2,0,130)>]
[<TestCase(3,0,130)>]
[<TestCase(4,0,130)>]
[<TestCase(5,0,150)>]
[<TestCase(1,1,360)>]
[<TestCase(5,1,420)>]
[<TestCase(1,2,414)>]
[<TestCase(5,2,483)>]
[<TestCase(1,3,558)>]
[<TestCase(5,3,627)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-eternal blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (guiding-lantern {level})))
      (fighter enemy coefficient-dummy red )
       (act actor guiding-lantern {burst}{target}))"""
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
      (fighter actor core-fusion-eternal blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (death-sentence {level})))
      (fighter enemy coefficient-dummy red )
       (act actor death-sentence {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,5,0,0,0)>]
[<TestCase(1,5,70,250,1)>]
[<TestCase(3,5,105,250,2)>]
[<TestCase(5,5,140,250,3)>]
let auditShieldUsesPinnedStatAndTargets level growth cost amount tier =
    let burst = if tier=0 then "" else $"(burst {tier})"
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000) (attack 500)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter s core-fusion-eternal blue (gauge 100) (growth {growth}) (ap {cost})
        (max_hp 1000) (attack 100) (critical_rate 0%%) (levels (guiding-lantern {level})))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act s guiding-lantern {burst} e))
    """
    for id in ["s";"a";"e"] do
        let barrier = result.State.Units[id].Statuses |> Map.tryFind "fusion-eternal-burst-shield"
        eq (amount > 0 && List.contains id ["s"]) (Option.isSome barrier)
        barrier |> Option.iter (fun xs ->
            eq (Rational.ofInt amount) xs.Head.Value
            eq (Some 1) xs.Head.RemainingTurns)
