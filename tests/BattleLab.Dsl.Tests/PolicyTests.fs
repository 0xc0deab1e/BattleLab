module BattleLab.Dsl.PolicyTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private scenario =
    let source = """
(unit attacker (stats (speed 100) (max_hp 100))
 (skill hit (input_targets enemies 2)
   (effect hit (each chosen (chance 50% (damage 12) (damage 1))))
   (burst 1 5 0) (burst 2 10 0))
 (skill wait (input_targets none))
 (passive (trigger start-ap turn_started owner unlimited (targets self (ap 5)))))
(unit target (stats (speed 1) (max_hp 100))
 (skill wait (input_targets none))
 (skill strike (input_targets enemies 1) (effect attack (targets chosen (damage 2)))))
(scenario (seed 0) (max_turns 5)
 (fighter a attacker blue (gauge 101))
 (fighter b target red (gauge 100))
 (fighter c target red))
"""
    load source |> ok

let private initial () = Scenario.prepare scenario |> ok
let private choose skill burst targets = { SkillId = skill; BurstLevel = burst; Targets = targets }
let private hit = choose "hit" 1 ["c"; "b"]
let private wait = choose "wait" 0 []
let private strike = choose "strike" 0 ["a"]
let private actor = PolicyScope.Actor "a"
let private bind scope policy = { Scope = scope; Policy = policy }
let private settings bindings = { SearchSettings.Default with Policies = bindings }
let private limits depth = { MaxDepth = depth; MaxNodes = None }
let private decision sim =
    match Scenario.advance sim |> ok with
    | InputRequired value -> value
    | other -> failwithf "Expected decision, got %A" other

let private run bindings depth =
    Search.runWith (settings bindings) (limits depth) (SearchStart.Simulation(initial ())) |> ok

[<Test>]
let scopedPoliciesIntersectInScopeOrderAndMatchTheOfflineFilter () =
    let unrestricted = Search.run (limits 2) (initial ()) |> ok
    let game = ActionPolicy.Filtered(fun choice -> choice.SkillId <> "hit" || choice.BurstLevel = 1)
    let team = ActionPolicy.Filtered(fun choice -> choice.SkillId = "strike")
    let individual = ActionPolicy.Dynamic(fun context ->
        eq true (context.LegalChoices |> Seq.exists (fun choice -> choice.SkillId = "wait"))
        eq false (context.Choices |> Seq.exists (fun choice -> choice.SkillId = "hit" && choice.BurstLevel = 0))
        eq 5 context.State.Units["a"].ActionPoints
        eq Normal context.Turn.Source
        eq 0 context.Depth
        eq true (context.SinceStart.Events |> List.exists (function TurnStarted _ -> true | _ -> false))
        if context.State.Units["a"].ActionPoints >= 5 then ActionPolicy.Fixed hit else ActionPolicy.Fixed wait)
    let result = run [bind actor individual; bind (PolicyScope.Team "red") team; bind PolicyScope.Battle game] 2
    let expected = unrestricted.Paths |> List.filter (fun path ->
        path.Actions[0].Choice = hit && path.Actions[1].Choice = strike)
    eq expected result.Paths
    eq 1 result.CompletedPaths
    eq [] result.RejectedPaths
    eq true result.IsComplete

[<Test>]
let invalidFixedActionRejectsWithoutConsumingATurnAndFallbackIsExplicit () =
    let invalid = choose "hit" 2 ["b"; "c"]
    let rejected = run [bind actor (ActionPolicy.Fixed invalid)] 2
    eq [] rejected.Paths
    eq true rejected.IsComplete
    let stopped = rejected.RejectedPaths.Head
    eq PathEnd.PolicyRejected stopped.End
    eq 0L stopped.FinalState.TurnsConsumed
    eq 5 stopped.FinalState.Units["a"].ActionPoints
    eq 0 stopped.ChoicesConsumed
    let sequence =
        ActionPolicy.sequence actor [invalid] ActionPolicy.Exhaustive (UnavailableAction.Fallback(ActionPolicy.Fixed wait))
    let fallback = run [bind actor sequence] 1
    eq [wait] (fallback.Paths.Head.Actions |> List.map _.Choice)
    let cutoff =
        Search.runWith (settings [bind actor (ActionPolicy.Fixed wait)]) { MaxDepth = 2; MaxNodes = Some 1 }
            (SearchStart.Simulation(initial ())) |> ok
    eq [] cutoff.RejectedPaths
    eq false cutoff.IsComplete
    eq true cutoff.NodeLimitReached

[<Test>]
let sequenceAdvancesOnlyForItsScopeAndPostfixPolicyApplies () =
    let sequence = ActionPolicy.sequence actor [hit; wait] (ActionPolicy.Filtered(fun action -> action.SkillId = "wait")) UnavailableAction.Reject
    let paths = (run [bind actor sequence; bind (PolicyScope.Team "red") (ActionPolicy.Fixed wait)] 4).Paths
    eq 1 paths.Length
    eq ["a", hit; "b", wait; "a", wait; "a", wait] (paths.Head.Actions |> List.map (fun step -> step.ActorId, step.Choice))

[<Test>]
let midBattleAndPendingDecisionResumeSameEventsAndRandomState () =
    let sim = initial ()
    let first = decision sim
    let settled, prefix =
        match Scenario.submit hit first |> ok with
        | TurnAdvanced(next, events) -> next, sim.InitialEvents @ events
        | other -> failwithf "Expected settled turn, got %A" other
    let full = ResizeArray<SearchHistory>()
    Search.visitHistories full.Add (limits 3) sim |> ok |> ignore
    let expected =
        full |> Seq.filter (fun history -> history.Path.Actions.Head.Choice = hit)
        |> Seq.map (fun history ->
            history.Path.Actions.Tail, history.Path.FinalState,
            (history.Checkpoints |> List.collect _.Events |> List.skip prefix.Length))
        |> Seq.toList
    let prefixAction = { ActorId = "a"; Choice = hit }
    let pendingEvents = (decision settled).Action.Events
    let checkStart anchored start =
        let policy = ActionPolicy.Dynamic(fun ctx ->
            eq [prefixAction] ctx.Prior.Actions
            eq (if anchored then prefix @ pendingEvents else prefix) ctx.Prior.Events
            if ctx.Depth = 0 then
                eq [] ctx.SinceStart.Actions
                eq "b" ctx.Turn.ActorId
                eq (if anchored then [] else pendingEvents) ctx.SinceStart.Events
            ActionPolicy.Exhaustive)
        let settings =
            { settings [bind PolicyScope.Battle policy] with PriorHistory = { Actions = [prefixAction]; Events = prefix } }
        let observed = ResizeArray<SearchHistory>()
        Search.visitWith settings observed.Add (limits 2) start |> ok |> ignore
        let expected =
            if anchored then expected |> List.map (fun (actions, state, events) -> actions, state, List.skip pendingEvents.Length events)
            else expected
        eq expected (observed |> Seq.map (fun history ->
            history.Path.Actions, history.Path.FinalState, history.Checkpoints |> List.collect _.Events) |> Seq.toList)
    checkStart false (SearchStart.Simulation settled)
    checkStart true (SearchStart.Decision(decision settled))
    let pending = decision settled
    let zero = Search.runWith SearchSettings.Default (limits 0) (SearchStart.Decision pending) |> ok
    eq pending.Action.State zero.Paths.Head.FinalState

[<Test>]
let dynamicPolicySwitchesWhenTurnStartMakesABurstAffordable () =
    let burstTwo = choose "hit" 2 ["b"; "c"]
    let policy =
        ActionPolicy.Dynamic(fun context ->
            ActionPolicy.Fixed(if context.State.Units["a"].ActionPoints >= 10 then burstTwo else wait))
    let result = run [bind actor policy; bind (PolicyScope.Team "red") (ActionPolicy.Fixed wait)] 3
    eq [wait; wait; burstTwo] (result.Paths.Head.Actions |> List.map _.Choice)

[<Test>]
let policyRejectionIsNotACompletedAnalysisPathOrIncompleteWindow () =
    let window = { ThroughTime = None; StopAt = [WindowBoundary.TotalTurns 1L] }
    let invalid = choose "hit" 1 ["b"; "b"]
    let settings = { settings [bind actor (ActionPolicy.Fixed invalid)] with Window = Some window }
    let objective = { Metric = fun ctx -> decimal ctx.Depth
                      Direction = OptimizationDirection.Maximize }
    let report = Analysis.optimizeUsing settings [] objective (limits 1) (SearchStart.Simulation(initial ())) |> ok
    eq None report.Best
    eq true report.Statistics.IsComplete
    eq 1 report.Statistics.PolicyRejectedPaths
    eq 0 report.Statistics.CompletedPaths
