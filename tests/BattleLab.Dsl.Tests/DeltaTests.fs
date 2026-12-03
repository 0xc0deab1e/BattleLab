module BattleLab.Dsl.DeltaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private deltaFile = Path.Combine(root, "units/demiurge-delta.battle")
let private etherFile = Path.Combine(root, "statuses/outerplane-ether-boost.battle")
let private deltaDocs =
    [ yield deltaFile, File.ReadAllText deltaFile
      yield etherFile, File.ReadAllText etherFile
      yield! Directory.EnumerateFiles(Path.Combine(root, "statuses"), "demiurge-delta-*.battle")
             |> Seq.sort
             |> Seq.map (fun file -> file, File.ReadAllText file) ]

let private ok = function Ok value -> value | Error error -> failwithf "Expected success, got %A" error
let private load source = Dsl.loadMany (deltaDocs @ ["delta-test.battle", source]) |> ok
let private batch source = load source |> Scenario.run |> ok

[<Test>]
let defaultProfileAndEntryGrowthAreAppliedWithoutAddingTheDisplayedSpeedBonusTwice () =
    let sim =
        load """
        (unit delta-test-healer (stats (speed 80) (max_hp 1000)) (battle_type healer) (skill wait (input_targets none)))
        (scenario (seed 730) (max_turns 0)
          (fighter delta demiurge-delta blue (growth 6))
          (fighter ally delta-test-healer blue))
        """ |> Scenario.run |> ok
    let delta = sim.State.Units["delta"]
    let ally = sim.State.Units["ally"]
    eq 10059 delta.MaxHp
    eq 1572 delta.Attack
    eq 1981 delta.Defense
    eq (Rational.ofInt 119) (EffectiveStats.value sim.State delta SpeedStat)
    eq (Rational.ofInt 90) (EffectiveStats.value sim.State ally SpeedStat)
    eq 25 delta.ActionPoints
    eq true (delta.Statuses.ContainsKey "demiurge-delta-entry-resistance")
    eq (Some "healer") delta.BattleType

[<Test>]
let s1BurstKeepsItsInitialHealingTargetAfterTheHealChangesHpRanking () =
    let result =
        batch (File.ReadAllText(Path.Combine(root, "scenarios/delta-s1-burst-binding.battle")))
    eq 552 result.State.Units["lowest"].Hp
    eq 500 result.State.Units["next"].Hp
    eq 70 result.State.Units["lowest"].ActionPoints
    eq 0 result.State.Units["next"].ActionPoints
    eq true (result.Events |> List.exists (function ActionPointsChanged("lowest", 0, 70) -> true | _ -> false))

[<TestCase(1, 40, 3, false)>]
[<TestCase(2, 55, 3, false)>]
[<TestCase(3, 55, 2, false)>]
[<TestCase(4, 70, 2, false)>]
[<TestCase(5, 70, 2, true)>]
let s2AppliesUpgradeSpecificCleanseHealingGaugeAndCooldown level gauge cooldown cleanseAll =
    let rawSource = """
      (status weak-a (category debuff) (duration permanent))
      (status weak-b (category debuff) (duration permanent))
      (status weak-c (category debuff) (duration permanent))
      (unit delta-test-carrier (stats (speed 1) (max_hp 10000))
        (skill wait (input_targets none))
        (passive (trigger seed entered_battle owner unlimited
          (each self (apply weak-a) (apply weak-b) (apply weak-c))))
      )
      (scenario (seed 731) (max_turns 1)
        (fighter delta demiurge-delta blue (gauge 100) (levels (code-icarus LEVEL)))
        (fighter ally delta-test-carrier blue (hp 1))
        (fighter enemy delta-test-carrier red)
        (act delta code-icarus ally))
    """
    let source = rawSource.Replace("LEVEL", string level)
    let result = batch source
    let ally = result.State.Units["ally"]
    eq 4024 ally.Hp
    eq (Rational.ofInt gauge) ally.Gauge
    eq (cooldown - 1) (result.State.Units["delta"].Cooldowns |> Map.tryFind "code-icarus" |> Option.defaultValue 0)
    let remaining = ally.Statuses |> Map.keys |> Set.ofSeq
    eq (if cleanseAll then Set.empty else Set ["weak-c"]) remaining
    let removed = result.Events |> List.choose (function StatusRemoved("ally", id, _, Dispelled) -> Some id | _ -> None)
    eq (if cleanseAll then ["weak-a"; "weak-b"; "weak-c"] else ["weak-a"; "weak-b"]) removed

[<Test>]
let s3GrantsTheExtraTurnToDeltaAndEtherBoostExcludesHealers () =
    let simulation =
        load (File.ReadAllText(Path.Combine(root, "scenarios/delta-ether-burst.battle")))
        |> Scenario.prepare |> ok
    let first, _ = Scenario.advanceUntilInput simulation |> ok
    match first with
    | InputRequired decision ->
        eq "delta" decision.Action.Turn.ActorId
        match Scenario.submit { SkillId = "code-reverse"; BurstLevel = 0; Targets = [] } decision |> ok with
        | TurnAdvanced(next, events) ->
            eq true (events |> List.exists (function StatusApplied("striker", "outerplane-ether-boost", _) -> true | _ -> false))
            eq false (next.State.Units["ally"].Statuses.ContainsKey "outerplane-ether-boost")
            eq true (next.State.Units["striker"].Statuses.ContainsKey "outerplane-ether-boost")
            match Scenario.advance next |> ok with
            | InputRequired following ->
                eq "delta" following.Action.Turn.ActorId
                eq Extra following.Action.Turn.Source
            | step -> failwithf "Expected Delta extra turn, received %A" step
        | step -> failwithf "Expected completed S3, received %A" step
    | step -> failwithf "Expected Delta decision, received %A" step

[<Test>]
let etherBoostReducesAnUnlockedBurstCostToZeroWithoutGrantingAp () =
    let source = """
      (unit striker (stats (speed 100) (max_hp 1000) (attack 500))
        (skill test-burst (input_targets none) (burst 1 100 1) (burst 2 150 1) (burst 3 200 1))
        (passive (trigger ether-entry entered_battle owner unlimited
          (targets self (apply outerplane-ether-boost)))))
      (unit enemy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 724) (max_turns 1)
        (fighter striker striker blue (ap 0) (growth 5))
        (fighter enemy enemy red)
        (act striker test-burst (burst 3)))
    """
    let result = batch source
    eq 0 result.State.Units["striker"].ActionPoints
    eq true (result.Events |> List.exists (function SkillUsed trace when trace.Action.ActorId = "striker" && trace.Action.Choice.BurstLevel = 3 -> true | _ -> false))

[<Test>]
let growthSixS3GrantsEtherBoostOnlyToLivingDarkNonhealers () =
    let baseSource = File.ReadAllText(Path.Combine(root, "scenarios/delta-ether-burst.battle"))
    let source =
        baseSource.Replace("(growth 5) (levels (code-reverse 5))", "(growth 6) (levels (code-reverse 5))")
            .Replace("(scenario (seed 722)", """
      (unit delta-scenario-dark-ally (stats (speed 30) (max_hp 1000) (attack 200)) (element dark) (battle_type attacker) (skill wait (input_targets none)))
      (unit delta-scenario-light-ally (stats (speed 30) (max_hp 1000) (attack 300)) (element light) (battle_type attacker) (skill wait (input_targets none)))
      (scenario (seed 722)""")
            .Replace("(fighter striker delta-scenario-striker blue (ap 0) (growth 5))", "(fighter striker delta-scenario-striker blue (ap 0) (growth 5))
 (fighter dark-ally delta-scenario-dark-ally blue)
 (fighter light-ally delta-scenario-light-ally blue)")
    let simulation = load source |> Scenario.prepare |> ok
    let first, _ = Scenario.advanceUntilInput simulation |> ok
    match first with
    | InputRequired decision ->
        match Scenario.submit { SkillId = "code-reverse"; BurstLevel = 0; Targets = [] } decision |> ok with
        | TurnAdvanced(_, events) ->
            let granted id = events |> List.exists (function StatusApplied(target, "outerplane-ether-boost", _) when target = id -> true | _ -> false)
            eq true (granted "striker")
            eq true (granted "dark-ally")
            eq false (granted "light-ally")
            eq false (granted "delta")
            eq false (granted "ally")
        | step -> failwithf "Expected completed S3, received %A" step
    | step -> failwithf "Expected Delta decision, received %A" step

[<Test>]
let s1BurstThreeClearsTheCastersSkillCooldowns () =
    let source = """
      (unit enemy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 725) (max_turns 3)
        (fighter delta demiurge-delta blue (gauge 100) (ap 95) (growth 5))
        (fighter enemy enemy red)
        (act delta code-icarus delta)
        (act delta code-reverse)
        (act delta code-purifier (burst 3) enemy))
    """
    let result = batch source
    eq false (result.State.Units["delta"].Cooldowns.ContainsKey "code-icarus")
    eq false (result.State.Units["delta"].Cooldowns.ContainsKey "code-reverse")
[<Test>]
let s3RevivesTheUnitThatHeldTheStatusWhenItDied () =
    let result = batch (File.ReadAllText(Path.Combine(root, "scenarios/delta-revival.battle")))
    eq true (result.Events |> List.exists (function Revived "delta" -> true | _ -> false))
    eq false result.State.Units["delta"].IsDead
    eq 1 result.State.Units["delta"].Hp

[<Test>]
let resistedApplicationCanTriggerTheGrowthEffectButEntryApplicationCannot () =
    let rawSource = """
      (status weak (category debuff) (duration permanent))
      (unit delta-test-enemy (stats (speed 1) (max_hp 10000))
        (skill cast (input_targets enemies 1)
          (effect first (each chosen (attempt weak 100% normal check (apply weak))))
          (effect second (each chosen (attempt weak 100% normal check (apply weak))))))
      (scenario (seed 732) (max_turns 2)
        (fighter delta demiurge-delta blue (gauge 100) (growth 3) (resilience 1000000))
        (fighter enemy delta-test-enemy red (gauge 100))
        (act delta code-purifier enemy)
        (act enemy cast delta))
    """
    let result = batch rawSource
    let resisted = result.Events |> List.filter (function EffectResisted _ -> true | _ -> false)
    eq 2 resisted.Length
    eq (Rational.ofInt 50) result.State.Units["delta"].Gauge
    eq 1 (result.Events |> List.filter (function EffectActivated trace when trace.Action.Choice.SkillId = "delta-resisted-ally" -> true | _ -> false) |> List.length)
