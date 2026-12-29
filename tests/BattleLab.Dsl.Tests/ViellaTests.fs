module BattleLab.Dsl.ViellaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack = [
    read "units/viella.battle"
    read "statuses/viella-growth-speed.battle"
    read "statuses/viella-barrier.battle"
    read "statuses/viella-ee-team-poison-damage.battle"
    read "statuses/laine-poison.battle"
    read "statuses/core-fusion-notia-poison.battle"
    read "statuses/shichifuja-poison.battle"
    read "statuses/gnosis-viella-acid-poison.battle"
    read "statuses/outerplane-debuff-immunity.battle"
]
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("viella-test.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/viella.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 0, 3, 0, 7, 0)>]
[<TestCase(2, 1, 3, 70, 7, 0)>]
[<TestCase(3, 2, 3, 105, 10, 50)>]
[<TestCase(4, 2, 3, 105, 10, 50)>]
[<TestCase(1, 3, 5, 140, 32, 50)>]
[<TestCase(2, 3, 5, 140, 32, 50)>]
[<TestCase(3, 3, 5, 140, 35, 50)>]
[<TestCase(4, 3, 5, 140, 35, 50)>]
[<TestCase(5, 3, 5, 140, 38, 50)>]
let treatmentUsesLevelAndCumulativeBurst (level: int) burst (growth: int) (ap: int) percent teamAp =
    let suffix = if burst > 0 then $"(burst {burst})" else ""
    let result = run $"""
    (unit patient (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (max_hp 1000) (hp 800) (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
       (growth {growth}) (ap {ap}) (levels (time-for-treatment {level})))
      (fighter a patient blue (max_hp 200) (hp 100))
      (fighter b patient blue (hp 250))
      (fighter e patient red (element earth))
      (act v time-for-treatment {suffix} e))
    """
    let u = result.State.Units
    eq (if burst = 0 then 800 else min 1000 (800 + 10 * percent)) u["v"].Hp
    eq (if burst = 0 then 100 else 100 + 2 * percent) u["a"].Hp
    eq (250 + 10 * percent) u["b"].Hp
    let expectedDamage = [140;150;150;160;160][level-1]
    eq (1000 - expectedDamage) u["e"].Hp
    eq 0 u["v"].ActionPoints
    eq teamAp u["a"].ActionPoints
    eq teamAp u["b"].ActionPoints

[<TestCase(1, false, 10, 4)>]
[<TestCase(3, false, 10, 3)>]
[<TestCase(4, false, 20, 3)>]
[<TestCase(5, false, 20, 3)>]
[<TestCase(5, true, 0, 0)>]
let counterHealsOnlyWhenAllowed (level: int) protectedHit percent cooldown =
    let option = if protectedHit then "prevent_counter" else ""
    let result = run $"""
    (unit patient (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (unit attacker (stats (speed 1) (max_hp 1000)) (element earth)
      (skill strike (input_targets enemies 1) (effect touch (targets chosen (attack_contact {option})))))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (max_hp 2000) (hp 1000) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (effectiveness 999) (levels (frail-but-deadly {level})))
      (fighter a patient blue (hp 300))
      (fighter e attacker red (gauge 100))
      (fighter f attacker red)
      (act e strike v))
    """
    let u = result.State.Units
    let counters = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = Counter -> Some trace.Action.Choice.SkillId
        | _ -> None)
    let contacts = result.Events |> List.choose (function
        | AttackHit info when info.Result.Context.SourceId = "v" -> Some info.TargetId
        | _ -> None)
    eq (if protectedHit then [] else ["frail-but-deadly"]) counters
    eq (if protectedHit then [] else ["e"; "f"]) (List.sort contacts)
    eq (1000 + 20 * percent) u["v"].Hp
    eq (300 + 10 * percent) u["a"].Hp
    for id, cap in ["v", 300; "a", 150] do
        let barrier = Map.tryFind "viella-barrier" u[id].Statuses
        if protectedHit then eq None barrier
        else
            eq (Rational.ofInt cap) barrier.Value.Head.Value
            eq (Some 2) barrier.Value.Head.RemainingTurns
    for id in ["e"; "f"] do
        eq (if protectedHit then None else Some (if id = "e" then 1 else 2))
           (Map.tryFind "laine-poison" u[id].Statuses |> Option.bind (fun statuses -> statuses.Head.RemainingTurns))
    eq cooldown (Map.tryFind "frail-but-deadly" u["v"].Cooldowns |> Option.defaultValue 0)

[<TestCase(1, 15, 2, 4)>]
[<TestCase(2, 15, 3, 4)>]
[<TestCase(3, 15, 3, 3)>]
[<TestCase(4, 25, 3, 3)>]
[<TestCase(5, 35, 3, 3)>]
let truthCleansesBeforeHealingAndOnlyEarthGainsGauge (level: int) percent duration cooldown =
    let result = run $"""
    (status illness (category debuff) (duration owner_turn_end 3) (blocks_healing true))
    (unit patient (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))
      (passive (trigger enter entered_battle owner 1 (targets self (apply illness)))))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (max_hp 1000) (hp 400) (gauge 100) (levels (pain-is-truth {level})))
      (fighter a patient blue (element earth) (hp 300))
      (fighter b patient blue (element light) (hp 300))
      (fighter e patient red)
      (act v pain-is-truth))
    """
    let u = result.State.Units
    for id in ["a"; "b"] do
        eq (300 + 10 * percent) u[id].Hp
        eq false (Map.containsKey "illness" u[id].Statuses)
    for id in ["v"; "a"; "b"] do
        eq (Some duration) u[id].Statuses["outerplane-debuff-immunity"].Head.RemainingTurns
    eq (Rational.ofInt 15) u["a"].Gauge
    eq (Rational.ofInt 0) u["b"].Gauge
    eq (Rational.ofInt 15) u["v"].Gauge
    eq cooldown u["v"].Cooldowns["pain-is-truth"]

[<TestCase(3, false, 112, 80, 0)>]
[<TestCase(4, false, 117, 85, 0)>]
[<TestCase(6, false, 122, 90, 25)>]
[<TestCase(6, true, 122, 90, 25)>]
let entryGrowthDoesNotRepeatAssembledOwnerSpeed (growth: int) assembled ownSpeed allySpeed ap =
    let stats =
        if assembled then
            "(stat_source assembled) (max_hp 1000) (speed 122) (attack 0) (defense 0) (effectiveness 0) (resilience 0) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else ""
    let result = run $"""
    (unit patient (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (growth {growth}) {stats})
      (fighter a patient blue)
      (fighter e patient red (gauge 100))
      (act e wait))
    """
    let u = result.State.Units
    eq (Rational.ofInt ownSpeed) (EffectiveStats.value result.State u["v"] SpeedStat)
    eq (Rational.ofInt allySpeed) (EffectiveStats.value result.State u["a"] SpeedStat)
    eq ap u["v"].ActionPoints

[<TestCase(1,0,140)>]
[<TestCase(2,0,150)>]
[<TestCase(3,0,150)>]
[<TestCase(4,0,160)>]
[<TestCase(5,0,160)>]
[<TestCase(1,1,140)>]
[<TestCase(5,1,160)>]
[<TestCase(1,2,140)>]
[<TestCase(5,2,160)>]
[<TestCase(1,3,140)>]
[<TestCase(5,3,160)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor viella blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (time-for-treatment {level})))
      (fighter enemy coefficient-dummy red )
      (act actor time-for-treatment {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,90)>]
[<TestCase(2,0,100)>]
[<TestCase(3,0,100)>]
[<TestCase(4,0,100)>]
[<TestCase(5,0,100)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor viella blue  (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (frail-but-deadly {level})))
      (fighter enemy coefficient-dummy red (gauge 100))
      (act enemy tap actor))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("neither", 0, false)>]
[<TestCase("ordinary", 0, true)>]
[<TestCase("acid", 0, true)>]
[<TestCase("both", 0, true)>]
[<TestCase("notia", 0, true)>]
[<TestCase("shichifuja", 0, true)>]
[<TestCase("new", 0, true)>]
[<TestCase("dot-only", 0, false)>]
[<TestCase("neither", 3, false)>]
[<TestCase("ordinary", 3, true)>]
[<TestCase("acid", 3, true)>]
[<TestCase("both", 3, true)>]
let poisonOnChosenEnemyEnablesAssist poison burst expected =
    let firstEffect =
        match poison with
        | "ordinary" -> "(targets self (apply laine-poison))"
        | "acid" -> "(targets self (apply gnosis-viella-acid-poison))"
        | "both" -> "(sequence (targets self (apply laine-poison)) (targets self (apply gnosis-viella-acid-poison)))"
        | "notia" -> "(targets self (apply core-fusion-notia-poison))"
        | "shichifuja" -> "(targets self (apply shichifuja-poison))"
        | "new" -> "(targets self (apply new-poison))"
        | "dot-only" -> "(targets self (apply dot-only))"
        | _ -> "(sequence)"
    let command = if burst > 0 then $" (burst {burst})" else ""
    let result = run $"""
    (status new-poison (category debuff) (semantic_group ordinary-poison))
    (status dot-only (category debuff) (periodic_damage poison owner_turn_start source_attack 1000 dynamic once))
    (unit patient (stats (speed 1) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
    (unit foe (stats (speed 1) (max_hp 1000))
      (skill idle (input_targets none))
      (passive (trigger enter entered_battle owner 1 {firstEffect})))
    (scenario (seed 17) (max_turns 1)
      (fighter v viella blue (gauge 100) (growth 5) (ap 140) (attack 100))
      (fighter a patient blue (attack 200))
      (fighter b patient blue (attack 100))
      (fighter e foe red)
      (act v time-for-treatment{command} e))
    """
    let assists =
        result.Events |> List.choose (function
            | UnquantifiedAttackHit(trace, target, _) when trace.Action.Kind = Assist -> Some(trace.Action.ActorId, target)
            | _ -> None)
    eq (if expected then [("a", "e")] else []) assists

[<TestCase("laine-poison", 130, 150)>]
[<TestCase("core-fusion-notia-poison", 130, 150)>]
[<TestCase("shichifuja-poison", 130, 150)>]
[<TestCase("new-poison", 130, 150)>]
[<TestCase("gnosis-viella-acid-poison", 100, 100)>]
[<TestCase("dot-only", 100, 100)>]
let equipmentConsumersUseOnlyOrdinaryPoison status withEe withBoth =
    let probe gear = run $"""
      (status new-poison (category debuff) (semantic_group ordinary-poison))
      (status dot-only (category debuff) (periodic_damage poison owner_turn_start source_attack 1000 dynamic once))
      (unit sample (stats (speed 100) (max_hp 1000) (attack 100)) (skill strike (input_targets enemies 1)
        (effect attack (targets chosen (integer_damage 1000 normal)))))
      (unit subject (stats (speed 1) (max_hp 1000))
        (passive (trigger entry entered_battle owner 1 (targets self (apply {status}))))
        (skill idle (input_targets none)))
      (scenario (seed 7) (max_turns 1)
        (fighter v viella blue (growth 3) (equipment viella-ee-plus10))
        (fighter a sample blue (gauge 100) {gear})
        (fighter e subject red) (act a strike e))"""
    eq (1000 - withEe) (probe "").State.Units["e"].Hp
    eq (1000 - withBoth) (probe "(equipment (outerplane-accessory-1645 (breakthrough 4)))").State.Units["e"].Hp

[<Test>]
let poisonEquipmentReadsTheCurrentStateForEachAttack () =
    let result = run """
      (status new-poison (category debuff) (semantic_group ordinary-poison))
      (unit sample (stats (speed 100) (max_hp 1000) (attack 100))
        (skill strike (input_targets enemies 1)
          (effect hit (each chosen (apply new-poison) (integer_damage 1000 normal)
            (remove new-poison) (integer_damage 1000 normal)))))
      (unit subject (stats (speed 1) (max_hp 1000)) (skill idle (input_targets none)))
      (scenario (seed 7) (max_turns 1)
        (fighter a sample blue (gauge 100) (equipment (outerplane-accessory-1645 (breakthrough 4))))
        (fighter e subject red) (act a strike e))"""
    let hits = result.Events |> List.choose (function AttackHit hit -> Some hit.HpLost | _ -> None)
    eq [120; 100] hits

[<Test>]
let counterPoisonTicksFromViellaAttackAtEnemyTurnStart () =
    let result = run """
    (unit attacker (stats (speed 170) (max_hp 1000) (attack 5))
      (skill strike (input_targets enemies 1)
        (effect hit (targets chosen (attack_contact)))
        (effect boost (targets self (gauge 150%p))))
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter v viella blue (attack 400) (levels (frail-but-deadly 5)))
      (fighter e attacker red (gauge 100) (resilience 999))
      (act e strike v)
      (act e wait))
    """
    // Rank 5: 400 direct damage and floor(400 × 755‰) poison damage.
    eq (1000 - 400 - 302) result.State.Units["e"].Hp
    eq false (Map.containsKey "laine-poison" result.State.Units["e"].Statuses)

let private gnosisDocuments =
    lazy (
        read "units/gnosis-viella.battle" ::
        (Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle")
         |> Array.map (fun path -> path, File.ReadAllText path)
         |> Array.toList))

let private runGnosis source =
    BattleLab.Dsl.ChainPackFixtures.load (("gnosis-viella-policy-test.battle", source) :: gnosisDocuments.Value)
    |> ok |> Scenario.run |> ok

let private gnosisPolicyObserver = """
(status gnosis-probe-area-ward (category unique) (duration permanent) (dispellable false)
  (interceptor incoming 0 (scale 50%) (kind attack) (area true)))
(unit gnosis-probe (stats (speed 1) (max_hp 10000) (defense 0))
  (skill idle (input_targets none))
  (skill answer (selectable false) (input_targets none))
  (passive (equipment ward) (trigger prepare entered_battle owner 1 (targets self (apply gnosis-probe-area-ward))))
  (passive (trigger measure attack_hit enemy (per_action 1) (target owner)
    (when (event_area)) (targets self (ap 8))))
  (passive (trigger retaliate attack_hit enemy (per_action 1) (target owner) (kind counter) (use_skill answer keep)))
  (passive (trigger pursue attack_hit enemy (per_action 1) (target owner) (kind revenge) (use_skill answer keep)))
  (passive (trigger quick attack_hit enemy (per_action 1) (target owner) (kind swift_response) (use_skill answer keep))))
"""

// Raw 10901/10919/10920 are SINGLE, 10921 ALL; each of the named 6★
// exclusions applies independently of scope. Source burst costs: 80/120/160.
[<TestCase(5, 0, true)>]
[<TestCase(5, 1, true)>]
[<TestCase(5, 2, true)>]
[<TestCase(5, 3, true)>]
[<TestCase(6, 0, true)>]
[<TestCase(6, 1, true)>]
[<TestCase(6, 2, true)>]
[<TestCase(6, 3, true)>]
[<TestCase(6, 3, false)>]
let gnosisViellaS1TranscendenceComposesWithEveryBurstTier (growth:int) (burst:int) twoFoes =
    let burstArg = if burst = 0 then "" else $" (burst {burst})"
    let area = burst = 3
    let chosen = if area then "" else " b"
    let other = if twoFoes then "(fighter c gnosis-probe red (weakness_gauge 10) (immunity debuff))" else ""
    let result = runGnosis (gnosisPolicyObserver + $"""
(scenario (seed 17) (max_turns 1)
  (fighter v gnosis-viella blue (growth {growth}) (gauge 100) (max_hp 4000) (critical_rate 0%%) (ap 200))
  (fighter b gnosis-probe red (equipment ward) (weakness_gauge 10) (immunity debuff))
  {other}
  (act v piercing-pleasure{burstArg}{chosen}))
        """)
    let targets = if area && twoFoes then ["b"; "c"] else ["b"]
    let traces = result.Events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
    let primary = traces |> List.find (fun trace -> trace.Action.ActorId = "v")
    eq area primary.IsArea
    let hits =
        result.Events |> List.choose (function
            | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun origin -> origin.Id = primary.Id) -> Some hit
            | _ -> None)
    eq targets (hits |> List.map _.TargetId |> List.sort)
    let suppress = if growth = 6 then Set.ofList [SuppressCounter; SuppressRevenge; SuppressSwiftResponse] else Set.empty
    // The source uses 25% of 4000 HP. Immune neutral targets with zero DEF isolate
    // the 1300/1650‰ clip and the separate +30% burst multiplier.
    let damage = [1300; 1690; 1690; 2145][burst]
    for hit in hits do
        let policy = hit.Result.Context.Profile.Policy
        eq (area, false, Rational.ofInt 0, suppress)
           (policy.IsArea, policy.PreventsRevival, policy.PenetrationBonus, policy.SuppressedResponses)
        eq (Some (if area then 7L else 10L)) hit.ClipLandedHits
        eq (if area && hit.TargetId = "b" then damage / 2 else damage) hit.HpLost
    let replies = traces |> List.filter (fun trace -> trace.Action.Choice.SkillId = "answer")
    let masks =
        if growth = 6 then Map.empty
        else Map.ofList [Counter, targets.Length; Revenge, targets.Length; SwiftResponse, targets.Length]
    eq masks (replies |> List.countBy (fun trace -> trace.Action.Kind) |> Map.ofList)
    eq (250 - [0; 80; 120; 160][burst]) result.State.Units["v"].ActionPoints
    for id in (if twoFoes then ["b"; "c"] else ["b"]) do
        eq (if area then 8 else 0) result.State.Units[id].ActionPoints
        eq (if List.contains id targets then 9 else 10) result.State.Units[id].WeaknessGauge.Value.Current
        let loss = if not (List.contains id targets) then 0 elif area && id = "b" then damage / 2 else damage
        eq (10000 - loss) result.State.Units[id].Hp

[<TestCase(false)>]
[<TestCase(true)>]
let gnosisViellaB3KeepsDamageMathAndRevivalWithExclusiveGear geared =
    let equipment = if geared then "(equipment gnosis-viella-ee-plus10)" else ""
    let result = runGnosis $"""
(unit gnosis-pierce-probe (stats (speed 1) (max_hp 10000) (defense 1000))
  (skill idle (input_targets none))
  (passive (trigger return death any 1 (target owner) (kind death_reaction) (eligibility dead false false true)
    (targets (life self dead) (revive 20)))))
(scenario (seed 17) (max_turns 1)
  (fighter v gnosis-viella blue (growth 6) (gauge 100) (max_hp 4000) (critical_rate 0%%)
    (ap 200) (penetration 10%%) {equipment})
  (fighter b gnosis-pierce-probe red (hp 100) (immunity debuff))
  (act v piercing-pleasure (burst 3)))
    """
    let hit = result.Events |> List.choose (function AttackHit detail -> Some detail | _ -> None) |> List.exactlyOne
    // 2145 × 1000 / (1000 + 1000 × (1 - PEN)); EE adds 30%p to the original 10%p.
    eq (if geared then 1340 else 1128) hit.Result.Context.Requested
    eq (true, false, Rational.ofInt 0)
       (hit.Result.Context.Profile.Policy.IsArea, hit.Result.Context.Profile.Policy.PreventsRevival,
        hit.Result.Context.Profile.Policy.PenetrationBonus)
    eq true (result.Events |> List.exists (function Revived "b" -> true | _ -> false))
    eq 20 result.State.Units["b"].Hp

[<TestCase(5, false)>]
[<TestCase(6, false)>]
[<TestCase(5, true)>]
[<TestCase(6, true)>]
let gnosisViellaS2AndS3PreserveTheirNativeScopeWithGrowth (growth:int) useUltimate =
    let skillId, chosen = if useUltimate then "cocoon-of-rebirth", "" else "surging-domain", " b"
    let result = runGnosis (gnosisPolicyObserver + $"""
(scenario (seed 17) (max_turns 1)
  (fighter v gnosis-viella blue (growth {growth}) (gauge 100) (max_hp 4000) (critical_rate 0%%))
  (fighter b gnosis-probe red (weakness_gauge 10) (immunity debuff))
  (fighter c gnosis-probe red (equipment ward) (weakness_gauge 10) (immunity debuff))
  (act v {skillId}{chosen}))
        """)
    let traces = result.Events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
    let primary = traces |> List.find (fun trace -> trace.Action.ActorId = "v")
    eq useUltimate primary.IsArea
    eq (if useUltimate then 8750 else 7500) result.State.Units["b"].Hp
    eq (if useUltimate then 9375 else 10000) result.State.Units["c"].Hp
    eq (if useUltimate then 8 else 9) result.State.Units["b"].WeaknessGauge.Value.Current
    eq (if useUltimate then 8 else 10) result.State.Units["c"].WeaknessGauge.Value.Current
    eq (if useUltimate then 8 else 0) result.State.Units["b"].ActionPoints
    eq (if useUltimate then 8 else 0) result.State.Units["c"].ActionPoints
    eq (if growth = 6 then 0 elif useUltimate then 6 else 3)
       (traces |> List.filter (fun trace -> trace.Action.Choice.SkillId = "answer") |> List.length)
