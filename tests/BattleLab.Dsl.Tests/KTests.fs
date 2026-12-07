module BattleLab.Dsl.KTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for name in ["units/k.battle"; "statuses/outerplane-taunt.battle";
                   "statuses/outerplane-attack-down.battle"; "statuses/k-growth-damage-reduction.battle"] do
        yield name, File.ReadAllText(Path.Combine(root, name)) ]
let private parse source = Dsl.loadMany (("k-fixture.battle", source) :: pack) |> ok
let private run source = parse source |> Scenario.run |> ok

let private fixture = """
(status boon-1 (category buff) (duration owner_turn_end 3))
(status boon-2 (category buff) (duration owner_turn_end 3))
(unit reserve (stats (speed 70) (max_hp 1000))
 (skill support (slot 1) (input_targets enemies 1)
  (effect strike (targets chosen (attack_contact)))))
(unit foe (stats (speed 80) (max_hp 1000))
 (skill basic (slot 1) (input_targets enemies 1))
 (skill special (slot 2) (input_targets none))
 (passive (trigger ready entered_battle owner 1
   (each self (apply boon-1) (apply boon-2)))))
"""

[<TestCase(1, 2, 80, 1)>]
[<TestCase(2, 3, 120, 1)>]
[<TestCase(3, 5, 160, 2)>]
let burstCallsDocumentedCountAgainstOriginalTarget tier growth cost copies =
    let ally2 = if copies = 2 then "(fighter b reserve blue)" else ""
    let source = String.concat "\n" [
        fixture
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter k1 k blue (growth {growth}) (gauge 100) (ap {cost}))"
        $" (fighter a reserve blue) {ally2} (fighter e foe red)"
        $" (act k1 sliding-uppercut (burst {tier}) e))" ]
    let result = run source
    let assists =
        result.Events |> List.choose (function SkillUsed trace when trace.Action.Kind = Assist -> Some trace.Action.Choice | _ -> None)
    eq copies assists.Length
    for action in assists do
        eq ["e"] action.Targets
        eq "support" action.SkillId
    eq 0 result.State.Units["k1"].ActionPoints
    eq 2 result.State.Units["k1"].Cooldowns["sliding-uppercut"]

[<TestCase("", 2)>]
[<TestCase("(equipment k-ee)", 1)>]
[<TestCase("(equipment k-ee k-ee-plus10)", 0)>]
let equipmentRemovesOneOrTwoBuffsWithoutDoubleApplication gear remaining =
    let source = String.concat "\n" [
        fixture
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter k1 k blue (gauge 100) (effectiveness 999) {gear})"
        " (fighter e foe red) (act k1 sliding-uppercut e))" ]
    let result = run source
    let buffs = ["boon-1"; "boon-2"] |> List.filter result.State.Units["e"].Statuses.ContainsKey
    eq remaining buffs.Length

[<Test>]
let ragingStormWeakensEachEnemy () =
    let source = fixture + """
(scenario (seed 17) (max_turns 1)
 (fighter k1 k blue (gauge 100) (levels (raging-storm 5)) (effectiveness 999))
 (fighter e foe red) (fighter f foe red)
 (act k1 raging-storm))
"""
    let result = run source
    for id in ["e"; "f"] do
        eq (Some 2) result.State.Units[id].Statuses["outerplane-attack-down"].Head.RemainingTurns
    eq 2 result.State.Units["k1"].Cooldowns["raging-storm"]

[<Test>]
let successfulTauntConstrainsBasicAndSourceForOneTurn () =
    let scenario seed action =
        String.concat "\n" [
            fixture
            $"(scenario (seed {seed}) (max_turns 2)"
            " (fighter k1 k blue (gauge 100) (effectiveness 999) (levels (sliding-uppercut 5)))"
            " (fighter a reserve blue) (fighter e foe red (gauge 99))"
            $" (act k1 sliding-uppercut e) {action})" ]
    let tauntApplied result =
        result.Events |> List.exists (function StatusApplied("e", "outerplane-taunt", _) -> true | _ -> false)
    let seed =
        [0..31] |> List.find (fun n -> scenario n "(act e basic k1)" |> run |> tauntApplied)
    let result = scenario seed "(act e basic k1)" |> run
    eq false (result.State.Units["e"].Statuses.ContainsKey "outerplane-taunt")
    for bad in ["(act e basic a)"; "(act e special)"] do
        match scenario seed bad |> parse |> Scenario.run with
        | Error _ -> ()
        | Ok _ -> Assert.Fail("Taunt allowed an alternate target or nonbasic skill.")
