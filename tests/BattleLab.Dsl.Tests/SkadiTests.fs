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
      "statuses/skadi-growth-damage.battle"; "statuses/outerplane-defense-down.battle" ] |> List.map read
let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("skadi-test.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/skadi.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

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
        $"  (fighter s skadi blue (gauge 100) (growth {growth}) (ap {ap}) (attack 1) (critical_rate 0%%) (levels (close-range-fire 5)))"
        "  (fighter a helper blue)"
        "  (fighter e dummy red)"
        $"  (act s close-range-fire (burst {tier}) e))" ]
    let result = run scenario
    eq 0 result.State.Units["s"].ActionPoints
    eq (Some 1) result.State.Units["a"].Statuses["outerplane-attack-up"].Head.RemainingTurns
    eq false (result.State.Units["s"].Statuses.ContainsKey "outerplane-attack-up")
    eq 19 result.State.Units["a"].ActionPoints
    eq 982 result.State.Units["e"].Hp // 5 minimum-damage hits, then the 13-damage ally assist.

[<TestCase(1,0,85)>]
[<TestCase(2,0,95)>]
[<TestCase(3,0,95)>]
[<TestCase(4,0,106)>]
[<TestCase(5,0,116)>]
[<TestCase(1,1,85)>]
[<TestCase(5,1,116)>]
[<TestCase(1,2,85)>]
[<TestCase(5,2,116)>]
[<TestCase(1,3,85)>]
[<TestCase(5,3,116)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor skadi blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (close-range-fire {level})))
      (fighter enemy coefficient-dummy red )
      (act actor close-range-fire {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,105)>]
[<TestCase(2,0,115)>]
[<TestCase(3,0,115)>]
[<TestCase(4,0,115)>]
[<TestCase(5,0,135)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor skadi blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (critical_damage 50%%) (damage_increase 0%%) (levels (mid-range-acrobatic-shooting {level})))
      (fighter enemy coefficient-dummy red )
      (act actor mid-range-acrobatic-shooting {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,98)>]
[<TestCase(2,0,108)>]
[<TestCase(3,0,108)>]
[<TestCase(4,0,108)>]
[<TestCase(5,0,128)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor skadi blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (voltaic-arrowstorm {level})))
      (fighter enemy coefficient-dummy red )
      (act actor voltaic-arrowstorm {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,false,0)>]
[<TestCase(1,true,2)>]
[<TestCase(4,true,2)>]
[<TestCase(5,true,3)>]
let irregularDefenseDownPrecedesAttackAndBypassesBothChecks level irregular turns =
    let tag = if irregular then "(combat_tags irregular)" else ""
    let result = run $"""
    (status guard (category buff) (immunity debuff))
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900) (resilience 99999))
      {tag} (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply guard)))))
    (scenario (seed 17) (max_turns 1)
      (fighter s skadi blue (growth 3) (gauge 100) (effectiveness 0) (attack 100)
        (levels (mid-range-acrobatic-shooting {level})))
      (fighter e foe red)
      (act s mid-range-acrobatic-shooting e))
    """
    let status = Map.tryFind "outerplane-defense-down" result.State.Units["e"].Statuses
    eq irregular (Option.isSome status)
    if irregular then
        eq (Some turns) status.Value.Head.RemainingTurns
        let bind = result.Events |> List.findIndex (function StatusApplied("e","outerplane-defense-down",_) -> true | _ -> false)
        let hit = result.Events |> List.findIndex (function DamageResolved row when row.Context.TargetId="e" -> true | _ -> false)
        eq true (bind < hit)
