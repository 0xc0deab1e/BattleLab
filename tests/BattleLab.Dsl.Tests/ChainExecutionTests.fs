module BattleLab.Dsl.ChainExecutionTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private useTraces events = events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
let private members events = useTraces events |> List.filter (fun trace -> trace.Action.Kind = ChainMember)
let private cancelled events = events |> List.choose (function ActionCancelled action when action.Kind = ChainMember -> Some action.ActorId | _ -> None)
let private limits = { MaxDepth = 1; MaxNodes = None }
let private leadChoice = { SkillId = "start"; BurstLevel = 0; Targets = ["x"] }
let private run source = source |> load |> ok |> Scenario.run |> ok

[<Test>]
let chainMemberAdjustsEachEquippedUltimateAndKeepsOtherCooldowns () =
    let scenario = System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c7-slots.battle")) |> load |> ok
    let result = Scenario.run scenario |> ok
    let cooldowns id = result.State.Units[id].Cooldowns
    eq [("p", ChainMember)] (members result.Events |> List.map (fun trace -> trace.Action.ActorId, trace.Action.Kind))
    // Only the turn owner ticks cooldowns after the chain resolves.
    eq (Map ["basic", 6; "nova", 3]) (cooldowns "a")
    eq 2 result.State.Units["a"].ActionPoints
    eq (Map ["basic", 7; "comet", 3]) (cooldowns "p")
    eq (Map ["basic", 7; "aux", System.Int32.MaxValue; "bolt", 3]) (cooldowns "q")
    eq (Map ["basic", 7]) (cooldowns "u")

    let units = scenario.Units |> List.map (fun unit ->
        if unit.Input.Participant.Combatant.Id = "u" then
            { unit with UltimateSkill = Some "missing"; Definition = { unit.Definition with SkillSlots = Map [2, "missing"] } }
        else unit)
    let inconsistent = Scenario.run { scenario with Units = units } |> ok
    eq (Map ["basic", 7]) inconsistent.State.Units["u"].Cooldowns

    let source = System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c7-slots.battle"))
    let withDuplicate =
        source.Replace("(skill bolt (slot 3) (input_targets none)))",
                       "(skill bolt (slot 3) (input_targets none)) (skill later (slot 2) (input_targets none)))")
        |> load |> ok
    let alternateUltimate =
        withDuplicate.Units |> List.map (fun unit ->
            if unit.Input.Participant.Combatant.Id = "q" then { unit with UltimateSkill = Some "later" }
            else unit)
    let configured = Scenario.run { withDuplicate with Units = alternateUltimate } |> ok
    eq (Map ["basic", 7; "aux", System.Int32.MaxValue; "later", 3]) configured.State.Units["q"].Cooldowns

// Synthetic coefficients and formation. The starter, two companions and finisher are declared explicitly.
let private chain = """
(status edge (category buff))
(unit lead (stats (speed 120) (max_hp 100))
  (skill start (chain_cost 10) (input_targets enemies 1)
    (effect touch (targets chosen (attack_contact)))
    (effect companions (targets (where other_allies (battle_type target companion)) (chain_member join)))
    (effect finisher (targets (where other_allies (battle_type target finisher)) (chain_member finish)))
    (effect duplicate (targets (where other_allies (battle_type target companion)) (chain_member join)))))
(unit partner (battle_type companion) (stats (speed 80) (max_hp 100))
  (passive (growth 2) (trigger edge entered_battle owner 1 (targets self (apply edge))))
  (skill join (selectable false) (input_targets enemies 1) (cooldown 4) (chain_cost 20)
    (effect hit (targets chosen (damage (+ (stat actor attack) (if (has_status actor edge) 2 0)))))
    (effect wg (targets chosen (wg_damage 2))))
  (unlock (equipment kit) join (effect gear (targets chosen (damage 3)))))
(unit final (battle_type finisher) (stats (speed 90) (max_hp 100))
  (skill finish (selectable false) (input_targets enemies 1) (cooldown 5)
    (effect hit (targets chosen (damage (stat actor attack))))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 13) (max_turns 1) (team_cp blue CP)
  (fighter a lead blue (gauge 101) (ap 9))
  (fighter p partner blue (gauge 80) (attack 7) (ap 5) (growth 2) (equipment kit))
  (fighter q partner blue (gauge 50) (attack 4) (speed 100))
  (fighter f final blue (gauge 22) (attack 6))
  (fighter x dummy red (weakness_gauge 10)) (act a start x))
"""

[<TestCase(9, false)>]
[<TestCase(12, true)>]
let chainChoiceChargesOnceAndExecutesOneOrderedActionPerParticipant (cp: int) allowed =
    let scenario = chain.Replace("CP", string cp) |> load |> ok
    let decision = Scenario.prepare scenario |> ok |> Scenario.advance |> ok
    match decision with
    | InputRequired input -> eq allowed (Battle.enumerateChoices input.Action |> Seq.contains leadChoice)
    | TurnAdvanced (_, events) when not allowed ->
        eq true (events |> List.exists (function ActionSkipped(_, NoAvailableSkill) -> true | _ -> false))
    | other -> Assert.Fail(sprintf "Unexpected chain decision %A" other)
    if allowed then
        let result = Scenario.run scenario |> ok
        let traces = useTraces result.Events
        eq ["a",Selected; "p",ChainMember; "q",ChainMember; "f",ChainMember]
            (traces |> List.map (fun trace -> trace.Action.ActorId, trace.Action.Kind))
        eq [1; 2; 3; 4] (traces |> List.map (fun trace -> trace.Id.Ordinal))
        eq (List.replicate 3 (Some traces.Head.Id)) (traces.Tail |> List.map _.ParentAction)
        eq (List.replicate 4 ["x"]) (traces |> List.map (fun trace -> trace.Action.Choice.Targets))
        eq [("blue", 12, 2)] (result.Events |> List.choose (function ChainPointsChanged(team,before,after) -> Some(team,before,after) | _ -> None))
        eq [("p",9); ("p",3); ("q",4); ("f",6)] (result.Events |> List.choose (function
            | DamageApplied info -> info.Result.Context.Origin |> Option.map (fun trace -> trace.Action.ActorId, info.HpLost)
            | _ -> None))
        eq [traces[1].Id; traces[2].Id] (result.Events |> List.choose (function WeaknessGaugeChanged("x",_,_,id) -> id | _ -> None))
        eq 6 result.State.Units["x"].WeaknessGauge.Value.Current
        eq (9, 5, 1L) (result.State.Units["a"].ActionPoints, result.State.Units["p"].ActionPoints, result.State.TurnsConsumed)
        for id, gauge in ["p",80; "q",50; "f",22] do
            let unit = result.State.Units[id]
            eq (Rational.ofInt gauge, 0L, Map.empty) (unit.Gauge, unit.TurnsConsumed, unit.Cooldowns)

let private deaths = """
(status locked (blocks_action true))
(unit lead (stats (speed 120) (max_hp 100))
  (skill start (chain_cost 10) (input_targets enemies 1)
    (effect kill-member (targets (where other_allies (battle_type target victim)) (damage 100)))
    (effect stop-member (targets (where other_allies (battle_type target blocked)) (apply locked)))
    (effect first (targets (where other_allies (battle_type target first)) (chain_member join)))
    (effect skipped (targets (where other_allies (not (or (battle_type target first) (battle_type target last)))) (chain_member join)))
    (effect last (targets (where other_allies (battle_type target last))
      (chain_member finish (highest (where enemies (not (same_element actor target))) hp 1))))))
(unit first (battle_type first) (stats (speed 60) (max_hp 100))
  (skill join (input_targets enemies 1) (effect hit (targets chosen (damage 100)))))
(unit victim (battle_type victim) (stats (speed 60) (max_hp 100)) (skill join (input_targets enemies 1)))
(unit blocked (battle_type blocked) (stats (speed 60) (max_hp 100)) (skill join (input_targets none)))
(unit inherit (stats (speed 60) (max_hp 100)) (skill join (input_targets enemies 1)))
(unit missing (stats (speed 60) (max_hp 100)) (skill wait (input_targets none)))
(unit last (battle_type last) (element fire) (stats (speed 60) (max_hp 100))
  (skill finish (input_targets enemies 1) (effect hit (targets chosen (damage 8)))))
(unit revival (stats (speed 1) (max_hp 100)) (skill wait (input_targets none))
  (passive (trigger revive death any 1 (target owner) (kind death_reaction) (eligibility dead false false)
    (targets (life self dead) (revive 30)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 13) (max_turns 1) (team_cp blue 10)
  (fighter a lead blue (gauge 100)) (fighter v victim blue) (fighter l blocked blue)
  (fighter k first blue) (fighter i MEMBER blue) (fighter f last blue)
  (fighter x revival red) (fighter y dummy red) (act a start x))
"""

[<TestCase("inherit")>]
[<TestCase("missing")>]
let defeatsAreSettledBetweenMembersAndRetargetingRequiresASelector (definition: string) =
    let result = run (deaths.Replace("MEMBER", definition))
    eq ["v"; "l"; "i"] (cancelled result.Events)
    eq ["k",["x"]; "f",["y"]] (members result.Events |> List.map (fun trace -> trace.Action.ActorId, trace.Action.Choice.Targets))
    let phases = result.Events |> List.choose (function
        | Died id -> Some("died", id)
        | Revived id -> Some("revived", id)
        | SkillUsed trace when trace.Action.Kind = ChainMember -> Some("used", trace.Action.ActorId)
        | _ -> None)
    eq ["died","v"; "used","k"; "died","x"; "used","f"; "revived","x"] phases
    eq (30, 92) (result.State.Units["x"].Hp, result.State.Units["y"].Hp)

[<Test>]
let explicitSelectorStillHasToSatisfyTheParticipantInputPolicy () =
    let result =
        deaths.Replace("MEMBER", "inherit")
              .Replace("(highest (where enemies (not (same_element actor target))) hp 1)", "(highest allies hp 1)")
        |> run
    eq ["v"; "l"; "i"; "f"] (cancelled result.Events)
    eq 100 result.State.Units["y"].Hp

[<Test>]
let cooldownPreventsJoiningButNoMemberAdvancesItsCooldown () =
    let result =
        chain.Replace("CP", "12")
             .Replace("(skill join", "(passive (equipment kit) (trigger cooling entered_battle owner 1 (targets self (set_cooldown join 2)))) (skill join")
        |> run
    eq ["p"] (cancelled result.Events)
    eq ["q"; "f"] (members result.Events |> List.map (fun trace -> trace.Action.ActorId))
    eq (Some 2, None) (Map.tryFind "join" result.State.Units["p"].Cooldowns, Map.tryFind "join" result.State.Units["q"].Cooldowns)

[<Test>]
let inheritedTargetsAndAoeUseEachMembersInputAndReactionContracts () =
    let result = run """
    (status mark (category buff))
    (unit lead (stats (speed 120) (max_hp 100))
      (skill start (chain_cost 5) (input_targets enemies 1)
        (effect first (targets (where other_allies (battle_type target first)) (chain_member join)))
        (effect last (targets (where other_allies (battle_type target last)) (chain_member finish)))))
    (unit first (battle_type first) (stats (speed 60) (max_hp 100))
      (skill join (input_targets enemies 1)
        (effect attack (each chosen (apply mark) (attack_contact) (damage 4) (remove mark)))
        (effect more (sequence (targets self (follow_up extra chosen))
                               (targets (where other_allies (battle_type target helper)) (assist)))))
      (skill extra (selectable false) (input_targets enemies 1) (effect hit (targets chosen (damage 2)))))
    (unit last (battle_type last) (stats (speed 60) (max_hp 100))
      (skill finish (input_targets none) (damage_policy area allow_revival) (effect hit (targets enemies (damage 3)))))
    (unit helper (battle_type helper) (stats (speed 60) (max_hp 100))
      (skill assist (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 1)))))
    (unit enemy (stats (speed 1) (max_hp 100))
      (passive (trigger counter attack_contact enemy (per_action 1) (target owner) (when (event_skill join)) (counter_basic)))
      (passive (trigger revenge attack_hit enemy (per_action 1) (target owner) (when (event_skill join)) (kind revenge) (use_skill reply keep)))
      (passive (trigger swift attack_hit enemy (per_action 1) (target owner) (when (event_skill join)) (kind swift_response) (use_skill reply keep)))
      (skill bite (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 5))))
      (skill reply (selectable false) (input_targets none)))
    (scenario (seed 13) (max_turns 1) (team_cp blue 5)
      (fighter a lead blue (gauge 100)) (fighter p first blue) (fighter f last blue) (fighter h helper blue)
      (fighter x enemy red) (fighter y enemy red) (act a start x))
    """
    let traces = useTraces result.Events
    eq [Selected; ChainMember; ChainMember; FollowUp; Assist; Counter; Revenge; SwiftResponse] (traces |> List.map (fun trace -> trace.Action.Kind))
    eq (["x"], [], true) (traces[1].Action.Choice.Targets, traces[2].Action.Choice.Targets, traces[2].IsArea)
    eq (List.replicate 5 (Some traces[1].Id)) (traces |> List.skip 3 |> List.map _.ParentAction)
    let markers = result.Events |> List.choose (function
        | StatusApplied("x", "mark", _) -> Some "applied"
        | UnquantifiedAttackHit(trace, "x", _) when trace.Id = traces[1].Id -> Some "contact"
        | AttackHit info when info.Result.Context.Origin |> Option.exists (fun trace -> trace.Id = traces[1].Id) -> Some "hit"
        | DamageApplied info when info.Result.Context.Origin |> Option.exists (fun trace -> trace.Id = traces[1].Id) -> Some "damage"
        | StatusRemoved("x", "mark", _, _) -> Some "removed"
        | ActionFinished action when action.Kind = ChainMember && action.ActorId = "p" -> Some "finished"
        | _ -> None)
    eq ["applied"; "contact"; "hit"; "damage"; "removed"; "finished"] markers
    eq (90, 97, 95) (result.State.Units["x"].Hp, result.State.Units["y"].Hp, result.State.Units["p"].Hp)

[<TestCase("(chain_cost 10)", "(chain_cost -1)")>]
[<TestCase("(chain_member finish)", "(chain_member finish unknown_selector)")>]
[<TestCase("(chain_member finish)", "(chain_member finish enemies enemies)")>]
[<TestCase("(targets (where other_allies (battle_type target finisher)) (chain_member finish))", "(targets self (chain_member missing))")>]
let invalidChainDeclarationsAreRejected (before: string) (after: string) =
    eq true (chain.Replace("CP", "12").Replace(before, after) |> load |> Result.isError)

[<Test>]
let scenarioSearchSweepAndSeedAndExactShareTheChainExecution () =
    let scenario = chain.Replace("CP", "12") |> load |> ok
    let direct = Scenario.run scenario |> ok
    let histories = ResizeArray<SearchHistory>()
    let initial = Scenario.prepare scenario |> ok
    Search.visitHistories histories.Add limits initial |> ok |> ignore
    let history = Seq.exactlyOne histories
    eq ["a", leadChoice] (history.Path.Actions |> List.map (fun row -> row.ActorId, row.Choice))
    eq direct.State history.Path.FinalState
    eq direct.Events (history.Checkpoints |> List.collect _.Events)
    let metric (context: EvaluationContext) = decimal context.State.Units["x"].Hp
    let goal =
        { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
          Predicate = fun context -> metric context = 78m && (members context.Events |> List.length) = 3 }
    let objective = { Metric = metric; Direction = OptimizationDirection.Minimize }
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.InitialAp; Values = InputValues.Discrete [9m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    let sweepRow = (Sweep.run sweep scenario |> ok).Combinations.Head.Evaluation |> ok
    eq Verdict.Yes sweepRow.All
    eq direct.State sweepRow.Minimum.Value.Path.FinalState

    let seeds =
        { Seeds = SeedSet.Explicit [13UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = []; Window = None
          Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let seedRow = (SeedAnalysis.run seeds scenario |> ok).Samples.Head.Evaluation |> ok
    eq Verdict.Yes seedRow.All
    eq direct.Events seedRow.Success.Value.At.Events

    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = limits; Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []
          Metric = metric; RetainLeaves = true }
    let result = ExactAnalysis.run exact scenario |> ok
    eq (Rational.ofInt 1) result.Summary.Value.Success
    let exactHistory = (List.exactlyOne result.Leaves).History.Value
    let final = exactHistory.Path.FinalState
    eq direct.State { final with Random = direct.State.Random }
    eq direct.Events (exactHistory.Checkpoints |> List.collect _.Events)

[<Test>]
let exactBranchesInsideTheMemberWithoutBranchingTheSelectedAction () =
    let scenario =
        chain.Replace("CP", "12")
             .Replace("(effect hit (targets chosen (damage (stat actor attack))))", "(effect hit (chance 50% (targets chosen (damage 6)) (targets chosen (damage 2))))")
        |> load |> ok
    let metric (context: EvaluationContext) = decimal context.State.Units["x"].Hp
    let request =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = limits; Budget = { MaxAttempts = None; MaxSplits = None }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun context -> metric context = 78m }
          Constraints = []; Metric = metric; RetainLeaves = true }
    let exact = ExactAnalysis.run request scenario |> ok
    let half = Rational.ofDecimal 0.5m
    eq 1L exact.Splits
    eq [(78m, half); (82m, half)] exact.Summary.Value.Distribution
    for leaf in exact.Leaves do
        let events = leaf.History.Value.Checkpoints |> List.collect _.Events
        let final = List.last (members events)
        let rolled = events |> List.choose (function ProbabilityDecision decision -> decision.ActionId | _ -> None)
        eq [final.Id] rolled
        eq 1 leaf.History.Value.Path.Actions.Length

let private formation = """
(status stopped (blocks_action true))
(unit member (stats (speed 100) (max_hp 100))
  (passive (equipment fallen) (trigger fallen entered_battle owner 1 (targets self (defeat fixture))))
  (passive (trigger participation skill_used owner (per_action 1)
    (when (event_action_kind chain_member)) (targets self (ap chain_position))))
  (passive (trigger charge attack_hit owner (per_action 1)
    (when (event_action_kind chain_member)) (targets self (cp 1))))
  (skill wait (input_targets none))
  (skill start (input_targets none) (chain_cost 10)
    (select_when (and (= (target_count allies) 4) (= (target_count (life allies any)) 4)))
    LOCK
    (effect plan (sequence ORDER)))
  (skill join (selectable false) (input_targets none) (damage_policy area allow_revival)
    (effect strike (targets enemies (damage chain_position)))
    (effect previous (targets chain_previous (ap 2)))
    (effect next (targets chain_next (ap 3)))
    (effect count (targets self (ap chain_count))))
  (unlock (equipment starter) join (effect slot (when (= chain_position 1) (targets self (ap 10)))))
  (unlock (equipment finisher) join (effect slot (when (= chain_position chain_count) (targets self (ap 20)))))
  (unlock (equipment companion) join (effect slot (targets self (ap 30)))))
(unit enemy (stats (speed 1) (max_hp 100))
  (passive (trigger after attack_hit enemy (per_action 1) (target owner)
    (when (event_action_kind chain_member)) (kind swift_response) (use_skill reply keep)))
  (skill reply (selectable false) (input_targets none)) (skill wait (input_targets none)))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 13) (max_turns 1) (team_cp blue 12)
  (fighter a member blue (gauge 100) (equipment companion))
  (fighter b member blue (gauge 30) (attack 1) (equipment companion))
  THIRD
  (fighter d member blue (gauge 50) (attack 3) (equipment starter))
  (fighter x enemy red) (fighter y dummy red) (act a start))
"""

let private formationSource third order lockEffect =
    let actions =
        order |> List.map (fun id ->
            let selector =
                match id with
                | "a" -> "self"
                | "b" -> "(lowest other_allies attack 1)"
                | "c" -> "(where other_allies (= (stat target attack) 2))"
                | _ -> "(highest other_allies attack 1)"
            $"(targets {selector} (chain_member join))") |> String.concat " "
    formation.Replace("THIRD", third).Replace("ORDER", actions).Replace("LOCK", lockEffect)

let private livingThird = "(fighter c member blue (gauge 40) (attack 2) (equipment finisher))"

[<TestCase(false)>]
[<TestCase(true)>]
let inadequateLivingFormationCannotSpendChainPoints includeDead =
    let third =
        if includeDead then "(fighter c member blue (attack 2) (equipment fallen))" else ""
    let scenario = formationSource third ["b"; "d"; "a"; "c"] "" |> load |> ok
    let setup = Scenario.prepare scenario |> ok
    if includeDead then eq true setup.State.Units["c"].IsDead
    match Scenario.advance setup |> ok with
    | InputRequired decision ->
        eq ["wait"] decision.Action.SkillIds
        eq 12 decision.Action.State.TeamChainPoints["blue"]
        eq false (decision.Action.Events |> List.exists (function ChainPointsChanged _ -> true | _ -> false))
        match Scenario.submit { SkillId = "start"; BurstLevel = 0; Targets = [] } decision with
        | Error(UnavailableSkill("a", "start")) -> ()
        | other -> Assert.Fail(sprintf "Unexpected chain submission %A" other)
        match Scenario.submit { SkillId = "wait"; BurstLevel = 0; Targets = [] } decision |> ok with
        | TurnAdvanced(next, events) ->
            eq 12 next.State.TeamChainPoints["blue"]
            eq false (events |> List.exists (function ChainPointsChanged _ -> true | _ -> false))
        | other -> Assert.Fail(sprintf "Unexpected wait result %A" other)
    | other -> Assert.Fail(sprintf "Unexpected formation decision %A" other)

[<TestCase(false)>]
[<TestCase(true)>]
let launcherAndRolesAreIndependentFromFourScheduledAreaAttacks starterFirst =
    let order = if starterFirst then ["d"; "c"; "b"; "a"] else ["b"; "d"; "a"; "c"]
    let result = run (formationSource livingThird order "")
    let traces = useTraces result.Events
    let launcher = traces.Head
    eq ("a", Selected, None) (launcher.Action.ActorId, launcher.Action.Kind, launcher.Chain)
    let participants = members result.Events
    eq order (participants |> List.map (fun trace -> trace.Action.ActorId))
    eq (List.replicate 4 (Some launcher.Id)) (participants |> List.map _.ParentAction)
    let contexts = participants |> List.map (fun trace ->
        let chain = trace.Chain.Value
        chain.Position, chain.Count, chain.PreviousActorId, chain.NextActorId)
    let expected =
        order |> List.mapi (fun index _ -> 1 + index, 4, List.tryItem (index - 1) order, List.tryItem (index + 1) order)
    eq expected contexts
    eq (List.replicate 4 (SwiftResponse, None)) (traces |> List.skip 5 |> List.map (fun trace -> trace.Action.Kind, trace.Chain))
    eq (90, 90) (result.State.Units["x"].Hp, result.State.Units["y"].Hp)
    let ap = ["a"; "b"; "c"; "d"] |> List.map (fun id -> result.State.Units[id].ActionPoints)
    eq (if starterFirst then [41; 42; 11; 17] else [42; 37; 31; 11]) ap
    let cpHistory = result.Events |> List.choose (function ChainPointsChanged("blue", before, after) -> Some(before, after) | _ -> None)
    eq [(12,2); (2,3); (3,4); (4,5); (5,6)] cpHistory
    eq 1L result.State.TurnsConsumed
    eq ["a"] (result.Events |> List.choose (function TurnAcquired turn -> Some turn.ActorId | _ -> None))
    for id, gauge in ["b",30; "c",40; "d",50] do
        eq (0L, Rational.ofInt gauge) (result.State.Units[id].TurnsConsumed, result.State.Units[id].Gauge)

[<Test>]
let aCancelledMemberDoesNotRenumberOrReplaceScheduledNeighbours () =
    let stopped = "(effect stop (targets (highest other_allies attack 1) (apply stopped)))"
    let result = run (formationSource livingThird ["b"; "d"; "a"; "c"] stopped)
    eq ["d"] (cancelled result.Events)
    let traces = members result.Events
    eq [1; 3; 4] (traces |> List.map (fun trace -> trace.Chain.Value.Position))
    eq [4; 4; 4] (traces |> List.map (fun trace -> trace.Chain.Value.Count))
    eq (Some "d", Some "d") (traces[0].Chain.Value.NextActorId, traces[1].Chain.Value.PreviousActorId)
    eq 5 result.State.Units["d"].ActionPoints


let private sharedOpener = """
(chain_opener group (chain_cost 7) (member_count 3) (member_skill hit)
  (normal_turn_only true) REQUIRE_ACTION)
(status during (category buff) (duration until chain_finished))
(status ordinary (category buff) (duration owner_turn_end 2))
(status stopped (blocks_action true))
(unit lead (stats (speed 120) (max_hp 100))
  (wg_modifier other_allies (flat (if (action_kind chain_member) 1 0)))
  (skill wait (input_targets none))
  (passive (trigger completed chain_finished owner 1
    (when (event_chain_opener))
    (sequence
      (targets self (ap chain_executed_count))
      (targets (where chain_executed (not (has_status target during))) (cp 1))))))
(unit member (stats (speed 60) (max_hp 100))
  ENTRY_BLOCK
  (skill first (selectable false) (input_targets none)
    (effect setup (sequence
      (targets chain_participants (apply during))
      (targets chain_participants (apply ordinary))
      FIRST_BLOCK)))
  (skill hit (selectable false) (input_targets none)
    (damage_policy_patch (when (has_status actor during)) (scope area))
    (effect strike (sequence
      (targets enemies (damage (+ 5 (if (has_status actor during) 8 0))))
      (when (parent_skill group) (targets chain_previous_executed (ap chain_executed_count)))
      (targets enemies (wg_damage 2))
      LAST_BLOCK))))
(unit idle (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 13) (max_turns 1) (team_cp blue CP)
  (fighter a lead blue (gauge 110)) (fighter z lead blue (gauge 100))
  (fighter p member blue) (fighter q SECOND blue) (fighter r member blue)
  (fighter x idle red (weakness_gauge 20))
  (enable_chain group (openers a z) (members (p first) q r))
  (act OPENER group p q r))
"""

let private completions events = events |> List.choose (function ChainFinished chain -> Some chain | _ -> None)
let private sharedChoice = { SkillId = "group"; BurstLevel = 0; Targets = ["p"; "q"; "r"] }
let private sharedSource mode opener cp =
    let requireAction, entryBlock, firstBlock, lastBlock, second =
        match mode with
        | "all" -> "(requires_action false)", "(passive (trigger stop entered_battle owner 1 (targets self (apply stopped))))", "", "", "member"
        | "blocked" -> "", "(passive (trigger stop entered_battle owner 1 (targets self (apply stopped))))", "", "", "member"
        | "middle" -> "", "", "(targets chain_next (apply stopped))", "", "member"
        | "last" -> "", "", "", "(targets chain_next (apply stopped))", "member"
        | "missing" -> "", "", "", "", "idle"
        | _ -> "", "", "", "", "member"
    sharedOpener.Replace("REQUIRE_ACTION", requireAction).Replace("ENTRY_BLOCK", entryBlock)
        .Replace("FIRST_BLOCK", firstBlock).Replace("LAST_BLOCK", lastBlock).Replace("SECOND", second)
        .Replace("CP", string cp).Replace("OPENER", opener)
    |> fun source -> if opener = "z" then source.Replace("(gauge 110)", "(gauge 99)") else source

[<TestCase("full", "a", 74, 3)>]
[<TestCase("full", "z", 74, 3)>]
[<TestCase("middle", "a", 87, 2)>]
[<TestCase("last", "a", 87, 2)>]
[<TestCase("all", "a", 100, 0)>]
let sharedOpenerReportsCompletionAfterEveryReservation mode opener hp count =
    let source = sharedSource mode opener 9
    let source =
        if opener <> "z" then source
        else
            let assembled =
                "(stat_source assembled) (speed 120) (max_hp 100) (attack 1) (defense 0) (effectiveness 0) (resilience 0) "
                + "(critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
            source.Replace("(fighter z lead blue (gauge 100))", $"(fighter z lead blue (gauge 100) {assembled})")
    let result = run source
    let chain = List.exactlyOne (completions result.Events)
    let rows = chain.Participants
    let used = members result.Events
    let traces = useTraces result.Events
    eq chain.Opener.Id chain.Id
    eq (opener, true) (chain.Opener.Action.ActorId, chain.Opener.IsChainOpener)
    eq ["p";"q";"r"] (rows |> List.map (fun row -> row.ReservedAction.ActorId))
    eq [2;3;4] (rows |> List.map (fun row -> row.ActionId.Ordinal))
    eq count (used.Length)
    eq true (used |> List.filter (fun trace -> trace.Action.Choice.SkillId = "hit") |> List.forall _.IsArea)
    // Both eligible openers provide +1 WG to other allies; the member skill supplies 2.
    eq (20 - 4 * max 0 (count - 1)) result.State.Units["x"].WeaknessGauge.Value.Current
    eq (used |> List.map _.Id) (rows |> List.filter _.Executed |> List.map _.ActionId)
    eq (cancelled result.Events) (rows |> List.filter (fun row -> not row.Executed) |> List.map (fun row -> row.ReservedAction.ActorId))
    eq (1L, hp, count, 2 + count)
        (result.State.TurnsConsumed, result.State.Units["x"].Hp, result.State.Units[opener].ActionPoints, result.State.TeamChainPoints["blue"])
    eq [(9,2)] (result.Events |> List.choose (function ChainPointsChanged("blue", before, after) when before > after -> Some(before,after) | _ -> None))
    for id in ["p";"q";"r"] do
        let unit = result.State.Units[id]
        eq (0L, false, count > 0) (unit.TurnsConsumed, unit.Statuses.ContainsKey "during", unit.Statuses.ContainsKey "ordinary")

    let phases = result.Events |> List.choose (function
        | ActionFinished action when action.Kind = Selected || action.Kind = ChainMember -> Some $"finished:{action.ActorId}"
        | ActionCancelled action when action.Kind = ChainMember -> Some $"cancelled:{action.ActorId}"
        | ChainFinished _ -> Some "chain"
        | EffectActivated trace when trace.TriggerId = Some "completed" -> Some "trigger"
        | TurnConsumed _ -> Some "turn"
        | _ -> None)
    let memberPhases =
        rows |> List.map (fun row ->
            let verb = if row.Executed then "finished" else "cancelled"
            $"{verb}:{row.ReservedAction.ActorId}")
    eq ([ $"finished:{opener}" ] @ memberPhases @ ["chain";"trigger";"turn"]) phases
    eq traces.Head.Id chain.Opener.Id
    if mode = "middle" then
        let participation = used[1].Chain.Value
        eq (3, 3, Some "q", None, 1, Some "p", chain.Id)
            (participation.Position, participation.Count, participation.PreviousActorId, participation.NextActorId,
             participation.ExecutedCount, participation.PreviousExecutedActorId, participation.ChainId)
        eq 1 result.State.Units["p"].ActionPoints

[<TestCase("full", 6)>]
[<TestCase("blocked", 9)>]
[<TestCase("missing", 9)>]
let impossibleCommonChoicesAreNotOffered mode cp =
    let scenario = sharedSource mode "a" cp |> load |> ok
    match scenario |> Scenario.prepare |> ok |> Scenario.advance |> ok with
    | InputRequired input ->
        eq ["wait"] input.Action.SkillIds
        eq None (input.Action.TargetCandidates "group")
        eq cp input.Action.State.TeamChainPoints["blue"]
    | other -> Assert.Fail(sprintf "Expected fallback skill, got %A" other)

[<Test>]
let duplicatedSelectionsAreRejectedAndCommonIdsCannotShadowSkills () =
    let source = sharedSource "full" "a" 9
    let scenario = load source |> ok
    match scenario |> Scenario.prepare |> ok |> Scenario.advance |> ok with
    | InputRequired input ->
        let duplicate = { sharedChoice with Targets = ["p";"q";"p"] }
        eq false (Battle.enumerateChoices input.Action |> Seq.contains duplicate)
        eq true (Scenario.submit duplicate input |> Result.isError)
    | other -> Assert.Fail(sprintf "Expected opener, got %A" other)
    for invalid in [source.Replace("(members (p first) q r)", "(members (p first) q r p)")
                    source.Replace("(chain_opener group", "(chain_opener wait").Replace("enable_chain group", "enable_chain wait")] do
        eq true (load invalid |> Result.isError)

[<Test>]
let commonChoiceAndCompletionAreSharedByAnalysisEntrypoints () =
    let scenario = sharedSource "middle" "a" 9 |> load |> ok
    let direct = Scenario.run scenario |> ok
    let histories = ResizeArray<SearchHistory>()
    Search.visitHistories histories.Add limits (Scenario.prepare scenario |> ok) |> ok |> ignore
    let history =
        histories |> Seq.find (fun row -> row.Path.Actions |> List.exists (fun action -> action.Choice = sharedChoice))
    eq direct.Events (history.Checkpoints |> List.collect _.Events)
    let goal =
        { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
          Predicate = fun context -> completions context.Events = completions direct.Events }
    let metric (context: EvaluationContext) = decimal context.State.Units["x"].Hp
    let objective = { Metric = metric; Direction = OptimizationDirection.Minimize }
    let policy = { Scope = PolicyScope.Battle; Policy = ActionPolicy.Fixed sharedChoice }
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.InitialAp; Values = InputValues.Discrete [0m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    let sweepRow = (Sweep.runWith [policy] sweep scenario |> ok).Combinations.Head.Evaluation |> ok
    eq Verdict.Yes sweepRow.All
    eq direct.State sweepRow.Minimum.Value.Path.FinalState
    let seeds =
        { Seeds = SeedSet.Explicit [13UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = [policy]; Window = None
          Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let sample = (SeedAnalysis.run seeds scenario |> ok).Samples.Head.Evaluation |> ok
    eq direct.Events sample.Success.Value.At.Events
    let exact =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun context -> context.Choices |> Seq.tryFind ((=) sharedChoice))
          Limits = limits; Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []
          Metric = metric; RetainLeaves = true }
    let result = ExactAnalysis.run exact scenario |> ok
    eq (Rational.ofInt 1) result.Summary.Value.Success
    eq direct.Events ((List.exactlyOne result.Leaves).History.Value.Checkpoints |> List.collect _.Events)


[<Test>]
let enemyDeathCanCancelEveryRemainingReservation () =
    let source =
        (sharedSource "full" "a" 9)
            .Replace("(normal_turn_only true)", "(normal_turn_only true) (member_targets (highest enemies hp 1))")
            .Replace("(selectable false) (input_targets none)", "(selectable false) (input_targets enemies 1)")
            .Replace("(targets chain_participants (apply ordinary))",
                     "(targets chain_participants (apply ordinary)) (targets chosen (damage 100))")
    let result = run source
    let chain = List.exactlyOne (completions result.Events)
    eq [true;false;false] (chain.Participants |> List.map _.Executed)
    let phases = result.Events |> List.choose (function
        | Died id -> Some id
        | ActionCancelled action -> Some action.ActorId
        | ChainFinished _ -> Some "chain"
        | _ -> None)
    eq ["x";"q";"r";"chain"] phases

[<Test>]
let chainCleanupHonorsEarlierRemovalAndDoesNotReopenTheScope () =
    let source =
        (sharedSource "full" "a" 9)
            .Replace("(targets chain_participants (apply ordinary))",
                     "(targets chain_participants (apply ordinary)) (targets chain_next (force_remove during))")
            .Replace("(targets self (ap chain_executed_count))",
                     "(targets self (ap chain_executed_count)) (targets self (apply during))")
    let result = run source
    let removed = result.Events |> List.choose (function
        | StatusRemoved(holder, "during", _, reason) -> Some(holder, reason)
        | _ -> None)
    eq ["q",Forced; "p",EndCondition; "r",EndCondition] removed
    eq 82 result.State.Units["x"].Hp
    eq true (result.State.Units |> Map.forall (fun _ unit -> not (unit.Statuses.ContainsKey "during")))
