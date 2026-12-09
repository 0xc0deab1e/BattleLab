module BattleLab.Dsl.RoxieTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read key = File.ReadAllText(Path.Combine(root, key))
let private documents =
    [ "units/roxie.battle"; "statuses/sigma-shock.battle"; "statuses/roxie-growth-crit.battle"; "statuses/roxie-tornado-advantage.battle"; "statuses/outerplane-effectiveness-up.battle" ]
    |> List.map (fun file -> file, read file)
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("roxie-case.battle", source) :: documents) |> ok |> Scenario.run |> ok
let private fixture = read "scenarios/roxie-ranger-response.battle"
let private cooldown (unit: BattleUnit) id = Map.tryFind id unit.Cooldowns |> Option.defaultValue 0
let private effectiveness (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind "outerplane-effectiveness-up" |> Option.bind (fun rows -> rows.Head.RemainingTurns)
let private attacks result =
    result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "help-me-sis" -> Some(trace.Action.Kind, trace.Action.Choice.Targets)
        | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/roxie.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 25, 4)>]
[<TestCase(2, 25, 4)>]
[<TestCase(3, 25, 3)>]
[<TestCase(4, 40, 3)>]
[<TestCase(5, 40, 3)>]
let oneRangerActionTargetsFastestOnceAndBuffsOnlyMatchingClasses level gauge cd =
    let result = run (fixture.Replace("(help-me-sis 4)", sprintf "(help-me-sis %d)" level))
    let subject = result.State.Units["roxie"]
    eq [(FollowUp, ["fast"])] (attacks result)
    eq (Rational.ofInt gauge) subject.Gauge
    eq cd (cooldown subject "help-me-sis")
    for id in ["ranger"; "mage"; "roxie"] do eq (Some 2) (effectiveness result.State.Units[id])
    for id in ["slow"; "fast"] do eq None (effectiveness result.State.Units[id])
    let withHealer = run (fixture.Replace("(battle_type mage)", "(battle_type healer)"))
    eq None (effectiveness withHealer.State.Units["mage"])

[<Test>]
let otherNonRangerAttackDoesNotQueueRoxie () =
    let result = run (fixture.Replace("(battle_type ranger)", "(battle_type striker)"))
    eq [] (attacks result)
    eq (Rational.ofInt 0) result.State.Units["roxie"].Gauge

[<TestCase("", 2, 61)>]
[<TestCase("(equipment roxie-ee)", 3, 61)>]
[<TestCase("(equipment roxie-ee-plus10)", 3, 41)>]
let equipmentExtendsSelfBuffAndOnlyPlusTenDrainsContactedTarget equipment duration fastGauge =
    let scenario =
        fixture.Replace("(growth 6)", sprintf "(growth 6) (effectiveness 999) %s" equipment)
               .Replace("(fighter fast roxie-fast-fixture red)", "(fighter fast roxie-fast-fixture red (gauge 61))")
    let result = run scenario
    eq (Some duration) (effectiveness result.State.Units["roxie"])
    eq (Some 2) (effectiveness result.State.Units["ranger"])
    eq (Rational.ofInt fastGauge) result.State.Units["fast"].Gauge
    eq (Rational.ofInt 0) result.State.Units["slow"].Gauge

[<TestCase(false)>]
[<TestCase(true)>]
let growthTeamCriticalChanceDoesNotDoubleApplyImportedOwner assembled =
    let raw =
        "(stat_source assembled) (speed 124) (max_hp 7597) (attack 2683) (defense 1224) "
        + "(effectiveness 140) (resilience 130) (critical_rate 21%) (critical_damage 180%) "
        + "(penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)"
    let source = if assembled then fixture.Replace("roxie blue (growth 6)", "roxie blue (growth 6) " + raw).Replace("(help-me-sis 4)) (attack 100)", "(help-me-sis 4))") else fixture
    let result = run source
    let crit id = EffectiveStats.value result.State result.State.Units[id] CriticalRateStat
    eq (Rational.ofDecimal 0.21m) (crit "roxie")
    eq (Rational.ofDecimal 0.06m) (crit "ranger")
    eq 25 result.State.Units["roxie"].ActionPoints

[<Test>]
let thirdBurstClearsUltAndQueuesTheSameFastestEnemyFollowUp () =
    let result = run "(unit roxie-ranger-fixture\n (stats (speed 120) (max_hp 900))\n (battle_type ranger)\n (skill ranger-opener (input_targets enemies 1)\n   (effect contacts (targets enemies (attack_contact)))))\n(unit roxie-mage-fixture (stats (speed 110) (max_hp 800)) (battle_type mage) (skill wait (input_targets none)))\n(unit roxie-slow-fixture (stats (speed 40) (max_hp 700)) (skill wait (input_targets none)))\n(unit roxie-fast-fixture (stats (speed 80) (max_hp 600)) (skill wait (input_targets none)))\n(scenario (seed 147) (max_turns 2)\n (fighter ranger roxie-ranger-fixture blue)\n (fighter mage roxie-mage-fixture blue)\n (fighter roxie roxie blue (growth 5) (attack 100) (gauge 100) (ap 140) (levels (help-me-sis 4)))\n (fighter slow roxie-slow-fixture red)\n (fighter fast roxie-fast-fixture red)\n (act roxie twin-tornado)\n (act roxie chilling-isnt-it (burst 3) slow))"
    let subject = result.State.Units["roxie"]
    eq [(FollowUp, ["fast"])] (attacks result)
    eq 0 (cooldown subject "twin-tornado")
    eq 2 (cooldown subject "help-me-sis")
    eq 0 subject.ActionPoints
    eq (Rational.ofInt 40) subject.Gauge

[<TestCase(1,0,130)>]
[<TestCase(2,0,140)>]
[<TestCase(3,0,150)>]
[<TestCase(4,0,160)>]
[<TestCase(5,0,160)>]
[<TestCase(1,1,130)>]
[<TestCase(5,1,160)>]
[<TestCase(1,2,130)>]
[<TestCase(5,2,160)>]
[<TestCase(1,3,175)>]
[<TestCase(5,3,205)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor roxie blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (chilling-isnt-it {level})))
      (fighter enemy coefficient-dummy red )
       (act actor chilling-isnt-it {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "chilling-isnt-it")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,180)>]
[<TestCase(2,0,190)>]
[<TestCase(3,0,190)>]
[<TestCase(4,0,190)>]
[<TestCase(5,0,205)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (unit caster-unit (stats (speed 100) (max_hp 1000)) (battle_type ranger) (skill mark (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor roxie blue  (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (help-me-sis {level})))
      (fighter enemy coefficient-dummy red )
      (fighter caster caster-unit blue (gauge 100)) (act caster mark enemy))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,159)>]
[<TestCase(2,0,171)>]
[<TestCase(3,0,195)>]
[<TestCase(4,0,195)>]
[<TestCase(5,0,195)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%))
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor roxie blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (twin-tornado {level})))
      (fighter enemy coefficient-dummy red )
       (act actor twin-tornado {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", 159)>]
[<TestCase("(apply first)", 186)>]
[<TestCase("(apply first) (apply second) (apply tagged)", 212)>]
let tornadoCountsOnlyDebuffInstances setup damage =
    let result = runCoefficient $"""
    (status first (category debuff))
    (status second (category debuff))
    (status tagged (category buff))
    (unit dummy (stats (speed 1) (max_hp 10000))
      (passive (trigger prep entered_battle owner 1 (each self {setup} (sequence))))
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor roxie blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%))
      (fighter enemy dummy red)
      (act actor twin-tornado))"""
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(0, 1, 50, 2)>]
[<TestCase(1, 2, 100, 2)>]
[<TestCase(2, 2, 100, 3)>]
[<TestCase(3, 2, 100, 3)>]
let burstUsesTwoIndependentShockChecksAndUpperTiersExtend tier checks rate turns =
    let burst = if tier=0 then "" else $" (burst {tier})"
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (element water) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor roxie blue (growth 5) (gauge 100) (ap 140) (attack 100) (effectiveness 9999)
        (critical_rate 0%%) (damage_increase 0%%) (levels (chilling-isnt-it 5)))
      (fighter enemy foe red)
      (act actor chilling-isnt-it{burst} enemy))
    """
    let rates = result.Events |> List.choose (function
      | EffectApplicationChecked a when a.Kind = StatusEffect "sigma-shock" -> a.ActivationRate
      | _ -> None)
    eq (List.replicate checks (Rational.ofDecimal (decimal rate / 100m))) rates
    if tier>0 then
        let active = result.State.Units["enemy"].Statuses["sigma-shock"]
        eq 2 active.Length
        eq [Some turns; Some turns] (active |> List.map _.RemainingTurns)

[<TestCase("ranger", true)>]
[<TestCase("speed", true)>]
[<TestCase("defender", false)>]
let speedClassAliasesTriggerSameFollowUp battleType shouldFollow =
    let result = run $"""
    (unit partner (stats (speed 10) (max_hp 1000)) (battle_type {battleType})
      (skill tap (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a partner blue (gauge 100)) (fighter r roxie blue (speed 1) (attack 100))
      (fighter e foe red) (act a tap e))
    """
    let actual = result.Events |> List.exists (function
      | DamageResolved row -> row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "help-me-sis")
      | _ -> false)
    eq shouldFollow actual
