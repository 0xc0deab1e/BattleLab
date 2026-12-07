module BattleLab.Dsl.CoreFusionVeronicaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for name in ["units/core-fusion-veronica.battle"; "statuses/outerplane-taunt.battle";
                   "statuses/outerplane-defense-up.battle"; "statuses/outerplane-effectiveness-up.battle";
                   "statuses/outerplane-attack-down.battle"; "statuses/outerplane-critical-damage-up.battle";
                   "statuses/cf-veronica-growth-reduction.battle"; "statuses/cf-veronica-attack-down-short.battle"] do
        yield name, File.ReadAllText(Path.Combine(root, name)) ]
let private run lines =
    let source = String.concat "\n" lines
    Dsl.loadMany (("cf-veronica-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private helpers = """
(status case-buff-one (category buff) (duration owner_turn_end 3))
(status case-buff-two (category buff) (duration owner_turn_end 3))
(unit ally (stats (speed 70) (max_hp 1000))
 (skill ally-strike (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
(unit foe (stats (speed 80) (max_hp 1000) (resilience 9999))
 (skill basic (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact))))
 (passive (trigger ready entered_battle owner 1 (each self (apply case-buff-one) (apply case-buff-two)))))
"""

[<TestCase(2, 90, 1)>]
[<TestCase(3, 120, 2)>]
let burstIgnoresResilienceAndRetainsOriginalAssistTarget rank ap count =
    let result = run [
        helpers
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter v core-fusion-veronica blue (growth 5) (gauge 100) (ap {ap}) (levels (resolute-command 5)))"
        " (fighter a ally blue (attack 400)) (fighter b ally blue (attack 200)) (fighter e foe red)"
        $" (act v resolute-command (burst {rank}) e))" ]
    let assists = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = Assist -> Some(trace.Action.ActorId, trace.Action.Choice.Targets)
        | _ -> None)
    eq count assists.Length
    eq ["e"] (snd assists.Head)
    eq "a" (fst assists.Head)
    eq 0 result.State.Units["v"].ActionPoints
    eq (Some 1) result.State.Units["e"].Statuses["outerplane-taunt"].Head.RemainingTurns

[<TestCase(1, 1, 2)>]
[<TestCase(3, 0, 2)>]
[<TestCase(5, 0, 3)>]
let kingdomSwordStripAndDuration level remaining duration =
    let result = run [
        helpers
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter v core-fusion-veronica blue (gauge 100) (levels (guardian-sword-of-the-kingdom {level})))"
        " (fighter a ally blue) (fighter e foe red) (fighter f foe red)"
        " (act v guardian-sword-of-the-kingdom))" ]
    for id in ["e"; "f"] do
        let buffs = ["case-buff-one"; "case-buff-two"] |> List.filter result.State.Units[id].Statuses.ContainsKey
        eq remaining buffs.Length
    eq (Some duration) result.State.Units["a"].Statuses["outerplane-defense-up"].Head.RemainingTurns
    eq (Some duration) result.State.Units["v"].Statuses["outerplane-effectiveness-up"].Head.RemainingTurns
    eq 4 result.State.Units["v"].Cooldowns["guardian-sword-of-the-kingdom"]

[<Test>]
let swordDestroyerCountersFastestEnemyRatherThanOriginalAttacker () =
    let result = run [
        helpers
        "(scenario (seed 17) (max_turns 1)"
        " (fighter v core-fusion-veronica blue (levels (sword-destroyer 5)))"
        " (fighter attacker foe red (gauge 100) (speed 90))"
        " (fighter fastest foe red (speed 160))"
        " (act attacker basic v))" ]
    let counters = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = Counter -> Some(trace.Action.Choice.SkillId, trace.Action.Choice.Targets)
        | _ -> None)
    eq [("sword-destroyer", ["fastest"])] counters
