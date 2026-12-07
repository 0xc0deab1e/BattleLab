module BattleLab.Dsl.RyuLionTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/ryu-lion.battle"; "statuses/outerplane-speed-up.battle"; "statuses/mystic-sage-ame-growth-speed.battle" ]
    |> List.map read
let private run source = Dsl.loadMany (("ryu-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit ryu-fixture (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
let private cooldown key (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind key |> Option.defaultValue 0
let private speedBuff (unit: BattleUnit) = unit.Statuses.ContainsKey "outerplane-speed-up"
let private growthSpeed (unit: BattleUnit) = unit.Statuses["mystic-sage-ame-growth-speed"].Head.Stacks

[<TestCase(1, 2, true, 3)>]
[<TestCase(2, 2, true, 3)>]
[<TestCase(3, 1, true, 3)>]
[<TestCase(4, 0, false, 3)>]
[<TestCase(5, 0, true, 1)>]
let surgeFollowsUpOnFastestWithIndependentAllyRolls level ct ownerSpeed (draws: int) =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 1)"
          sprintf " (fighter r ryu-lion blue (gauge 100) (levels (surge %d) (aero-mana %d)))" level level
          " (fighter a ryu-fixture blue)"
          " (fighter slow ryu-fixture red (speed 80))"
          " (fighter fast ryu-fixture red (speed 120))"
          " (act r surge slow))" ]
        |> String.concat "\n"
    let result = run source
    let state = result.State.Units
    let uses = result.Events |> List.choose (function SkillUsed t -> Some(t.Action.Kind, t.Action.Choice.SkillId, t.Action.Choice.Targets) | _ -> None)
    eq [(Selected, "surge", ["slow"]); (FollowUp, "aero-mana", ["fast"])] uses
    eq ct (cooldown "aero-mana" state["r"])
    eq ownerSpeed (speedBuff state["r"])
    eq true (speedBuff state["a"])
    eq (bigint draws) result.State.Random.DrawCount

[<TestCase(1, 10, 4)>]
[<TestCase(3, 10, 3)>]
[<TestCase(4, 10, 3)>]
[<TestCase(5, 20, 3)>]
let luminousWindGrantsEachAllyPriorityAtItsLevel level points ct =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 1)"
          sprintf " (fighter r ryu-lion blue (gauge 100) (levels (luminous-wind %d)))" level
          " (fighter a ryu-fixture blue)"
          " (fighter e ryu-fixture red)"
          " (act r luminous-wind e))" ]
        |> String.concat "\n"
    let result = run source
    let state = result.State.Units
    eq (Rational.ofInt points) state["r"].Gauge
    eq (Rational.ofInt points) state["a"].Gauge
    eq (Rational.ofInt 0) state["e"].Gauge
    eq ct (cooldown "luminous-wind" state["r"])

[<Test>]
let registeredBurstUsesAPAndKeepsIndependentFollowUp () =
    let result = run (read "scenarios/ryu-lion-rampaging-strike.battle" |> snd)
    eq 25 result.State.Units["r"].ActionPoints
    eq (Rational.ofInt 100) result.State.Units["r"].Gauge
    eq 1 (growthSpeed result.State.Units["r"])
    eq 1 (growthSpeed result.State.Units["a"])
    eq true (speedBuff result.State.Units["a"])
    eq false (result.State.Units["fast"].Statuses.ContainsKey "mystic-sage-ame-growth-speed")

[<Test>]
let growthSpeedCapsAtFiveStacks () =
    let source =
        ([ dummy; "(scenario (seed 97) (max_turns 6)"
           " (fighter r ryu-lion blue (growth 4) (gauge 100) (levels (aero-mana 5)))"
           " (fighter a ryu-fixture blue)"
           " (fighter e ryu-fixture red)" ]
         @ List.replicate 5 " (act r surge e)"
         @ [" (act r surge e))"])
        |> String.concat "\n"
    let result = run source
    eq 5 (growthSpeed result.State.Units["r"])
    eq 5 (growthSpeed result.State.Units["a"])


[<TestCase(1, 2)>]
[<TestCase(5, 3)>]
let surgeCooldownReductionIsOutcomeOfItsLevelChance level ct =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 2)"
          sprintf " (fighter r ryu-lion blue (gauge 100) (levels (surge %d) (aero-mana 5)))" level
          " (fighter e ryu-fixture red)"
          " (act r luminous-wind e)"
          " (act r surge e))" ]
        |> String.concat "\n"
    let result = run source
    eq ct (cooldown "luminous-wind" result.State.Units["r"])

[<TestCase(5, false)>]
[<TestCase(6, true)>]
let sixStarAddsEntrySpeedButBothGetEntryAP growth expected =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 1)"
          sprintf " (fighter r ryu-lion blue (growth %d) (gauge 100))" growth
          " (fighter e ryu-fixture red)"
          " (act r luminous-wind e))" ]
        |> String.concat "\n"
    let result = run source
    eq 25 result.State.Units["r"].ActionPoints
    eq expected (result.Events |> List.exists (function StatusApplied("r", "outerplane-speed-up", _) -> true | _ -> false))
