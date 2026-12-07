module BattleLab.Dsl.SkadiTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ "units/skadi.battle"; "statuses/outerplane-attack-up.battle"
      "statuses/outerplane-critical-up.battle"; "statuses/outerplane-critical-damage-up.battle"
      "statuses/outerplane-effect-resistance.battle"; "statuses/outerplane-effectiveness-up.battle"
      "statuses/skadi-growth-damage.battle" ] |> List.map read
let private run source =
    Dsl.loadMany (("skadi-test.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(3, 3, 2)>]
[<TestCase(4, 2, 2)>]
[<TestCase(5, 2, 3)>]
let criticalPairUsesIndependentLevelBoundaries level cooldown turns =
    let scenario = String.concat "\n" [
        "(unit dummy (stats (speed 1) (max_hp 1000)) (skill idle (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        $"  (fighter s skadi blue (gauge 100) (levels (mid-range-acrobatic-shooting {level})))"
        "  (fighter a dummy blue)"
        "  (fighter e dummy red)"
        "  (act s mid-range-acrobatic-shooting e))" ]
    let result = run scenario
    for id in ["s"; "a"] do
        for status in ["outerplane-critical-up"; "outerplane-critical-damage-up"] do
            eq (Some turns) result.State.Units[id].Statuses[status].Head.RemainingTurns
    eq 0 result.State.Units["e"].Statuses.Count
    eq cooldown result.State.Units["s"].Cooldowns["mid-range-acrobatic-shooting"]

[<TestCase("", 25)>]
[<TestCase("(equipment skadi-ee)", 60)>]
[<TestCase("(equipment skadi-ee-plus10)", 75)>]
let arrowstormReducesOnlyAllyCooldownsAndReplacesGearAP gear expectedAp =
    let scenario = String.concat "\n" [
        "(unit ally (stats (speed 80) (max_hp 1000)) (skill reserve (input_targets none) (cooldown 5)))"
        "(unit foe (stats (speed 20) (max_hp 1000)) (skill wait (input_targets none)))"
        "(scenario (seed 17) (max_turns 2)"
        $"  (fighter s skadi blue (gauge 90) (growth 6) {gear} (levels (voltaic-arrowstorm 5)))"
        "  (fighter a ally blue (gauge 100))"
        "  (fighter e foe red)"
        "  (act a reserve)"
        "  (act s voltaic-arrowstorm))" ]
    let result = run scenario
    let skadi = result.State.Units["s"]
    let ally = result.State.Units["a"]
    eq expectedAp skadi.ActionPoints
    eq 3 skadi.Cooldowns["voltaic-arrowstorm"]
    eq 3 ally.Cooldowns["reserve"]
    eq (Some 3) ally.Statuses["outerplane-effect-resistance"].Head.RemainingTurns
    eq (Some 3) ally.Statuses["outerplane-effectiveness-up"].Head.RemainingTurns
    eq 2 ally.Statuses["skadi-growth-damage"].Head.Stacks
    eq 0 result.State.Units["e"].Statuses.Count

[<TestCase(1, 3, 60)>]
[<TestCase(2, 3, 90)>]
[<TestCase(3, 5, 120)>]
let closeRangeCarriesSingleAllyAssistAcrossBursts tier growth ap =
    let scenario = String.concat "\n" [
        "(unit helper (stats (speed 1) (max_hp 1000) (attack 5000)) (skill poke (slot 1) (input_targets enemies 1) (effect fixture-hit (targets chosen (profile_damage attack true false true 13))) (effect fixture-ap (targets self (ap 19)))))"
        "(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
        "(scenario (seed 17) (max_turns 1)"
        $"  (fighter s skadi blue (gauge 100) (growth {growth}) (ap {ap}) (levels (close-range-fire 5)))"
        "  (fighter a helper blue)"
        "  (fighter e dummy red)"
        $"  (act s close-range-fire (burst {tier}) e))" ]
    let result = run scenario
    eq 0 result.State.Units["s"].ActionPoints
    eq (Some 1) result.State.Units["a"].Statuses["outerplane-attack-up"].Head.RemainingTurns
    eq false (result.State.Units["s"].Statuses.ContainsKey "outerplane-attack-up")
    eq 19 result.State.Units["a"].ActionPoints
    eq 987 result.State.Units["e"].Hp
