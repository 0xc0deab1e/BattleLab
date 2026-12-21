module BattleLab.Dsl.MidnightRushSkadiTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ "units/midnight-rush-skadi.battle"; "statuses/midnight-skadi-rush.battle"
      "statuses/midnight-skadi-passive-protection.battle"; "statuses/midnight-skadi-shield.battle";
      "statuses/midnight-skadi-counter.battle"; "statuses/midnight-skadi-entry-shield.battle"; "statuses/outerplane-silence.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("midnight-skadi-case.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/midnight-rush-skadi.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 85)>]
[<TestCase(2, 85)>]
[<TestCase(3, 80)>]
[<TestCase(4, 80)>]
[<TestCase(5, 75)>]
let hitAndHitUsesPerLevelPriorityAndIgnoresResistance (level: int) expected =
    let result = run (String.concat "\n" [
        "(unit dummy (stats (speed 80) (max_hp 1000) (resilience 9999)) (skill idle (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        $"  (fighter s midnight-rush-skadi blue (max_hp 400) (gauge 100) (levels (hit-and-hit {level})))"
        "  (fighter d dummy red (gauge 95))"
        "  (act s hit-and-hit d))" ])
    eq (Rational.ofInt expected) result.State.Units["d"].Gauge

[<TestCase(3, 75)>]
[<TestCase(5, 55)>]
let sweetieDriverChecksRushForEachEnemyAndStillRespectsPriorityImmunity (growth: int) expected =
    let result = run (String.concat "\n" [
        "(status ward (immunity gauge_reduction))"
        "(unit dummy (stats (speed 80) (max_hp 1000) (resilience 9999)) (skill idle (input_targets none)))"
        "(unit protected (stats (speed 80) (max_hp 1000)) (skill idle (input_targets none))"
        " (passive (trigger prep entered_battle owner 1 (targets self (apply ward)))))"
        "(scenario (seed 17) (max_turns 1)"
        $"  (fighter s midnight-rush-skadi blue (max_hp 400) (gauge 100) (growth {growth}))"
        "  (fighter e dummy red (gauge 95)) (fighter p protected red (gauge 95))"
        "  (act s sweetie-driver))" ])
    eq (Rational.ofInt expected) result.State.Units["e"].Gauge
    eq (Rational.ofInt 95) result.State.Units["p"].Gauge

[<TestCase(3, "attack", "true", 900)>]
[<TestCase(5, "attack", "true", 950)>]
[<TestCase(3, "periodic", "false", 950)>]
[<TestCase(5, "periodic", "false", 975)>]
let rushAndSweetieDriverInterceptSeparateDamageKinds (growth: int) (kind: string) (hit: string) expected =
    let result = run (String.concat "\n" [
        "(unit foe (stats (speed 80) (max_hp 1000)) (skill strike (input_targets enemies 1)"
        $" (effect direct (targets chosen (profile_damage {kind} {hit} false true 100)))))"
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter s midnight-rush-skadi blue (growth {growth}) (max_hp 1000) (damage_reduction 0%%))"
        " (fighter e foe red (gauge 100)) (act e strike s))" ])
    eq expected result.State.Units["s"].Hp

[<Test>]
let burstGrantsExtraTurnAndFollowUpUsesLowestCurrentHp () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/midnight-skadi-rush-loop.battle")) |> run
    let caster = result.State.Units["s"]
    eq 0 caster.ActionPoints
    eq 3 caster.Cooldowns["catch-me-if-you-can"]
    eq 1 caster.Cooldowns["sweetie-driver"]
    eq (Some 3) caster.Statuses["midnight-skadi-rush"].Head.RemainingTurns
    eq (Rational.ofInt 55) result.State.Units["high"].Gauge
    eq (Rational.ofInt 5) result.State.Units["low"].Gauge
    let skills = result.Events |> List.choose (function
        | SkillUsed trace -> Some(trace.Action.Choice.SkillId, trace.Action.Kind, trace.Action.Choice.Targets)
        | _ -> None)
    eq [("sweetie-driver", Selected, []); ("catch-me-if-you-can", Selected, ["high"]); ("hit-and-hit", FollowUp, ["low"])] skills
    let protectedFollowUp =
        result.Events |> List.exists (function
            | DamageResolved row when row.Context.TargetId = "low" && row.HpLost > 0 ->
                row.Context.Origin |> Option.exists (fun trace ->
                    trace.Action.Kind = FollowUp && trace.Action.Choice.SkillId = "hit-and-hit"
                    && row.Context.Profile.Policy.SuppressedResponses = Set.ofList [ SuppressCounter; SuppressRevenge; SuppressSwiftResponse ])
            | _ -> false)
    eq true protectedFollowUp

[<Test>]
let burstClearsAnUltimateThatActuallyHasCooldown () =
    let result = run (String.concat "\n" [
        "(unit dummy (stats (speed 80) (max_hp 10000)) (skill idle (input_targets none)))"
        "(scenario (seed 17) (max_turns 3)"
        " (fighter s midnight-rush-skadi blue (max_hp 400) (growth 5) (ap 175) (gauge 100))"
        " (fighter d dummy red)"
        " (act s catch-me-if-you-can d)"
        " (act s sweetie-driver (burst 3))"
        " (act s catch-me-if-you-can d))" ])
    let s3 = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "catch-me-if-you-can" -> Some trace.Action.Kind
        | _ -> None)
    eq [Selected; Selected] s3

[<TestCase(1, 0, 0, 2)>]
[<TestCase(1, 1, 100, 2)>]
[<TestCase(1, 2, 150, 2)>]
[<TestCase(1, 3, 200, 2)>]
[<TestCase(2, 0, 0, 2)>]
[<TestCase(2, 1, 100, 2)>]
[<TestCase(2, 2, 150, 2)>]
[<TestCase(2, 3, 200, 2)>]
[<TestCase(3, 0, 0, 2)>]
[<TestCase(3, 1, 100, 2)>]
[<TestCase(3, 2, 150, 2)>]
[<TestCase(3, 3, 200, 2)>]
[<TestCase(4, 0, 0, 2)>]
[<TestCase(4, 1, 100, 2)>]
[<TestCase(4, 2, 150, 2)>]
[<TestCase(4, 3, 200, 2)>]
[<TestCase(5, 0, 0, 3)>]
[<TestCase(5, 1, 100, 3)>]
[<TestCase(5, 2, 150, 3)>]
[<TestCase(5, 3, 200, 3)>]
let sweetieDriverGrantsBarrierAndCounterAtEveryRankAndBurst level burst cost duration =
    let choice = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
    (unit waiting (stats (speed 1) (max_hp 9000)) (skill wait (input_targets none)))
    (scenario (seed 33) (max_turns 1)
      (fighter s midnight-rush-skadi blue (gauge 100) (growth 5) (max_hp 2000) (ap {cost})
        (levels (sweetie-driver {level})))
      (fighter e waiting red)
      (act s sweetie-driver {choice}))
    """
    let statuses = result.State.Units["s"].Statuses
    eq (Rational.ofInt 400) statuses["midnight-skadi-shield"].Head.Value
    eq (Some duration) statuses["midnight-skadi-shield"].Head.RemainingTurns
    eq (Some duration) statuses["midnight-skadi-counter"].Head.RemainingTurns

[<Test>]
let sweetieDriverCountersTheActualAttackerOnce () =
    let result = run """
    (unit ambusher (stats (speed 80) (max_hp 2000)) (element fire)
      (skill hit (slot 1) (input_targets enemies 1) (effect twice (each chosen (attack_contact) (attack_contact)))))
    (scenario (seed 33) (max_turns 2)
      (fighter s midnight-rush-skadi blue (gauge 100) (growth 3) (max_hp 800) (critical_rate 0%) (damage_increase 0%))
      (fighter e ambusher red (gauge 99))
      (act s sweetie-driver)
      (act e hit s))
    """
    let counters = result.Events |> List.choose (function SkillUsed trace when trace.Action.Kind = Counter -> Some trace | _ -> None)
    eq [("s","hit-and-hit",["e"])] (counters |> List.map (fun trace -> trace.Action.ActorId,trace.Action.Choice.SkillId,trace.Action.Choice.Targets))
    let counterDamage = result.Events |> List.choose (function
        | DamageResolved row when row.Context.TargetId = "e" &&
                                  (row.Context.Origin |> Option.exists (fun a -> a.Action.Kind = Counter)) -> Some row.HpLost
        | _ -> None)
    // A Fire-on-Fire Lv1 counter still receives the single 1.2 multiplier.
    eq [276] counterDamage

[<TestCase(799, 1)>]
[<TestCase(800, 2)>]
[<TestCase(801, 2)>]
let ultimateShortensOnlyLowerMaxHpTargetBeforeAttack maxHp expected =
    let result = run $"""
    (status armor (category buff) (duration owner_turn_end 2))
    (unit enemy (stats (speed 1) (max_hp 800) (resilience 99999))
      (skill idle (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply armor)))))
    (scenario (seed 33) (max_turns 1)
      (fighter s midnight-rush-skadi blue (gauge 100) (growth 3) (max_hp 800) (critical_rate 0%%))
      (fighter target enemy red (max_hp {maxHp}))
      (act s catch-me-if-you-can target))
    """
    eq (Some expected) result.State.Units["target"].Statuses["armor"].Head.RemainingTurns
    let reduced = result.Events |> List.tryFindIndex (function StatusDurationReduced("target", "armor", _, _) -> true | _ -> false)
    if expected = 1 then
        let attack = result.Events |> List.findIndex (function DamageResolved row when row.Context.TargetId = "target" -> true | _ -> false)
        eq true (reduced |> Option.exists (fun i -> i < attack))
    else eq None reduced

[<TestCase(5,false)>]
[<TestCase(6,true)>]
let entryBarrierIsRestrictedToSixStars growth applies =
    let result = run $"""
    (unit helper (stats (speed 1) (max_hp 2000)) (skill wait (input_targets none)))
    (scenario (seed 33) (max_turns 1)
      (fighter s midnight-rush-skadi blue (growth {growth}) (max_hp 800))
      (fighter actor helper blue (gauge 100))
      (fighter e helper red)
      (act actor wait))
    """
    let status = Map.tryFind "midnight-skadi-entry-shield" result.State.Units["s"].Statuses
    eq applies (Option.isSome status)
    status |> Option.iter (fun xs ->
        eq (Some 1) xs.Head.RemainingTurns
        eq (Rational.ofInt 160) xs.Head.Value)

[<TestCase(1,0,115)>]
[<TestCase(2,0,125)>]
[<TestCase(3,0,135)>]
[<TestCase(4,0,145)>]
[<TestCase(5,0,165)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element neutral)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor midnight-rush-skadi blue (gauge 100) (growth 3) (ap 300) (attack 777) (max_hp 400)
        (critical_rate 0%%) (damage_increase 0%%) (levels (hit-and-hit {level})))
      (fighter enemy coefficient-dummy red )
       (act actor hit-and-hit {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "hit-and-hit")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,113)>]
[<TestCase(2,0,123)>]
[<TestCase(3,0,123)>]
[<TestCase(4,0,133)>]
[<TestCase(5,0,143)>]
[<TestCase(1,1,129)>]
[<TestCase(5,1,164)>]
[<TestCase(1,2,163)>]
[<TestCase(5,2,207)>]
[<TestCase(1,3,163)>]
[<TestCase(5,3,207)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element neutral)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor midnight-rush-skadi blue (gauge 100) (growth 5) (ap 300) (attack 777) (max_hp 400)
        (critical_rate 0%%) (damage_increase 0%%) (levels (sweetie-driver {level})))
      (fighter enemy coefficient-dummy red )
       (act actor sweetie-driver {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "sweetie-driver")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,540)>]
[<TestCase(2,0,560)>]
[<TestCase(3,0,560)>]
[<TestCase(4,0,580)>]
[<TestCase(5,0,620)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element neutral)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor midnight-rush-skadi blue (gauge 100) (growth 3) (ap 300) (attack 777) (max_hp 400)
        (critical_rate 0%%) (damage_increase 0%%) (levels (catch-me-if-you-can {level})))
      (fighter enemy coefficient-dummy red )
       (act actor catch-me-if-you-can {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "catch-me-if-you-can")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<Test>]
let sweetieDriverHasPermanentAttackAdvantageWithoutRushOrGrowth () =
    let elements = ["fire"; "water"; "earth"; "light"; "dark"; "neutral"]
    let foes =
        elements |> List.map (fun e ->
            $"(unit foe-{e} (element {e}) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))")
        |> String.concat "\n"
    let fighters = elements |> List.map (fun e -> $"(fighter {e} foe-{e} red)") |> String.concat "\n"
    let result = run $"""
    {foes}
    (scenario (seed 17) (max_turns 1)
      (fighter s midnight-rush-skadi blue (growth 3) (gauge 100) (max_hp 400)
        (critical_rate 0%%) (damage_increase 0%%))
      {fighters}
      (act s sweetie-driver))
    """
    let skadi = result.State.Units["s"]
    eq false (Map.containsKey "midnight-skadi-rush" skadi.Statuses)
    eq Fire (EffectiveStats.element skadi)
    for e in elements do
        // Base Lv1: (400 × 25%) × 1.13; advantage × 1.2, truncated once.
        eq (if e = "neutral" then 113 else 135) (10000 - result.State.Units[e].Hp)

[<TestCase("earth", false, 4, 0, 10)>]
[<TestCase("fire", false, 4, 0, 0)>]
[<TestCase("fire", true, 4, 0, 10)>]
[<TestCase("fire", true, 0, 0, 0)>]
[<TestCase("fire", true, 5, 10, 15)>]
[<TestCase("fire", true, 6, 9, 20)>]
[<TestCase("earth", true, 6, 10, 30)>]
let tacticiansCharmPaysOnceAtSkadisAttackStart element forced stars (enhancement: int) expectedAp =
    let gear = if stars = 0 then "" else $"(equipment (talisman-tacticians-charm (stars {stars}) (enhancement {enhancement})))"
    let scenario = $"""
    (unit foe (element {element}) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s midnight-rush-skadi blue (growth 3) (gauge 100) (max_hp 400) (ap 50) (max_ap 120)
        (critical_rate 0%%) (damage_increase 0%%) {gear})
      (fighter d foe red)
      (act s sweetie-driver))
    """
    // Keep the authored skill and its hits identical. Remove only forced affinity in the natural controls.
    let documents =
        pack |> List.map (fun (name, source) ->
            if not forced && name = "statuses/midnight-skadi-passive-protection.battle" then
                name, source.Replace("(attack_element_advantage all)", "")
            else name, source)
    let talisman = "equipment/talisman-tacticians-charm.battle"
    let result =
        (talisman, File.ReadAllText(Path.Combine(root, talisman))) :: ("skadi-tactician.battle", scenario) :: documents
        |> ChainPackFixtures.load |> ok |> Scenario.run |> ok
    eq (if forced || element = "earth" then 135 else 113) (10000 - result.State.Units["d"].Hp)
    eq (50 + expectedAp) result.State.Units["s"].ActionPoints
    let skillStart, firstDamage, payments =
        let indexed = List.indexed result.Events
        let start = indexed |> List.pick (function i, SkillUsed trace when trace.Action.ActorId = "s" -> Some i | _ -> None)
        let damage = indexed |> List.pick (function i, DamageResolved row when row.Context.TargetId = "d" -> Some i | _ -> None)
        let payments = indexed |> List.choose (function i, ActionPointsChanged("s", before, after) -> Some(i, before, after) | _ -> None)
        start, damage, payments
    if expectedAp = 0 then eq [] payments
    else
        let index, before, after = List.exactlyOne payments
        eq 50 before
        eq (50 + expectedAp) after
        eq true (skillStart < index && index < firstDamage)

[<TestCase(1, false, 2000)>]
[<TestCase(1, true, 2300)>]
[<TestCase(4, true, 2300)>]
[<TestCase(5, true, 2500)>]
let ultimateAddsOnlyTheRawBossRateForTheCurrentSkillLevel level boss rate =
    let tag = if boss then "(combat_tags boss)" else ""
    let result = run $"""
      (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element fire) {tag}
        (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter s midnight-rush-skadi blue (growth 3) (max_hp 400) (gauge 100)
          (critical_rate 0%%) (damage_increase 0%%) (levels (catch-me-if-you-can {level})))
        (fighter x foe red (weakness_gauge 10))
        (act s catch-me-if-you-can x))"""
    let factor = (Map.ofList [1,2700; 4,2900; 5,3100])[level]
    let damage = result.Events |> List.choose (function
        | DamageResolved row when row.Context.Origin |> Option.exists (fun origin ->
            origin.Action.Choice.SkillId = "catch-me-if-you-can") -> Some row.Context.Requested
        | _ -> None) |> List.exactlyOne
    let input =
        { AttackStat = 100I; SkillFactor = bigint factor; HitFactor = 1000I; Defense = 900I
          PiercePowerRate = 0I; FlatPiercePower = 0I; DamageRate = bigint (rate:int)
          ElementRate = 1200I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    let hits = [(50I,3);(40I,3);(60I,5);(80I,3);(190I,1)]
               |> List.map (fun (f,n) -> {input with HitFactor=f},n)
    eq (QuantifiedDamage.calculateClip input hits).RequestedDamage (bigint damage)
    eq (if level = 1 then 8 else 7) result.State.Units["x"].WeaknessGauge.Value.Current
