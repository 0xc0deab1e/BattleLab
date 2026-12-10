module BattleLab.Dsl.AnalysisDiagnosticsTests

open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private scenario =
    load """
    (unit lead (stats (speed 100) (max_hp 100)) (skill wait))
    (unit far (stats (speed 1) (max_hp 100)) (skill wait))
    (scenario (seed 17) (max_turns 2)
      (fighter a lead blue (gauge 100)) (fighter b far red))
    """ |> ok

let private impossible =
    let related = AnalysisAst.matchesEvent (EventPattern.SkillUsed("a", None, None))
    let goal =
        { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> false) }
    AnalysisDiagnostics.fromConstraint "missing goal" false related goal

[<Test>]
let diagnosticsRetainRelatedEventsAndASeededReplay () =
    let report = AnalysisDiagnostics.search SearchSettings.Default { MaxDepth = 2; MaxNodes = None } [impossible] scenario |> ok
    let example = report.Counterexamples |> List.exactlyOne
    eq DiagnosticReason.ConditionFailed example.Reason
    eq (DiagnosticReplay.Seed 17UL) example.Replay
    eq ["missing goal", Verdict.No] (example.Conditions |> List.map (fun e -> e.Name, e.Verdict))
    let input = { example.Input with Actions = example.Actions |> List.map (fun step -> step.ActorId, step.Choice) }
    let replay = Scenario.run input |> ok
    eq (example.Conditions.Head.Events |> List.map snd) (replay.Events |> List.filter impossible.Related)

[<Test>]
let policyRejectionAndNodeCutoffAreReportedSeparately () =
    let rejection =
        { Scope = PolicyScope.Battle
          Policy = ActionPolicy.Fixed { SkillId = "missing"; BurstLevel = 0; Targets = [] } }
    let rejected = AnalysisDiagnostics.search { SearchSettings.Default with Policies = [rejection] }
                       { MaxDepth = 2; MaxNodes = None } [impossible] scenario |> ok
    eq 1 rejected.Statistics.PolicyRejectedPaths
    eq [DiagnosticReason.NoValidAction] (rejected.Counterexamples |> List.map _.Reason)
    let capped = AnalysisDiagnostics.search SearchSettings.Default { MaxDepth = 2; MaxNodes = Some 1 } [impossible] scenario |> ok
    eq true capped.Statistics.NodeLimitReached
    eq [DiagnosticReason.LimitReached "nodes"] (capped.Counterexamples |> List.map _.Reason)
