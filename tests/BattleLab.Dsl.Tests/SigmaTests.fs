module BattleLab.Dsl.SigmaTests
open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root=Path.Combine(__SOURCE_DIRECTORY__,"../../content/packs/outerplane")
let private read p=p,File.ReadAllText(Path.Combine(root,p))
let private pack =
    read "units/sigma.battle" ::
    (["sigma-shock";"sigma-effectiveness-up";"sigma-counter";"sigma-tower-administrator";"sigma-gear-boss";"sigma-team-attack-5";"sigma-team-attack-10";"outerplane-stun";"outerplane-attack-up";"outerplane-penetration-up";"philia-shocked-marker"] |> List.map(fun p -> read ("statuses/"+p+".battle")))
let private units = """
(unit dummy (stats (speed 1) (max_hp 10000)) (element dark)
 (skill wait (input_targets none))
 (skill seed (input_targets none) (effect seed (targets (highest other_allies speed) (apply philia-shocked-marker))))
 (skill tap (input_targets enemies 1) (skill_class attack)
  (effect dmg (targets chosen (integer_damage 1000 normal)))))
(unit boss-dummy (stats (speed 1) (max_hp 10000)) (element dark) (combat_tags boss)
 (skill wait (input_targets none)))
"""
let private run sc = BattleLab.Dsl.ChainPackFixtures.load (("sigma-test.battle",units+sc)::pack) |> ok |> Scenario.run |> ok
let private statuses id key r = Map.tryFind key r.State.Units[id].Statuses |> Option.defaultValue []
let private dur id key r = statuses id key r |> List.map _.RemainingTurns
let private g = Rational.ofInt
let private used r = r.Events |> List.choose(function SkillUsed r -> Some r.Action.Choice.SkillId | _ -> None)

[<TestCase(0,0,1930,25,false,false)>]
[<TestCase(1,80,2509,25,true,false)>]
[<TestCase(2,120,2895,35,true,false)>]
[<TestCase(3,160,3624,35,true,true)>]
let burstAndBossBenefitsAreIndependentOfNumberOfBosses
    (tier:int) (ap:int) (damage:int) (ownGauge:int) (counter:bool) (pen:bool) =
    let burst = if tier=0 then "" else $"(burst {tier})"
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter s sigma blue (growth 5) (gauge 100) (ap {ap}) (attack 1000) (critical_rate 0%%)
  (damage_increase 0%%) (levels (homing-laser 5)))
 (fighter a dummy blue) (fighter d boss-dummy red) (fighter e boss-dummy red)
 (act s homing-laser {burst}))"""
    eq (10000-damage) r.State.Units["d"].Hp
    eq (10000-damage) r.State.Units["e"].Hp
    eq (g ownGauge) r.State.Units["s"].Gauge
    eq (g (if tier >= 2 then 10 else 0)) r.State.Units["a"].Gauge
    eq (if counter then [Some 2] else []) (dur "s" "sigma-counter" r)
    eq (if pen then [Some 1] else []) (dur "s" "outerplane-penetration-up" r)
    eq [Some 2] (dur "s" "sigma-effectiveness-up" r)
    eq [Some 2] (dur "d" "sigma-shock" r)
    eq [Some 2] (dur "e" "sigma-shock" r)
    eq 0 r.State.Units["s"].ActionPoints

[<TestCase(false,true,1300,20)>]
[<TestCase(true,true,1950,20)>]
[<TestCase(true,false,1300,0)>]
let plusTenOnlyEnhancesBossDamage (gear:bool) (boss:bool) (damage:int) (gauge:int) =
    let gear = if gear then "(equipment sigma-ee sigma-ee-plus10)" else ""
    let enemy = if boss then "boss-dummy" else "dummy"
    let r=run $"""
(scenario (seed 89) (max_turns 1)
 (fighter s sigma blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%) {gear})
 (fighter d {enemy} red) (act s beam-sword d))"""
    eq (10000-damage) r.State.Units["d"].Hp
    eq (g gauge) r.State.Units["s"].Gauge

[<Test>]
let confirmedShockMarkerAmplifiesBeamAndWiderAttackDoesNotCreateShockOnUnmarkedEnemies () =
    let r=run """
(scenario (seed 89) (max_turns 3)
 (fighter s sigma blue (growth 3) (gauge 100) (speed 200) (attack 1000) (critical_rate 0%)
  (damage_increase 0%) (levels (launcher-strike 5)))
 (fighter t dummy red (gauge 101)) (fighter m dummy red (speed 2)) (fighter e dummy red)
 (act t seed) (act s beam-sword m) (act s launcher-strike))"""
    eq (10000-1690-1600) r.State.Units["m"].Hp
    eq (10000-1600) r.State.Units["e"].Hp
    eq [Some 2] (dur "m" "sigma-shock" r)
    eq [] (dur "e" "sigma-shock" r)

[<Test>]
let burstCounterUsesBeamSwordAfterAnEnemyAttack () =
    let r=run """
(scenario (seed 89) (max_turns 2)
 (fighter s sigma blue (growth 3) (gauge 100) (speed 300) (ap 80))
 (fighter d dummy red (gauge 100) (attack 1000))
 (act s homing-laser (burst 1)) (act d tap s))"""
    eq ["homing-laser";"tap";"beam-sword"] (used r)

[<TestCase(3,"",0)>]
[<TestCase(4,"sigma-team-attack-5",0)>]
[<TestCase(6,"sigma-team-attack-10",25)>]
let growthReplacesTeamAttackAndEntryAp (g:int) (key:string) (ap:int) =
    let r=run $"""
(scenario (seed 89) (max_turns 1)
 (fighter s sigma blue (growth {g}) (gauge 100))
 (fighter a dummy blue) (fighter d dummy red) (act s beam-sword d))"""
    let names id=r.State.Units[id].Statuses |> Map.toList |> List.map fst |> List.filter(fun x -> x.StartsWith("sigma-team-attack-"))
    eq (if key="" then [] else [key]) (names "s")
    eq (if key="" then [] else [key]) (names "a")
    eq ap r.State.Units["s"].ActionPoints
    eq [None] (dur "s" "sigma-tower-administrator" r)

[<Test>]
let launcherRefundsLaserCooldownOnceWithMultipleBosses () =
    let r=run """
(scenario (seed 89) (max_turns 2)
 (fighter s sigma blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%)
  (damage_increase 0%) (levels (homing-laser 5) (launcher-strike 5)))
 (fighter d boss-dummy red) (fighter e boss-dummy red)
 (act s homing-laser) (act s launcher-strike))"""
    eq false (Map.containsKey "homing-laser" r.State.Units["s"].Cooldowns)
    eq [Some 2;Some 2] (dur "d" "sigma-shock" r)
    eq (g 10) r.State.Units["s"].Gauge

[<Test>]
let shockTicksFromCurrentSourceAttackAtTheHoldersNextTurn () =
    let r=run """
(scenario (seed 89) (max_turns 2)
 (fighter s sigma blue (growth 3) (gauge 100) (speed 300) (attack 1000) (critical_rate 0%)
  (damage_increase 0%) (levels (homing-laser 5)))
 (fighter d dummy red (gauge 100))
 (act s homing-laser) (act d wait))"""
    // 1300 × 1.43 initial damage, then floor(1300 × .685) at the enemy turn start.
    eq (10000-1859-890) r.State.Units["d"].Hp
    eq [Some 1] (dur "d" "sigma-shock" r)

[<TestCase(1,1,2.5)>]
[<TestCase(1,3,7.5)>]
[<TestCase(5,1,5.0)>]
[<TestCase(5,3,15.0)>]
let launcherGainsGaugeByDistinctDamagedFoes (level:int) (count:int) (expected:float) =
    let enemies = [1..count] |> List.map (fun i -> $"(fighter e{i} dummy red)") |> String.concat "\n"
    let result = run $"""
    (scenario (seed 17) (max_turns 1)
      (fighter s sigma blue (growth 3) (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
        (levels (launcher-strike {level})))
      (fighter a dummy blue) {enemies}
      (act s launcher-strike))
    """
    eq (Rational.ofDecimal (decimal expected)) result.State.Units["s"].Gauge
    eq (Rational.ofDecimal (decimal expected)) result.State.Units["a"].Gauge

[<TestCase("(equipment sigma-ee)", true)>]
[<TestCase("(equipment sigma-ee-plus10)", true)>]
[<TestCase("", false)>]
let upgradedEquipmentRetainsExistingShockStun equipment expectsCheck =
    let result = run $"""
    (unit target (stats (speed 1) (max_hp 10000)) (element dark) (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1 (targets self (apply sigma-shock)))))
    (scenario (seed 17) (max_turns 1)
      (fighter s sigma blue (growth 3) (gauge 100) (attack 100) (critical_rate 0%%) {equipment})
      (fighter e target red) (act s launcher-strike))
    """
    let checks = result.Events |> List.choose (function
      | EffectApplicationChecked a when a.Kind = StatusEffect "outerplane-stun" -> Some a.ActivationRate
      | _ -> None)
    eq (if expectsCheck then [Some(Rational.ofDecimal 0.75m)] else []) checks
