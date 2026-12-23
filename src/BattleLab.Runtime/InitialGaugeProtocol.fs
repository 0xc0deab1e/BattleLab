namespace BattleLab.Runtime

open System
open System.Globalization
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Runtime.AnalysisProtocol
open BattleLab.Runtime.Projection

module internal InitialGaugeProtocol =
    let private invalid message = raise (AnalysisProtocolError message)
    let private unwrap result = Result.defaultWith invalid result
    let private projectTrial (trial: InitialGaugeTrial) =
        let outcome, error =
            match trial.Outcome with
            | InitialGaugeOutcome.Won -> "won", None
            | InitialGaugeOutcome.Lost -> "lost", None
            | InitialGaugeOutcome.Draw -> "draw", None
            | InitialGaugeOutcome.Unresolved -> "unresolved", None
            | InitialGaugeOutcome.Error message -> "error", Some message
        obj [ "seed", str (string trial.Seed); "bonuses", array intNode trial.BonusPoints
              "predictedFirst", Projection.optional str trial.PredictedFirst; "turns", array str trial.Turns
              "outcome", str outcome; "error", Projection.optional str error; "nodes", str (string trial.Nodes)
              "unquantifiedContacts", intNode trial.UnquantifiedContacts ]

    let readSettings cases winTeam stratify (request: JsonObject) =
        let seed =
            match UInt64.TryParse(text "seed" request, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, value -> value
            | _ -> invalid "Expected an unsigned 64-bit seed string."
        let samples = integer 1 4096 "maxSamples" request
        let sensitivity = AnalysisProtocol.optional "maxSensitivity" (integer 0 256) request |> Option.defaultValue 0
        let nodes = integer 1 5000 "maxNodes" request
        if int64 cases * int64 (samples + sensitivity) * int64 nodes > 2000000L then
            invalid "Initial gauge budget exceeds 2,000,000 sample nodes."
        fun policies select ->
            { Seed = seed; WinTeam = winTeam; Stratify = stratify
              MaxSamples = samples; MaxSensitivity = sensitivity
              MaxMilliseconds = AnalysisProtocol.optional "maxMilliseconds" (integer 1 60000) request
              Limits = { MaxDepth = integer 1 250 "maxDepth" request; MaxNodes = Some nodes }
              Policies = policies; Select = select }

    let project samples (report: InitialGaugeReport) =
        let count = report.Strata |> List.sumBy (fun row -> row.Trials.Length)
        let compared, mismatches =
            report.Strata |> List.collect _.Trials |> List.fold (fun (compared, mismatches) t ->
                    match t.PredictedFirst, t.Turns with
                    | Some actor, first :: _ -> compared + 1, mismatches + (if first <> actor then 1 else 0)
                    | _ -> compared, mismatches) (0, 0)
        obj [ "kind", str "initial_gauge_analysis"; "strategy", str report.Strategy
              "actors", array str report.Actors
              "reversiblePairs", array (fun (a, b) -> array str [a; b]) report.ReversiblePairs
              "gridPoints", intNode report.GridPoints; "classificationAssignments", intNode report.ClassificationAssignments
              "samples", intNode count; "sampleBudgetRemaining", intNode (samples - count)
              "firstActorCompared", intNode compared; "firstActorMismatches", intNode mismatches
              "strata", array (fun layer ->
                obj [ "orders", array (array str) layer.Orders; "gridPoints", intNode layer.GridPoints
                      "mass", rational (Rational.tryCreate (bigint layer.GridPoints) (bigint report.GridPoints)).Value
                      "trials", array projectTrial layer.Trials ]) report.Strata
              "mass", obj [ "win", rational report.WinMass; "loss", rational report.LossMass; "draw", rational report.DrawMass
                            "unrun", rational report.UnrunMass; "unresolved", rational report.UnresolvedMass; "error", rational report.ErrorMass ]
              "sensitivity", array (fun (probe: InitialGaugeProbe) ->
                obj [ "kind", str probe.Kind; "trial", projectTrial probe.Trial
                      "changedOrder", flag probe.ChangedOrder; "changedOutcome", flag probe.ChangedOutcome ]) report.Sensitivity
              "unrunSensitivity", intNode report.UnrunSensitivity
              "classificationMs", floatNode report.ClassificationTime.TotalMilliseconds
              "samplingMs", floatNode report.SamplingTime.TotalMilliseconds
              "sensitivityMs", floatNode report.SensitivityTime.TotalMilliseconds ]

    let run (scenario: Scenario) (request: JsonObject) =
        let policies, select = inversePolicy scenario request["policy"]
        let stratify =
            match text "mode" request with
            | "stratified" -> true
            | "seed" -> false
            | _ -> invalid "Initial gauge mode must be stratified or seed."
        let settings = readSettings 1 (text "winTeam" request) stratify request policies select
        InitialGaugeAnalysis.run settings scenario |> unwrap |> project settings.MaxSamples
