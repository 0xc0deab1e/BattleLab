module BattleLab.Dsl.WindowSweepTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private limits = { MaxDepth = 6; MaxNodes = None }
let private timing = """
(unit actor (stats (speed 100) (max_hp 100))
 (skill act (input_targets none) (cooldown 3)
   (effect marker (targets self (ap 5)))
   (effect later (each self (ap 7) (extra_turn))))
 (skill wait (input_targets none))
 (passive (trigger start-a turn_started owner unlimited (targets self (ap 1)))))
(unit target (stats (speed 50) (max_hp 100))
 (skill wait (input_targets none))
 (passive (trigger start-b turn_started owner unlimited (targets self (ap 1)))))
(scenario (seed 57) (max_turns 12)
 (fighter a actor blue)
 (fighter b target red))
"""

let private run window limits source =
    let sim = load source |> ok |> Scenario.prepare |> ok
    let histories = ResizeArray<SearchHistory>()
    let stats = Search.visitWindow window histories.Add limits sim |> ok
    List.ofSeq histories, stats

let private selected (history: SearchHistory) = history.Path.Actions |> List.map (fun action -> action.Choice.SkillId)
let private changes id history =
    history.Checkpoints |> List.collect _.Events |> List.choose (function
        | ActionPointsChanged(actor, _, after) when actor = id -> Some after
        | _ -> None)

let private timed value = { ThroughTime = Some(Rational.ofDecimal value); StopAt = [] }

[<Test>]
let logicalTimeIsInclusiveAndLaterTurnStartEffectsAreExcluded () =
    let before, _ = run (timed 0.99m) limits timing
    eq [[]] (before |> List.map selected)
    eq [] (changes "a" before.Head)
    let equal, stats = run (timed 1m) limits timing
    eq true stats.IsComplete
    let extra = equal |> List.find (fun path -> selected path = ["act"; "wait"])
    eq [1; 6; 13; 14] (changes "a" extra)
    eq (Rational.ofInt 1) extra.Path.FinalState.Time
    eq 2L extra.Path.FinalState.TurnsConsumed
    eq true (equal |> List.forall (fun path -> List.isEmpty (changes "b" path)))
    let after, _ = run (timed 2m) limits timing
    eq true (after |> List.exists (fun path -> changes "b" path = [1]))

[<Test>]
let eventBoundaryIncludesMatchingEventAndExcludesLaterEffects () =
    let marker = function ActionPointsChanged("a", 1, 6) -> true | _ -> false
    let window = { timed 1m with StopAt = [WindowBoundary.Event marker] }
    let paths, _ = run window limits timing
    let cut = paths |> List.find (fun path -> path.Path.End = PathEnd.EventBoundary)
    eq ["act"] (selected cut)
    eq [1; 6] (changes "a" cut)
    eq 0 cut.Path.FinalState.Units["a"].ActionPoints
    eq (Rational.ofInt 1) cut.Checkpoints[1].Time
    let start = function TurnStarted turn -> turn.ActorId = "a" | _ -> false
    let paths, _ = run { window with StopAt = [WindowBoundary.Event start] } limits timing
    eq [[]] (paths |> List.map selected)
    eq [] (changes "a" paths.Head)

[<Test>]
let eventBoundaryDoesNotEvaluateAnUnknownDamageTotalAfterTheCut () =
    let source = """
(unit actor (stats (speed 100) (max_hp 100))
 (skill hit (input_targets enemies 1)
   (effect contact (targets chosen (attack_contact roll_critical)))
   (effect invalid (targets self (ap (total_hp_lost previous))))))
(unit dummy (stats (speed 50) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a actor blue (gauge 100)) (fighter b dummy red) (act a hit b))
"""
    let scenario = source |> load |> ok
    match Scenario.runDetailed scenario with
    | Error(ScenarioRunError.Engine(EffectFailed(_, UnquantifiedDamageInScope))) -> ()
    | result -> Assert.Fail(sprintf "Expected an explicit unavailable damage total, got %A" result)
    let window = { ThroughTime = Some(Rational.ofInt 1); StopAt = [WindowBoundary.Event DamageCoverage.isUnquantified] }
    let paths, stats = run window limits source
    let history = List.exactlyOne paths
    eq true stats.IsComplete
    eq PathEnd.EventBoundary history.Path.End
    eq 1 history.Path.DamageCoverage.UnquantifiedContacts
    eq None history.Path.DamageCoverage.TotalHpLost
    eq 100 history.Path.FinalState.Units["b"].Hp
    let events history = history.Checkpoints |> List.collect (fun (point: SearchCheckpoint) -> point.Events)
    eq true (history |> events |> List.last |> DamageCoverage.isUnquantified)
    let request =
        { Settings = { SearchSettings.Default with Window = Some window }
          Mode = ExactMode.Single(fun view -> Seq.tryHead view.Choices); Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
                   Predicate = fun view -> view.DamageCoverage.TotalHpLost.IsNone }
          Constraints = []; Metric = fun view -> decimal view.DamageCoverage.UnquantifiedContacts
          RetainLeaves = true }
    let exact = ExactAnalysis.run request scenario |> ok
    eq (Rational.ofInt 1) exact.Summary.Value.Success
    eq history.Path.DamageCoverage (List.exactlyOne exact.Leaves).History.Value.Path.DamageCoverage

[<Test>]
let closureIsIndependentFromDepthNodeAndScenarioLimits () =
    let paths, stats = run (timed 1m) { limits with MaxDepth = 1 } timing
    eq 1 stats.IncompletePaths
    eq [["wait"]] (paths |> List.map selected)
    eq false stats.IsComplete
    let _, capped = run (timed 1m) { limits with MaxNodes = Some 1 } timing
    eq true capped.NodeLimitReached
    eq 0 capped.IncompletePaths
    let _, turnCap = run (timed 1m) limits (timing.Replace("(max_turns 12)", "(max_turns 0)"))
    eq 1 turnCap.IncompletePaths

[<Test>]
let unitAndTeamCountersIncludeSkippedAndExtraTurns () =
    let blocked = timing.Replace("(unit target", "(status blocked (blocks_action true))\n(unit target")
                        .Replace("(passive (trigger start-b", "(passive (trigger block entered_battle owner 1 (targets self (apply blocked))))\n (passive (trigger start-b")
    let paths, stats = run { ThroughTime = None; StopAt = [WindowBoundary.TeamTurns("red", 1L); WindowBoundary.TotalTurns 5L] } limits blocked
    eq true stats.IsComplete
    eq true (paths |> List.forall (fun path -> path.Path.FinalState.Units["b"].TurnsConsumed = 1L
                                               && path.Path.FinalState.TurnsConsumed > int64 path.Path.ChoicesConsumed))
    let own, _ = run { ThroughTime = None; StopAt = [WindowBoundary.UnitTurns("a", 2L)] } limits timing
    eq true (own |> List.forall (fun path -> path.Path.FinalState.Units["a"].TurnsConsumed = 2L))

[<Test>]
let battleEndAndStateWindowAreExplicitAlternatives () =
    let lethal = timing.Replace("(targets self (ap 5))", "(targets enemies (damage 200))")
    let window = { ThroughTime = None; StopAt = [WindowBoundary.BattleEnd; WindowBoundary.State(fun state -> state.TurnsConsumed >= 2L && Battle.outcome state = Ongoing)] }
    let paths, stats = run window limits lethal
    eq true stats.IsComplete
    eq true (paths |> List.exists (fun path -> path.Path.End = PathEnd.BattleFinished(Victory "blue")))
    eq true (paths |> List.exists (fun path -> path.Path.End = PathEnd.StateBoundary))

let private ap id (view: EvaluationContext) = view.State.Units[id].ActionPoints
let private variable actor field values = { ActorId = actor; Field = field; Values = values }
let private request variables predicate =
    { Variables = variables; MaxCombinations = None; Limits = limits
      Window = Some { ThroughTime = None; StopAt = [WindowBoundary.TotalTurns 1L] }
      Constraints = []; Goal = Some { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = predicate }
      Objective = { Metric = ap "a" >> decimal; Direction = OptimizationDirection.Minimize } }

[<Test>]
let disjointIntervalsAndQuantifiersDoNotFillUntestedValues () =
    let path = Path.Combine(__SOURCE_DIRECTORY__, "../../examples/analysis/disjoint-ap.battle")
    let scenario = File.ReadAllText path |> load |> ok
    let input = request [variable "a" InputField.InitialAp (InputValues.Range(0m, 6m, 1m))] (fun view -> ap "a" view = 0)
    let report = Sweep.run input scenario |> ok
    eq (Some [0m, 0m; 4m, 5m]) (Sweep.intervals false report)
    eq (Some [0m, 0m]) (Sweep.intervals true report)
    eq [(input.Variables.Head, 0m, 5m)] (Sweep.extrema false report)
    let partial = Sweep.run { input with MaxCombinations = Some 5 } scenario |> ok
    eq [[5m]; [6m]] (Seq.toList partial.Untested)
    eq (Some [0m, 0m; 4m, 4m]) (Sweep.intervals false partial)
    eq true partial.PathsComplete
    eq false partial.IsProvenOptimal
    let capped = Sweep.run { input with Limits = { limits with MaxNodes = Some 1 } } scenario |> ok
    eq true capped.InputsComplete
    eq false capped.PathsComplete
    eq Verdict.Unknown (capped.Combinations.Head.Evaluation |> ok).Exists

[<Test>]
let combinationsPreserveCorrelationsAndReplayIndependently () =
    let scenario = timing |> load |> ok
    let values = InputValues.Discrete [0m; 1m]
    let input = request [variable "a" InputField.InitialAp values; variable "b" InputField.InitialAp values]
                        (fun view -> ap "a" view - 1 = ap "b" view)
    let report = Sweep.run input scenario |> ok
    eq [[0m; 0m]; [1m; 1m]] (Sweep.matching false report |> List.map _.Values)
    let project row = row.Values, (row.Evaluation |> ok).Minimum.Value.Path
    eq (report.Combinations |> List.map project) ((Sweep.run input scenario |> ok).Combinations |> List.map project)
    for row in report.Combinations do
        let units =
            scenario.Units |> List.mapi (fun index unit ->
                Content.configure unit.Definition { unit.Input with InitialAp = int row.Values[index] } |> ok)
        let direct = { scenario with Units = units }
        let measurement = Analysis.measureWindow input.Window.Value false [] input.Objective.Metric limits (Scenario.prepare direct |> ok) |> ok
        eq measurement.Minimum (row.Evaluation |> ok).Minimum

[<Test>]
let growthLevelsAndEquipmentReconfigureWithoutLeakingAcrossInputs () =
    let source = """
    (unit unit-a (stats (speed 100) (max_hp 100))
      (skill wait (input_targets none)
        (effect gain (targets self (ap 1)))
        (level 2 (effect gain (targets self (ap 2)))))
      (unlock (growth 3) wait (trigger growth entered_battle owner 1 (targets self (ap 3))))
      (unlock (equipment charm) wait (effect equipment (targets self (ap 4)))))
    (unit unit-b (stats (speed 50) (max_hp 100)) (skill wait (input_targets none)))
    (scenario (seed 1) (max_turns 4)
      (fighter a unit-a blue (gauge 100)) (fighter b unit-b red))
    """
    let scenario = load source |> ok
    let candidates field values = variable "a" field (InputValues.Discrete values)
    let input =
        request [ candidates InputField.Growth [2m; 3m]
                  candidates (InputField.SkillLevel "wait") [0m; 1m; 2m]
                  candidates (InputField.Equipment "charm") [1m; 0m]
                  candidates InputField.MaxHp [80m] ] (fun _ -> true)
    let report = Sweep.run input scenario |> ok
    eq 12I report.TotalCombinations
    for row in report.Combinations do
        let growth, level, gear = row.Values[0], row.Values[1], row.Values[2]
        match row.Evaluation with
        | Error _ -> eq 0m level
        | Ok result ->
            let expected = level + (if growth = 3m then 3m else 0m) + 4m * gear
            eq expected result.Minimum.Value.Value
            eq 80 result.Minimum.Value.Path.FinalState.Units["a"].Hp
            eq true result.Statistics.IsComplete
    eq false report.IsProvenOptimal
