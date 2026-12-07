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
      "statuses/midnight-skadi-passive-protection.battle"; "statuses/outerplane-silence.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = Dsl.loadMany (("midnight-skadi-case.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 85)>]
[<TestCase(2, 85)>]
[<TestCase(3, 80)>]
[<TestCase(4, 80)>]
[<TestCase(5, 75)>]
let hitAndHitUsesPerLevelPriorityAndIgnoresResistance (level: int) expected =
    let result = run (String.concat "\n" [
        "(unit dummy (stats (speed 80) (max_hp 1000) (resilience 9999)) (skill idle (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        $"  (fighter s midnight-rush-skadi blue (gauge 100) (levels (hit-and-hit {level})))"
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
        $"  (fighter s midnight-rush-skadi blue (gauge 100) (growth {growth}))"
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
            | UnquantifiedAttackHit(trace, "low", true) -> trace.Action.Choice.SkillId = "hit-and-hit"
            | _ -> false)
    eq true protectedFollowUp

[<Test>]
let burstClearsAnUltimateThatActuallyHasCooldown () =
    let result = run (String.concat "\n" [
        "(unit dummy (stats (speed 80) (max_hp 1000)) (skill idle (input_targets none)))"
        "(scenario (seed 17) (max_turns 3)"
        " (fighter s midnight-rush-skadi blue (growth 5) (ap 175) (gauge 100))"
        " (fighter d dummy red)"
        " (act s catch-me-if-you-can d)"
        " (act s sweetie-driver (burst 3))"
        " (act s catch-me-if-you-can d))" ])
    let s3 = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "catch-me-if-you-can" -> Some trace.Action.Kind
        | _ -> None)
    eq [Selected; Selected] s3
