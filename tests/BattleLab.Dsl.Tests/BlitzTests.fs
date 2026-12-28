module BattleLab.Dsl.BlitzTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Outerplane
open NUnit.Framework

let private fixture = """
(status cap (category unique) (interceptor incoming 0 (request_cap 500)))
(status shield (category buff) (interceptor incoming 10 (shield)))
(status power (category buff) (modifier attack rate 100% always dynamic))
(unit attacker (stats (speed 100) (max_hp 20000) (attack 1000) (defense 0) (critical_damage 150%))
 (skill hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
  (effect hit (targets enemies (integer_damage 1000 normal (hit 500 2 reuse)))))
 (skill crit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 critical (attack_rate 1000 1000)))))
 (skill fixed (input_targets enemies 1)
  (effect hit (targets chosen (damage 1000)))))
(unit opponent (stats (speed 1) (max_hp 20000) (attack 1000) (defense 0))
 (skill wait (input_targets none)))
(unit boosted (stats (speed 1) (max_hp 20000) (attack 1000) (defense 0))
 (passive (trigger entry entered_battle owner 1 (targets self (apply power))))
 (skill wait (input_targets none)))
(unit guarded (stats (speed 1) (max_hp 20000) (attack 2000) (defense 1000) (damage_reduction 10%) (final_damage_reduction 20%))
 (passive (trigger entry entered_battle owner 1 (each self (apply cap) (apply shield 200))))
 (skill wait (input_targets none)))
(unit counter (stats (speed 1) (max_hp 20000) (attack 1000) (defense 0))
 (passive (trigger reply attack_contact enemy (per_action 1) (target owner) (counter_basic)))
 (skill strike (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000))))))
"""
let private gear id tier = $"(equipment (outerplane-weapon-{id} (breakthrough {tier})))"
let private run equipment enemies action =
    Dsl.load "blitz.battle" (fixture + $"""
      (scenario (seed 7) (max_turns 1)
       (fighter a attacker blue (gauge 100) {equipment}) {enemies} (act a {action}))""")
    |> ok |> Scenario.run |> ok

let private hits events =
    events |> List.choose (function DamageCalculated row -> Some(row.TargetId, row.Clip.RequestedDamage, row.Clip.HitRuns) | _ -> None)

[<TestCase(0, 1050)>]
[<TestCase(1, 1062)>]
[<TestCase(2, 1075)>]
[<TestCase(3, 1087)>]
[<TestCase(4, 1100)>]
let blitzUsesEverySourceIdAndTier tier (expected: int) =
    let ids = [17; 167; 317; 467; 617; 767; 92131; 92132; 92133; 93471; 93472; 93473]
    for id in ids do
        eq true (NormalEquipmentPassives.Supports("weapon", id, System.Nullable tier))
        let result = run (gear id tier) "(fighter e opponent red)" "hit e"
        eq [("e", bigint expected, [bigint expected, 1])] (hits result.Events)

[<Test>]
let blitzReadsEachRecipientAndCapsTheRatePerClip () =
    let enemies = "(fighter e opponent red) (fighter f boosted red) (fighter g opponent red (attack 12000))"
    let result = run (gear 17 4) enemies "area"
    eq [("e", 1100I, [550I, 2]); ("f", 1200I, [600I, 2]); ("g", 2000I, [1000I, 2])]
        (hits result.Events |> List.sortBy (fun (target, _, _) -> target))
    let baseline = run "" enemies "area"
    eq [1000I; 1000I; 1000I] (hits baseline.Events |> List.map (fun (_, damage, _) -> damage))

[<Test>]
let blitzAddsToTheCriticalRateBeforeFinalReductionCapAndShield () =
    let result = run (gear 17 4) "(fighter e guarded red)" "crit e"
    // (1500 + 200 - 100)? at 50% defense and 20% final reduction requests 640.
    eq [("e", 640I, [640I, 1])] (hits result.Events)
    eq 19700 result.State.Units["e"].Hp
    let fixedHit = run (gear 17 4) "(fighter e opponent red)" "fixed e"
    eq 19000 fixedHit.State.Units["e"].Hp

[<Test>]
let blitzUsesTheCounterAttackerAndItsActualRecipient () =
    let result = run "" $"(fighter e counter red {gear 17 4})" "hit e"
    eq [("e", 1000I, [1000I, 1]); ("a", 1100I, [1100I, 1])] (hits result.Events)
