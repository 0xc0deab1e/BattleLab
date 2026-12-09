module BattleLab.Dsl.RemainingKuroTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/kuro.battle"; "statuses/kuro-static-ee-effectiveness.battle"
      "statuses/kuro-mark.battle"
      "statuses/kuro-team-growth.battle"
      "statuses/kuro-team-offense-1.battle"
      "statuses/kuro-team-offense-2.battle"
      "statuses/kuro-team-offense-4.battle"
      "statuses/outerplane-attack-down.battle"
      "statuses/outerplane-attack-up.battle"
      "statuses/outerplane-critical-down.battle"
      "statuses/outerplane-critical-up.battle"
      "statuses/outerplane-defense-down.battle"
      "statuses/outerplane-defense-up.battle"
      "statuses/outerplane-speed-down.battle"
      "statuses/outerplane-speed-up.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("kuro-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let maxRankBasicMarksAndDealsSeparateFixedDamage () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a kuro blue (gauge 100) (critical_rate 0%) (attack 100) (effectiveness 200) (levels (friend-spotted 5)))
      (fighter e foe red )
      (act a friend-spotted e))
    """
    eq (Some 2) result.State.Units["e"].Statuses["kuro-mark"].Head.RemainingTurns
    eq 9545 result.State.Units["e"].Hp

[<Test>]
let deathReactionRevivesAtTenPercentAndDoesNotBecomeAnActiveSkill () =
    let result = run """
    (unit foe (stats (speed 1) (max_hp 10000))
      (skill strike (input_targets enemies 1) (effect impact (targets chosen (profile_damage attack true false true 1000)))))
    (scenario (seed 17) (max_turns 1)
      (fighter a kuro blue (max_hp 1000) (effectiveness 200) (levels (not-sleepy-yet 5)))
      (fighter e foe red (gauge 100))
      (act e strike a))
    """
    eq 100 result.State.Units["a"].Hp
    eq 9 result.State.Units["a"].Cooldowns["not-sleepy-yet"]
    let returns = result.Events |> List.choose (function
      | SkillUsed used when used.Action.Choice.SkillId = "not-sleepy-yet" -> Some used.Action.Kind
      | _ -> None)
    eq [DeathReaction] returns
