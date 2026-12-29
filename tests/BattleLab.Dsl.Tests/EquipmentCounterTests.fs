module BattleLab.Dsl.EquipmentCounterTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private fixture = """
(status cap (category unique) (interceptor incoming 0 (request_cap 500)))
(status shield (category buff) (interceptor incoming 10 (shield)))
(status final20 (category buff) (modifier final_damage_reduction flat 0.20 always dynamic))
(status final30 (category buff) (modifier final_damage_reduction flat 0.30 always dynamic))
(status stopped (category debuff) (duration permanent) (blocks_action true))
(unit attacker (stats (speed 100) (max_hp 10000) (attack 1000) (defense 0))
 (skill hit (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect strike (targets chosen (integer_damage 1000 normal))))
 (skill volley (input_targets none) (skill_class attack) (damage_policy area allow_revival)
  (effect strike (targets enemies (integer_damage 1000 normal (hit 500 2 reuse))))
  (effect strike-again (targets enemies (integer_damage 1000 normal))))
 (skill silenced (input_targets enemies 1) (skill_class attack)
  (damage_policy single allow_revival (suppress_responses counter))
  (effect strike (targets chosen (integer_damage 1000 normal))))
 (skill sequence (input_targets enemies 1) (skill_class attack)
  (effect sequence (each chosen (integer_damage 1000 normal) (heal 500) (integer_damage 1000 normal))))
 (skill invite (input_targets enemies 1)
  (effect aid (targets other_allies (assist))))
 (skill contact (input_targets enemies 1)
  (effect contact (targets chosen (attack_contact)))))
(unit wearer (stats (speed 70) (max_hp 10000) (attack 100) (defense 0))
 INTRINSIC
 (skill reply (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect strike (each chosen (integer_damage 1000 normal) (wg_damage 2)))))
(unit guarded (stats (speed 70) (max_hp 10000) (defense 0) (final_damage_reduction 10%))
 (passive (trigger setup entered_battle owner 1
  (each self (apply final20) (apply final30) (apply cap) (apply shield 200))))
 (skill wait (input_targets none)))
"""

let private run seed intrinsic fighters action =
    Dsl.load "equipment-counters.battle" (fixture.Replace("INTRINSIC", intrinsic) + $"""
      (scenario (seed {seed}) (max_turns 1)
       (fighter a attacker blue (gauge 100) (weakness_gauge 10)) {fighters} (act a {action}))""")
    |> ok |> Scenario.run |> ok

let private gear slot id tier = $"(equipment (outerplane-{slot}-{id} (breakthrough {tier})))"
let private rolls source events =
    events |> List.choose (function
        | RandomDecision { SourceId = id; TriggerId = Some trigger; Outcome = ChanceDecided(TriggerChance, roll) }
            when id = source && (trigger.EndsWith("/counter") || trigger = "armor-set-counter") ->
            Some roll.Probability
        | _ -> None)
let private requests target events =
    events |> List.choose (function DamageCalculated hit when hit.TargetId = target -> Some hit.Clip.RequestedDamage | _ -> None)
let private counters events =
    events |> List.choose (function ActionFinished a when a.Kind = Counter -> Some a.ActorId | _ -> None)

[<TestCase(0, 150)>]
[<TestCase(1, 175)>]
[<TestCase(2, 200)>]
[<TestCase(3, 225)>]
[<TestCase(4, 250)>]
let preservationUsesCurrentHpAcrossAllIdsAndTiers tier maximum =
    for id in [24; 174; 324; 474; 624; 774; 92201; 92202; 92203; 93391; 93392; 93393] do
        for hp in [10000; 7500; 5000; 2500] do
            let equipment = gear "weapon" id tier
            let result = run 7 "" $"(fighter e wearer red (hp {hp}) {equipment})" "hit e"
            // The damage formula uses pre-hit HP and truncates the receiving rate to per mille.
            let damage = 1000 - (10000 - hp) * maximum / 10000
            eq [bigint damage] (requests "e" result.Events)
            // AttackHit is published after HP is committed.
            let probability = decimal ((10000 - hp + damage) * maximum) / 10000000m
            eq [Rational.ofDecimal probability] (rolls "e" result.Events)

[<Test>]
let preservationUpdatesAfterDamageAndHealingWithoutChangingSpeedOrGauge () =
    let equipment = gear "weapon" 24 4
    let baseline = run 7 "" "(fighter e wearer red)" "sequence e"
    let result = run 7 "" $"(fighter e wearer red {equipment})" "sequence e"
    eq [1000I; 1000I] (requests "e" baseline.Events)
    eq [] (rolls "e" baseline.Events)
    eq [1000I; 988I] (requests "e" result.Events)
    eq [Rational.ofDecimal 0.025m] (rolls "e" result.Events)
    let e (r: ScenarioResult) = r.State.Units["e"]
    eq (e baseline).Gauge (e result).Gauge
    eq (Rational.ofInt 70) (EffectiveStats.value result.State (e result) SpeedStat)
    eq (Rational.ofDecimal 0.0372m) (EffectiveStats.value result.State (e result) DamageReductionStat)

[<Test>]
let preservationUsesGeneralReductionBeforeHighestFinalReductionCapAndShield () =
    let equipment = gear "weapon" 24 4
    let result = run 7 "" $"(fighter e guarded red (hp 5000) {equipment})" "hit e"
    eq [612I] (requests "e" result.Events)
    eq 4700 result.State.Units["e"].Hp

[<TestCase(0, 150)>]
[<TestCase(1, 187)>]
[<TestCase(2, 225)>]
[<TestCase(3, 262)>]
[<TestCase(4, 300)>]
let punishmentUsesEachSourceIdAndRollsOnceForMultipleRecipientsAndClips tier rate =
    for id in [1011; 1161; 1311; 1461; 1611; 1761; 93011; 93012; 93013] do
        let equipment = gear "accessory" id tier
        let fighters = $"(fighter e wearer red {equipment}) (fighter f wearer red) (fighter g wearer red)"
        let single = run 7 "" fighters "hit f"
        let area = run 7 "" fighters "volley"
        let expected = [Rational.ofDecimal (decimal rate / 1000m)]
        eq expected (rolls "e" single.Events)
        eq expected (rolls "e" area.Events)
        eq [] (rolls "e" (run 7 "" fighters "hit e").Events)
        eq [] (rolls "e" (run 7 "" fighters "silenced f").Events)
        eq [] (rolls "e" (run 7 "" "(fighter e wearer red) (fighter f wearer red)" "hit f").Events)

[<Test>]
let equipmentCountersYieldToIntrinsicAndDeduplicateEachOther () =
    let equipment = gear "accessory" 1011 4
    let weapon = "(outerplane-weapon-24 (breakthrough 4))"
    let accessory = "(outerplane-accessory-1011 (breakthrough 4))"
    let intrinsic = "(passive (trigger reply attack_contact enemy (per_action 1) (target owner) (counter_basic)))"
    let owner = $"(fighter e wearer red (hp 5000) (counter_rate 800) (equipment {weapon} {accessory}))"
    let ally = "(fighter f wearer red)"
    let capped = run 7 "" $"{owner} {ally}" "volley"
    let chances = rolls "e" capped.Events
    eq 2 chances.Length
    eq true (List.contains (Rational.ofDecimal 0.30m) chances)
    eq true (List.contains (Rational.ofDecimal 0.946875m) chances)
    eq ["e"] (counters capped.Events)
    let withIntrinsic = run 7 intrinsic $"{owner} (fighter f guarded red)" "volley"
    eq ["e"] (counters withIntrinsic.Events)
    eq [100I] (requests "a" withIntrinsic.Events)
    eq (Some 8) (withIntrinsic.State.Units["a"].WeaknessGauge |> Option.map _.Current)
    // The owner can be queued by an earlier ally contact and die later in the same area attack.
    let doomed = run 7 "" $"(fighter f wearer red) (fighter e wearer red (hp 1) (counter_rate 1000) {equipment})" "volley"
    eq true doomed.State.Units["e"].IsDead
    eq [] (counters doomed.Events)

[<Test>]
let punishmentChecksEachWearerAndHonorsActionBlock () =
    let equipment = gear "accessory" 1011 4
    let fighters = $"(fighter e wearer red {equipment}) (fighter f wearer red) (fighter g wearer red {equipment})"
    let seed =
        [0..31] |> List.find (fun seed ->
            let result = run seed "" fighters "hit f"
            Set.ofList (counters result.Events) = set ["e"; "g"])
    let result = run seed "" fighters "hit f"
    eq [Rational.ofDecimal 0.30m] (rolls "e" result.Events)
    eq [Rational.ofDecimal 0.30m] (rolls "g" result.Events)
    eq [100I; 100I] (requests "a" result.Events)
    eq (Some 6) (result.State.Units["a"].WeaknessGauge |> Option.map _.Current)
    let blocked = "(passive (trigger setup entered_battle owner 1 (targets self (apply stopped))))"
    eq [] (counters (run seed blocked fighters "hit f").Events)

[<Test>]
let punishmentHandlesAssistAndUnquantifiedContactWithoutCounterChains () =
    let equipment = gear "accessory" 1011 4
    let fighters = $"(fighter e wearer red {equipment}) (fighter f wearer red) (fighter h wearer blue {equipment})"
    let contact = run 7 "" fighters "contact f"
    eq [Rational.ofDecimal 0.30m] (rolls "e" contact.Events)
    let assist =
        [0..31] |> List.map (fun seed -> run seed "" fighters "invite f")
        |> List.find (fun result -> counters result.Events = ["e"])
    eq [Rational.ofDecimal 0.30m] (rolls "e" assist.Events)
    eq [100I] (requests "h" assist.Events)
    // A second wearer sees the counter against its own ally in this variant.
    let retaliated =
        [0..31] |> List.map (fun seed -> run seed "" fighters "hit f")
        |> List.find (fun result -> counters result.Events = ["e"])
    eq [100I] (requests "a" retaliated.Events)
    eq [] (rolls "h" retaliated.Events)
