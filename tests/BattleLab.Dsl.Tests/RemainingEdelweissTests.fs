module BattleLab.Dsl.RemainingEdelweissTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/edelweiss.battle"
      "statuses/fatal-stealth.battle"
      "statuses/edelweiss-ninja-afterimage.battle"
      "statuses/edelweiss-single-pierce-3.battle"
      "statuses/edelweiss-single-pierce-5.battle"
      "statuses/edelweiss-single-pierce-low.battle"
      "statuses/edelweiss-team-growth.battle"
      "statuses/edelweiss-unbuffable.battle"
      "statuses/outerplane-heal-block.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("edelweiss-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let burstOneAtMaxRankAppliesTwoTurnUnbuffable () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a edelweiss blue (gauge 100) (critical_rate 0%) (ap 60) (attack 100) (effectiveness 200) (levels (ninja-variety-combo 5)))
      (fighter e foe red )
      (act a ninja-variety-combo (burst 1) e))
    """
    eq (Some 2) result.State.Units["e"].Statuses["edelweiss-unbuffable"].Head.RemainingTurns
    eq 0 result.State.Units["a"].ActionPoints

[<Test>]
let alliedDebuffQueuesNonselectableCleanseAndMaxRankHealBlock () =
    let result = run """
    (status nuisance (category debuff))
    (unit foe (stats (speed 1) (max_hp 10000))
      (skill annoy (input_targets enemies 1) (effect debuff (targets chosen (apply nuisance)))))
    (unit ally (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a edelweiss blue (effectiveness 200) (levels (elven-kuji-in 5)))
      (fighter f ally blue)
      (fighter e foe red (gauge 100))
      (act e annoy f))
    """
    eq false (result.State.Units["f"].Statuses.ContainsKey "nuisance")
    let block = result.State.Units["e"].Statuses["outerplane-heal-block"].Head
    // The triggering enemy consumes its own current turn after the pre-settlement reaction.
    eq (Some 2) block.RemainingTurns

[<TestCase(1, false, false)>]
[<TestCase(3, false, false)>]
[<TestCase(5, false, false)>]
[<TestCase(5, true, false)>]
[<TestCase(5, true, true)>]
let waterspoutStealsOnlyWhenItStartedAgainstOneEnemy level multiple killOther =
    let other =
        if multiple then
            let hp = if killOther then 1 else 100000
            $"(fighter q warded red (max_hp {hp}))"
        else ""
    let result = run $"""
      (status first-boon (category buff) (duration owner_turn_end 3))
      (status second-boon (category buff) (duration owner_turn_end 4))
      (status anchored-boon (category buff) (dispellable false))
      (unit warded (stats (speed 1) (max_hp 100000))
        (passive (trigger setup entered_battle owner 1
          (each self (apply first-boon) (apply second-boon) (apply anchored-boon))))
        (skill wait))
      (scenario (seed 7) (max_turns 1)
        (fighter a edelweiss blue (gauge 100) (attack 500) (critical_rate 0%%) (levels (ninja-waterspout {level})))
        (fighter e warded red) {other}
        (act a ninja-waterspout))"""
    let moved = result.Events |> List.indexed |> List.choose (function
        | i, StatusRemoved("e", id, _, Transferred) -> Some (i, id)
        | _ -> None)
    eq (if multiple then [] else ["first-boon"; "second-boon"]) (List.map snd moved)
    eq true (result.State.Units["e"].Statuses.ContainsKey "anchored-boon")
    if killOther then eq true result.State.Units["q"].IsDead
    if not multiple then
        let hit = result.Events |> List.findIndex (function
            | DamageResolved row when row.Context.SourceId = "a" -> true
            | _ -> false)
        eq true (moved |> List.forall (fun (i, _) -> hit < i))

[<TestCase("", 1000, 0)>]
[<TestCase("(equipment edelweiss-ee)", 1350, 0)>]
[<TestCase("(equipment (edelweiss-ee (enhancement 0)))", 1350, 0)>]
[<TestCase("(equipment (edelweiss-ee (enhancement 9)))", 1350, 0)>]
[<TestCase("(equipment (edelweiss-ee (enhancement 10)))", 1350, 1)>]
[<TestCase("(equipment edelweiss-ee-plus10)", 1350, 1)>]
[<TestCase("(equipment edelweiss-ee edelweiss-ee-plus10)", 1350, 1)>]
[<TestCase("(equipment (edelweiss-ee (enhancement 10)) edelweiss-ee-plus10)", 1350, 1)>]
let waterspoutEquipmentAppliesHpAndStealthOnce (gear: string) (expectedHp: int) (grants: int) =
    for source, hp in ["manual", 1000; "assembled", expectedHp] do
        let result = run $"""
(unit foe (stats (speed 1) (max_hp 100000)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1)
 (fighter a edelweiss blue (gauge 100) (stat_source {source}) (max_hp {hp}) (hp {hp})
  (speed 100) (attack 100) (defense 100) (effectiveness 100) (resilience 100)
  (critical_rate 0%%) (critical_damage 150%%) (penetration 0%%) (damage_increase 0%%)
  (damage_reduction 0%%) (critical_damage_reduction 0%%) {gear})
 (fighter e foe red)
 (act a ninja-waterspout))
"""
        let actor = result.State.Units["a"]
        eq (expectedHp, expectedHp) (actor.MaxHp, actor.Hp)
        let durations = result.Events |> List.choose (function
            | StatusApplied("a", "fatal-stealth", status) -> Some status.RemainingTurns
            | _ -> None)
        eq (List.replicate grants (Some 1)) durations
