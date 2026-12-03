module BattleLab.Dsl.ExpectimaxTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private payoff =
    File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "../../examples/analysis/expectimax-payoff.battle")) |> load |> ok
let private r n = Rational.ofInt n
let private ratio n d = Rational.tryCreate (bigint (n: int)) (bigint (d: int)) |> Option.get
let private ap (view: EvaluationContext) = decimal view.State.Units["a"].ActionPoints
let private first (view: PolicyContext) = Seq.tryHead view.Choices
let private goal predicate = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = predicate }
let private maxMetric bounds = ExpectimaxPurpose.Metric({ Direction = OptimizationDirection.Maximize; Metric = ap }, 0m, 0m, bounds)

let private request depth =
    { Settings = SearchSettings.Default; Optimize = PolicyScope.Actor "a"; Other = first
      Limits = { MaxDepth = depth; MaxNodes = None }; Budget = { MaxAttempts = None; MaxSplits = None }
      Goal = goal (fun view -> ap view >= 100m); Constraints = []; Purpose = maxMetric None }

let private decision (report: ExpectimaxReport) = report.FirstDecisions.Head
let private skill (point: ExpectimaxDecision) = point.Selected.SkillId
let private value skillId (point: ExpectimaxDecision) =
    point.Candidates |> List.find (fun (choice, _) -> choice.SkillId = skillId) |> snd |> _.SelectedValue

[<Test>]
let choosesExpectedMetricOrGoalWithDifferentBestActions () =
    let options = request 1
    let report = Expectimax.run options payoff |> ok
    eq (Some(r 70)) (value "a" (decision report))
    eq (Some(r 80)) (value "b" (decision report))
    eq "b" (skill (decision report))
    eq (Some(r 80)) report.Selected.Expectation
    eq [60m, ratio 1 2; 100m, ratio 1 2] report.Selected.Scores
    eq true report.IsProvenOptimal
    match report.Root.Step with
    | ExpectimaxStep.Decision first ->
        eq true (first.Candidates |> List.forall (fun (_, child) -> match child.Step with ExpectimaxStep.Chance _ -> true | _ -> false))
    | _ -> failwith "Future branches cannot precede the first decision."
    let goalRun = Expectimax.run { options with Purpose = ExpectimaxPurpose.GoalProbability } payoff |> ok
    eq "a" (skill (decision goalRun))
    eq (ratio 7 10) goalRun.Selected.Success
    eq goalRun.Selected (Expectimax.replay goalRun payoff |> ok)
    let minimized = ExpectimaxPurpose.Metric({ Direction = OptimizationDirection.Minimize; Metric = ap }, 0m, 0m, None)
    let minimum = Expectimax.run { options with Purpose = minimized } payoff |> ok
    eq "a" (skill (decision minimum))
    eq (Some(r 70)) minimum.Selected.Expectation

let private adaptiveSource = """
(unit a (stats (speed 100) (max_hp 100))
 (skill setup (input_targets none) (cooldown 3)
   (effect setup (each self (chance 50% (ap 1) (ap 0)) (extra_turn))))
 (skill take (input_targets none) (effect safe (targets self (ap 60))))
 (skill cash (input_targets none)
   (burst 1 1 0 (effect payout (targets self (ap 100))))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 2)
 (fighter a a blue (gauge 100)) (fighter b b red (gauge 99.5)))
"""

[<Test>]
let laterActionsAdaptAndReplayMatchesExactAnalysis () =
    let scenario = load adaptiveSource |> ok
    let options = request 2
    let report = Expectimax.run options scenario |> ok
    let firstChoice = decision report
    eq "setup" (skill firstChoice)
    eq (Some(r 60)) (value "take" firstChoice)
    eq (Some(r 80)) report.Selected.Expectation
    eq [["setup"; "cash"]; ["setup"; "take"]]
       (report.Selected.Leaves |> List.map (fun leaf -> leaf.History.Value.Path.Actions |> List.map (fun action -> action.Choice.SkillId)))
    let selector = Expectimax.trySelector report |> ok
    let fixedSelector (context: PolicyContext) =
        context.Choices |> Seq.tryFind (fun choice ->
            choice.SkillId = (if context.Turn.ActorId = "b" then "wait" elif context.Depth = 0 then "setup" else "take"))
    let exact select =
        let input =
            { Settings = options.Settings; Mode = ExactMode.Single select; Limits = options.Limits; Budget = options.Budget
              Goal = options.Goal; Constraints = options.Constraints; Metric = ap; RetainLeaves = true }
        ExactAnalysis.run input scenario |> ok
    let replay = exact selector
    eq report.Selected.Expectation replay.Summary.Value.ExpectedValue
    eq report.Selected.Scores replay.Summary.Value.Distribution
    eq report.Selected.Success replay.Summary.Value.Success
    eq report.Selected.Leaves replay.Leaves
    eq (Some(ratio 121 2)) (exact fixedSelector).Summary.Value.ExpectedValue
    eq report.Selected (Expectimax.replay report scenario |> ok)

[<Test>]
let entryChanceCanChangeTheFirstOptimalAction () =
    let source = """
(unit a (stats (speed 100) (max_hp 100))
 (passive (trigger lottery entered_battle owner unlimited (probability 50%) (targets self (ap 1))))
 (skill safe (input_targets none) (effect payout (targets self (ap 60))))
 (skill cash (input_targets none) (burst 1 1 0 (effect payout (targets self (ap 100))))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red))
"""
    let scenario = load source |> ok
    let report = Expectimax.run (request 1) scenario |> ok
    match report.Root.Step with
    | ExpectimaxStep.Chance _ -> ()
    | _ -> failwith "The entry reaction should branch before action selection."
    eq ["cash"; "safe"] (report.FirstDecisions |> List.map skill)
    eq [1; 0] (report.FirstDecisions |> List.map (fun choice -> choice.State.Units["a"].ActionPoints))
    eq (Some(r 80)) report.Selected.Expectation
    eq report.Selected (Expectimax.replay report scenario |> ok)

let private certainSource = """
(unit a (stats (speed 100) (max_hp 100) (attack 2))
 (skill a (input_targets none) (effect payout (targets self (ap 100))))
 (skill b (input_targets none) (effect payout (targets self (ap 100)))))
(unit b (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a a blue (gauge 100)) (fighter b b red))
"""

[<Test>]
let reportsTiesAndCertifiesDominanceOnlyWithEnoughBounds () =
    let scenario = load certainSource |> ok
    let full = Expectimax.run (request 1) scenario |> ok
    eq ["a"; "b"] ((decision full).Tied |> List.map _.SkillId)
    let bounded =
        { request 1 with Limits = { MaxDepth = 1; MaxNodes = Some 2 }; Purpose = maxMetric (Some(0m, 100m)) }
    let result = Expectimax.run bounded scenario |> ok
    eq true result.Statistics.NodeLimitReached
    eq true result.IsProvenOptimal
    eq false result.ExplorationComplete
    eq (Some(r 100)) result.Selected.Expectation
    eq None (value "b" (decision result))
    let unknown = Expectimax.run { bounded with Purpose = maxMetric None } scenario |> ok
    eq false unknown.IsProvenOptimal
    eq { Lower = Some(r 100); Upper = None } unknown.Root.Bounds

[<Test>]
let cutoffErrorAndPenaltyMassHaveDifferentMeanings () =
    let options = request 1
    let bounded = { options with Purpose = maxMetric (Some(0m, 100m)); Budget = { MaxAttempts = None; MaxSplits = Some 0 } }
    let cutoff = Expectimax.run bounded payoff |> ok
    eq false cutoff.IsProvenOptimal
    eq { Lower = Some(r 0); Upper = Some(r 100) } cutoff.Root.Bounds
    eq (r 1) cutoff.Selected.Unexplored
    eq None cutoff.Selected.Expectation
    let fault = certainSource.Replace("(effect payout (targets self (ap 100)))))", "(effect payout (each self (chance (stat actor attack) (ap 1) (ap 2))))))")
    let fault = load fault |> ok
    let errors = Expectimax.run options fault |> ok
    match (decision errors).Candidates[1] |> snd |> _.Step with
    | ExpectimaxStep.Terminal { Disposition = ExactDisposition.ExecutionError _ } -> ()
    | other -> failwithf "Expected an error leaf, got %A" other
    eq false errors.IsProvenOptimal
    let policy = { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Filtered(fun _ -> false) }
    let penalties = ExpectimaxPurpose.Metric({ Direction = OptimizationDirection.Maximize; Metric = ap }, -20m, -10m, None)
    let rejected = Expectimax.run { options with Purpose = penalties; Settings = { options.Settings with Policies = [policy] } } payoff |> ok
    eq (r 1) rejected.Selected.Rejected
    eq (Some(r -20)) rejected.Selected.Expectation
    let excluded = Expectimax.run { options with Purpose = penalties; Constraints = [goal (fun view -> ap view >= 100m)] } payoff |> ok
    eq (ratio 3 10) excluded.Selected.Excluded
    eq (Some(r 67)) excluded.Selected.Expectation
    eq [ -10m, ratio 3 10; 100m, ratio 7 10 ] excluded.Selected.Scores

[<Test>]
let anUnvisitedChanceOutcomeContributesOnlyItsProbabilityToBounds () =
    let input = { request 1 with Purpose = maxMetric (Some(0m, 100m)); Budget = { MaxAttempts = Some 5; MaxSplits = None } }
    let report = Expectimax.run input payoff |> ok
    let point = decision report
    let a = point.Candidates |> List.find (fun (action, _) -> action.SkillId = "a") |> snd
    eq { Lower = Some(r 70); Upper = Some(r 100) } a.Bounds
    eq (ratio 3 10) report.Selected.Unexplored
    eq None report.Selected.Expectation
    eq false report.IsProvenOptimal

[<Test>]
let fixedOpponentBeforeOptimizedTeamUsesItsExistingSelector () =
    let source = """
(unit mine (stats (speed 100) (max_hp 100))
 (skill low (input_targets none) (effect pay (targets self (ap 1))))
 (skill high (input_targets none) (effect pay (targets self (ap 2)))))
(unit rival (stats (speed 1) (max_hp 100))
 (skill no-change (input_targets none))
 (skill grant (input_targets enemies 1) (effect grant (targets chosen (ap 5)))))
(scenario (seed 0) (max_turns 2)
 (fighter a mine blue (gauge 100)) (fighter b rival red (gauge 101)))
"""
    let other (view: PolicyContext) = view.Choices |> Seq.tryFind (fun action -> action.SkillId = "grant")
    let scenario = load source |> ok
    let report = Expectimax.run { request 2 with Optimize = PolicyScope.Team "blue"; Other = other } scenario |> ok
    eq "grant" (skill (decision report))
    eq 1 (decision report).Candidates.Length
    eq ["high"] (report.FirstOptimizedDecisions |> List.map skill)
    eq (Some(r 7)) report.Selected.Expectation

[<Test>]
let sweepReoptimizesEachInputAndSavedActionsDoNotExtrapolate () =
    let options = request 1
    let variable = { ActorId = "a"; Field = InputField.InitialAp; Values = InputValues.Discrete [0m; 10m] }
    let rows = Expectimax.sweep [variable] None options payoff |> ok
    eq [Some(r 80); Some(r 90)] (rows.Combinations |> List.map (fun (_, result) -> (result |> ok).Selected.Expectation))
    let _, recorded = rows.Combinations.Head
    let modified =
        { payoff with
            Units = payoff.Units |> List.map (fun unit ->
                if unit.Input.Participant.Combatant.Id <> "a" then unit
                else Content.configure unit.Definition { unit.Input with InitialAp = 10 } |> ok) }
    let replay = Expectimax.replay (recorded |> ok) modified |> ok
    eq (r 1) replay.Rejected
