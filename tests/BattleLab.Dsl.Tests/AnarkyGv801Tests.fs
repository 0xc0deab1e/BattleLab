module BattleLab.Dsl.AnarkyGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/anarky.battle"; "statuses/anarky-barrier.battle"; "statuses/anarky-counter.battle"; "statuses/anarky-defense-stacks-10.battle"; "statuses/anarky-defense-stacks-5.battle"; "statuses/anarky-gear-conditional-penetration.battle"; "statuses/anarky-gear-defense.battle"; "statuses/anarky-growth-reduction.battle"; "statuses/anarky-penetration-aura.battle"; "statuses/outerplane-taunt.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let ultimateUsesDefenseBarrierAndTauntsAtRankFive () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u anarky blue (defense 1000) (gauge 100) (levels (love-and-freedom 5)))
      (fighter a dummy blue) (fighter e dummy red (resilience 9999))
      (act u love-and-freedom))
    
    """
    eq (Rational.ofInt 400) result.State.Units["a"].Statuses["anarky-barrier"].Head.Value
    eq (Some 2) result.State.Units["a"].Statuses["anarky-counter"].Head.RemainingTurns
    eq (Some 2) result.State.Units["e"].Statuses["outerplane-taunt"].Head.RemainingTurns
    eq (Rational.ofInt 30) result.State.Units["a"].Gauge

[<TestCase(true)>]
[<TestCase(false)>]
let chainCompanionLowersEachAlliedUltimateAtEitherPosition anarkyFirst =
    let anarky = "(targets (where other_allies (element_is target light)) (chain_member chain-strike))"
    let other = "(targets (where other_allies (element_is target water)) (chain_member probe))"
    let order, expected = if anarkyFirst then anarky + other, ["a";"w"] else other + anarky, ["w";"a"]
    let result = run $"""
(unit leader (ultimate nova) (element fire) (stats (speed 500) (max_hp 90000))
  (skill basic (slot 1) (input_targets none))
  (skill nova (slot 3) (input_targets none))
  (skill lead-chain (chain_cost 1) (input_targets enemies 1)
    (effect prime (sequence
      (targets allies (set_cooldown (equipped_ultimate) 4))
      (targets enemies (set_cooldown (equipped_ultimate) 4))
      (targets allies (set_cooldown (skill_slot 1) 7))))
    (effect participants (sequence {order}))))
(unit aquatic (element water) (ultimate comet) (stats (speed 1) (max_hp 90000))
  (skill basic (slot 1) (input_targets none))
  (skill comet (slot 2) (input_targets none))
  (skill probe (selectable false) (input_targets enemies 1)))
(unit bare (stats (speed 1) (max_hp 90000))
  (skill basic (slot 1) (input_targets none)))
(scenario (seed 7) (max_turns 1) (team_cp blue 1)
  (fighter l leader blue (gauge 100)) (fighter a anarky blue)
  (fighter w aquatic blue) (fighter b bare blue) (fighter e aquatic red)
  (act l lead-chain e))"""
    let cooldowns id = result.State.Units[id].Cooldowns
    let members =
        result.Events |> List.choose (function
            | SkillUsed t when t.Action.Kind = ChainMember -> Some t.Action.ActorId
            | _ -> None)
    if members <> expected then failwithf "Expected participant order %A, got %A" expected members
    // The opener owns the normal turn; only its cooldowns then tick once.
    eq (Map ["basic", 6; "nova", 2]) (cooldowns "l")
    eq (Map ["freedom-of-expression", 7; "love-and-freedom", 3]) (cooldowns "a")
    eq (Map ["basic", 7; "comet", 3]) (cooldowns "w")
    eq (Map ["basic", 7]) (cooldowns "b")
    eq (Map ["comet", 4]) (cooldowns "e")
