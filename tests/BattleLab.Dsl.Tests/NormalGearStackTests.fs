module BattleLab.Dsl.NormalGearStackTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private unitDefinitions = """
(unit striker (stats (speed 100) (max_hp 100000) (attack 100)
                     (critical_rate 0.1) (critical_damage 1.5) (penetration 0.05) (resilience 120) (effectiveness 150))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 normal))))
 (skill critical (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 critical))))
 (skill repeated (input_targets enemies 1)
  (effect strike1 (targets chosen (integer_damage 1000 critical)))
  (effect strike2 (targets chosen (integer_damage 1000 critical))))
 (skill wait (input_targets none)))
(unit idle (stats (speed 1) (max_hp 100000) (attack 10))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 normal)))))
"""

let private stackCount id prefix (result: ScenarioResult) =
    result.State.Units[id].Statuses |> Map.toSeq |> Seq.sumBy (fun (key, instances) ->
        if key.StartsWith("outerplane-normal-stack-" + prefix + "-") then
            instances |> List.sumBy _.Stacks
        else 0)

let private stat id key (result: ScenarioResult) =
    EffectiveStats.value result.State result.State.Units[id] key

let private gear id tier = $"(equipment ({id} (breakthrough {tier})))"
let private scenario actorGear skill turns =
    let actions = List.replicate turns (if skill = "wait" then "(act a wait)" else $"(act a {skill} b)") |> String.concat " "
    unitDefinitions + $"""
(scenario (seed 42) (max_turns {turns})
 (fighter a striker blue (gauge 100) {actorGear})
 (fighter b idle red)
 {actions})
"""
let private play text = Dsl.load "stacks.battle" text |> ok |> Scenario.run |> ok

[<TestCase(0, 150)>]
[<TestCase(1, 185)>]
[<TestCase(2, 225)>]
[<TestCase(3, 260)>]
[<TestCase(4, 300)>]
let mindEyeActionStacksFiveAndEachTierHasExactRate tier bonus =
    // Non-attack actual skill actions count, but the independent gear effect
    // itself must not recursively count as another action.
    let id = if tier = 4 then "outerplane-weapon-93363" else "outerplane-weapon-759"
    let result = play (scenario (gear id tier) "wait" 7)
    eq 5 (stackCount "a" "minds-eye" result)
    eq (Rational.ofDecimal (0.1m + decimal bonus / 1000m)) (stat "a" CriticalRateStat result)
    eq 0 (stackCount "b" "minds-eye" result)

[<Test>]
let swordDanceOneSuccessfulGrantPerCriticalActionAndDamageGrowsOnlyAfterAction () =
    let result = play (scenario (gear "outerplane-weapon-92123" 4) "repeated" 7)
    eq 5 (stackCount "a" "sword-dance" result)
    eq (Rational.ofDecimal 2.0m) (stat "a" CriticalDamageStat result)
    let damage =
        result.Events |> List.choose (function DamageResolved item -> Some item.HpLost | _ -> None)
    eq [150;150;160;160;170;170;180;180;190;190;200;200;200;200] damage
    let noncritical = play (scenario (gear "outerplane-weapon-766" 4) "hit" 3)
    eq 0 (stackCount "a" "sword-dance" noncritical)
    eq (Rational.ofDecimal 1.5m) (stat "a" CriticalDamageStat noncritical)

[<TestCase(0, 105)>]
[<TestCase(1, 133)>]
[<TestCase(2, 161)>]
[<TestCase(3, 189)>]
[<TestCase(4, 210)>]
let revengeAccumulatesOnlyActualOwnerIncomingContacts tier bonus =
    let actions = List.replicate 9 "(act a repeated b)" |> String.concat " "
    let wearing = gear "outerplane-accessory-93402" tier
    let text = $"(scenario (seed 42) (max_turns 9) (fighter a striker blue (gauge 100)) (fighter b idle red (penetration 0) {wearing}) {actions})"
    let result = play (unitDefinitions + text)
    eq 7 (stackCount "b" "revenge" result)
    eq (Rational.ofDecimal(decimal bonus / 1000m)) (stat "b" PenetrationStat result)
    eq 0 (stackCount "a" "revenge" result)

[<TestCase(0, 120)>]
[<TestCase(1, 125)>]
[<TestCase(2, 130)>]
[<TestCase(3, 135)>]
[<TestCase(4, 140)>]
let maturationAtTurnStartAffectsCurrentDamageAndCaps tier attack =
    let result = play (scenario (gear "outerplane-accessory-93523" tier) "hit" 7)
    eq 5 (stackCount "a" "maturation" result)
    eq (Rational.ofInt attack) (stat "a" AttackStat result)
    let damage = result.Events |> List.choose (function DamageResolved item -> Some item.HpLost | _ -> None)
    let increment = (attack-100)/5
    eq [for n in 1..7 -> 100 + min n 5 * increment] damage

[<Test>]
let organizationStacksAtOwnTurnAndCoexistsWithMindEye () =
    let both = "(equipment (outerplane-accessory-93512 (breakthrough 4)) (outerplane-weapon-759 (breakthrough 4)))"
    let result = play (scenario both "wait" 7)
    eq 5 (stackCount "a" "organization" result)
    eq 5 (stackCount "a" "minds-eye" result)
    eq (Rational.ofDecimal 0.75m) (stat "a" CriticalRateStat result)
    let raw = scenario "(equipment (outerplane-accessory-1768 (breakthrough 4)))" "wait" 1
    match Scenario.prepare (Dsl.load "turn.battle" raw |> ok) |> ok |> Scenario.advance |> ok with
    | InputRequired decision ->
        eq (Rational.ofDecimal 0.17m) (EffectiveStats.value decision.Action.State decision.Action.State.Units["a"] CriticalRateStat)
    | step -> failwithf "Expected an action decision, got %A" step

[<TestCase(0, 500)>]
[<TestCase(1, 625)>]
[<TestCase(2, 750)>]
[<TestCase(3, 875)>]
[<TestCase(4, 1000)>]
let swordDanceExactChanceAndSeedReplay tier probability =
    // Forced critical has no hit-decision random branch, so the exact probability
    // mass is the equipment trigger chance. Inspect status rather than using the
    // selected action's damage, which is resolved before the new stack.
    let compiled = Dsl.load "chance.battle" (scenario (gear "outerplane-weapon-766" tier) "critical" 1) |> ok
    let policy = { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed { SkillId = "critical"; BurstLevel = 0; Targets = ["b"] } }
    let metric (context: EvaluationContext) =
        if context.State.Units["a"].Statuses.ContainsKey "outerplane-normal-stack-sword-dance-100" then 1m else 0m
    let success = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun view -> metric view = 1m }
    let limits = { MaxDepth = 1; MaxNodes = None }
    let request =
        { Settings = { SearchSettings.Default with Policies = [policy] }
          Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = limits; Budget = { MaxAttempts = None; MaxSplits = None }; Goal = success
          Constraints = []; Metric = metric; RetainLeaves = true }
    let result = ExactAnalysis.run request compiled |> ok
    eq (Rational.ofDecimal(decimal probability / 1000m)) result.Summary.Value.Success
    eq (Rational.ofInt 1) result.Summary.Value.Total
    let first = Scenario.run compiled |> ok
    eq first.Events (Scenario.run compiled |> ok).Events

[<TestCase(0, 500, 30)>]
[<TestCase(1, 625, 40)>]
[<TestCase(2, 750, 50)>]
[<TestCase(3, 875, 60)>]
[<TestCase(4, 1000, 70)>]
let organizationExactChanceAndOneStackAmount tier probability amount =
    let compiled = Dsl.load "organization.battle" (scenario (gear "outerplane-accessory-1768" tier) "wait" 1) |> ok
    let policy = { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed { SkillId = "wait"; BurstLevel = 0; Targets = [] } }
    let metric (context: EvaluationContext) =
        let current = EffectiveStats.value context.State context.State.Units["a"] CriticalRateStat
        if current = Rational.ofDecimal(0.1m + decimal amount / 1000m) then 1m else 0m
    let success = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun view -> metric view = 1m }
    let request =
        { Settings = { SearchSettings.Default with Policies = [policy] }
          Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = { MaxDepth = 1; MaxNodes = None }; Budget = { MaxAttempts = None; MaxSplits = None }
          Goal = success; Constraints = []; Metric = metric; RetainLeaves = true }
    let result = ExactAnalysis.run request compiled |> ok
    eq (Rational.ofDecimal(decimal probability / 1000m)) result.Summary.Value.Success

[<Test>]
let stackPolicyIsPermanentUniqueNonDispellableAndClearedAtDeath () =
    let configured = Dsl.load "duration.battle" (scenario (gear "outerplane-weapon-759" 4) "wait" 1) |> ok
    let item = configured.Statuses |> List.find (fun x -> x.Policy.Id = "outerplane-normal-stack-minds-eye-60")
    eq Unique item.Policy.Category
    eq Permanent item.Policy.Duration
    eq false item.Policy.Dispellable
    eq true item.Policy.EndsOnHolderDeath
    eq (AddStacks 5) item.Policy.StackPolicy
    let initial = play (scenario (gear "outerplane-weapon-759" 4) "wait" 1)
    eq 1 (stackCount "a" "minds-eye" initial)
    eq None initial.State.Units["a"].Statuses[item.Policy.Id].Head.RemainingTurns

[<Test>]
let preparedPartyAndRuntimeReconfigureActivateOnlyEquippedStackTriggers () =
    let baseText = scenario "" "wait" 1
    let baseline, change = Dsl.prepareParty ["base.battle", baseText] |> ok
    eq 0 (stackCount "a" "minds-eye" (Scenario.run baseline |> ok))
    let wearing = "(fighter a striker blue (gauge 100) (equipment (outerplane-weapon-759 (breakthrough 4))))"
    let variant = change ["a", "blue", "striker", wearing] |> ok
    let result = Scenario.run variant |> ok
    eq 1 (stackCount "a" "minds-eye" result)
    eq (Rational.ofDecimal 0.16m) (stat "a" CriticalRateStat result)
    let original = "(fighter a striker blue (gauge 100))"
    let baselineWith, replaceGear = Dsl.prepareParty ["equipped.battle", scenario (gear "outerplane-weapon-759" 4) "wait" 1] |> ok
    eq 1 (stackCount "a" "minds-eye" (Scenario.run baselineWith |> ok))
    let unequipped = replaceGear ["a", "blue", "striker", original] |> ok
    eq 0 (stackCount "a" "minds-eye" (Scenario.run unequipped |> ok))
    // Runtime gear optimization and PvP hypotheses reconfigure a compiled
    // scenario directly, hence an initially unequipped world must carry the
    // inactive internal policy too.
    let originalUnit = baseline.Units |> List.find (fun x -> x.Input.Participant.Combatant.Id = "a")
    let withGear = variant.Units |> List.find (fun x -> x.Input.Participant.Combatant.Id = "a")
    let input =
        { originalUnit.Input with Equipment = withGear.Input.Equipment
                                  EquipmentRanks = withGear.Input.EquipmentRanks }
    let configured = Content.reconfigure originalUnit input |> ok
    let world = { baseline with Units = baseline.Units |> List.map (fun u ->
                                      if u.Input.Participant.Combatant.Id = "a" then configured else u) }
    eq 1 (stackCount "a" "minds-eye" (Scenario.run world |> ok))
    eq 0 (stackCount "a" "minds-eye" (Scenario.run baseline |> ok))

[<Test>]
let internalStackPolicyCannotBeOverriddenByAuthoredStatus () =
    let source = "(status outerplane-normal-stack-minds-eye-60 (category buff))\n" + scenario (gear "outerplane-weapon-759" 4) "wait" 1
    match Dsl.load "reserved.battle" source with
    | Error diagnostic -> eq "Reserved normal equipment stack status ID" diagnostic.Message
    | Ok _ -> Assert.Fail("Authored status collides with a normal equipment stack policy")

[<TestCase(0, 10)>]
[<TestCase(1, 12)>]
[<TestCase(2, 15)>]
[<TestCase(3, 17)>]
[<TestCase(4, 20)>]
let eventMindEyeVariantsUseTheirOwnTiersAndFiveStackCap tier amount =
    for id in ["outerplane-weapon-479"; "outerplane-weapon-645"] do
        let one = play (scenario (gear id tier) "repeated" 1)
        eq 1 (stackCount "a" "minds-eye" one)
        eq (Rational.ofDecimal(0.1m + decimal amount / 1000m)) (stat "a" CriticalRateStat one)
        let capped = play (scenario (gear id tier) "wait" 11)
        eq 5 (stackCount "a" "minds-eye" capped)
        eq (Rational.ofDecimal(0.1m + decimal (5 * amount) / 1000m)) (stat "a" CriticalRateStat capped)
        eq 0 (stackCount "b" "minds-eye" capped)

[<TestCase(0, 20)>]
[<TestCase(1, 25)>]
[<TestCase(2, 30)>]
[<TestCase(3, 35)>]
[<TestCase(4, 40)>]
let irregularInspectionGuaranteedOneStackPerOwnTurnAndFiveStackCap tier amount =
    let equipped = gear "outerplane-accessory-1641" tier
    let one = play (scenario equipped "wait" 1)
    eq 1 (stackCount "a" "irregular-inspection" one)
    eq (Rational.ofDecimal(0.1m + decimal amount / 1000m)) (stat "a" CriticalRateStat one)
    let capped = play (scenario equipped "wait" 7)
    eq 5 (stackCount "a" "irregular-inspection" capped)
    eq (Rational.ofDecimal(0.1m + decimal (5 * amount) / 1000m)) (stat "a" CriticalRateStat capped)
    eq 0 (stackCount "b" "irregular-inspection" capped)

[<TestCase(0, 25)>]
[<TestCase(1, 31)>]
[<TestCase(2, 37)>]
[<TestCase(3, 43)>]
[<TestCase(4, 50)>]
let bladeSharpeningIsAttackRateAtTurnStartAndCapsAtEight tier amount =
    let equipped = gear "outerplane-accessory-1644" tier
    let one = play (scenario equipped "wait" 1)
    eq 1 (stackCount "a" "blade-sharpening" one)
    eq (Rational.ofDecimal(100m * (1m + decimal amount / 1000m))) (stat "a" AttackStat one)
    let capped = play (scenario equipped "wait" 10)
    eq 8 (stackCount "a" "blade-sharpening" capped)
    eq (Rational.ofDecimal(100m * (1m + decimal (8 * amount) / 1000m))) (stat "a" AttackStat capped)
    eq 0 (stackCount "b" "blade-sharpening" capped)

[<Test>]
let eventStackFamiliesApplyInDifferentPhasesAndRemainIndependent () =
    let both = "(equipment (outerplane-accessory-1641 (breakthrough 4)) (outerplane-weapon-645 (breakthrough 4)))"
    let source = scenario both "wait" 1
    match Scenario.prepare (Dsl.load "event-turn.battle" source |> ok) |> ok |> Scenario.advance |> ok with
    | InputRequired decision ->
        let actor = decision.Action.State.Units["a"]
        eq (Rational.ofDecimal 0.14m) (EffectiveStats.value decision.Action.State actor CriticalRateStat)
        eq false (actor.Statuses.ContainsKey "outerplane-normal-stack-minds-eye-20")
        eq true (actor.Statuses.ContainsKey "outerplane-normal-stack-irregular-inspection-40")
    | step -> failwithf "Expected an action decision, got %A" step
    let endState = play source
    eq (Rational.ofDecimal 0.16m) (stat "a" CriticalRateStat endState)
    let capped = play (scenario both "wait" 7)
    eq 5 (stackCount "a" "irregular-inspection" capped)
    eq 5 (stackCount "a" "minds-eye" capped)
    eq (Rational.ofDecimal 0.4m) (stat "a" CriticalRateStat capped)
    let attack = play (scenario (gear "outerplane-accessory-1644" 4) "hit" 10)
    let damage = attack.Events |> List.choose (function DamageResolved item -> Some item.HpLost | _ -> None)
    eq [for n in 1..10 -> 100 + min n 8 * 5] damage

[<Test>]
let skippedOwnTurnStacksButEnemyTurnAndAbsentActionDoNot () =
    let unitWithSkip = """
      (status fixture-skip (blocks_action true))
      (unit striker (stats (speed 100) (max_hp 1000))
        (passive (trigger entry entered_battle owner 1 (targets self (apply fixture-skip))))
        (skill wait (slot 1) (input_targets none)))
      (unit idle (stats (speed 1) (max_hp 1000))
        (skill hit (slot 1) (input_targets enemies 1) (effect strike (targets chosen (damage 1)))))
      """
    let both = "(equipment (outerplane-accessory-1641 (breakthrough 4)) (outerplane-weapon-479 (breakthrough 4)))"
    let result = play (unitWithSkip + $"""
        (scenario (seed 42) (max_turns 2)
          (fighter a striker blue (gauge 100) {both})
          (fighter b idle red (gauge 100) (speed 1))
          (act b hit a))
        """)
    eq true (result.Events |> List.exists (function ActionSkipped(turn, ActionBlocked) when turn.ActorId = "a" -> true | _ -> false))
    eq 1 (stackCount "a" "irregular-inspection" result)
    eq 0 (stackCount "a" "minds-eye" result)

[<Test>]
let eventStacksAreRemovedOnDeathAndNotOnReassemblyOfOriginalScenario () =
    let definitions = """
      (unit stacker (stats (speed 100) (max_hp 1000) (attack 100))
        (skill wait (slot 1) (input_targets none)))
      (unit killer (stats (speed 1) (max_hp 1000) (attack 100))
        (skill defeat (slot 1) (input_targets enemies 1)
          (effect end (targets chosen (defeat fixture)))))
      """
    let both = "(equipment (outerplane-accessory-1641 (breakthrough 4)) (outerplane-weapon-479 (breakthrough 4)))"
    let result = play (definitions + $"""
      (scenario (seed 42) (max_turns 2)
        (fighter a stacker blue (gauge 100) {both})
        (fighter reserve stacker blue (speed 1))
        (fighter b killer red (gauge 100))
        (act a wait) (act b defeat a))
      """)
    eq true result.State.Units["a"].IsDead
    eq 0 (stackCount "a" "irregular-inspection" result)
    eq 0 (stackCount "a" "minds-eye" result)
    let raw = scenario "" "wait" 1
    let baseline, change = Dsl.prepareParty ["base.battle", raw] |> ok
    let configured = change ["a", "blue", "striker", $"(fighter a striker blue (gauge 100) {both})"] |> ok
    let equipped = Scenario.run configured |> ok
    eq 1 (stackCount "a" "irregular-inspection" equipped)
    eq 1 (stackCount "a" "minds-eye" equipped)
    let fresh = Scenario.run baseline |> ok
    eq 0 (stackCount "a" "irregular-inspection" fresh)
    eq 0 (stackCount "a" "minds-eye" fresh)

[<TestCase(0, 10)>]
[<TestCase(1, 12)>]
[<TestCase(2, 15)>]
[<TestCase(3, 17)>]
[<TestCase(4, 20)>]
let shiningBarrelUsesResilienceRateAndNeverEffectiveness tier amount =
    let equipment = gear "outerplane-accessory-1651" tier
    let source = scenario equipment "repeated" 1
    match Scenario.prepare (Dsl.load "barrel.battle" source |> ok) |> ok |> Scenario.advance |> ok with
    | InputRequired decision ->
        let actor = decision.Action.State.Units["a"]
        eq (Rational.ofInt 120) (EffectiveStats.value decision.Action.State actor ResilienceStat)
        eq (Rational.ofInt 150) (EffectiveStats.value decision.Action.State actor EffectivenessStat)
    | step -> failwithf "Expected an action decision, got %A" step
    let once = play source
    eq 1 (stackCount "a" "shining-barrel" once)
    eq (Rational.ofDecimal(120m * (1m + decimal amount / 1000m))) (stat "a" ResilienceStat once)
    eq (Rational.ofInt 150) (stat "a" EffectivenessStat once)
    let capped = play (scenario equipment "wait" 7)
    eq 5 (stackCount "a" "shining-barrel" capped)
    eq (Rational.ofDecimal(120m * (1m + decimal (5 * amount) / 1000m))) (stat "a" ResilienceStat capped)
    eq (Rational.ofInt 150) (stat "a" EffectivenessStat capped)
    eq 0 (stackCount "b" "shining-barrel" capped)

[<Test>]
let shiningBarrelAndMindEyeStackIndependentlyAndAreRemovedAtDeath () =
    let both = "(equipment (outerplane-accessory-1651 (breakthrough 4)) (outerplane-weapon-479 (breakthrough 4)))"
    let result = play (scenario both "wait" 7)
    eq 5 (stackCount "a" "shining-barrel" result)
    eq 5 (stackCount "a" "minds-eye" result)
    eq (Rational.ofInt 132) (stat "a" ResilienceStat result)
    eq (Rational.ofDecimal 0.20m) (stat "a" CriticalRateStat result)
    let definitions = """
      (unit stacker (stats (speed 100) (max_hp 1000) (attack 100))
        (skill wait (slot 1) (input_targets none)))
      (unit killer (stats (speed 1) (max_hp 1000) (attack 100))
        (skill defeat (slot 1) (input_targets enemies 1)
          (effect end (targets chosen (defeat fixture)))))
      """
    let defeated = play (definitions + $"""
      (scenario (seed 42) (max_turns 2)
        (fighter a stacker blue (gauge 100) {both})
        (fighter reserve stacker blue (speed 1))
        (fighter b killer red (gauge 100))
        (act a wait) (act b defeat a))
      """)
    eq true defeated.State.Units["a"].IsDead
    eq 0 (stackCount "a" "shining-barrel" defeated)
    eq 0 (stackCount "a" "minds-eye" defeated)
    let skipped = play ("""
      (status fixture-skip (blocks_action true))
      (unit stacker (stats (speed 100) (max_hp 1000))
        (passive (trigger entry entered_battle owner 1 (targets self (apply fixture-skip))))
        (skill wait (slot 1) (input_targets none)))
      (unit idle (stats (speed 1) (max_hp 1000))
        (skill hit (slot 1) (input_targets enemies 1) (effect strike (targets chosen (damage 1)))))
      """ + $"""
      (scenario (seed 42) (max_turns 2)
        (fighter a stacker blue (gauge 100) {both})
        (fighter b idle red (gauge 100))
        (act b hit a))
      """)
    eq true (skipped.Events |> List.exists (function ActionSkipped(turn, ActionBlocked) when turn.ActorId = "a" -> true | _ -> false))
    eq 0 (stackCount "a" "shining-barrel" skipped)
    eq 0 (stackCount "a" "minds-eye" skipped)
