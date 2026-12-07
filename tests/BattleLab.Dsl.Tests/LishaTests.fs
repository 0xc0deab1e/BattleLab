module BattleLab.Dsl.LishaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in ["units/lisha.battle"; "statuses/outerplane-attack-up.battle"
                   "statuses/outerplane-critical-up.battle"; "statuses/lisha-critical-up-one-turn.battle"
                   "statuses/lisha-growth-critical.battle"] do
        yield file, File.ReadAllText(Path.Combine(root, file)) ]

let private run source = Dsl.loadMany (("lisha-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private hits events =
    events |> List.choose (function UnquantifiedAttackHit(_, target, _, _) -> Some target | _ -> None)
let private duration key (unit: BattleUnit) = unit.Statuses[key].Head.RemainingTurns

[<TestCase(1, 3)>]
[<TestCase(3, 2)>]
[<TestCase(5, 1)>]
let normalLightningContactsExactlyTwoSelectedTargets level cooldown =
    let result = run $"""
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l lisha blue (gauge 100) (levels (lightning-bolt {level})))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act l lightning-bolt a c))
    """
    eq ["a"; "c"] (hits result.Events)
    eq cooldown result.State.Units["l"].Cooldowns["lightning-bolt"]

[<Test>]
let ultimateBuffEnablesInputFreeAreaOnNextTurn () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/lisha-attack-up-cycle.battle")) |> run
    eq ["a"; "b"; "c"; "a"; "b"; "c"] (hits result.Events)
    eq (Some 1) (duration "outerplane-attack-up" result.State.Units["l"])
    eq 25 result.State.Units["l"].ActionPoints
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State result.State.Units["l"] CriticalRateStat)

[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let lightningBurstPaysExactCostAndThirdTierUsesAllTargets burst growth ap =
    let args = if burst = 3 then "" else "a c"
    let expected = if burst = 3 then ["a"; "b"; "c"] else ["a"; "c"]
    let result = run $"""
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l lisha blue (gauge 100) (growth {growth}) (ap {ap}))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act l lightning-bolt (burst {burst}) {args}))
    """
    eq expected (hits result.Events)
    eq 0 result.State.Units["l"].ActionPoints

[<Test>]
let masteredBasicGrantsOneTurnOfCriticalButNotAssistAttackBuff () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l lisha blue (gauge 100) (growth 2) (levels (meow-meow-zap 5)))
      (fighter e foe red) (act l meow-meow-zap e))
    """
    eq ["e"] (hits result.Events)
    eq (Some 1) (duration "lisha-critical-up-one-turn" result.State.Units["l"])
    eq false (Map.containsKey "outerplane-attack-up" result.State.Units["l"].Statuses)

[<Test>]
let requestedAssistGrantsTheSameOneTurnAttackBuff () =
    let result = run """
    (unit helper (stats (speed 150) (max_hp 1000))
      (skill call (input_targets enemies 1)
        (effect hit (targets chosen (attack_contact)))
        (effect partner (targets other_allies (assist)))))
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter h helper blue (gauge 100)) (fighter l lisha blue (growth 2))
      (fighter e foe red) (act h call e))
    """
    eq ["e"; "e"] (hits result.Events)
    eq (Some 1) (duration "outerplane-attack-up" result.State.Units["l"])

[<Test>]
let manualFourStarAndAssembledSixStarDoNotDoubleCountCritical () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter m lisha blue (growth 4))
      (fighter i lisha blue (growth 6) (stat_source assembled)
        (speed 119) (max_hp 6857) (attack 2460) (defense 1186) (critical_rate 21%)
        (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%)
        (critical_damage_reduction 0%) (final_damage_increase 0%) (final_damage_reduction 0%)
        (effectiveness 140) (resilience 130))
      (fighter e foe red (gauge 100)) (act e wait))
    """
    eq (Rational.ofDecimal 0.18m) (EffectiveStats.value result.State result.State.Units["m"] CriticalRateStat)
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State result.State.Units["i"] CriticalRateStat)
    eq 25 result.State.Units["i"].ActionPoints
