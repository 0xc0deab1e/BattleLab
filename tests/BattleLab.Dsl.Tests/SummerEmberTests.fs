module BattleLab.Dsl.SummerEmberTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ "units/summer-knights-dream-ember.battle"; "statuses/summer-ember-azure-will.battle"
      "statuses/summer-ember-cap-65.battle"; "statuses/summer-ember-cap-55.battle"; "statuses/summer-ember-cap-45.battle"
      "statuses/summer-ember-team-cover.battle"; "statuses/summer-ember-growth-guard.battle"; "statuses/summer-ember-ee-team-boss-damage.battle"
      "statuses/summer-ember-ee-main-equipped.battle"; "statuses/summer-ember-ee-main-legacy.battle"; "equipment/summer-knights-dream-ember-ee.battle"
      "statuses/summer-ember-defense-short.battle"; "statuses/summer-ember-penetration-short.battle"
      "statuses/outerplane-defense-up.battle"; "statuses/outerplane-penetration-up.battle" ]
    |> List.map (fun file -> file, File.ReadAllText(Path.Combine(root, file)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("ember-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit dummy (stats (speed 50) (max_hp 1000)) (skill wait (input_targets none)))"
let private stacks (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind "summer-ember-azure-will" |> Option.map (fun xs -> xs.Head.Stacks) |> Option.defaultValue 0


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/summer-knights-dream-ember.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 715, 10)>]
[<TestCase(2, 695, 10)>]
[<TestCase(3, 645, 10)>]
[<TestCase(4, 595, 10)>]
[<TestCase(5, 595, 20)>]
let normalUltimateUsesLevelValues level hp gauge =
    let result =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter ember summer-knights-dream-ember blue (critical_rate 0%%) (damage_increase 0%%) (growth 3) (gauge 100) (max_hp 1000) (levels (sudden-strike %d)))" level
          " (fighter target dummy red) (act ember sudden-strike))" ]
        |> String.concat "\n" |> run
    let owner = result.State.Units["ember"]
    eq hp result.State.Units["target"].Hp
    eq (Rational.ofInt gauge) owner.Gauge
    eq (if level >= 4 then 3 else 4) owner.Cooldowns["sudden-strike"]
    let fixedIndex = result.Events |> List.findIndex (function DamageApplied _ -> true | _ -> false)
    let attackIndex = result.Events |> List.findIndex (function DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> true | _ -> false)
    eq true (fixedIndex < attackIndex)

[<TestCase(1, 3, 1, "summer-ember-defense-short", "summer-ember-penetration-short")>]
[<TestCase(3, 2, 1, "summer-ember-defense-short", "summer-ember-penetration-short")>]
[<TestCase(4, 2, 2, "outerplane-defense-up", "outerplane-penetration-up")>]
let supportUsesLevelDuration level cd duration defense penetration =
    let result =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter ember summer-knights-dream-ember blue (critical_rate 0%%) (damage_increase 0%%) (growth 3) (gauge 100) (levels (master-spike %d)))" level
          " (fighter ally dummy blue) (fighter target dummy red) (act ember master-spike))" ]
        |> String.concat "\n" |> run
    let owner = result.State.Units["ember"]
    let ally = result.State.Units["ally"]
    eq cd owner.Cooldowns["master-spike"]
    eq (Rational.ofInt 20) owner.Gauge
    for target in [owner; ally] do
        eq (Some duration) target.Statuses[defense].Head.RemainingTurns
        eq (Some duration) target.Statuses[penetration].Head.RemainingTurns

[<TestCase(false,446)>]
[<TestCase(true,286)>]
let fullResourceDoublesAndIsConsumed boss expectedHp =
    let targetUnit = if boss then dummy.Replace("(unit dummy ", "(unit dummy (combat_tags boss) ") else dummy
    let result =
        [ targetUnit; "(scenario (seed 17) (max_turns 3)"
          " (fighter ember summer-knights-dream-ember blue (critical_rate 0%) (damage_increase 0%) (growth 5) (gauge 100) (ap 70) (speed 100)"
          "  (max_hp 500) (levels (dolphin-charge 5) (sudden-strike 5)))"
          " (fighter target dummy red (gauge 90))"
          " (act ember dolphin-charge (burst 3)) (act target wait) (act ember sudden-strike))" ]
        |> String.concat "\n" |> run
    eq expectedHp result.State.Units["target"].Hp
    let bossAfter = result.Events |> List.choose (function
        | DamageResolved row when not row.Context.Profile.CanKill ->
            Some (row.Context.TargetId, row.Context.Requested, row.HpLost, row.Context.Profile.IsAttackHit)
        | _ -> None)
    eq (if boss then ["target",160,160,false] else []) bossAfter
    eq (Rational.ofInt 40) result.State.Units["ember"].Gauge
    eq 0 (stacks result.State.Units["ember"])
    eq 0 result.State.Units["ember"].ActionPoints
    eq true (result.Events |> List.exists (function
        | StatusStacksChanged(_, "summer-ember-azure-will", _, next) -> next.Stacks = 5
        | _ -> false))

[<TestCase("", 0)>]
[<TestCase("(equipment summer-ember-ee-plus10)", 2)>]
[<TestCase("(equipment summer-knights-dream-ember-ee-plus10)", 2)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 10)))", 2)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 10)) summer-knights-dream-ember-ee-plus10 summer-ember-ee-plus10)", 2)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 9)))", 0)>]
let equipmentCountsRepeatedContactsOnceThisTurn equipment expected =
    let result =
        [ dummy
          "(unit source-unit (stats (speed 50) (max_hp 1000)) (skill splash (input_targets none) (effect contact (targets enemies (attack_contact)))))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter ember summer-knights-dream-ember blue (critical_rate 0%%) (damage_increase 0%%) (growth 3) %s)" equipment
          " (fighter ally dummy blue) (fighter target source-unit red (gauge 100))"
          " (act target splash))" ]
        |> String.concat "\n" |> run
    eq expected (stacks result.State.Units["ember"])

[<TestCase(1,0,100)>]
[<TestCase(2,0,110)>]
[<TestCase(3,0,110)>]
[<TestCase(4,0,125)>]
[<TestCase(5,0,140)>]
[<TestCase(1,1,100)>]
[<TestCase(5,1,140)>]
[<TestCase(1,2,130)>]
[<TestCase(5,2,182)>]
[<TestCase(1,3,175)>]
[<TestCase(5,3,227)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (true && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor summer-knights-dream-ember blue (gauge 100) (growth 5) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (dolphin-charge {level})))
      (fighter enemy coefficient-dummy red )
       (act actor dolphin-charge {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "dolphin-charge")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,80)>]
[<TestCase(2,0,90)>]
[<TestCase(3,0,90)>]
[<TestCase(4,0,100)>]
[<TestCase(5,0,100)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor summer-knights-dream-ember blue (gauge 100) (growth 3) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (master-spike {level})))
      (fighter enemy coefficient-dummy red )
       (act actor master-spike {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,117)>]
[<TestCase(2,0,127)>]
[<TestCase(3,0,127)>]
[<TestCase(4,0,127)>]
[<TestCase(5,0,127)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor summer-knights-dream-ember blue (gauge 100) (growth 3) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (sudden-strike {level})))
      (fighter enemy coefficient-dummy red )
       (act actor sudden-strike {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "sudden-strike")) -> Some row.HpLost | _ -> None)
    eq [damage] hits


[<Test>]
let ultimateBossFixedDamageFollowsOrdinaryDamageAndCannotDefeat () =
    let source = dummy + """
      (unit boss-dummy (stats (speed 50) (max_hp 1000)) (combat_tags boss) (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter e summer-knights-dream-ember blue (critical_rate 0%) (damage_increase 0%)
          (growth 3) (gauge 100) (max_hp 1000) (levels (sudden-strike 4)))
        (fighter x boss-dummy red (hp 450))
        (fighter y dummy red (hp 450))
        (act e sudden-strike))"""
    let result = run source
    eq (1,45) (result.State.Units["x"].Hp,result.State.Units["y"].Hp)
    let timeline = result.Events |> List.indexed |> List.choose (function
        | i, DamageResolved row when row.Context.TargetId="x" -> Some(i,row) | _ -> None)
    let hit = timeline |> List.find (fun (_,row) -> row.Context.Profile.IsAttackHit)
    let last, added = timeline |> List.last
    eq true (fst hit < last)
    eq (80,44,FixedAmount,false,false,false)
        (added.Context.Requested,added.HpLost,added.Context.Basis,added.Context.Profile.IsAttackHit,added.Context.Profile.IsCritical,added.Context.Profile.CanKill)

[<TestCase(false)>]
[<TestCase(true)>]
let equipmentBossRateIncludesWaterWearerButNotFixedDamage boss =
    let targetUnit = if boss then dummy.Replace("(unit dummy ", "(unit dummy (combat_tags boss) ") else dummy
    let cast gear =
        run $"""
        {targetUnit}
        (scenario (seed 17) (max_turns 1)
          (fighter ember summer-knights-dream-ember blue
             (critical_rate 0%%) (damage_increase 0%%) (growth 3) (gauge 100) (max_hp 1000) {gear})
          (fighter target dummy red)
          (act ember sudden-strike))"""
    let hits (result: ScenarioResult) =
        result.Events |> List.choose (function
          | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> Some row.Context.Requested
          | _ -> None)
    let fixedDamage (result: ScenarioResult) =
        result.Events |> List.choose (function
          | DamageResolved row when row.Context.Profile.Kind = AdditionalDamage -> Some row.Context.Requested
          | _ -> None)
    let ungeared = cast ""
    let geared = cast "(equipment summer-knights-dream-ember-ee)"
    eq (fixedDamage ungeared) (fixedDamage geared)
    eq (List.isEmpty (hits ungeared)) false
    if boss then
        let extra = List.sum (hits geared) - List.sum (hits ungeared)
        Assert.That(extra, Is.GreaterThan(0))
        eq extra (ungeared.State.Units["target"].Hp - geared.State.Units["target"].Hp)
    else
        eq (hits ungeared) (hits geared)
        eq ungeared.State.Units["target"].Hp geared.State.Units["target"].Hp

[<TestCase("", 0, false)>]
[<TestCase("(equipment summer-knights-dream-ember-ee)", 170, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 0)))", 170, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 1)))", 175, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 2)))", 180, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 3)))", 185, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 4)))", 191, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 5)))", 197, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 6)))", 203, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 7)))", 209, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 8)))", 216, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 9)))", 223, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 10)))", 230, false)>]
[<TestCase("(equipment summer-knights-dream-ember-ee-plus10)", 230, false)>]
[<TestCase("(equipment summer-ember-ee-plus10)", 230, false)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 10)) summer-knights-dream-ember-ee-plus10 summer-ember-ee-plus10)", 230, true)>]
[<TestCase("(equipment (summer-knights-dream-ember-ee (enhancement 4)) summer-ember-ee-plus10)", 230, false)>]
let fireTargetGearUsesOneRankedRateWithoutAmplifyingFixedDamage gear bonus assembled =
    let stats =
        if assembled then
            """(stat_source assembled) (speed 111) (attack 100) (defense 100) (effectiveness 0) (resilience 0)
               (critical_damage 150%) (penetration 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"""
        else ""
    let result = run (dummy + $"""
(scenario (seed 17) (max_turns 1)
 (fighter e summer-knights-dream-ember blue (growth 3) (gauge 100) (max_hp 1000)
   (critical_rate 0%%) (damage_increase 0%%) {stats} {gear})
 (fighter fire dummy red (element fire))
 (fighter water dummy red (element water))
 (act e sudden-strike))""")
    let damage target kind =
        result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = target && row.Context.Profile.Kind = kind -> Some row.HpLost | _ -> None)
    // Lv1: 1000 x 200‰ HP basis x 1175‰ clip, then damage rate and 1200‰ element rate.
    let hit = 235 * (1000 + bonus) * 1200 / 1000000
    eq [hit] (damage "fire" AttackDamageKind)
    eq [235] (damage "water" AttackDamageKind)
    eq [50] (damage "fire" AdditionalDamage)
    eq [50] (damage "water" AdditionalDamage)
    eq (950 - hit) result.State.Units["fire"].Hp

[<TestCase(1, 3500)>]
[<TestCase(2, 3500)>]
[<TestCase(3, 4500)>]
[<TestCase(4, 4500)>]
[<TestCase(5, 5500)>]
let soleDefenderSharesBudgetWithAssistAndAdditionalDamage (level: int) expectedHp =
    let result = run $"""
      (unit attacker (stats (speed 100) (max_hp 1000))
        (skill strike (input_targets enemies 1)
          (effect hit (each chosen (damage 2000) (additional_damage 1000)))
          (effect assist (targets other_allies (assist)))
          (effect extra (targets self (follow_up repeat-hit chosen))))
        (skill repeat-hit (selectable false) (input_targets enemies 1)
          (effect hit (targets chosen (damage 5000)))))
      (unit helper (stats (speed 1) (max_hp 1000))
        (assist_skill help)
        (skill help (selectable false) (input_targets enemies 1)
          (effect hit (targets chosen (damage 1000)))))
      (scenario (seed 17) (max_turns 1)
        (fighter a attacker red (gauge 100)) (fighter h helper red)
        (fighter e summer-knights-dream-ember blue (growth 3) (max_hp 10000) (levels (master-spike {level})))
        (act a strike e))"""
    eq expectedHp result.State.Units["e"].Hp
    let skills = result.Events |> List.choose (function
        | DamageResolved hit when hit.Context.TargetId = "e" -> hit.Context.Origin |> Option.map (fun trace -> trace.Action.Choice.SkillId)
        | _ -> None)
    eq ["help"; "repeat-hit"; "strike"; "strike"] (List.sort skills)

[<TestCase(false, 1000)>]
[<TestCase(true, 3500)>]
let otherDefenderDisablesCapUntilDefeated defeated expectedHp =
    let firstTarget = if defeated then "d" else "a"
    let result = run (dummy + $"""
      (unit defender (stats (speed 1) (max_hp 1000)) (battle_type defender)
        (skill wait (input_targets none)))
      (unit attacker (stats (speed 100) (max_hp 1000))
        (skill strike (input_targets enemies 1)
          (effect hit (targets chosen (damage 10000)))))
      (scenario (seed 17) (max_turns 2)
        (fighter x attacker red (gauge 100)) (fighter y attacker red (gauge 99))
        (fighter e summer-knights-dream-ember blue (growth 3) (max_hp 10000))
        (fighter a dummy blue) (fighter d defender blue)
        (act x strike {firstTarget}) (act y strike e))""")
    eq defeated result.State.Units["d"].IsDead
    eq expectedHp result.State.Units["e"].Hp
