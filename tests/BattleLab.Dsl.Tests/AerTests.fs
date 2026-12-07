module BattleLab.Dsl.AerTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ "units/aer.battle"; "statuses/outerplane-critical-up.battle"; "statuses/aer-growth-critical-damage.battle" ]
    |> List.map read
let private run source =
    Dsl.loadMany (("aer-test.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 20, 3)>]
[<TestCase(2, 25, 3)>]
[<TestCase(3, 25, 2)>]
[<TestCase(5, 30, 2)>]
let beachDispelsEvenAtHighResilienceAndGainsGaugeOnlyWhileCriticalBuffed level gauge cooldown =
    let scenario = String.concat "\n" [
        "(status test-buff (category buff))"
        "(status test-protected (category buff) (dispellable false))"
        "(status test-debuff (category debuff))"
        "(unit fixture-ally (stats (speed 80) (max_hp 1000)) (skill idle (input_targets none))"
        "  (passive (trigger prep entered_battle owner 1 (targets other_allies (apply outerplane-critical-up)))))"
        "(unit fixture-foe (stats (speed 80) (max_hp 1000) (resilience 9999)) (skill idle (input_targets none))"
        "  (passive (trigger prepare entered_battle owner 1 (each self (apply test-buff) (apply test-protected) (apply test-debuff)))))"
        "(scenario (seed 17) (max_turns 1)"
        $"  (fighter a aer blue (gauge 100) (levels (to-the-beach {level})))"
        "  (fighter s fixture-ally blue) (fighter e fixture-foe red)"
        "  (act a to-the-beach e))"
    ]
    let result = run scenario
    let a = result.State.Units["a"]
    let e = result.State.Units["e"]
    eq (Rational.ofInt gauge) a.Gauge
    eq cooldown a.Cooldowns["to-the-beach"]
    eq false (Map.containsKey "test-buff" e.Statuses)
    eq true (Map.containsKey "test-protected" e.Statuses)
    eq true (Map.containsKey "test-debuff" e.Statuses)

[<TestCase("", true)>]
[<TestCase("(apply test-buff)", false)>]
[<TestCase("(apply test-debuff)", true)>]
let surfingExtraTurnDependsOnAnyBuffNotDebuffs grant expected =
    let scenario = String.concat "\n" [
        "(status test-buff (category buff))"
        "(status test-debuff (category debuff))"
        "(unit fixture-foe (stats (speed 80) (max_hp 1000)) (skill idle (input_targets none))"
        $"  (passive (trigger prep entered_battle owner 1 (each self {grant} (sequence)))))"
        "(scenario (seed 17) (max_turns 1)"
        "  (fighter a aer blue (gauge 100)) (fighter e fixture-foe red)"
        "  (act a gone-surfing e))"
    ]
    let result = run scenario
    eq (if expected then Some "a" else None) result.State.ExtraTurn
    eq 4 result.State.Units["a"].Cooldowns["gone-surfing"]

[<Test>]
let burstThreeResetsSurfingAndConsumesExactly160Ap () =
    let name = "scenarios/aer-surfing-loop.battle"
    let result = run (File.ReadAllText(Path.Combine(root, name)))
    let a = result.State.Units["a"]
    eq 0 a.ActionPoints
    eq 0 (Map.tryFind "gone-surfing" a.Cooldowns |> Option.defaultValue 0)
    eq 3 a.Cooldowns["to-the-beach"]
    eq (Rational.ofInt 0) a.Gauge
