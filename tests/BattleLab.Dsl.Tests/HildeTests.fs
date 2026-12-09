module BattleLab.Dsl.HildeTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private names =
    [ "units/hilde.battle"; "statuses/hilde-area-protection.battle";
      "statuses/hilde-damage-sharing.battle"; "statuses/hilde-growth-reduction.battle";
      "statuses/outerplane-stun.battle"; "statuses/outerplane-petrify.battle";
      "statuses/outerplane-effectiveness-up.battle" ]
let private pack = names |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root, p)))
let private probe =
    String.concat "\n"
        [ "(unit mock (stats (speed 90) (max_hp 1000))"
          " (skill strike (slot 1) (input_targets enemies 1)"
          "   (effect hit (targets chosen (profile_damage attack true false true 100))))"
          " (skill area (slot 2) (input_targets enemies 1) (damage_policy area allow_revival)"
          "   (effect hit (targets chosen (profile_damage attack true false true 100)))))" ]
let private run lines =
    let fixture = String.concat "\n" (probe :: lines)
    BattleLab.Dsl.ChainPackFixtures.load (("fixture.battle", fixture) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/hilde.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase("strike", 930, 970)>]
[<TestCase("area", 940, 975)>]
let mitigatesDeclaredAreaOnlyBeforeSharing skill allyHp hildeHp =
    let result = run
                    [ "(scenario (seed 17) (max_turns 1)"
                      " (fighter h hilde blue (max_hp 1000))"
                      " (fighter a mock blue) (fighter e mock red (gauge 100))"
                      $" (act e {skill} a))" ]
    eq allyHp result.State.Units["a"].Hp
    eq hildeHp result.State.Units["h"].Hp
    let shares = result.Events |> List.choose (function DamageShared row -> Some(row.SharedWith, row.Shared) | _ -> None)
    eq [(Some "h", 1000 - hildeHp)] shares
    eq false (result.Events |> List.exists (function SkillUsed row -> row.Action.Kind = Counter | _ -> false))

[<TestCase(1, 4, 75)>]
[<TestCase(2, 4, 75)>]
[<TestCase(3, 3, 75)>]
[<TestCase(4, 3, 85)>]
[<TestCase(5, 3, 100)>]
let counterSelectsLowestMaximumHpAndUsesRank level cooldown rate =
    let result = run
                    [ "(scenario (seed 17) (max_turns 1)"
                      $" (fighter h hilde blue (max_hp 1000) (effectiveness 500) (levels (come-here-hound {level})))"
                      " (fighter enemy mock red (gauge 100) (hp 20))"
                      " (fighter low mock red (max_hp 700))"
                      " (act enemy strike h))" ]
    let targets = result.Events |> List.choose (function SkillUsed row when row.Action.Kind = Counter -> Some row.Action.Choice.Targets | _ -> None)
    eq [["low"]] targets
    eq 900 result.State.Units["h"].Hp
    eq cooldown result.State.Units["h"].Cooldowns["come-here-hound"]
    let checkedRates = result.Events |> List.choose (function EffectApplicationChecked row -> row.ActivationRate | _ -> None)
    eq [Rational.ofDecimal (decimal rate / 100M)] checkedRates

[<TestCase(0, 1000, 1)>]
[<TestCase(0, 1001, 0)>]
[<TestCase(1, 1001, 1)>]
[<TestCase(2, 1001, 1)>]
[<TestCase(3, 1001, 2)>]
let hpBoundaryAndBurstChangeAssistCount tier enemyMax count =
    let cost = [0; 60; 90; 120][tier]
    let action = if tier = 0 then "(act h leave-it-to-me e))" else $"(act h leave-it-to-me (burst {tier}) e))"
    let result = run
                    [ "(scenario (seed 17) (max_turns 1)"
                      $" (fighter h hilde blue (growth 5) (max_hp 1000) (gauge 100) (ap {cost}) (levels (leave-it-to-me 5)))"
                      " (fighter ally-low mock blue (attack 50))"
                      " (fighter ally-high mock blue (attack 110))"
                      $" (fighter e mock red (max_hp {enemyMax}))"
                      action ]
    let assists = result.Events |> List.choose (function SkillUsed row when row.Action.Kind = Assist -> Some row.Action.ActorId | _ -> None)
    eq (["ally-high"; "ally-low"] |> List.take count) assists
    eq 0 result.State.Units["h"].ActionPoints
    eq (if tier >= 2 then Some 3 else None)
       (result.State.Units["ally-high"].Statuses |> Map.tryFind "outerplane-effectiveness-up"
        |> Option.bind (fun status -> status.Head.RemainingTurns))

[<TestCase(false, 1350, 880)>]
[<TestCase(true, 1000, 1200)>]
let growthAndGearAvoidReapplyingAssembledStats assembled maxHp selfReduction =
    let source = if assembled then "(stat_source assembled) (speed 110) (max_hp 1000) (attack 1646) (defense 2096) (effectiveness 80) (resilience 209) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 12%) (critical_damage_reduction 0%)" else "(max_hp 1000)"
    let result = run
                    [ "(scenario (seed 17) (max_turns 1)"
                      $" (fighter h hilde blue (growth 6) (equipment hilde-ee) (gauge 100) {source})"
                      " (fighter a mock blue) (fighter e mock red (max_hp 2000))"
                      " (act h leave-it-to-me e))" ]
    let h, a = result.State.Units["h"], result.State.Units["a"]
    eq maxHp h.MaxHp
    eq 25 h.ActionPoints
    eq (Rational.ofDecimal (decimal selfReduction / 10000M)) (EffectiveStats.value result.State h DamageReductionStat)
    eq (Rational.ofDecimal 0.048M) (EffectiveStats.value result.State a DamageReductionStat)

[<TestCase(1,0,110)>]
[<TestCase(2,0,120)>]
[<TestCase(3,0,120)>]
[<TestCase(4,0,130)>]
[<TestCase(5,0,130)>]
[<TestCase(1,1,110)>]
[<TestCase(5,1,130)>]
[<TestCase(1,2,110)>]
[<TestCase(5,2,130)>]
[<TestCase(1,3,110)>]
[<TestCase(5,3,130)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor hilde blue (gauge 100) (growth 5) (ap 300) (attack 100) (max_hp 625)
        (critical_rate 0%%) (damage_increase 0%%) (levels (leave-it-to-me {level})))
      (fighter enemy coefficient-dummy red )
       (act actor leave-it-to-me {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,155)>]
[<TestCase(2,0,165)>]
[<TestCase(3,0,165)>]
[<TestCase(4,0,165)>]
[<TestCase(5,0,185)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor hilde blue  (growth 3) (ap 300) (attack 100) (max_hp 625)
        (critical_rate 0%%) (damage_increase 0%%) (levels (come-here-hound {level})))
      (fighter enemy coefficient-dummy red (gauge 100))
       (act enemy tap actor))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "come-here-hound")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,180)>]
[<TestCase(2,0,190)>]
[<TestCase(3,0,190)>]
[<TestCase(4,0,210)>]
[<TestCase(5,0,210)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor hilde blue (gauge 100) (growth 3) (ap 300) (attack 100) (max_hp 625)
        (critical_rate 0%%) (damage_increase 0%%) (levels (for-pandemonium {level})))
      (fighter enemy coefficient-dummy red )
       (act actor for-pandemonium {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(4,0)>]
[<TestCase(5,300)>]
let auditUltimateShortensBeforeAttackAndPiercesOnlyAtFive level (pierce:int) =
    let result = runCoefficient $"""
    (status fixture-boon (category buff) (duration owner_turn_end 2))
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element dark)
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply fixture-boon)))))
    (scenario (seed 17) (max_turns 1)
      (fighter actor hilde blue (growth 3) (gauge 100) (max_hp 1000)
        (critical_rate 0%%) (damage_increase 0%%) (effectiveness 999) (levels (for-pandemonium {level})))
      (fighter enemy foe red)
      (act actor for-pandemonium enemy))
    """
    eq (Some 1) result.State.Units["enemy"].Statuses["fixture-boon"].Head.RemainingTurns
    let shortened = result.Events |> List.findIndex (function StatusDurationReduced("enemy","fixture-boon",_,_) -> true | _ -> false)
    let damage = result.Events |> List.findIndex (function DamageResolved row when row.Context.TargetId="enemy" -> true | _ -> false)
    eq true (shortened < damage)
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 160I; SkillFactor = 2100I; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1000I
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000-result.State.Units["enemy"].Hp))
