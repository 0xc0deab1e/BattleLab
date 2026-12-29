module BattleLab.Dsl.EquipmentEffectTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private fixture = """
(unit caster (stats (speed 120) (max_hp 100) (attack 10))
  (equipment_max_hp seal 20%)
  (passive (trigger innate entered_battle owner 1 (targets self (ap 1))))
  (passive (equipment seal) (trigger seal-entry entered_battle owner 1 (targets self (cp 2))))
  (passive (equipment seal (stars 6) (enhancement 10))
    (trigger seal-area attack_hit owner (per_action 1) (when (and (event_area) (event_action_kind selected))) (targets self (ap 4))))
  (passive (equipment seal (enhancement 10))
    (trigger seal-burst skill_used owner (per_action 1) (when (> event_burst_level 0)) (targets self (ap 2))))
  (passive (equipment badge) (trigger badge-entry entered_battle owner 1 (targets self (ap 3))))
  (passive (equipment badge) (trigger badge-crit attack_hit owner 1 (when (event_critical))
    (probability 50%) (targets self (cp 3))))
  (wg_bonus (equipment seal (stars 6) (enhancement 10))
    (if (and (not (action_area)) (not (action_kind assist))) 1 0))
  (wg_bonus (equipment badge (enhancement 2)) (if (action_kind selected) 2 0))
  (skill basic (slot 1) (input_targets enemies 1)
    (effect hit (targets chosen (damage 1)))
    (effect wg (targets (contacts action) (wg_damage 2)))
    (effect duplicate (targets (contacts action) (wg_damage 9))))
  (skill call (input_targets enemies 1)
    (effect more (targets self (follow_up basic chosen)))
    (effect help (targets other_allies (assist))))
  (skill area (input_targets none) (damage_policy area allow_revival)
    (effect hits (targets enemies (integer_damage 1000 normal (hit 500 2 reuse))))
    (effect wg (targets (contacts action) (wg_damage 2))) (burst 1 1 0))
  (skill critical (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 critical)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 8) (max_turns TURNS)
 (fighter a caster blue (gauge 100) GEAR STATS)
 HELPER
 (fighter x dummy red (weakness_gauge 20)) (fighter y dummy red (weakness_gauge 20)) ACT)
"""

let private input gear stats helper turns act =
    fixture.Replace("GEAR", gear).Replace("STATS", stats).Replace("HELPER", helper).Replace("TURNS", turns).Replace("ACT", act)
    |> load |> ok

let private ranked = "(equipment (seal (stars 6) (enhancement 10)))"
let private ranks enhancement stars = $"(equipment (seal (stars {stars}) (enhancement {enhancement})))"
let private ap id (state: BattleState) = state.Units[id].ActionPoints
let private wg id (state: BattleState) = state.Units[id].WeaknessGauge.Value.Current
let private cp (state: BattleState) = Map.tryFind "blue" state.TeamChainPoints |> Option.defaultValue 0

let private apChanges id events =
    events |> List.choose (function ActionPointsChanged(actor, before, after) when actor = id -> Some(before, after) | _ -> None)

[<TestCase("single", "x", 1, 0, 0, 1)>]
[<TestCase("area", "x y", 20, 0, 0, 40)>]
[<TestCase("area", "x y", 20, 95, 0, 100)>]
[<TestCase("area", "x y", 20, 0, 5, 45)>]
[<TestCase("single", "ally", 20, 0, 0, 0)>]
[<TestCase("single", "protected", 20, 0, 0, 0)>]
[<TestCase("single", "shared", 20, 0, 0, 0)>]
[<TestCase("finish", "guard", 20, 0, 0, 20)>]
[<TestCase("finish", "last", 20, 0, 0, 20)>]
let exclusiveKillApPaysTheDamageOwnerPerConfirmedEnemyDeath skill targets reward initial extra expected =
    let guard = if targets = "shared" then "(fighter guard guard red (hp 1))" else "(fighter guard dummy red (hp 1))"
    let opponents =
        if targets = "last" then "(fighter last guard red)"
        else $"(fighter x dummy red) (fighter y dummy red) (fighter protected protector red) (fighter shared dummy red) {guard}"
    let source = $"""
      (status floor (interceptor incoming 0 (retain_hp 1)))
      (status share (interceptor other_ally_incoming 0 (share 1/2)))
      (unit attacker (stats (speed 100) (max_hp 1000) (attack 100))
        (passive (trigger other-bonus death owner (per_action 1) (target enemy) (targets self (ap {extra}))))
        (skill single (effect strike (targets chosen (damage 100))))
        (skill area (input_targets enemies 2) (damage_policy area allow_revival)
          (effect strike (each chosen (damage 100) (damage 100))))
        (skill finish (effect strike (targets chosen (additional_damage 300)))))
      (unit dummy (stats (speed 1) (max_hp 100))
        (passive (trigger rise death any 1 (target owner) (kind death_reaction) (eligibility dead false false true)
          (targets (life self dead) (revive 20))))
        (skill wait))
      (unit protector (stats (speed 1) (max_hp 100))
        (passive (trigger protection entered_battle owner 1 (targets self (apply floor)))) (skill wait))
      (unit guard (stats (speed 1) (max_hp 100))
        (passive (trigger defense entered_battle owner 1 (targets self (apply share)))) (skill wait))
      (scenario (seed 7) (max_turns 1)
        (fighter a attacker blue (gauge 100) (ap {initial}) (max_ap 100) (exclusive_kill_ap {reward}))
        (fighter ally dummy blue)
        {opponents}
        (act a {skill} {targets}))"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq expected (ap "a" result.State)

[<TestCase("single", "owner", 1, 1)>]
[<TestCase("multi", "owner", 10, 10)>]
[<TestCase("area", "", 10, 10)>]
[<TestCase("fixed", "owner", 10, 0)>]
[<TestCase("evade", "owner", 10, 0)>]
[<TestCase("assist", "owner", 10, 10)>]
let exclusiveHitApBelongsToTheShieldedReceiverOncePerAttack skill targets reward expected =
    let source = $"""
      (status shell (interceptor incoming 0 (shield)))
      (unit attacker (stats (speed 100) (max_hp 1000) (attack 100))
        (skill single (slot 1) (input_targets enemies 1) (effect strike (targets chosen (damage 10))))
        (skill multi (input_targets enemies 1) (effect strike (each chosen (damage 10) (damage 10))))
        (skill area (input_targets none) (damage_policy area allow_revival) (effect strike (targets enemies (damage 10))))
        (skill fixed (input_targets enemies 1) (effect strike (targets chosen (additional_damage 10))))
        (skill evade (input_targets enemies 1) (effect strike (targets chosen (integer_damage 1000 missed))))
        (skill assist (input_targets enemies 1) (effect call (targets other_allies (assist)))))
      (unit receiver (stats (speed 1) (max_hp 1000))
        (passive (trigger shell entered_battle owner 1 (targets self (apply shell 100)))) (skill wait))
      (scenario (seed 7) (max_turns 1)
        (fighter a attacker blue (gauge 100) (exclusive_hit_ap 10))
        (fighter helper attacker blue)
        (fighter owner receiver red (ap 95) (max_ap 100) (exclusive_hit_ap {reward}))
        (fighter other receiver red)
        (act a {skill} {targets}))"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let capped = min (95 + expected) 100
    eq capped (ap "owner" result.State)
    eq (if capped = 95 then [] else [95, capped]) (apChanges "owner" result.Events)
    eq [] (apChanges "a" result.Events)
    eq 1000 result.State.Units["owner"].Hp

[<Test>]
let exclusiveHitApAcceptsACounterAndKeepsTheTwoOwnersSeparate () =
    let source = """
      (unit probe (stats (speed 100) (max_hp 100))
        (passive (trigger retaliation attack_contact enemy 1 (target owner) (counter_basic)))
        (skill hit (slot 1) (input_targets enemies 1) (effect strike (targets chosen (damage 10)))))
      (scenario (seed 7) (max_turns 1)
        (fighter a probe blue (gauge 100) (exclusive_hit_ap 10))
        (fighter b probe red (exclusive_hit_ap 1))
        (act a hit b))"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq [0, 10] (apChanges "a" result.Events)
    eq [0, 1] (apChanges "b" result.Events)

[<Test>]
let exclusiveKillApUsesThePeriodicDamageSourceRatherThanTheTurnActor () =
    let source = """
      (status poison (duration owner_turn_end 2)
        (periodic_damage poison owner_turn_end (fixed 150) 1000 dynamic once))
      (unit caster (stats (speed 100) (max_hp 100))
        (skill poison (input_targets enemies 1) (effect apply-poison (targets chosen (apply poison)))))
      (unit dummy (stats (speed 90) (max_hp 100))
        (skill wait (input_targets none)))
      (scenario (seed 2) (max_turns 2)
        (fighter a caster blue (gauge 101) (exclusive_kill_ap 2))
        (fighter x dummy red (gauge 100) (exclusive_hit_ap 10) (exclusive_kill_ap 20))
        (act a poison x) (act x wait))"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq [0, 2] (apChanges "a" result.Events)
    eq [] (apChanges "x" result.Events)
    eq true result.State.Units["x"].IsDead

let private familyFixture () =
    System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c85-equipment-families.battle"))

[<Test>]
let equipmentFamilyMergesRanksAndSelectsOneValuePerStaticStatKey () =
    let result = familyFixture () |> load |> ok |> Scenario.run |> ok
    let stats id =
        let unit = result.State.Units[id]
        unit.MaxHp, unit.Hp, unit.Defense
    eq (100, 50, 110) (stats "plain")
    eq (110, 55, 110) (stats "base")
    eq (125, 62, 140) (stats "ranked")
    eq (stats "ranked") (stats "alias")
    eq (stats "ranked") (stats "both")
    eq (125, 62, 135) (stats "higher")
    eq (100, 50, 100) (stats "imported")
    let belowThreshold =
        (familyFixture ()).Replace("(equipment seal)", "(equipment (seal (enhancement 9)))")
        |> load |> ok |> Scenario.run |> ok
    let low = belowThreshold.State.Units["base"]
    eq (stats "base") (low.MaxHp, low.Hp, low.Defense)

[<TestCase("(alias seal-plus10 12)", "Duplicate equipment alias")>]
[<TestCase("(alias seal 12)", "Duplicate equipment family member")>]
[<TestCase("(defense main 10 90%)", "Duplicate equipment stat enhancement")>]
let ambiguousEquipmentFamilyDeclarationsAreRejected row message =
    let source = (familyFixture ()).Replace("(alias seal-plus10 10)", $"(alias seal-plus10 10) {row}")
    match load source with
    | Error error -> Assert.That(sprintf "%A" error, Does.Contain message)
    | Ok _ -> Assert.Fail "Expected an equipment family validation error"

[<TestCase("", 1, 0, 100, 18)>]
[<TestCase("(equipment seal)", 1, 2, 120, 18)>]
[<TestCase("(equipment (seal (stars 5) (enhancement 10)))", 1, 2, 120, 18)>]
[<TestCase("(equipment (seal (stars 6) (enhancement 9)))", 1, 2, 120, 18)>]
[<TestCase("(equipment (seal (stars 6) (enhancement 10)) (badge (enhancement 2)))", 4, 2, 120, 15)>]
let equipmentRankAndIndependentGearModifyOnlyTheirOwnEffects gear expectedAp expectedCp hp expectedWg =
    let result = input gear "" "" "1" "(act a basic x)" |> Scenario.run |> ok
    eq (expectedAp, expectedCp, hp, expectedWg) (ap "a" result.State, cp result.State, result.State.Units["a"].MaxHp, wg "x" result.State)
    eq [20,expectedWg] (result.Events |> List.choose (function WeaknessGaugeChanged("x", before, after, _) -> Some(before, after) | _ -> None))

[<Test>]
let rankedGearRunsInAssembledInputWithoutReassemblingHp () =
    let manual = input ranked "" "" "1" "(act a basic x)" |> Scenario.run |> ok
    let assembled =
        "(stat_source assembled) (max_hp 120) (speed 120) (attack 10) (defense 0) (effectiveness 0) (resilience 0) " +
        "(critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
    let imported = input ranked assembled "" "1" "(act a basic x)" |> Scenario.run |> ok
    eq manual.State imported.State
    eq manual.Events imported.Events

[<Test>]
let rankedBurstAndAreaRewardsUseCauseAndSettleOnceAcrossTheClipTargets () =
    let scenario = input ranked "" "" "1" "(act a area (burst 1))"
    let result = Scenario.run scenario |> ok
    eq (6,2,18,18) (ap "a" result.State, cp result.State, wg "x" result.State, wg "y" result.State)
    eq [(0,1); (1,0); (0,2); (2,6)] (result.Events |> List.choose (function ActionPointsChanged("a",before,after) -> Some(before,after) | _ -> None))
    let low = input (ranks 9 6) "" "" "1" "(act a area (burst 1))" |> Scenario.run |> ok
    eq (0,18,18) (ap "a" low.State, wg "x" low.State, wg "y" low.State)

[<Test>]
let weaknessBonusAppliesToFollowUpsButExcludesAssists () =
    let helper = $"(fighter h caster blue {ranked})"
    let scenario = input ranked "" helper "1" "(act a call x)"
    let result = Scenario.run scenario |> ok
    let trace = result.Events |> List.choose (function SkillUsed trace -> Some(trace.Id, trace.Action.Kind) | _ -> None) |> Map.ofList
    let changes = result.Events |> List.choose (function
        | WeaknessGaugeChanged("x", before, after, Some action) -> Some(trace[action], before - after)
        | _ -> None)
    eq [(FollowUp,3); (Assist,2)] changes

[<Test>]
let rankGatesAndEquipmentSweepLeaveExactProbabilityWithTheExistingTrigger () =
    let scenario = input "(equipment badge)" "" "" "1" "(act a critical x)"
    let limits = { MaxDepth = 1; MaxNodes = None }
    let fixedChoice = { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed { SkillId = "critical"; BurstLevel = 0; Targets = ["x"] } }
    let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun view -> ap "a" view.State = 4 }
    let metric (view: EvaluationContext) = decimal (cp view.State)
    let settings = { SearchSettings.Default with Policies = [fixedChoice] }
    let request =
        { Settings = settings; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = metric; RetainLeaves = false }
    let exact = ExactAnalysis.run request scenario |> ok
    let half = Rational.ofDecimal 0.5m
    eq [(0m,half); (3m,half)] exact.Summary.Value.Distribution
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.Equipment "badge"; Values = InputValues.Discrete [0m;1m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal
          Objective = { Metric = metric; Direction = OptimizationDirection.Maximize } }
    let rows = (Sweep.runWith [fixedChoice] sweep scenario |> ok).Combinations
    eq [Verdict.No; Verdict.Yes] (rows |> List.map (fun row -> (row.Evaluation |> ok).Exists))

let private packRoot = System.IO.Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private documents folder =
    System.IO.Directory.GetFiles(System.IO.Path.Combine(packRoot, folder), "*.battle")
    |> Array.map (fun path -> path, System.IO.File.ReadAllText path)
    |> Array.toList

[<Test>]
let outerplaneRankedAliasesHaveIdenticalConfiguredPayloads () =
    let catalog = Dsl.loadCatalog (documents "units" @ documents "statuses") |> ok
    let baseline = input "" "" "" "1" "(act a basic x)" |> _.Units |> List.head |> _.Input
    let baselineUnit = { baseline with Equipment = Set.empty; EquipmentRanks = Map.empty }
    let mutable compared = 0
    let differences = System.Collections.Generic.HashSet<string>()
    for definition, _ in catalog.Units do
        let gear = definition.Id + "-ee"
        let alias = gear + "-plus10"
        let hasRank = function
            | EquipmentAtLeast(id, { Enhancement = Some 10 }, _) when id = gear -> true
            | _ -> false
        if definition.Unlocks |> List.exists (fun (gate, _, _) -> hasRank gate) then
            compared <- compared + 1
            let before =
                { definition with Unlocks = definition.Unlocks |> List.filter (fun (gate, _, _) -> not (hasRank gate)) }
            let levelsAt level = definition.Skills |> Map.map (fun _ skill -> min level (1 + skill.Levels.Length))
            let highestLevel = definition.Skills |> Map.values |> Seq.map (fun skill -> 1 + skill.Levels.Length) |> Seq.max
            let minimum, maximum = defaultArg definition.GrowthRange (1, 6)
            for growth in minimum .. maximum do
                for assembled in [false;true] do
                    for level in 1 .. highestLevel do
                        let levels = levelsAt level
                        let configure definition equipment rank =
                            let cfg =
                                { baselineUnit with Growth = growth; AssembledStats = assembled; Levels = levels
                                                    Equipment = Set.ofList equipment
                                                    EquipmentRanks = rank |> Option.map (fun n -> Map.ofList [gear, { Stars = Some 6; Enhancement = Some n; Breakthrough = None }]) |> Option.defaultValue Map.empty }
                            Content.configure definition cfg |> ok
                        let signature (x: ConfiguredUnit) =
                            // The canonical gear documents and legacy fallbacks use different route markers.
                            // SummerEmberTests, SantaSweetheartLunaTests and DianneTests replay the
                            // damage and simultaneous-input equivalence of their respective routes.
                            // AmeTests likewise verifies actual per-recipient damage for both routes.
                            let existingTrigger (trigger: EffectAst.Trigger) =
                                match definition.Id, trigger.Id with
                                | ("summer-knights-dream-ember" | "santa-sweetheart-luna"), ("ee-main-canonical" | "ee-main-legacy")
                                | "dianne", ("dianne-ee-dark-equipped" | "dianne-ee-dark-legacy")
                                | "demiurge-luna", ("luna-ee-dark-equipped" | "luna-ee-dark-legacy")
                                | "mystic-sage-ame", ("ame-ee-dark-equipped" | "ame-ee-dark-legacy") -> false
                                | _ -> true
                            // These two exact operations are idempotent when repeated
                            // adjacently. Each also has a dedicated damage/response replay.
                            let normalize skillId (skill: Skill) =
                                let collapsible (rule: EffectAst.DamagePolicyRule) =
                                    match definition.Id, skillId, rule.Patches with
                                    | "demiurge-luna", "moonlight-heralding-dawn", [AddSuppressedResponses s] ->
                                        s = Set.singleton SuppressCounter
                                    | "lisha", "meowteor-shower", [SetPenetrationBonus v] ->
                                        v = Rational.ofDecimal 0.30m
                                    | _ -> false
                                let rules = skill.DamagePolicyRules |> List.fold (fun active rule ->
                                    match active with
                                    | previous :: _ when previous = rule && collapsible rule -> active
                                    | _ -> rule :: active) [] |> List.rev
                                { skill with DamagePolicyRules = rules; Triggers = List.filter existingTrigger skill.Triggers }
                            Map.map normalize x.Skills, List.filter existingTrigger x.Triggers, x.WeaknessBonuses,
                            x.WeaknessModifiers, x.DamagePolicyRules, x.EquippedHp, x.Input.Application
                        let check what expected current =
                            if signature current <> signature expected then
                                differences.Add($"{definition.Id}: {what} (assembled={assembled})") |> ignore
                        for items, rank in [[], None; [gear], None; [gear], Some 0; [gear], Some 9; [alias], None; [gear;alias], Some 9] do
                            check "unchanged lower/no-rank/legacy" (configure before items rank) (configure definition items rank)
                        let oldAlias = configure before [alias] None
                        let oldImport = configure before [gear;alias] (Some 10)
                        check "legacy versus Import" oldAlias oldImport
                        check "explicit +10" oldAlias (configure definition [gear] (Some 10))
                        check "explicit +10 and alias" oldAlias (configure definition [gear;alias] (Some 10))
    Assert.That(differences, Is.Empty, System.String.Join("\n", differences))
    Assert.That(compared, Is.GreaterThanOrEqualTo(97), "The regression must exercise the broad OUTERPLANE rank cut, not only Hanbyul.")

let private runOuterplane slug source =
    let file = System.IO.Path.Combine(packRoot, "units", slug + ".battle")
    Dsl.loadMany ((file, System.IO.File.ReadAllText file) :: ("rank-fixture.battle", source) :: documents "statuses")
    |> ok |> Scenario.run |> ok

[<TestCase("", 0)>]
[<TestCase("(equipment (ais-wallenstein-ee (enhancement 0)))", 25)>]
[<TestCase("(equipment (ais-wallenstein-ee (enhancement 9)))", 25)>]
[<TestCase("(equipment (ais-wallenstein-ee (enhancement 10)))", 50)>]
[<TestCase("(equipment ais-wallenstein-ee-plus10)", 50)>]
[<TestCase("(equipment (ais-wallenstein-ee (enhancement 10)) ais-wallenstein-ee-plus10)", 50)>]
let aisRankReplacesRatherThanAddsPriority gear expected =
    let result = runOuterplane "ais-wallenstein" $"""
        (unit dummy (stats (speed 1) (max_hp 10000))
          (skill contact (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
        (scenario (seed 9) (max_turns 1)
           (fighter a ais-wallenstein blue (growth 3) {gear})
           (fighter x dummy red (gauge 100))
           (act x contact a))"""
    eq (Rational.ofInt expected) result.State.Units["a"].Gauge

[<TestCase("", 50, false)>]
[<TestCase("(equipment (demiurge-astei-ee (enhancement 9)))", 50, true)>]
[<TestCase("(equipment (demiurge-astei-ee (enhancement 10)))", 80, true)>]
[<TestCase("(equipment demiurge-astei-ee-plus10)", 80, true)>]
[<TestCase("(equipment (demiurge-astei-ee (enhancement 10)) demiurge-astei-ee-plus10)", 80, true)>]
let asteiRankAddsApWithoutDuplicatingOrReplacingBaseDuration gear expectedAp extended =
    let result = runOuterplane "demiurge-astei" $"""
        (unit dummy (stats (speed 1) (max_hp 100000)) (skill wait (input_targets none)))
        (scenario (seed 9) (max_turns 1)
           (fighter a demiurge-astei blue (growth 5) (gauge 100) {gear})
           (fighter x dummy red)
           (act a sanctuary-for-all))"""
    eq expectedAp (ap "a" result.State)
    let remaining = Map.tryFind "demiurge-astei-caretaker" result.State.Units["a"].Statuses |> Option.bind (List.tryHead >> Option.bind _.RemainingTurns)
    // Entry grants one turn. Sanctuary adds one if equipped; owner-end consumes one.
    eq (if extended then Some 1 else None) remaining

[<TestCase(false)>]
[<TestCase(true)>]
let akariRankedManualEffectivenessDoesNotReapplyToAssembledStats assembled =
    let stats =
        if assembled then
            "(stat_source assembled) (max_hp 5000) (speed 100) (attack 300) (defense 100) (effectiveness 200) (resilience 0) " +
            "(critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else "(effectiveness 100)"
    let result = runOuterplane "akari" $"""
        (unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
        (scenario (seed 9) (max_turns 1)
           (fighter a akari blue (growth 3) {stats} (equipment (akari-ee (enhancement 10)) akari-ee-plus10))
           (fighter x dummy red (gauge 100))
           (act x wait))"""
    let marker = result.State.Units["a"].Statuses |> Map.tryFind "akari-ee-effectiveness" |> Option.defaultValue []
    eq (if assembled then 0 else 1) marker.Length
    eq (Rational.ofInt 200) (EffectiveStats.value result.State result.State.Units["a"] EffectivenessStat)

[<TestCase("", true, 1, 1250)>]
[<TestCase("(equipment (dahlia-ee (enhancement 9)))", true, 1, 1250)>]
[<TestCase("(equipment (dahlia-ee (enhancement 10)))", false, 1, 1250)>]
[<TestCase("(equipment (dahlia-ee (enhancement 10)))", true, 1, 1625)>]
[<TestCase("(equipment dahlia-ee-plus10)", true, 2, 1690)>]
[<TestCase("(equipment (dahlia-ee (enhancement 10)) dahlia-ee-plus10)", true, 3, 1820)>]
[<TestCase("(equipment (dahlia-ee (enhancement 10)))", true, 4, 1820)>]
[<TestCase("(equipment (dahlia-ee (enhancement 10)))", true, 5, 2080)>]
let dahliaRankedIceLanceBoostsOnlyFrozenTarget gear frozen level expected =
    let ice = if frozen then "(passive (trigger frozen-at-entry entered_battle owner 1 (targets self (apply outerplane-freeze))))" else ""
    let result = runOuterplane "dahlia" $"""
        (unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element water)
          {ice} (skill wait (input_targets none)))
        (scenario (seed 9) (max_turns 1)
           (fighter a dahlia blue (growth 3) (gauge 100) (attack 1000)
             (critical_rate 0%%) (levels (icicle-lance {level})) {gear})
           (fighter x dummy red)
           (act a icicle-lance x))"""
    eq (10000 - expected) result.State.Units["x"].Hp

[<TestCase("(equipment (parti-ee (enhancement 9)))", 1)>]
[<TestCase("(equipment (parti-ee (enhancement 10)))", 2)>]
[<TestCase("(equipment parti-ee-plus10)", 2)>]
[<TestCase("(equipment (parti-ee (enhancement 10)) parti-ee-plus10)", 2)>]
let partiRankReplacesRatherThanStacksFineDiningAttackDuration gear duration =
    let result = runOuterplane "parti" $"""
        (unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
        (scenario (seed 9) (max_turns 1)
           (fighter a parti blue (growth 3) (gauge 100) {gear})
           (fighter x dummy red)
           (act a fine-dining x))"""
    let status = result.State.Units["a"].Statuses.["outerplane-attack-up"]
    eq 1 status.Length
    eq (Some duration) (List.head status).RemainingTurns
    let markers =
        result.State.Units["a"].Statuses
        |> Map.toList |> List.map fst |> List.filter (fun id -> id.StartsWith("parti-ee-attack"))
    eq 1 markers.Length

[<TestCase("(equipment (dahlia-ee (enhancement 9)))")>]
[<TestCase("(equipment (dahlia-ee (enhancement 10)) dahlia-ee-plus10)")>]
let dahliaRankedIceLanceDoesNotModifyAbsoluteZero gear =
    let result = runOuterplane "dahlia" $"""
        (unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element water)
          (passive (trigger frozen-at-entry entered_battle owner 1 (targets self (apply outerplane-freeze))))
          (skill wait (input_targets none)))
        (scenario (seed 9) (max_turns 1)
           (fighter a dahlia blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%%) {gear})
           (fighter x dummy red)
           (act a absolute-zero))"""
    eq 8740 result.State.Units["x"].Hp
