module BattleLab.Dsl.KappaTests

open System.IO
open NUnit.Framework
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in [ "units/kappa.battle"; "statuses/outerplane-defense-up.battle"
                    "statuses/kappa-barrier.battle"; "statuses/kappa-burst-penetration.battle"; "statuses/kappa-growth-reduction.battle" ] do
          yield file, File.ReadAllText(Path.Combine(root, file)) ]

let private fixtures =
    [ "(status fixture-buff (category buff))"
      "(status fixture-debuff (category debuff))"
      "(unit water-dummy (element water) (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"
      "(unit fire-dummy (element fire) (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"
      "(unit ward-dummy (element water) (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none))"
      " (passive (trigger start entered_battle owner 1 (each self (apply fixture-buff) (apply fixture-debuff)))))" ]
    |> String.concat "\n"

let private run (caster: string) (target: string) (action: string) =
    let scenario =
        [ fixtures
          "(scenario (seed 17) (max_turns 1)"
          $" (fighter k kappa blue (gauge 100) (defense 100) (critical_rate 0%%) (damage_increase 0%%) {caster})"
          $" (fighter w {target} red)"
          " (fighter f fire-dummy red)"
          $" (act k {action}))" ]
        |> String.concat "\n"
    BattleLab.Dsl.ChainPackFixtures.load (("kappa-fixture.battle", scenario) :: pack) |> ok |> Scenario.run |> ok

let private fixedDamageOn id (result: ScenarioResult) =
    result.Events |> List.sumBy (function
        | DamageResolved row when row.Context.TargetId = id && row.Context.Profile.Kind = AdditionalDamage -> row.HpLost
        | _ -> 0)

let private used (result: ScenarioResult) =
    result.Events |> List.choose (function SkillUsed t -> Some t.Action.Choice.SkillId | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/kappa.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, "outerplane-defense-up", 1)>]
[<TestCase(2, "outerplane-defense-up", 1)>]
[<TestCase(3, "outerplane-defense-up", 2)>]
let desertWrathWaterRoutesExileAfterBuff (level: int) buff turns =
    let result = run $"(levels (exile {level}) (desert-wrath 5))" "water-dummy" "desert-wrath w"
    eq [ "desert-wrath"; "exile" ] (used result)
    eq 150 (fixedDamageOn "w" result)
    eq 0 (fixedDamageOn "f" result)
    eq (Some turns) result.State.Units["k"].Statuses[buff].Head.RemainingTurns
    eq 3 result.State.Units["k"].Cooldowns["desert-wrath"]

[<Test>]
let nonWaterContactDoesNotPretendItKilled () =
    let result = run "" "water-dummy" "desert-wrath f"
    eq [ "desert-wrath" ] (used result)
    eq 0 (fixedDamageOn "w" result)

[<TestCase(1, 80, false)>]
[<TestCase(2, 120, true)>]
[<TestCase(3, 160, true)>]
let onlySecondAndThirdBasicBurstsQueueOneExile (tier: int) (cost: int) exile =
    let result = run $"(growth 5) (ap {cost})" "water-dummy" $"merciless-assault (burst {tier}) f"
    eq (if exile then [ "merciless-assault"; "exile" ] else [ "merciless-assault" ]) (used result)
    eq (if exile then 150 else 0) (fixedDamageOn "w" result)
    eq 0 result.State.Units["k"].ActionPoints

[<TestCase(1, 0, 0, 1, 70)>]
[<TestCase(1, 1, 80, 1, 70)>]
[<TestCase(1, 2, 120, 1, 70)>]
[<TestCase(1, 3, 160, 1, 70)>]
[<TestCase(2, 0, 0, 1, 70)>]
[<TestCase(2, 1, 80, 1, 70)>]
[<TestCase(2, 2, 120, 1, 70)>]
[<TestCase(2, 3, 160, 1, 70)>]
[<TestCase(3, 0, 0, 1, 70)>]
[<TestCase(3, 1, 80, 1, 70)>]
[<TestCase(3, 2, 120, 1, 70)>]
[<TestCase(3, 3, 160, 1, 70)>]
[<TestCase(4, 0, 0, 2, 70)>]
[<TestCase(4, 1, 80, 2, 70)>]
[<TestCase(4, 2, 120, 2, 70)>]
[<TestCase(4, 3, 160, 2, 70)>]
[<TestCase(5, 0, 0, 2, 100)>]
[<TestCase(5, 1, 80, 2, 100)>]
[<TestCase(5, 2, 120, 2, 100)>]
[<TestCase(5, 3, 160, 2, 100)>]
let kappaUsesCasterDefenseForRankAndBurst level burst cost turns amount =
    let choice = if burst = 0 then "" else $"(burst {burst})"
    let result = runCoefficient $"""
    (unit helper (stats (speed 1) (max_hp 2500) (defense 900)) (element light) (skill wait (input_targets none)))
    (scenario (seed 88) (max_turns 1)
      (fighter k kappa blue (gauge 100) (growth 5) (ap {cost}) (defense 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (merciless-assault {level})))
      (fighter a helper blue) (fighter f helper red)
      (act k merciless-assault {choice} f))
    """
    let check id =
        let shield = result.State.Units[id].Statuses["kappa-barrier"].Head
        eq (Rational.ofInt amount) shield.Value
        eq (Some turns) shield.RemainingTurns
    check "k"
    if burst > 0 then check "a"
    else eq false (Map.containsKey "kappa-barrier" result.State.Units["a"].Statuses)
    eq false (Map.containsKey "kappa-burst-penetration" result.State.Units["k"].Statuses)
    if burst = 3 then
        let expected =
            QuantifiedDamage.calculate
                { AttackStat = 110I; SkillFactor = bigint ([1350;1450;1550;1550;1650][level-1]); HitFactor = 1000I
                  Defense = 900I; PiercePowerRate = 300I; FlatPiercePower = 0I; DamageRate = 1000I
                  ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
        let actual =
            result.Events |> List.sumBy (function
                | DamageResolved row when row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "merciless-assault") ->
                    bigint row.HpLost
                | _ -> 0I)
        eq expected actual

[<TestCase(false, 180)>]
[<TestCase(true, 150)>]
let equipmentDefenseDoesNotDoubleCountAssembly assembled waterHp =
    let statSource = if assembled then "(stat_source assembled) (speed 111) (max_hp 9406) (attack 2033) (effectiveness 80) (resilience 209) (critical_damage 180%) (penetration 0%) (damage_reduction 0%) (critical_damage_reduction 0%)" else ""
    let result = run $"(equipment kappa-ee-plus10) {statSource}" "water-dummy" "desert-wrath w"
    eq waterHp (fixedDamageOn "w" result)

[<Test>]
let levelThreePurgesBothDispelClasses () =
    let result = run "(levels (desert-wrath 3))" "ward-dummy" "desert-wrath w"
    eq false (result.State.Units["w"].Statuses.ContainsKey "fixture-buff")
    eq false (result.State.Units["w"].Statuses.ContainsKey "fixture-debuff")

[<TestCase(1,0,110)>]
[<TestCase(2,0,121)>]
[<TestCase(3,0,132)>]
[<TestCase(4,0,132)>]
[<TestCase(5,0,143)>]
[<TestCase(1,1,110)>]
[<TestCase(5,1,143)>]
[<TestCase(1,2,110)>]
[<TestCase(5,2,143)>]
[<TestCase(1,3,148)>]
[<TestCase(5,3,181)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor kappa blue (gauge 100) (growth 5) (ap 300) (attack 100) (defense 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (merciless-assault {level})))
      (fighter enemy coefficient-dummy red )
       (act actor merciless-assault {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "merciless-assault")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,151)>]
[<TestCase(2,0,168)>]
[<TestCase(3,0,168)>]
[<TestCase(4,0,184)>]
[<TestCase(5,0,184)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor kappa blue (gauge 100) (growth 3) (ap 300) (attack 100) (defense 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (exile {level})))
      (fighter enemy coefficient-dummy red )
      (fighter other coefficient-dummy red) (act actor merciless-assault (burst 2) other))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "exile")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,351)>]
[<TestCase(2,0,364)>]
[<TestCase(3,0,364)>]
[<TestCase(4,0,390)>]
[<TestCase(5,0,390)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor kappa blue (gauge 100) (growth 3) (ap 300) (attack 100) (defense 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (desert-wrath {level})))
      (fighter enemy coefficient-dummy red )
       (act actor desert-wrath {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(4, 390)>]
[<TestCase(5, 682)>]
let levelFiveUltimateReadsLostHpBeforeTheHit level damage =
    let result = runCoefficient $"""
    (unit dummy (element earth) (stats (speed 1) (max_hp 3000)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor kappa blue (gauge 100) (defense 100) (critical_rate 0%%) (damage_increase 0%%)
        (levels (desert-wrath {level})))
      (fighter enemy dummy red (hp 1500))
      (act actor desert-wrath enemy))"""
    eq (1500-damage) result.State.Units["enemy"].Hp
