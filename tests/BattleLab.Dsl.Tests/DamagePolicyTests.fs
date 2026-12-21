module BattleLab.Dsl.DamagePolicyTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private damageRateSource =
    System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c83-damage-rate.battle"))

let private damageRateDeclaration = "(damage_rate_modifier break (when (is_break_active target)) 500)"

let private damageRateFixture (upgrade: int) removeAura migrated =
    let lifetime =
        if removeAura then "(targets (where other_allies (battle_type target provider)) (defeat synthetic))"
        else "(targets self (ap 0))"
    damageRateSource.Replace("UPGRADE", string upgrade).Replace("AURA_LIFETIME", lifetime)
        .Replace("STATUS_RATE", if migrated then damageRateDeclaration else "")
        .Replace("LEGACY_RATE",
            if migrated then "" else "(damage_rate (if (and (has_status actor focus) (is_break_active target)) 500 0))")

[<TestCase(10, false, 230, 180, 200)>]
[<TestCase(9, false, 220, 170, 200)>]
[<TestCase(10, true, 230, 180, 150)>]
let conditionalDamageRatesUseTheActiveTargetAndEachEffectOwner upgrade removeAura breakBoss afterRemove waterCritical =
    let result = damageRateFixture upgrade removeAura true |> load |> ok |> Scenario.run |> ok
    let requests actor target =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.SourceId = actor && row.Context.TargetId = target -> Some row.Context.Requested
            | _ -> None)
    // The scaled probe has the same active modifiers as the preceding attack, without its authored +200‰.
    eq [170; breakBoss; 7; breakBoss - 20; afterRemove; 170] (requests "a" "x")
    eq [120; breakBoss - 50; afterRemove - 50; 120] (requests "a" "y")
    eq [170; 170; 170; 170] (requests "a" "z")
    eq (if removeAura then [] else [150]) (requests "p" "x")
    eq [150] (requests "h" "x")
    eq [waterCritical] (requests "w" "x")
    eq 0I result.State.Random.DrawCount
    let focusSources =
        result.Events |> List.choose (function
            | StatusApplied("a", "focus", status) -> Some status.SourceId
            | _ -> None)
    eq ["a"; "p"] (List.sort focusSources)
    eq [1; 1; 5] (["x"; "y"; "z"] |> List.map (fun id -> result.State.Units[id].WeaknessGauge.Value.Current))

[<Test>]
let migratingOneStatusDeclarationPreservesTheLegacyPerRequestDamage () =
    let run migrated = damageRateFixture 10 false migrated |> load |> ok |> Scenario.run |> ok
    let legacy = run false
    let shared = run true
    eq legacy.Events shared.Events
    eq legacy.State shared.State

[<Test>]
let sharedDamageRateRejectsDuplicateDeclarationsAndUnavailableContext () =
    let valid = damageRateFixture 10 false true
    eq true (valid.Replace(damageRateDeclaration, damageRateDeclaration + " " + damageRateDeclaration) |> load |> Result.isError)
    eq true (valid.Replace(damageRateDeclaration, "(damage_rate_modifier break (when (event_critical)) 500)") |> load |> Result.isError)
    eq true (valid.Replace(damageRateDeclaration, "(damage_rate_modifier break (when (is_break_active target)) event_hp_lost)") |> load |> Result.isError)

[<TestCase("none", "x", "x", 20)>]
[<TestCase("one", "x", "y", 23)>]
[<TestCase("one", "y", "y", 23)>]
[<TestCase("many", "x", "z", 23)>]
[<TestCase("removed", "x", "x", 20)>]
[<TestCase("dead", "x", "y", 23)>]
[<TestCase("area", "x", "x y z", 20)>]
let authoredTargetPriorityKeepsHitGaugeAndReactionOnActualTargets mode original (expected: string) damage =
    let setup =
        match mode with
        | "removed" -> "(targets enemies (force_remove mark))"
        | "dead" -> "(targets (highest enemies hp) (defeat synthetic))"
        | _ -> "(targets self (ap 0))"
    let source =
        System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c8-target-priority.battle"))
            .Replace("PREPARATION", setup)
            .Replace("FIRST", if mode = "none" then "dummy" else "flagged")
            .Replace("SECOND", if mode = "none" || mode = "one" then "dummy" else "flagged")
            .Replace("ORIGINAL", original)
            .Replace("SKILL", if mode = "area" then "sweep" else "direct")
    let result = source |> load |> ok |> Scenario.run |> ok
    let targets = expected.Split(' ') |> Array.toList
    let action = result.Events |> List.pick (function SkillUsed trace -> Some trace | _ -> None)
    eq [original] action.Action.Choice.Targets
    let hits = result.Events |> List.choose (function
        | AttackHit info -> Some(info.TargetId, info.HpLost, info.Result.Context.Origin |> Option.map _.Id,
                                 info.Result.Context.Profile.Policy.IsArea)
        | _ -> None)
    eq (targets |> List.map (fun id -> id, damage, Some action.Id, mode = "area")) hits
    let weakened = result.Events |> List.choose (function
        | WeaknessGaugeChanged(id, before, after, origin) -> Some(id, before - after, origin)
        | _ -> None)
    eq (targets |> List.map (fun id -> id, 2, Some action.Id)) weakened
    eq targets (["x"; "y"; "z"] |> List.filter (fun id -> result.State.Units[id].ActionPoints = 1))

[<Test>]
let resolvedAffinityBelongsToTheDamageRequestAndItsOwnAction () =
    let result = System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c7-affinity.battle")) |> load |> ok |> Scenario.run |> ok
    let parent, child =
        result.Events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
        |> function [parent; child] -> parent, child | traces -> failwithf "Unexpected trace list %A" traces
    eq (Some parent.Id) child.ParentAction
    let requests target action =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = target
                                      && (row.Context.Origin |> Option.map _.Id) = Some action ->
                Some(row.Context.Requested, row.Context.ResolvedElementMultiplier)
            | _ -> None)
    for id, baseline, forced, ap in ["e", 120, 120, 3; "w", 80, 120, 1; "f", 100, 100, 0] do
        let row (amount: int) = amount, Some(Rational.ofDecimal (decimal amount / 100m))
        eq [row baseline; row forced] (requests id parent.Id)
        eq [row baseline; (1, None)] (requests id child.Id)
        eq ap result.State.Units[id].ActionPoints
    eq 0 result.State.Units["a"].ActionPoints

let private scenario source = load source |> ok
let private run source = scenario source |> Scenario.run |> ok
let private skills events = events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
let private damage events = events |> List.choose (function DamageResolved row -> Some row | _ -> None)
let private ap id (state: BattleState) = state.Units[id].ActionPoints
let private wg id (state: BattleState) = state.Units[id].WeaknessGauge.Value.Current
let private cp (state: BattleState) = Map.tryFind "blue" state.TeamChainPoints |> Option.defaultValue 0

let private forms = """
(status night (category unique))
(status guard (category unique) (interceptor incoming 0 (scale 50%) (area true)))
(equipment reward
  (passive (trigger area-hit attack_hit owner (per_action 1) (when (event_area)) (each self (ap 3) (cp 4))))
  (wg_bonus single (if (action_area) 0 1)))
(equipment restraint
  (damage_policy_patch counter (equipment restraint (enhancement 10)) (suppress_responses counter)))
(unit caster (stats (speed 120) (max_hp 100))
  (passive (equipment shadow) (trigger prepare entered_battle owner 1 (targets self (apply night))))
  (skill cast (input_targets enemies 1)
    (damage_policy single allow_revival)
    (damage_policy_patch (when (has_status actor night)) (scope area))
    (effect hit (if (action_area) (targets enemies (damage 20)) (targets chosen (damage 20))))
    (effect wg (targets (contacts action) (wg_damage 2)))))
(unit dummy (stats (speed 1) (max_hp 100))
  (passive (trigger prepare entered_battle owner 1 (targets self (apply guard))))
  (passive (trigger counter attack_hit enemy (per_action 1) (target owner) (kind counter) (use_skill reply keep)))
  (passive (trigger revenge attack_hit enemy (per_action 1) (target owner) (kind revenge) (use_skill reply keep)))
  (passive (trigger swift attack_hit enemy (per_action 1) (target owner) (kind swift_response) (use_skill reply keep)))
  (skill reply (input_targets none)))
(scenario (seed 9) (max_turns 1)
  (fighter a caster blue (gauge 100) (equipment reward GEAR))
  (fighter x dummy red (weakness_gauge 10)) OTHER (act a cast x))
"""

[<TestCase(false, false, false)>]
[<TestCase(true, false, true)>]
[<TestCase(true, true, true)>]
[<TestCase(false, true, true)>]
let formAndEquipmentChangeIndependentPartsOfTheRealHit dark multiple equipped =
    let gear =
        [ if dark then "shadow"
          if equipped then "(restraint (enhancement 10))" ]
        |> String.concat " "
    let other = if multiple then "(fighter y dummy red (weakness_gauge 10))" else ""
    let result = forms.Replace("GEAR", gear).Replace("OTHER", other) |> run
    let hits = damage result.Events
    let actions = skills result.Events
    let targets = if dark && multiple then ["x"; "y"] else ["x"]
    let suppressed = if equipped then Set.singleton SuppressCounter else Set.empty
    eq dark actions.Head.IsArea
    eq targets (hits |> List.map (fun hit -> hit.Context.TargetId))
    for hit in hits do
        eq dark hit.Context.Profile.Policy.IsArea
        eq suppressed hit.Context.Profile.Policy.SuppressedResponses
        eq (if dark then 10 else 20) hit.HpLost
    eq (List.replicate targets.Length actions.Head.Id) (hits |> List.map (fun hit -> hit.Context.Origin.Value.Id))
    eq (if dark then (3,4,8) else (0,0,7)) (ap "a" result.State, cp result.State, wg "x" result.State)
    let reactions = actions.Tail |> List.map (fun trace -> trace.Action.Kind) |> List.countBy id |> Map.ofList
    let kinds = if equipped then [Revenge; SwiftResponse] else [Counter; Revenge; SwiftResponse]
    eq (kinds |> List.map (fun kind -> kind, targets.Length) |> Map.ofList) reactions

let private tiers = """
(equipment sigil
  (damage_policy_patch change (equipment sigil (enhancement 10)) (replace_suppressed_responses revenge)))
(unit caster (stats (speed 120) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (damage_policy single allow_revival 10% (suppress_responses counter))
    (damage_policy_patch (when (action_kind selected)) (suppress_responses swift_response))
    (effect hit (targets chosen (damage 120)))
    (level 2 (damage_policy_patch (suppress_responses revenge) (penetration_bonus 20%)))
    (burst 1 1 0 (damage_policy_patch (when (= burst_level 1)) (scope area) (allow_responses revenge)))
    (burst 2 2 0 (damage_policy single allow_revival (suppress_responses revenge))))
  (unlock (growth 4) cast (damage_policy_patch (revival block_revival))))
(unit dummy (stats (speed 1) (max_hp 100))
  (passive (trigger rise death any 1 (target owner) (kind death_reaction) (eligibility dead false false true)
    (targets (life self dead) (revive 20))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1)
  (fighter a caster blue (gauge 100) (max_ap 3) (ap 3) (growth 4) (levels (cast 2)) GEAR)
  (fighter x dummy red) (act a cast (burst TIER) x))
"""

[<TestCase(0, false)>]
[<TestCase(1, false)>]
[<TestCase(1, true)>]
[<TestCase(2, false)>]
let skillLayersComposeInOrderAndLegacyWholeReplacementStillResets tier geared =
    let gear = if geared then "(equipment (sigil (enhancement 10)))" else ""
    let result = tiers.Replace("GEAR", gear).Replace("TIER", string tier) |> run
    let policy = (List.exactlyOne (damage result.Events)).Context.Profile.Policy
    let responses =
        if tier = 2 || geared then [SuppressRevenge]
        elif tier = 1 then [SuppressCounter; SuppressSwiftResponse]
        else [SuppressCounter; SuppressRevenge; SuppressSwiftResponse]
    eq (tier = 1, tier <> 2, Set.ofList responses) (policy.IsArea, policy.PreventsRevival, policy.SuppressedResponses)
    eq (if tier = 2 then Rational.ofInt 0 else Rational.ofDecimal 0.2m) policy.PenetrationBonus
    eq (if tier = 2 then 20 else 0) result.State.Units["x"].Hp
    eq (tier = 2) (result.Events |> List.exists (function Revived "x" -> true | _ -> false))

let private perRequest = """
(status shifted (category unique))
(equipment token (wg_bonus single (if (action_area) 0 1)))
(unit caster (stats (speed 100) (max_hp 100))
  (passive (trigger measure attack_contact owner (per_action_target 1) (when (event_area)) (targets self (ap 2))))
  (skill cast (input_targets none) (damage_policy single allow_revival)
    (damage_policy_patch (when (has_status actor shifted)) (scope area))
    (effect shift (targets self (apply shifted)))
    (effect contact (when (has_status actor shifted)
      (targets (lowest enemies hp 1) (with_damage_policy (scope area) (suppress_responses counter) CONTACT))))
    (effect request (targets enemies (with_damage_policy (scope area) (damage 10))))
    (effect default (targets enemies (damage 7)))
    (effect wg (targets (contacts action) (wg_damage 2)))))
(unit dummy (stats (speed 1) (max_hp 100))
  (passive (trigger counter attack_contact enemy 1 (target owner)
    (when (and (event_area) (event_skill cast))) (kind counter) (use_skill reply keep)))
  (passive (trigger revenge attack_contact enemy 1 (target owner)
    (when (event_area)) (kind revenge) (use_skill reply keep)))
  (skill reply (selectable false) (input_targets none)) (skill wait (input_targets none)))
(scenario (seed 18) (max_turns 1) (fighter a caster blue (gauge 100) (critical_rate 50%) (equipment token))
  (fighter x dummy red (hp 90) (weakness_gauge 10)) (fighter y dummy red (weakness_gauge 10)) (act a cast))
"""

[<Test>]
let damageRequestAndContactCanOverrideTheFrozenActionPolicy () =
    let result = perRequest.Replace("CONTACT", "(attack_contact)") |> run
    let start = (skills result.Events).Head
    eq false start.IsArea
    let contacts = result.Events |> List.choose (function PolicyAttackContact(trace,id,_,_,policy) -> Some(trace,id,policy) | _ -> None)
    let origin, target, policy = List.exactlyOne contacts
    eq (start,"x",true,Set.singleton SuppressCounter) (origin,target,policy.IsArea,policy.SuppressedResponses)
    let hits = damage result.Events
    eq [true; true; false; false] (hits |> List.map (fun hit -> hit.Context.Profile.Policy.IsArea))
    eq (List.replicate 4 (Some start)) (hits |> List.map (fun hit -> hit.Context.Origin))
    eq (73,83,4) (result.State.Units["x"].Hp, result.State.Units["y"].Hp, ap "a" result.State)
    eq (7,7) (wg "x" result.State, wg "y" result.State)
    // The contact suppresses only its own counter. The later area damage can reserve counters normally.
    let replies = skills result.Events |> List.tail
    eq 2 (replies |> List.filter (fun trace -> trace.Action.Kind = Counter) |> List.length)
    eq 2 (replies |> List.filter (fun trace -> trace.Action.Kind = Revenge) |> List.length)
    eq 1 (result.Events |> List.filter DamageCoverage.isUnquantified |> List.length)

[<Test>]
let patchingAContactDoesNotAddAProbabilityDraw () =
    let patched = perRequest.Replace("CONTACT", "(attack_contact roll_critical)")
    let original = patched.Replace("(with_damage_policy (scope area) (suppress_responses counter) (attack_contact roll_critical))", "(attack_contact roll_critical)")
    let observations source =
        let result = run source
        result.State.Random, (result.Events |> List.choose (function RandomDecision row -> Some row | _ -> None))
    let random, events = observations patched
    eq 1 events.Length
    eq (random, events) (observations original)

[<Test>]
let theSameSkillResolvesItsPolicyForAssistAndForSelectedUse () =
    let result = run """
    (unit lead (stats (speed 120) (max_hp 100))
      (skill call (input_targets enemies 1) (effect assist (targets other_allies (assist)))))
    (unit helper (stats (speed 100) (max_hp 100))
      (skill hit (slot 1) (input_targets enemies 1)
        (damage_policy single allow_revival)
        (damage_policy_patch (when (action_kind assist)) (scope area))
        (effect hit (targets chosen (damage 10)))))
    (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
    (scenario (seed 9) (max_turns 2) (fighter a lead blue (gauge 101)) (fighter h helper blue (gauge 100))
      (fighter x dummy red) (act a call x) (act h hit x))
    """
    let attacks = skills result.Events |> List.filter (fun trace -> trace.Action.ActorId = "h")
    eq [(Assist,true); (Selected,false)] (attacks |> List.map (fun trace -> trace.Action.Kind, trace.IsArea))
    eq [true; false] (damage result.Events |> List.map (fun hit -> hit.Context.Profile.Policy.IsArea))

[<Test>]
let dynamicPolicyIsSharedBySearchSweepSeedAndExactAnalysis () =
    let source = forms.Replace("GEAR", "shadow (restraint (enhancement 10))").Replace("OTHER", "")
    let input = scenario source
    let direct = Scenario.run input |> ok
    let limits = { MaxDepth = 1; MaxNodes = None }
    let metric (context: EvaluationContext) = decimal (wg "x" context.State)
    let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun context -> ap "a" context.State = 3 }
    let objective = { Metric = metric; Direction = OptimizationDirection.Maximize }
    let search = Analysis.find true goal limits (Scenario.prepare input |> ok) |> ok
    eq direct.Events search.FirstFound.Value.At.Events
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.Equipment "shadow"; Values = InputValues.Discrete [0m;1m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    let report = Sweep.run sweep input |> ok
    eq [Verdict.No,7m; Verdict.Yes,8m] (report.Combinations |> List.map (fun row ->
        let value = row.Evaluation |> ok
        value.Exists, value.Maximum.Value.Value))
    let seeds =
        { Seeds = SeedSet.Explicit [9UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = []; Window = None
          Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let seeded = (SeedAnalysis.run seeds input |> ok).Samples.Head.Evaluation |> ok
    eq direct.Events seeded.Success.Value.At.Events
    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = limits; Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []
          Metric = metric; RetainLeaves = true }
    let result = ExactAnalysis.run exact input |> ok
    eq [(8m, Rational.ofInt 1)] result.Summary.Value.Distribution
    eq direct.Events ((List.exactlyOne result.Leaves).History.Value.Checkpoints |> List.collect _.Events)
