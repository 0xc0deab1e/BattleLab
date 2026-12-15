#if C05
namespace BattleLab.Runtime

open System
open System.Diagnostics
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine

module internal C05Protocol =
    open Projection

    let run (world: Scenario) (input: JsonObject) =
        let integer (key: string) fallback =
            if input[key] = null then fallback else input[key].GetValue<int>()
        let text (key: string) fallback =
            if input[key] = null then fallback else input[key].GetValue<string>()
        let actor = text "actor" world.Units.Head.Input.Participant.Combatant.Id
        let ap (state: BattleState) = state.Units[actor].ActionPoints
        let goalAp = integer "goalAp" 1
        let window =
            match text "stopAt" "" with
            | "death" -> Some { ThroughTime = None; StopAt = [WindowBoundary.Event (function Died _ -> true | _ -> false)] }
            | "damage" -> Some { ThroughTime = None; StopAt = [WindowBoundary.Event (function DamageResolved _ -> true | _ -> false)] }
            | _ -> None
        let proof =
            if text "stopAt" "" = "proof" then
                Some(fun _ (history: SearchCheckpoint list) ->
                    history |> List.tryLast |> Option.bind (fun point ->
                        if ap point.State >= goalAp && point.Depth > 0 then Some(Verdict.Yes, Verdict.Yes) else None))
            else None
        let settings =
            { SearchSettings.Default with Window = window
                                          Policies = [RecordedPlan.binding PolicyScope.Battle world.Actions ActionPolicy.Exhaustive] }
        let request =
            { Settings = settings; Mode = ExactMode.Single(fun view -> Seq.tryHead view.Choices)
              Limits = { MaxDepth = integer "depth" world.MaxTurns; MaxNodes = Some(integer "maxNodes" 1000) }
              Budget = { MaxAttempts = Some(integer "maxAttempts" 1000); MaxSplits = Some(integer "maxSplits" 200) }
              Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun point -> ap point.State >= goalAp) }
              Constraints = []; Metric = (fun point -> if proof.IsSome then 0m else decimal (ap point.State)); RetainLeaves = true }
        let unwrap = function Ok result -> result | Error message -> invalidOp message
        let sample mode =
            let before = if OperatingSystem.IsBrowser() then 0L else GC.GetAllocatedBytesForCurrentThread()
            let start = Stopwatch.GetTimestamp()
            let report, stopped, work = ExactAnalysis.runC05 mode proof request world |> unwrap
            let ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
            let allocated =
                if OperatingSystem.IsBrowser() then null
                else str (string (GC.GetAllocatedBytesForCurrentThread() - before))
            (report, stopped),
            obj ["mode", str (string mode); "ms", JsonValue.Create ms; "allocatedBytes", allocated
                 "programEvaluations", str (string work.ProgramEvaluations); "operations", str (string work.Operations)
                 "captures", str (string work.Captures); "resumes", str (string work.Resumes); "fallbacks", str (string work.Fallbacks)
                 "maximumPending", intNode work.MaximumPending]
        let summary (report: ExactReport) stopped =
            let value = report.Summary.Value
            obj ["total", rational value.Total; "success", rational value.Success; "failure", rational value.Failure
                 "error", rational value.Error; "unexplored", rational value.Unexplored; "stopped", rational stopped
                 "policyRejected", rational value.PolicyRejected; "unquantified", rational value.UnquantifiedDamageMass
                 "attempts", str (string report.Attempts); "splits", str (string report.Splits)
                 "leaves", intNode report.Leaves.Length; "complete", flag value.IsComplete]
        match text "mode" "verify" with
        | "verify" ->
            let baseline, baselineStopped = ExactAnalysis.runC05Baseline proof request world |> unwrap
            let strip (report: ExactReport) = { report with Elapsed = TimeSpan.Zero }
            let readings =
                [Replay; Continuation; Frame] |> List.map (fun mode ->
                    let (report, stopped), counts = sample mode
                    if stopped <> baselineStopped || not (Unchecked.equals (strip baseline) (strip report)) then
                        let firstDifference =
                            Seq.zip (Seq.truncate report.Leaves.Length baseline.Leaves) (Seq.truncate baseline.Leaves.Length report.Leaves)
                            |> Seq.tryFindIndex (fun (expected, actual) -> not (Unchecked.equals expected actual))
                        invalidOp $"C05 divergence in {mode}. First unequal leaf: {firstDifference}. Baseline {baseline.Leaves.Length} leaves, candidate {report.Leaves.Length}."
                    counts)
            let definitions = world.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit.DefinitionId) |> Map.ofList
            let projected (point: SearchCheckpoint) =
                obj ["state", state definitions 0UL world.MaxTurns point.State
                     "events", array event point.Events; "turns", str (string point.TurnsConsumed); "depth", intNode point.Depth]
            let leaves =
                baseline.Leaves |> array (fun leaf ->
                    obj ["route", array (sprintf "%A" >> str) leaf.Route; "weight", rational leaf.Weight
                         "disposition", str (sprintf "%A" leaf.Disposition)
                         "history", optional (fun (h: SearchHistory) ->
                             obj ["end", str (sprintf "%A" h.Path.End); "damage", damageCoverage h.Path.DamageCoverage
                                  "state", state definitions 0UL world.MaxTurns h.Path.FinalState
                                  "checkpoints", array projected h.Checkpoints]) leaf.History])
            obj ["kind", str "c05"; "summary", summary baseline baselineStopped; "verified", flag true
                 "work", array id readings; "leaves", leaves]
        | name ->
            let mode =
                match name with
                | "Replay" -> Replay | "Continuation" -> Continuation | "Frame" -> Frame
                | _ -> invalidArg "mode" "Unknown C05 mode."
            let (report, stopped), reading = sample mode
            obj ["kind", str "c05"; "summary", summary report stopped; "measurement", reading]
#endif
