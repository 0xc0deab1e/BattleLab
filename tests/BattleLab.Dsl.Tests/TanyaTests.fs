module BattleLab.Dsl.TanyaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/tanya.battle"
      read "statuses/tanya-defense-up-short.battle"
      read "statuses/tanya-attack-down-short.battle"
      read "statuses/outerplane-defense-up.battle"
      read "statuses/outerplane-stun.battle"
      read "statuses/outerplane-debuff-immunity.battle" ]

let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("tanya-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private dummy =
    "(unit tanya-test-target (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/tanya.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, "tanya-defense-up-short", 1)>]
[<TestCase(3, "outerplane-defense-up", 2)>]
let s1UsesSourceDuration level status duration =
    let result = run $"""
    {dummy}
    (scenario (seed 4) (max_turns 1)
      (fighter t tanya blue (attack 100) (critical_rate 0%%) (gauge 100) (levels (split-boulders {level})))
      (fighter e tanya-test-target red)
      (act t split-boulders e))
    """
    eq (Some duration) result.State.Units["t"].Statuses[status].Head.RemainingTurns

[<TestCase(1, 0, 2, 0, 50, 1, 3)>]
[<TestCase(3, 1, 2, 80, 60, 1, 3)>]
[<TestCase(1, 2, 3, 120, 65, 1, 3)>]
[<TestCase(4, 3, 5, 160, 75, 2, 2)>]
[<TestCase(5, 3, 5, 160, 85, 2, 2)>]
let s2ChecksEachEnemyWithOneMergedChance level burst growth ap expectedRate duration cooldown =
    let result = run $"""
    {dummy}
    (scenario (seed 4) (max_turns 1)
      (fighter t tanya blue (attack 100) (critical_rate 0%%) (gauge 100) (growth {growth}) (ap {ap})
        (effectiveness 999) (levels (break-surface {level})))
      (fighter e tanya-test-target red)
      (fighter immune tanya-test-target red (immunity outerplane-stun))
      (act t break-surface (burst {burst})))
    """
    let attacks =
        result.Events |> List.choose (function AttackHit hit -> Some hit.TargetId | _ -> None)
    let checks =
        result.Events |> List.choose (function
            | EffectApplicationChecked report when report.Kind = StatusEffect "outerplane-stun" -> Some report
            | _ -> None)
    eq [ "e"; "immune" ] attacks
    eq 2 checks.Length
    eq (Some(Rational.ofDecimal (decimal expectedRate / 100m))) checks[0].ActivationRate
    eq ImmuneApplication checks[1].Result
    eq (Some duration) result.State.Units["e"].Statuses["outerplane-stun"].Head.RemainingTurns
    eq false (Map.containsKey "outerplane-stun" result.State.Units["immune"].Statuses)
    eq 0 result.State.Units["t"].ActionPoints
    eq cooldown result.State.Units["t"].Cooldowns["break-surface"]

[<TestCase(1, "", false, 5)>]
[<TestCase(3, "(equipment tanya-ee)", true, 4)>]
[<TestCase(5, "(equipment tanya-ee tanya-ee-plus10)", true, 3)>]
let s3GearGrantsTwoTurnsAndKeepsEntryAp level equipment equipped cooldown =
    let result = run $"""
    {dummy}
    (scenario (seed 17) (max_turns 1)
      (fighter t tanya blue (attack 100) (critical_rate 0%%) (gauge 100) (growth 6) (effectiveness 999)
        (levels (terminate-protection {level})) {equipment})
      (fighter e tanya-test-target red)
      (act t terminate-protection))
    """
    let tanya = result.State.Units["t"]
    eq (Some 1) result.State.Units["e"].Statuses["tanya-attack-down-short"].Head.RemainingTurns
    eq 25 tanya.ActionPoints
    eq cooldown tanya.Cooldowns["terminate-protection"]
    eq (if equipped then Some 2 else None)
        (Map.tryFind "outerplane-debuff-immunity" tanya.Statuses |> Option.bind (fun instances -> instances.Head.RemainingTurns))

[<TestCase(1,0,143)>]
[<TestCase(2,0,155)>]
[<TestCase(3,0,155)>]
[<TestCase(4,0,166)>]
[<TestCase(5,0,183)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tanya blue (gauge 100) (growth 3) (ap 300) (attack 100) (defense 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (split-boulders {level})))
      (fighter enemy coefficient-dummy red )
      (act actor split-boulders {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,91)>]
[<TestCase(2,0,102)>]
[<TestCase(3,0,102)>]
[<TestCase(4,0,102)>]
[<TestCase(5,0,114)>]
[<TestCase(1,1,115)>]
[<TestCase(5,1,144)>]
[<TestCase(1,2,115)>]
[<TestCase(5,2,144)>]
[<TestCase(1,3,115)>]
[<TestCase(5,3,144)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tanya blue (gauge 100) (growth 5) (ap 300) (attack 100) (defense 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (break-surface {level})))
      (fighter enemy coefficient-dummy red )
      (act actor break-surface {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,121)>]
[<TestCase(2,0,133)>]
[<TestCase(3,0,133)>]
[<TestCase(4,0,144)>]
[<TestCase(5,0,156)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor tanya blue (gauge 100) (growth 3) (ap 300) (attack 100) (defense 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (terminate-protection {level})))
      (fighter enemy coefficient-dummy red )
      (act actor terminate-protection {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp
