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
      for id in ["revival"; "effect-resistance"; "defense-down"] do
          let file = Path.Combine(root, "statuses", "outerplane-" + id + ".battle")
          yield file, File.ReadAllText file
      yield! Directory.EnumerateFiles(Path.Combine(root, "statuses"), "demiurge-delta-*.battle")
             |> Seq.sort
             |> Seq.map (fun file -> file, File.ReadAllText file) ]

let private ok = function Ok value -> value | Error error -> failwithf "Expected success, got %A" error
let private load source = BattleLab.Dsl.ChainPackFixtures.load (deltaDocs @ ["delta-test.battle", source]) |> ok
let private batch source = load source |> Scenario.run |> ok

let private deltaWithInitialCooldowns =
    deltaDocs
    |> List.map (fun (file, source) ->
        if file = deltaFile then
            let injected = "(passive (trigger delta-test-cooldowns entered_battle owner unlimited\n" +
                           "  (each self (set_cooldown code-icarus 4) (set_cooldown code-reverse 4))))\n"
            file, source.Replace("(stats (speed 109)", injected + " (stats (speed 109)")
        else file, source)

let private batchWithDeltaInitialCooldowns source =
    BattleLab.Dsl.ChainPackFixtures.load (deltaWithInitialCooldowns @ ["delta-test.battle", source]) |> ok |> Scenario.run |> ok

let private registeredDeltaLunaAmeDocs =
    let pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    [ yield Path.Combine(pack, "units/demiurge-delta.battle")
      yield Path.Combine(pack, "units/demiurge-luna.battle")
      yield Path.Combine(pack, "units/mystic-sage-ame.battle")
      yield Path.Combine(pack, "statuses/outerplane-ether-boost.battle")
      yield Path.Combine(pack, "statuses/outerplane-stun.battle")
      for id in ["immortality"; "invincibility"; "attack-up"; "critical-up"; "revival"; "effect-resistance"; "defense-down"] do
          yield Path.Combine(pack, "statuses", "outerplane-" + id + ".battle")
      yield! Directory.EnumerateFiles(Path.Combine(pack, "statuses"), "demiurge-delta-*.battle") |> Seq.sort
      yield! Directory.EnumerateFiles(Path.Combine(pack, "statuses"), "demiurge-luna-*.battle") |> Seq.sort
      yield! Directory.EnumerateFiles(Path.Combine(pack, "statuses"), "mystic-sage-ame-*.battle") |> Seq.sort
      yield Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/synthetic/units/reserve.battle") ]
    |> List.map (fun file -> file, File.ReadAllText file)

let private nextInput simulation =
    let step, _ = Scenario.advanceUntilInput simulation |> ok
    match step with
    | InputRequired decision -> decision
    | step -> failwithf "Expected an input decision, received %A" step

let private submitChoice skill burst targets decision =
    Scenario.submit { SkillId = skill; BurstLevel = burst; Targets = targets } decision |> ok
    |> function
       | TurnAdvanced(next, events) -> next, events
       | step -> failwithf "Expected a completed action, received %A" step

let private combinedScenarioSource () =
    let path = Path.Combine(root, "scenarios/delta-ame-luna-ether-burst.battle")
    File.ReadAllLines(path)
    |> Array.filter (fun line -> not (line.TrimStart().StartsWith("(act ", System.StringComparison.Ordinal)))
    |> String.concat "\n"
    |> fun source -> source + "\n)"

[<Test>]
let defaultProfileAndEntryGrowthAreAppliedWithoutAddingTheDisplayedSpeedBonusTwice () =
    let sim =
        load """
        (unit delta-test-healer (stats (speed 80) (max_hp 1000)) (battle_type healer) (skill wait (input_targets none)))
        (scenario (seed 730) (max_turns 0)
          (fighter delta demiurge-delta blue (growth 6))
          (fighter ally delta-test-healer blue)
          (fighter enemy delta-test-healer red))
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

[<TestCase(1, 1)>]
[<TestCase(2, 2)>]
[<TestCase(5, 3)>]
let s1BurstChargesTheOriginalHealingTargetAndDamagesEnemyWg level expectedWg =
    let source =
        File.ReadAllText(Path.Combine(root, "scenarios/delta-s1-burst-binding.battle"))
            .Replace("(code-purifier 1)", $"(code-purifier {level})")
            .Replace("(fighter enemy delta-scenario-enemy red)", "(fighter enemy delta-scenario-enemy red (weakness_gauge 10))")
    let result = batch source
    eq 70 result.State.Units["lowest"].ActionPoints
    eq 0 result.State.Units["next"].ActionPoints
    eq 0 result.State.Units["enemy"].ActionPoints
    let wgChanges =
        result.Events |> List.choose (function WeaknessGaugeChanged(id, before, after, _) -> Some(id, before - after) | _ -> None)
    eq ["enemy", expectedWg] wgChanges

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
let effectResistanceIncreaseRetainsTheCurrentFlatOneHundredHypothesis () =
    let source = """
      (unit delta-test-carrier (stats (speed 1) (max_hp 1000) (resilience 246)) (skill wait (input_targets none)))
      (unit enemy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 733) (max_turns 1)
        (fighter delta demiurge-delta blue (gauge 100) (ap 90) (growth 3))
        (fighter ally delta-test-carrier blue (hp 1))
        (fighter enemy enemy red)
        (act delta code-purifier (burst 2) enemy))
    """
    let result = batch source
    eq (Rational.ofInt 346) (EffectiveStats.value result.State result.State.Units["ally"] ResilienceStat)

[<Test>]
let s3GrantsTheExtraTurnToDeltaAndEtherBoostExcludesHealers () =
    let source =
        File.ReadAllText(Path.Combine(root, "scenarios/delta-ether-burst.battle"))
            .Replace("(act delta code-reverse)", "")
            .Replace("(act delta code-purifier enemy)", "")
    let simulation =
        load source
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
    let baseSource =
        File.ReadAllText(Path.Combine(root, "scenarios/delta-ether-burst.battle"))
            .Replace("(act delta code-reverse)", "")
            .Replace("(act delta code-purifier enemy)", "")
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
let s1BurstThreeClearsEveryCooldownOnTheInitiallySelectedAlly () =
    let source = """
      (unit delta-test-cooldown-ally (stats (speed 1) (max_hp 1000))
        (skill ally-one (input_targets none) (cooldown 4))
        (skill ally-two (input_targets none) (cooldown 5))
        (skill wait (input_targets none))
        (passive (trigger ally-test-cooldowns entered_battle owner unlimited
          (each self (set_cooldown ally-one 4) (set_cooldown ally-two 5)))))
      (unit enemy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 725) (max_turns 1)
        (fighter delta demiurge-delta blue (gauge 100) (ap 95) (growth 5))
        (fighter ally delta-test-cooldown-ally blue (hp 1))
        (fighter enemy enemy red)
        (act delta code-purifier (burst 3) enemy))
    """
    let result = batchWithDeltaInitialCooldowns source
    eq Map.empty result.State.Units["ally"].Cooldowns
    eq (Some 3) (Map.tryFind "code-icarus" result.State.Units["delta"].Cooldowns)
    eq (Some 3) (Map.tryFind "code-reverse" result.State.Units["delta"].Cooldowns)

[<Test>]
let s1BurstThreeClearsDeltaCooldownsWhenDeltaWasTheInitialHealingTarget () =
    let source = """
      (unit delta-test-cooldown-ally (stats (speed 1) (max_hp 1000))
        (skill ally-one (input_targets none) (cooldown 4))
        (skill wait (input_targets none))
        (passive (trigger ally-test-cooldowns entered_battle owner unlimited
          (targets self (set_cooldown ally-one 4)))))
      (unit enemy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 726) (max_turns 1)
        (fighter delta demiurge-delta blue (gauge 100) (hp 1) (ap 95) (growth 5))
        (fighter ally delta-test-cooldown-ally blue)
        (fighter enemy enemy red)
        (act delta code-purifier (burst 3) enemy))
    """
    let result = batchWithDeltaInitialCooldowns source
    eq Map.empty result.State.Units["delta"].Cooldowns
    eq (Some 4) (Map.tryFind "ally-one" result.State.Units["ally"].Cooldowns)

[<TestCase(0)>]
[<TestCase(1)>]
[<TestCase(2)>]
[<TestCase(3)>]
let s1AndEveryBurstStageUseTheSharedPublishedAttackCoefficient burstLevel =
    let burst = if burstLevel = 0 then "" else sprintf "(burst %d)" burstLevel
    let template = """
      (unit enemy (stats (speed 1) (max_hp 1000)) (element dark) (skill wait (input_targets none)))
      (scenario (seed 727) (max_turns 1)
        (fighter delta demiurge-delta blue (gauge 100) (ap 95) (growth 5) (attack 100) (critical_rate 0%))
        (fighter enemy enemy red)
        (act delta code-purifier BURST enemy))
      """
    let source = template.Replace("BURST", burst)
    let result = batch source
    eq 860 result.State.Units["enemy"].Hp // ATK 100 × 1.400
    eq 1 (result.Events |> List.filter (function AttackHit _ -> true | _ -> false) |> List.length)
    eq true (result.Events |> List.exists (function DamageResolved _ -> true | _ -> false))
[<Test>]
let s3RecoveryPreventsFirstDeathButDoesNotTriggerAgain () =
    let result = batch (File.ReadAllText(Path.Combine(root, "scenarios/delta-revival.battle")))
    eq 1 (result.Events |> List.filter (function Died "delta" -> true | _ -> false) |> List.length)
    eq 0 (result.Events |> List.filter (function Revived "delta" -> true | _ -> false) |> List.length)
    eq 1 (result.Events |> List.filter (function StatusRemoved("delta", "outerplane-revival", _, Depleted) -> true | _ -> false) |> List.length)
    eq true result.State.Units["delta"].IsDead
    eq 0 result.State.Units["delta"].Hp
    eq false (result.State.Units["delta"].Statuses.ContainsKey "outerplane-revival")

[<Test>]
let registeredAmeLunaAndDeltaEtherBoostControlsBurstCostAvailabilityAndExpiry () =
    let interactiveSource = (combinedScenarioSource ()).Replace("(max_turns 5)", "(max_turns 8)")
    let scenario =
        BattleLab.Dsl.ChainPackFixtures.load (registeredDeltaLunaAmeDocs @ ["combined.battle", interactiveSource])
        |> ok
        |> Scenario.prepare |> ok
    let choose expected skill burst targets simulation =
        let decision = nextInput simulation
        eq expected decision.Action.Turn.ActorId
        submitChoice skill burst targets decision
    let afterDrain, _ = choose "ap-drain" "drain-ap" 0 ["luna"] scenario
    let afterDeltaS3, _ = choose "delta" "code-reverse" 0 [] afterDrain
    let afterDeltaExtra, _ = choose "delta" "code-purifier" 0 ["enemy"] afterDeltaS3
    let afterAme, _ = choose "ame" "time-of-enlightenment" 0 [] afterDeltaExtra
    let lunaDecision = nextInput afterAme
    eq "luna" lunaDecision.Action.Turn.ActorId
    eq 0 lunaDecision.Action.State.Units["luna"].ActionPoints
    eq true (lunaDecision.Action.State.Units["luna"].Statuses.ContainsKey "outerplane-ether-boost")
    let burst = lunaDecision.Options |> List.find (fun option -> option.SkillId = "heavens-fall" && option.BurstLevel = 3)
    eq 0 burst.ApCost
    eq true burst.Available

    let burstThree, burstEvents = submitChoice "heavens-fall" 3 [] lunaDecision
    eq 0 burstThree.State.Units["luna"].ActionPoints
    eq false (burstThree.State.Units["luna"].Statuses.ContainsKey "outerplane-ether-boost")
    eq true (burstEvents |> List.exists (function SkillUsed trace when trace.Action.ActorId = "luna" && trace.Action.Choice.BurstLevel = 3 -> true | _ -> false))

    let s2, _ = submitChoice "abraxas" 0 [] lunaDecision
    let lunaExtra = nextInput s2
    eq "luna" lunaExtra.Action.Turn.ActorId
    eq Extra lunaExtra.Action.Turn.Source
    eq false (lunaExtra.Action.State.Units["luna"].Statuses.ContainsKey "outerplane-ether-boost")
    let restoredBurst = lunaExtra.Options |> List.find (fun option -> option.SkillId = "heavens-fall" && option.BurstLevel = 3)
    eq 200 restoredBurst.ApCost
    eq false restoredBurst.Available
    eq 25 lunaExtra.Action.State.Units["luna"].ActionPoints

[<Test>]
let etherBoostReducesCostButDoesNotUnlockAGrowthLockedBurst () =
    let source = combinedScenarioSource ()
    let scenario = BattleLab.Dsl.ChainPackFixtures.load (registeredDeltaLunaAmeDocs @ ["locked.battle", source]) |> ok
    let units =
        scenario.Units |> List.map (fun unit ->
            if unit.Input.Participant.Combatant.Id = "luna" then
                Content.configure unit.Definition { unit.Input with Growth = 3 } |> ok
            else unit)
    let simulation = { scenario with MaxTurns = 8; Units = units } |> Scenario.prepare |> ok
    let choose skill targets sim =
        let decision = nextInput sim
        let next, _ = submitChoice skill 0 targets decision
        next
    let afterDrain = choose "drain-ap" ["luna"] simulation
    let afterS3 = choose "code-reverse" [] afterDrain
    let afterExtra = choose "code-purifier" ["enemy"] afterS3
    let afterAme = choose "time-of-enlightenment" [] afterExtra
    let luna = nextInput afterAme
    eq "luna" luna.Action.Turn.ActorId
    eq true (luna.Action.State.Units["luna"].Statuses.ContainsKey "outerplane-ether-boost")
    let burst = luna.Options |> List.find (fun option -> option.SkillId = "heavens-fall" && option.BurstLevel = 3)
    eq 200 burst.ApCost
    eq false burst.Available

[<TestCase(3, 10, 0)>]
[<TestCase(4, 50, 1)>]
let resistedApplicationGrowthUnlocksAtFourStarsButEntryApplicationCannot growth expectedGauge expectedActivations =
    let rawSource = """
      (status weak (category debuff) (duration permanent))
      (unit delta-test-enemy (stats (speed 1) (max_hp 10000))
        (skill cast (input_targets enemies 1)
          (effect first (each chosen (attempt weak 100% normal check (apply weak))))
          (effect second (each chosen (attempt weak 100% normal check (apply weak))))))
      (scenario (seed 732) (max_turns 2)
        (fighter delta demiurge-delta blue (gauge 100) (growth GROWTH) (resilience 1000000))
        (fighter enemy delta-test-enemy red (gauge 100))
        (act delta code-purifier enemy)
        (act enemy cast delta))
    """
    let result = batch (rawSource.Replace("GROWTH", string growth))
    let resisted = result.Events |> List.filter (function EffectResisted _ -> true | _ -> false)
    eq 2 resisted.Length
    eq (Rational.ofInt expectedGauge) result.State.Units["delta"].Gauge
    eq expectedActivations (result.Events |> List.filter (function EffectActivated trace when trace.Action.Choice.SkillId = "delta-resisted-ally" -> true | _ -> false) |> List.length)

[<TestCase(1,140)>]
[<TestCase(2,150)>]
[<TestCase(3,150)>]
[<TestCase(4,150)>]
[<TestCase(5,150)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = batch $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a demiurge-delta blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (code-purifier {level})))
      (fighter d coefficient-dummy red) (act a code-purifier d))"""
    eq (10000-damage) result.State.Units["d"].Hp
