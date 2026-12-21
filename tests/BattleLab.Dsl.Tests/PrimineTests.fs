module BattleLab.Dsl.PrimineTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "primine.battle", File.ReadAllText(Path.Combine(root, "units/primine.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("primine-fixture.battle",source) :: pack) |> ok |> Scenario.run |> ok
let private uses id events =
    events |> List.choose (function SkillUsed trace when trace.Action.Choice.SkillId = id -> Some trace | _ -> None)


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/primine.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(false)>]
[<TestCase(true)>]
let swiftResponseRespectsSeal sealedFirst =
    let result = run ("""
    (unit striker (stats (speed 200) (max_hp 1000))
      (skill hit (input_targets enemies 1)
        BEFORE
        (effect contact (targets chosen (attack_contact)))))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter foe striker red (gauge 100))
      (fighter p primine blue (max_hp 1000) (levels (grant-mercy 5)))
      (fighter ally helper blue (hp 400))
      (act foe hit p))
    """.Replace("BEFORE", if sealedFirst then "(effect seal (targets chosen (apply outerplane-extra-skill-seal)))" else ""))
    eq (if sealedFirst then 400 else 550) result.State.Units["ally"].Hp
    eq (if sealedFirst then Rational.ofInt 0 else Rational.ofInt 20) result.State.Units["ally"].Gauge
    eq (if sealedFirst then 0 else 1) (uses "grant-mercy" result.Events).Length
    eq 0L result.State.Units["p"].TurnsConsumed
    eq 1L result.State.TurnsConsumed

[<TestCase(3, false, 1000, 1000)>]
[<TestCase(4, false, 1050, 1050)>]
[<TestCase(6, false, 1100, 1100)>]
[<TestCase(6, true, 1000, 1100)>]
let growthHpIsCumulativeWithoutDoubleApplyingAssembled growth assembled expectedSelf expectedAlly =
    let source =
        if assembled then
            "(stat_source assembled) (speed 98) (attack 788) (defense 445) (effectiveness 60) (resilience 150) (critical_rate 5%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else ""
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter p primine blue (gauge 100) (max_hp 1000) (growth {growth}) {source})
      (fighter ally helper blue)
      (fighter foe helper red)
      (act p heavenly-punishment))
    """
    eq expectedSelf result.State.Units["p"].MaxHp
    eq expectedAlly result.State.Units["ally"].MaxHp
    eq 1000 result.State.Units["foe"].MaxHp
    let expectedBarrier = Rational.ofInt (expectedSelf / 5)
    for id in ["p"; "ally"] do
        let statuses = result.State.Units[id].Statuses
        eq expectedBarrier statuses["primine-barrier"].Head.Value
        eq (Some 3) statuses["primine-barrier"].Head.RemainingTurns
        eq (Some 3) statuses["outerplane-debuff-immunity"].Head.RemainingTurns
    eq false (Map.containsKey "primine-barrier" result.State.Units["foe"].Statuses)


[<Test>]
let burstThreeExtendsExistingImmunityInsteadOfResettingIt () =
    let result = run """
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1)
        (effect contact (targets chosen (attack_contact)))))
    (unit warded (stats (speed 80) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1))
      (passive (trigger ward entered_battle owner 1
        (each self (apply outerplane-debuff-immunity)
          (extend_status outerplane-debuff-immunity 2)))))
    (scenario (seed 17) (max_turns 1)
      (fighter p primine blue (growth 5) (gauge 100) (ap 140)
        (levels (last-warning 5)))
      (fighter ally warded blue (attack 300))
      (fighter other helper blue (attack 100))
      (fighter foe helper red)
      (act p last-warning (burst 3) foe))
    """
    let duration id = result.State.Units[id].Statuses["outerplane-debuff-immunity"].Head.RemainingTurns
    eq (Some 4) (duration "ally")
    eq (Some 1) (duration "other")
    eq (Some 1) (duration "p")
    eq 50 result.State.Units["ally"].ActionPoints
    eq 50 result.State.Units["other"].ActionPoints
    eq 0 result.State.Units["p"].ActionPoints

[<TestCase(1,0,86)>]
[<TestCase(2,0,86)>]
[<TestCase(3,0,86)>]
[<TestCase(4,0,86)>]
[<TestCase(5,0,86)>]
[<TestCase(1,1,86)>]
[<TestCase(5,1,86)>]
[<TestCase(1,2,86)>]
[<TestCase(5,2,86)>]
[<TestCase(1,3,86)>]
[<TestCase(5,3,86)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor primine blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (last-warning {level})))
      (fighter enemy coefficient-dummy red )
      (act actor last-warning {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", 200, 0, 1000)>]
[<TestCase("(equipment primine-ee)", 0, 0, 1000)>]
[<TestCase("(equipment primine-ee)", 200, 1, 1300)>]
[<TestCase("(equipment primine-ee)", 200, 200, 1000)>]
[<TestCase("(equipment (primine-ee (enhancement 10)))", 200, 1, 1300)>]
[<TestCase("(equipment primine-ee-plus10)", 200, 1, 1300)>]
[<TestCase("(equipment (primine-ee (enhancement 10)) primine-ee-plus10)", 200, 1, 1300)>]
let leteChecksActualShieldOnTheAttacker gear shield chip expected =
    let setup =
        if shield > 0 then $"(passive (trigger ward entered_battle owner 1 (targets self (apply test-ward {shield}))))"
        else ""
    let result = run $"""
    (status test-ward (category buff) (duration owner_turn_end 3) (interceptor incoming 10 (shield)))
    (unit striker (stats (speed 1) (attack 1000) (max_hp 5000))
      (skill hit (input_targets enemies 1) (effect damage (targets chosen (integer_damage 1000 normal))))
      {setup})
    (unit enemy (stats (speed 1) (max_hp 10000))
      (skill chip (input_targets enemies 1) (effect damage (targets chosen (damage {chip})))))
    (scenario (seed 17) (max_turns 2)
      (fighter p primine blue (growth 3) {gear})
      (fighter a striker blue (gauge 100))
      (fighter e enemy red (gauge 120))
      (act e chip a) (act a hit e))"""
    eq (10000 - expected) result.State.Units["e"].Hp

[<TestCase("", 860, 1000)>]
[<TestCase("(equipment primine-ee)", 1118, 1300)>]
[<TestCase("(equipment (primine-ee (enhancement 10)) primine-ee-plus10)", 1118, 1300)>]
let leteCoversTheWearerAndHerActualAssist gear ownDamage assistDamage =
    let result = run $"""
    (status team-ward (category buff) (duration owner_turn_end 3) (interceptor incoming 10 (shield)))
    (unit helper (stats (speed 1) (attack 1000) (max_hp 8000))
      (skill hit (slot 1) (input_targets enemies 1)
        (effect damage (targets chosen (integer_damage 1000 normal))))
      (passive (trigger ward entered_battle owner 1 (targets allies (apply team-ward 200)))))
    (unit enemy (stats (speed 1) (max_hp 8000)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter p primine blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%%) (levels (last-warning 5)) {gear})
      (fighter ally helper blue)
      (fighter foe enemy red)
      (act p last-warning foe))"""
    let traces = result.Events |> List.choose (function SkillUsed trace -> Some(trace.Id,trace.Action) | _ -> None) |> Map.ofList
    let damageFrom id =
        result.Events |> List.sumBy (function
            | DamageResolved row when row.Context.SourceId = id && row.Context.TargetId = "foe" -> row.HpLost
            | _ -> 0)
    eq ownDamage (damageFrom "p")
    eq assistDamage (damageFrom "ally")
    eq true (traces |> Map.exists (fun _ action -> action.ActorId = "ally" && action.Kind = Assist))

[<TestCase("(equipment primine-ee)", 0)>]
[<TestCase("(equipment (primine-ee (enhancement 10)))", 5)>]
[<TestCase("(equipment primine-ee-plus10)", 5)>]
[<TestCase("(equipment (primine-ee (enhancement 10)) primine-ee-plus10)", 5)>]
let leteLeavesTheOpposingAttackerAndExistingGaugeAlone gear expectedGauge =
    let result = run $"""
    (status test-ward (category buff) (duration owner_turn_end 3) (interceptor incoming 10 (shield)))
    (unit attacker (stats (speed 1) (attack 1000) (max_hp 5000))
      (skill hit (input_targets enemies 1) (effect damage (targets chosen (integer_damage 1000 normal))))
      (passive (trigger ward entered_battle owner 1 (targets self (apply test-ward 200)))))
    (unit helper (stats (speed 1) (max_hp 5000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter p primine blue (growth 3) {gear})
      (fighter a helper blue)
      (fighter e attacker red (gauge 100))
      (act e hit a))"""
    eq 4000 result.State.Units["a"].Hp
    eq (Rational.ofInt expectedGauge) result.State.Units["p"].Gauge
