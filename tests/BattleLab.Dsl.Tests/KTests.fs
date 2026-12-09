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
                   "statuses/outerplane-attack-down.battle"; "statuses/k-growth-damage-reduction.battle"; "statuses/k-burst-shield.battle"; "statuses/k-irregular-action.battle"] do
        yield name, File.ReadAllText(Path.Combine(root, name)) ]
let private parse source = BattleLab.Dsl.ChainPackFixtures.load (("k-fixture.battle", source) :: pack) |> ok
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


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/k.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 2, 80, 1)>]
[<TestCase(2, 3, 120, 1)>]
[<TestCase(3, 5, 160, 2)>]
let burstCallsDocumentedCountAgainstOriginalTarget tier growth cost copies =
    let ally2 = if copies = 2 then "(fighter b reserve blue)" else ""
    let source = String.concat "\n" [
        fixture
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter k1 k blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (gauge 100) (ap {cost}))"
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
        $" (fighter k1 k blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (effectiveness 999) {gear})"
        " (fighter e foe red) (act k1 sliding-uppercut e))" ]
    let result = run source
    let buffs = ["boon-1"; "boon-2"] |> List.filter result.State.Units["e"].Statuses.ContainsKey
    eq remaining buffs.Length

[<Test>]
let ragingStormWeakensEachEnemy () =
    let source = fixture + """
(scenario (seed 17) (max_turns 1)
 (fighter k1 k blue (attack 100) (critical_rate 0%) (damage_increase 0%) (gauge 100) (levels (raging-storm 5)) (effectiveness 999))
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
            " (fighter k1 k blue (attack 100) (critical_rate 0%) (damage_increase 0%) (gauge 100) (effectiveness 999) (levels (sliding-uppercut 5)))"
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

[<TestCase(1,0,96)>]
[<TestCase(2,0,106)>]
[<TestCase(3,0,106)>]
[<TestCase(4,0,116)>]
[<TestCase(5,0,126)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor k blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (shield-rush {level})))
      (fighter enemy coefficient-dummy red )
       (act actor shield-rush {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,154)>]
[<TestCase(2,0,164)>]
[<TestCase(3,0,164)>]
[<TestCase(4,0,174)>]
[<TestCase(5,0,184)>]
[<TestCase(1,1,200)>]
[<TestCase(5,1,239)>]
[<TestCase(1,2,200)>]
[<TestCase(5,2,239)>]
[<TestCase(1,3,200)>]
[<TestCase(5,3,239)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor k blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (sliding-uppercut {level})))
      (fighter enemy coefficient-dummy red )
       (act actor sliding-uppercut {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,120)>]
[<TestCase(2,0,130)>]
[<TestCase(3,0,130)>]
[<TestCase(4,0,140)>]
[<TestCase(5,0,150)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor k blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (raging-storm {level})))
      (fighter enemy coefficient-dummy red )
       (act actor raging-storm {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,5,80,0,1)>]
[<TestCase(1,5,120,150,2)>]
[<TestCase(5,5,160,150,3)>]
let auditShieldUsesPinnedStatAndTargets level growth cost amount tier =
    let burst = if tier=0 then "" else $"(burst {tier})"
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000) (attack 500)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter s k blue (gauge 100) (growth {growth}) (ap {cost})
        (max_hp 1000) (attack 100) (critical_rate 0%%) (levels (sliding-uppercut {level})))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act s sliding-uppercut {burst} e))
    """
    for id in ["s";"a";"e"] do
        let barrier = result.State.Units[id].Statuses |> Map.tryFind "k-burst-shield"
        eq (amount > 0 && List.contains id ["s"]) (Option.isSome barrier)
        barrier |> Option.iter (fun xs ->
            eq (Rational.ofInt amount) xs.Head.Value
            eq (Some 2) xs.Head.RemainingTurns)

[<TestCase("",120,3)>]
[<TestCase("(combat_tags irregular)",180,2)>]
let ragingStormUsesIrregularTeamTagForDamageAndOtherAllyCooldown tag damage remaining =
    let result = runCoefficient $"""
    (unit ally (stats (speed 80) (max_hp 10000)) (skill setup (input_targets none) (cooldown 4)))
    (unit foe (stats (speed 1) (max_hp 10000)) (element fire) {tag} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter k k blue (gauge 100) (growth 3) (attack 100) (critical_rate 0%%) (damage_increase 0%%))
      (fighter a ally blue (gauge 110))
      (fighter e foe red)
      (act a setup)
      (act k raging-storm))
    """
    eq (10000-damage) result.State.Units["e"].Hp
    eq remaining result.State.Units["a"].Cooldowns["setup"]
    eq 2 result.State.Units["k"].Cooldowns["raging-storm"]
    eq false (Map.containsKey "k-irregular-action" result.State.Units["k"].Statuses)
