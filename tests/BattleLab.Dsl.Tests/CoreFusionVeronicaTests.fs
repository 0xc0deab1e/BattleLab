module BattleLab.Dsl.CoreFusionVeronicaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for name in ["units/core-fusion-veronica.battle"; "statuses/cf-veronica-turn-barrier.battle"; "statuses/outerplane-taunt.battle";
                   "statuses/outerplane-defense-up.battle"; "statuses/outerplane-effectiveness-up.battle";
                   "statuses/outerplane-attack-down.battle"; "statuses/outerplane-critical-damage-up.battle";
                   "statuses/cf-veronica-growth-reduction.battle"; "statuses/cf-veronica-attack-down-short.battle"] do
        yield name, File.ReadAllText(Path.Combine(root, name)) ]
let private run lines =
    let source = String.concat "\n" lines
    BattleLab.Dsl.ChainPackFixtures.load (("cf-veronica-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private helpers = """
(status case-buff-one (category buff) (duration owner_turn_end 3))
(status case-buff-two (category buff) (duration owner_turn_end 3))
(unit ally (stats (speed 70) (max_hp 1000))
 (skill ally-strike (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
(unit foe (stats (speed 80) (max_hp 1000) (resilience 9999))
 (skill basic (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact))))
 (passive (trigger ready entered_battle owner 1 (each self (apply case-buff-one) (apply case-buff-two)))))
"""


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/core-fusion-veronica.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(2, 90, 1)>]
[<TestCase(3, 120, 2)>]
let burstIgnoresResilienceAndRetainsOriginalAssistTarget rank ap count =
    let result = run [
        helpers
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter v core-fusion-veronica blue (max_hp 500) (damage_increase 0%%) (critical_rate 0%%) (growth 5) (gauge 100) (ap {ap}) (levels (resolute-command 5)))"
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
        $" (fighter v core-fusion-veronica blue (max_hp 500) (damage_increase 0%%) (critical_rate 0%%) (gauge 100) (levels (guardian-sword-of-the-kingdom {level})))"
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
        " (fighter v core-fusion-veronica blue (max_hp 500) (damage_increase 0%) (critical_rate 0%) (levels (sword-destroyer 5)))"
        " (fighter attacker foe red (gauge 100) (speed 90))"
        " (fighter fastest foe red (speed 160))"
        " (act attacker basic v))" ]
    let counters = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = Counter -> Some(trace.Action.Choice.SkillId, trace.Action.Choice.Targets)
        | _ -> None)
    eq [("sword-destroyer", ["fastest"])] counters

[<TestCase(1,0,100)>]
[<TestCase(2,0,110)>]
[<TestCase(3,0,110)>]
[<TestCase(4,0,120)>]
[<TestCase(5,0,130)>]
[<TestCase(1,1,130)>]
[<TestCase(5,1,169)>]
[<TestCase(1,2,130)>]
[<TestCase(5,2,169)>]
[<TestCase(1,3,130)>]
[<TestCase(5,3,169)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-veronica blue (gauge 100) (growth 5) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (resolute-command {level})))
      (fighter enemy coefficient-dummy red )
       (act actor resolute-command {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,100)>]
[<TestCase(2,0,110)>]
[<TestCase(3,0,110)>]
[<TestCase(4,0,110)>]
[<TestCase(5,0,120)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-veronica blue  (growth 5) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (sword-destroyer {level})))
      (fighter enemy coefficient-dummy red (gauge 100))
       (act enemy tap actor))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,212)>]
[<TestCase(2,0,222)>]
[<TestCase(3,0,222)>]
[<TestCase(4,0,242)>]
[<TestCase(5,0,242)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-veronica blue (gauge 100) (growth 5) (ap 300) (attack 100) (max_hp 500)
        (critical_rate 0%%) (damage_increase 0%%) (levels (guardian-sword-of-the-kingdom {level})))
      (fighter enemy coefficient-dummy red )
       (act actor guardian-sword-of-the-kingdom {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,200)>]
[<TestCase(3,200)>]
[<TestCase(4,350)>]
[<TestCase(5,350)>]
let auditShieldAtOwnerTurnStartUsesCasterHpAndSharesCleanseTarget level expected =
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 2000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v core-fusion-veronica blue (growth 5) (gauge 100) (max_hp 1000) (hp 100)
        (levels (sword-destroyer {level})))
      (fighter a foe blue (hp 900))
      (fighter b foe blue (hp 300))
      (fighter e foe red)
      (act v resolute-command e))
    """
    let barrier = result.State.Units["b"].Statuses["cf-veronica-turn-barrier"].Head
    eq (Some 1) barrier.RemainingTurns
    eq (Rational.ofInt expected) barrier.Value
    for id in ["a";"v";"e"] do
        eq false (result.State.Units[id].Statuses.ContainsKey "cf-veronica-turn-barrier")
