module BattleLab.Dsl.KanonTests

open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/kanon.battle" ::
    (["kanon-area-shield"; "kanon-growth-defense"; "outerplane-ee-wg-bonus"; "outerplane-defense-up"; "outerplane-critical-up"; "outerplane-immortality"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("kanon-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private units = """
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element fire) (skill wait (input_targets none)))
(unit setup (stats (speed 1) (max_hp 10000) (attack 100) (defense 0)) (element fire)
 (skill crit (input_targets enemies 1) (skill_class attack) (effect hit (targets chosen (integer_damage 1000 critical))))
 (skill normal (input_targets enemies 1) (skill_class attack) (effect hit (targets chosen (integer_damage 1000 normal))))
 (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
    (effect hit (targets enemies (integer_damage 1000 normal))))
 (skill shield (input_targets allies 1) (effect shield (targets chosen (apply kanon-area-shield 500)))))
"""
let private status id key r = Map.tryFind key r.State.Units[id].Statuses |> Option.defaultValue []
let private ct id key r = Map.tryFind key r.State.Units[id].Cooldowns |> Option.defaultValue 0
let private skills r = r.Events |> List.choose (function SkillUsed e -> Some e.Action.Choice.SkillId | _ -> None)

[<TestCase(false, 0)>]
[<TestCase(true, 20)>]
let basicUsesDefenseAndRequiresShieldForGauge (shield: bool) (gauge: int) =
    let lead = if shield then "(act a shield k)" else "(act a normal d)"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter k kanon blue (growth 3) (gauge 100) (attack 100) (defense 1000) (critical_rate 0%%)
   (levels (raging-wind-kick 5)))
 (fighter a setup blue (gauge 110)) (fighter d dummy red)
 {lead} (act k raging-wind-kick d))""")
    eq (if shield then 7920 else 7820) r.State.Units["d"].Hp
    eq (Rational.ofInt gauge) r.State.Units["k"].Gauge

[<TestCase(0, 0, 1500, false, false)>]
[<TestCase(1, 80, 1500, true, false)>]
[<TestCase(2, 120, 2300, true, false)>]
[<TestCase(3, 160, 2300, true, true)>]
let kickBurstsAccumulateTheNewBenefits (tier: int) (ap: int) (hp: int) (crit: bool) (immortal: bool) =
    let tier = if tier = 0 then "" else $"(burst {tier})"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter k kanon blue (growth 5) (gauge 100) (max_hp 4000) (hp 1500) (ap {ap}) (critical_rate 0%%))
 (fighter d dummy red) (act k raging-wind-kick {tier} d))""")
    eq hp r.State.Units["k"].Hp
    eq crit (not (status "k" "outerplane-critical-up" r).IsEmpty)
    eq immortal (not (status "k" "outerplane-immortality" r).IsEmpty)

[<TestCase("crit", 1, 2700, 30)>]
[<TestCase("normal", 0, 1500, 0)>]
let alliedCriticalReactionUsesHighestAttackTarget (first: string) (count: int) (hp: int) (gauge: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter k kanon blue (growth 3) (critical_rate 0%%) (defense 1000) (max_hp 4000) (hp 1500)
   (levels (worthy-opponent 5)))
 (fighter a setup blue (gauge 100))
 (fighter d dummy red (attack 10)) (fighter e dummy red (attack 2000))
 (act a {first} d))""")
    eq count (skills r |> List.filter ((=) "worthy-opponent") |> List.length)
    eq (if count = 1 then 7530 else 10000) r.State.Units["e"].Hp
    eq hp r.State.Units["k"].Hp
    eq (Rational.ofInt gauge) r.State.Units["k"].Gauge
    eq (if count = 1 then 3 else 0) (ct "k" "worthy-opponent" r)

[<Test>]
let enemyCriticalAgainstAllyActivatesReaction () =
    let r = run (units + """
(scenario (seed 89) (max_turns 1)
 (fighter k kanon blue (growth 3) (max_hp 4000) (hp 1500) (critical_rate 0%))
 (fighter a dummy blue)
 (fighter d setup red (gauge 100))
 (act d crit a))""")
    eq ["crit"; "worthy-opponent"] (skills r)
    eq 2300 r.State.Units["k"].Hp
    eq 4 (ct "k" "worthy-opponent" r)

[<TestCase("area", true)>]
[<TestCase("normal k", false)>]
let onlyAreaAttackAgainstKanonCreatesDefenseShield (action: string) (expected: bool) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter k kanon blue (growth 3) (defense 1000))
 (fighter a dummy blue)
 (fighter d setup red (gauge 100))
 (act d {action}))""")
    eq (if expected then [Rational.ofInt 450] else []) (status "k" "kanon-area-shield" r |> List.map _.Value)

[<TestCase(1000, 0)>]
[<TestCase(9000, 3)>]
let ultimateKillResetsReactionCooldown (hp: int) (expected: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter k kanon blue (growth 3) (gauge 100) (defense 1000) (critical_rate 0%%))
 (fighter a setup blue (gauge 110))
 (fighter d dummy red (hp {hp}) (attack 10))
 (fighter e dummy red (attack 1000))
 (act a crit e) (act k adamantine-fist d))""")
    eq expected (ct "k" "worthy-opponent" r)

[<TestCase(3, 0, 0)>]
[<TestCase(4, 1, 0)>]
[<TestCase(6, 2, 25)>]
let defenseGrowthIsTeamwideAndEntryApIsPersonal (growth: int) (count: int) (ap: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter k kanon blue (growth {growth}) (gauge 100) (critical_rate 0%%))
 (fighter a dummy blue) (fighter d dummy red) (act k adamantine-fist d))""")
    eq count (status "k" "kanon-growth-defense" r).Length
    eq count (status "a" "kanon-growth-defense" r).Length
    eq ap r.State.Units["k"].ActionPoints
    eq 0 r.State.Units["a"].ActionPoints
