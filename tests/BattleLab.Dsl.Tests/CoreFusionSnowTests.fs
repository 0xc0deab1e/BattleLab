module BattleLab.Dsl.CoreFusionSnowTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ read "units/core-fusion-snow.battle"; read "statuses/outerplane-freeze.battle"
      read "statuses/outerplane-speed-up.battle" ]
let private dummy =
    "(unit frost-target (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
let private run lines =
    let source = String.concat "\n" (dummy :: lines)
    Dsl.loadMany (("fusion-snow-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private frozen (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind "outerplane-freeze" |> Option.bind (fun rows -> rows.Head.RemainingTurns)
let private contacts skill result =
    result.Events |> List.choose (function
        | UnquantifiedAttackHit(trace, id, _) when trace.Action.Choice.SkillId = skill -> Some id
        | _ -> None)

[<TestCase(1, "fire", 15, 60)>]
[<TestCase(2, "water", 5, 60)>]
[<TestCase(3, "fire", 15, 80)>]
[<TestCase(4, "water", 5, 80)>]
[<TestCase(5, "fire", 25, 100)>]
[<TestCase(5, "water", 15, 100)>]
let arrowUsesRankedChanceAndElementalMagnitude (level: int) (element: string) reduction odds =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $"(fighter s core-fusion-snow blue (growth 5) (gauge 100) (effectiveness 999) (levels (icicle-arrow {level})))"
        $"(fighter e frost-target red (element {element}) (gauge 70))"
        "(act s icicle-arrow e))" ]
    let checks = result.Events |> List.choose (function
        | EffectApplicationChecked check when check.Kind = GaugeReduction -> Some check
        | _ -> None)
    eq 1 checks.Length
    eq (Some (Rational.ofDecimal (decimal odds / 100m))) checks.Head.ActivationRate
    let expected = if checks.Head.Result = PassedApplication then 70 - reduction else 70
    eq (Rational.ofInt expected) result.State.Units["e"].Gauge

[<TestCase(1, 5, 0, false)>]
[<TestCase(3, 6, 1, false)>]
[<TestCase(5, 5, 2, false)>]
[<TestCase(5, 5, 2, true)>]
let snowBreakKeepsGrowthApAndImmunity level growth burst immune =
    let cost = if burst = 0 then 0 elif burst = 1 then 80 else 120
    let ap = if growth = 6 then max 0 (cost - 25) else cost
    let immunity = if immune then "(immunity outerplane-freeze)" else ""
    let action = if burst = 0 then "(act s snow-break e))" else $"(act s snow-break (burst {burst}) e))"
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $"(fighter s core-fusion-snow blue (growth {growth}) (gauge 100) (ap {ap}) (levels (snow-break {level})))"
        $"(fighter e frost-target red (resilience 999) {immunity})"
        action ]
    eq 0 result.State.Units["s"].ActionPoints
    eq (Rational.ofInt (if level = 5 then 20 else 10)) result.State.Units["s"].Gauge
    eq (if level >= 3 then 2 else 3) result.State.Units["s"].Cooldowns["snow-break"]
    eq (if burst >= 2 && not immune then Some 2 else None) (frozen result.State.Units["e"])

[<TestCase(1, "fire", 1, 4, 60)>]
[<TestCase(3, "water", 1, 3, 70)>]
[<TestCase(5, "fire", 2, 3, 60)>]
let glacialRainAppliesSpeedAndRankedFreeze (level: int) (element: string) duration cooldown gauge =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $"(fighter s core-fusion-snow blue (growth 5) (gauge 100) (effectiveness 999) (levels (glacial-rain {level})))"
        $"(fighter e frost-target red (element {element}) (gauge 70))"
        "(act s glacial-rain e))" ]
    eq (Some duration) (frozen result.State.Units["e"])
    eq (Rational.ofInt gauge) result.State.Units["e"].Gauge
    eq cooldown result.State.Units["s"].Cooldowns["glacial-rain"]
    eq (Some 1) result.State.Units["s"].Statuses["outerplane-speed-up"].Head.RemainingTurns
    let speed = result.Events |> List.findIndex (function StatusApplied("s", "outerplane-speed-up", _) -> true | _ -> false)
    let hit = result.Events |> List.findIndex (function UnquantifiedAttackHit(_, "e", _) -> true | _ -> false)
    Assert.That(speed, Is.LessThan hit)

[<Test>]
let aoeBurstClearsAnActiveUltimateAndInheritsBypass () =
    let result = run [
        "(scenario (seed 17) (max_turns 2)"
        "(fighter s core-fusion-snow blue (growth 5) (gauge 100) (ap 160) (levels (snow-break 5)))"
        "(fighter f frost-target red (element fire) (resilience 999))"
        "(fighter w frost-target red (element water) (resilience 999))"
        "(act s glacial-rain f)"
        "(act s snow-break (burst 3)))" ]
    eq ["f"; "w"] (contacts "snow-break" result |> List.sort)
    eq (Some 2) (frozen result.State.Units["f"])
    eq (Some 2) (frozen result.State.Units["w"])
    eq 0 (result.State.Units["s"].Cooldowns |> Map.tryFind "glacial-rain" |> Option.defaultValue 0)
    eq 0 result.State.Units["s"].ActionPoints
    eq (Rational.ofInt 40) result.State.Units["s"].Gauge
