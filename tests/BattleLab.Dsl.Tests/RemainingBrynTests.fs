module BattleLab.Dsl.RemainingBrynTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/bryn.battle"
      "equipment/bryn-ee.battle"
      "equipment/bryn-ee-plus10.battle"
      "statuses/bryn-barrier.battle"
      "statuses/bryn-charisma.battle"
      "statuses/bryn-showmanship.battle"
      "statuses/bryn-team-growth.battle"
      "statuses/outerplane-attack-up.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("bryn-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let lovelyChoreographyUsesCasterAttackForTeamShield () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (unit ally (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a bryn blue (gauge 100) (critical_rate 0%) (attack 100) (levels (lovely-solo 5)))
      (fighter e foe red )
      (fighter side ally blue)
      (act a lovely-solo))
    """
    eq (Rational.ofInt 50) result.State.Units["a"].Statuses["bryn-barrier"].Head.Value
    eq (Rational.ofInt 50) result.State.Units["side"].Statuses["bryn-barrier"].Head.Value
    eq true (result.State.Units["e"].Statuses.ContainsKey "bryn-charisma")

[<Test>]
let showmanshipAccumulatesOnSelectedBasicsAndIsConsumedByUltimate () =
    let result = run """
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 4)
      (fighter a bryn blue (gauge 100) (attack 100) (critical_rate 0%) (levels (fan-service-time 3)))
      (fighter e foe red)
      (act a fan-service-time e)
      (act a fan-service-time e)
      (act a fan-service-time e)
      (act a dream-stage))
    """
    eq false (result.State.Units["a"].Statuses.ContainsKey "bryn-showmanship")
    let skills = result.Events |> List.choose (function SkillUsed used -> Some used.Action.Choice.SkillId | _ -> None)
    eq ["fan-service-time"; "fan-service-time"; "fan-service-time"; "dream-stage"] skills

let private damageBy id (result: ScenarioResult) =
    result.Events |> List.choose (function
        | AttackHit hit when hit.Result.Context.SourceId = id -> Some hit.Result.Context.Requested
        | _ -> None)

[<TestCase("", 1000)>]
[<TestCase("(equipment bryn-ee)", 1300)>]
[<TestCase("(equipment (bryn-ee (enhancement 0)))", 1300)>]
[<TestCase("(equipment (bryn-ee (enhancement 9)))", 1300)>]
[<TestCase("(equipment (bryn-ee (enhancement 10)))", 1600)>]
[<TestCase("(equipment bryn-ee-plus10)", 1600)>]
[<TestCase("(equipment (bryn-ee (enhancement 10)) bryn-ee-plus10)", 1600)>]
[<TestCase("(equipment bryn-ee bryn-ee-plus10)", 1600)>]
let brynEeRankAndAliasesAffectEveryShieldedAllyAndTarget gear expected =
    let result = run $"""
      (unit probe (element neutral) (stats (speed 1) (attack 1000) (max_hp 100000) (critical_rate 0%%))
        (skill area (input_targets none) (damage_policy area allow_revival)
          (effect hit (targets enemies (scaled_damage 1000 normal)))))
      (unit enemy (element neutral) (stats (speed 1) (max_hp 100000)) (skill wait (input_targets none)))
      (scenario (seed 7) (max_turns 3)
        (fighter b bryn blue (growth 3) (element neutral) (attack 1000) (critical_rate 0%%) (damage_increase 0%%) (gauge 110) {gear})
        (fighter a probe blue (gauge 105))
        (fighter c probe blue (gauge 100))
        (fighter x enemy red) (fighter y enemy red)
        (act b lovely-solo) (act a area) (act c area))"""
    eq [expected; expected] (damageBy "a" result)
    eq [expected; expected] (damageBy "c" result)

[<TestCase(false, 1300)>]
[<TestCase(true, 2080)>]
let brynEeIncludesHolderOnlyWhenShielded shield expected =
    let acts = if shield then "(act b lovely-solo) (act b fan-service-time x)" else "(act b fan-service-time x)"
    let count = if shield then 2 else 1
    let result = run $"""
      (unit enemy (element neutral) (stats (speed 1) (max_hp 100000)) (skill wait (input_targets none)))
      (scenario (seed 7) (max_turns {count})
        (fighter b bryn blue (growth 3) (element neutral) (speed 1000) (attack 1000)
          (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (equipment (bryn-ee (enhancement 10))))
        (fighter x enemy red) {acts})"""
    eq [expected] (damageBy "b" result)

[<Test>]
let brynEeChecksRemainingShieldRatherThanStatusHistory () =
    let result = run """
      (unit probe (element neutral) (stats (speed 1) (attack 1000) (max_hp 100000))
        (skill strike (input_targets enemies 1) (effect hit (targets chosen (scaled_damage 1000 normal)))))
      (unit enemy (element neutral) (stats (speed 1) (max_hp 100000))
        (skill disrupt (input_targets none)
          (effect soak (targets (where enemies (has_status target probe-soak)) (damage 300)))
          (effect dispel (targets (where enemies (has_status target probe-dispel)) (force_remove bryn-barrier)))))
      (status probe-soak (category unique))
      (status probe-dispel (category unique))
      (unit soak-probe (element neutral) (stats (speed 1) (attack 1000) (max_hp 100000))
        (passive (trigger mark entered_battle owner 1 (targets self (apply probe-soak))))
        (skill strike (input_targets enemies 1) (effect hit (targets chosen (scaled_damage 1000 normal)))))
      (unit dispel-probe (element neutral) (stats (speed 1) (attack 1000) (max_hp 100000))
        (passive (trigger mark entered_battle owner 1 (targets self (apply probe-dispel))))
        (skill strike (input_targets enemies 1) (effect hit (targets chosen (scaled_damage 1000 normal)))))
      (scenario (seed 7) (max_turns 5)
        (fighter b bryn blue (growth 3) (attack 1000) (gauge 120) (equipment bryn-ee))
        (fighter x enemy red (gauge 115))
        (fighter a soak-probe blue (gauge 110))
        (fighter c dispel-probe blue (gauge 105))
        (fighter d probe blue (gauge 100))
        (act b lovely-solo) (act x disrupt) (act a strike x) (act c strike x) (act d strike x))"""
    eq [1000] (damageBy "a" result)
    eq [1000] (damageBy "c" result)
    eq [1300] (damageBy "d" result)

[<Test>]
let brynEeOtherAllySupplyStopsAtDeathAndReturnsOnRevive () =
    let result = run """
      (unit enemy (element neutral) (stats (speed 1) (max_hp 100000))
        (skill kill (input_targets enemies 1) (effect lethal (targets chosen (damage 100000)))))
      (unit probe (element neutral) (stats (speed 1) (attack 1000) (max_hp 100000))
        (skill strike (input_targets enemies 1) (effect hit (targets chosen (scaled_damage 1000 normal)))
          (effect fixed (targets chosen (additional_damage 50)))
          (effect dot (targets chosen (dot_damage 100 1000 0))))
        (skill raise (input_targets none) (effect revive (targets (life allies dead) (revive 500)))))
      (scenario (seed 7) (max_turns 5)
        (fighter b bryn blue (growth 3) (max_hp 1000) (attack 1000) (gauge 120) (equipment bryn-ee-plus10))
        (fighter x enemy red (gauge 115))
        (fighter a probe blue (gauge 110))
        (fighter h probe blue (gauge 105))
        (fighter c probe blue (gauge 100))
        (act b lovely-solo) (act x kill b) (act a strike x) (act h raise) (act c strike x))"""
    let amounts id =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.SourceId = id -> Some row.Context.Requested
            | _ -> None)
    eq [1000; 50; 100] (amounts "a")
    eq [1600; 50; 100] (amounts "c")
