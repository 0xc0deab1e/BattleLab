module BattleLab.Dsl.AdelieTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    [ read "units/adelie.battle"; read "statuses/adelie-anchor-enabled.battle"; read "statuses/adelie-anchor-single-pierce.battle"; read "statuses/adelie-growth-crit.battle"
      read "statuses/outerplane-attack-up.battle" ]
let private enemy = """
(unit test-target (stats (speed 80) (max_hp 5000) (defense 0))
 (element water)
 (skill wait (input_targets none)))
"""
let private run scenario =
    BattleLab.Dsl.ChainPackFixtures.load (("adelie-test.battle", enemy + scenario) :: pack) |> ok |> Scenario.run |> ok
let private resetCount result =
    result.Events |> List.sumBy (function
        | EffectActivated row when row.TriggerId = Some "squid-reset" -> 1
        | _ -> 0)

[<TestCase("delicious-squid", 800, 800, 1, 0)>]
[<TestCase("delicious-squid", 1200, 1200, 0, 2)>]
[<TestCase("captain-ready", 800, 800, 0, 0)>]
let squidResetsOnlyForItsOwnDefeats skill hp1 hp2 resets cooldown =
    let result = run $"""
(scenario (seed 17) (max_turns 1)
 (fighter a adelie blue (growth 2) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%))
 (fighter b test-target red (hp {hp1})) (fighter c test-target red (hp {hp2}))
 (fighter spare test-target red)
 (act a {skill}))"""
    eq resets (resetCount result)
    eq (if cooldown = 0 then None else Some cooldown)
        (Map.tryFind "delicious-squid" result.State.Units["a"].Cooldowns)

[<TestCase(0, 2, 0, 460)>]
[<TestCase(1, 2, 80, 598)>]
[<TestCase(2, 3, 120, 690)>]
[<TestCase(3, 5, 160, 811)>]
let quantifiedBurstUsesItsOwnRateAndB3Penetrates burst growth ap expected =
    let choice = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
(scenario (seed 17) (max_turns 1)
 (fighter a adelie blue (growth {growth}) (gauge 100) (ap {ap}) (attack 1000) (critical_rate 0%%) (damage_increase 0%%))
 (fighter b test-target red (defense 1000))
 (act a delicious-squid {choice}))"""
    eq (5000 - expected) result.State.Units["b"].Hp
    eq 0 result.State.Units["a"].ActionPoints
    eq [expected] (result.Events |> List.choose (function DamageResolved row -> Some row.Context.Requested | _ -> None))

[<Test>]
let registeredFixtureShowsKillAndOneSurvivingEnemy () =
    let result = BattleLab.Dsl.ChainPackFixtures.load (read "scenarios/adelie-squid-reset.battle" :: pack) |> ok |> Scenario.run |> ok
    eq 0 result.State.Units["weak"].Hp
    eq 1080 result.State.Units["tough"].Hp
    eq Map.empty result.State.Units["captain"].Cooldowns
    eq 1 (resetCount result)

[<TestCase("", 1, 0, 0)>]
[<TestCase("(equipment adelie-ee)", 1, 300, 0)>]
[<TestCase("(equipment adelie-ee)", 3, 100, 0)>]
[<TestCase("(equipment adelie-ee)", 4, 0, 0)>]
[<TestCase("(equipment adelie-ee)", 5, 0, 0)>]
[<TestCase("(equipment adelie-ee-plus10)", 1, 300, 300)>]
[<TestCase("(equipment adelie-ee adelie-ee-plus10)", 2, 200, 0)>]
let anchorAppliesMissingTargetDamageAndSingleTargetPierce equipment (n:int) (bonus:int) (pierce:int) =
    let fighters = [1..n] |> List.map (fun i -> $"(fighter e{i} test-target red (defense 900))") |> String.concat "\n"
    let result = run $"""
    (scenario (seed 17) (max_turns 1)
      (fighter a adelie blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) {equipment})
      {fighters}
      (act a captain-ready))
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = 1210I; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = bigint (1000 + bonus)
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (5000-result.State.Units["e1"].Hp))
    eq false (Map.containsKey "adelie-anchor-single-pierce" result.State.Units["a"].Statuses)
