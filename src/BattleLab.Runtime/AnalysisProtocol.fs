namespace BattleLab.Runtime

open System
open System.Numerics
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine

exception internal AnalysisProtocolError of string
exception internal AnalysisExecutionError of string

module internal AnalysisProtocol =
    let private invalid message = raise (AnalysisProtocolError message)

    let private objectValue (node: JsonNode) =
        match node with
        | :? JsonObject as row -> row
        | _ -> invalid "Expected analysis object."

    let private text (key: string) (row: JsonObject) =
        match row[key] with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, data when not (String.IsNullOrEmpty data) -> data
            | _ -> invalid $"Expected string {key}."
        | _ -> invalid $"Expected string {key}."

    let private optional (key: string) read (row: JsonObject) =
        if row[key] = null then None else Some(read key row)

    let private integer low high (key: string) (row: JsonObject) =
        match row[key] with
        | :? JsonValue as value ->
            match value.TryGetValue<int>() with
            | true, number when number >= low && number <= high -> number
            | _ -> invalid $"Invalid integer {key}."
        | _ -> invalid $"Expected integer {key}."

    let private rows (key: string) minCount maxCount (row: JsonObject) =
        match row[key] with
        | :? JsonArray as data when data.Count >= minCount && data.Count <= maxCount -> Seq.toList data
        | _ -> invalid $"Invalid array {key}."

    let private rational (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<decimal>() with
            | true, number -> Rational.ofDecimal number
            | _ -> invalid "Expected a numeric threshold or rational object."
        | node ->
            let data = objectValue node
            let integer key =
                let raw = text key data
                let digits = if key = "numerator" && raw.StartsWith('-') then raw.Substring 1 else raw
                if raw.Length > 128 || String.IsNullOrEmpty digits
                   || (digits |> Seq.exists (fun ch -> ch < '0' || ch > '9'))
                   || (key = "denominator" && digits[0] = '0') then invalid $"Invalid rational {key}."
                match BigInteger.TryParse raw with
                | true, number -> number
                | _ -> invalid $"Invalid rational {key}."
            match Rational.tryCreate (integer "numerator") (integer "denominator") with
            | Some result -> result
            | None -> invalid "Expected a nonzero rational denominator."

    let private actionKind = function
        | "selected" -> Selected | "invoked" -> Invoked | "follow_up" -> FollowUp
        | "counter" -> Counter | "revenge" -> Revenge | "swift_response" -> SwiftResponse
        | "reaction" -> Reaction | "death_reaction" -> DeathReaction | "assist" -> Assist
        | "chain_member" -> ChainMember
        | _ -> invalid "Unknown analysis action kind."

    let private statusInstanceId key row =
        let raw = text key row
        match Int64.TryParse(raw, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
        | true, id when id > 0L -> id
        | _ -> invalid $"Invalid {key}."

    let private pattern node =
        let row = objectValue node
        let actor () = text "actorId" row
        match text "kind" row with
        | "skill_used" ->
            EventPattern.SkillUsed(actor (), optional "skillId" text row, optional "actionKind" text row |> Option.map actionKind)
        | "status_applied" -> EventPattern.StatusApplied(actor (), text "statusId" row)
        | "status_removed" -> EventPattern.StatusRemoved(actor (), text "statusId" row)
        | "status_stacks_changed" ->
            EventPattern.StatusStacksChanged
                { ActorId = actor (); StatusId = text "statusId" row; SourceId = optional "sourceId" text row
                  InstanceId = optional "instanceId" statusInstanceId row
                  Before = optional "before" (integer 0 Int32.MaxValue) row
                  After = optional "after" (integer 0 Int32.MaxValue) row }
        | "hp_changed" -> EventPattern.HpChanged(actor ())
        | "break_entered" -> EventPattern.BreakEntered(actor ())
        | "break_recovered" -> EventPattern.BreakRecovered(actor ())
        | "unquantified_contact" -> EventPattern.UnquantifiedContact
        | _ -> invalid "Unknown analysis event kind."

    let private occurrence node =
        let row = objectValue node
        { Pattern = pattern row["event"]; Number = integer 1 Int32.MaxValue "number" row }

    let private range node =
        match node with
        | null -> EventRange.ThroughCheckpoint, []
        | node ->
            let row = objectValue node
            match text "kind" row with
            | "through_checkpoint" -> EventRange.ThroughCheckpoint, []
            | "before" ->
                let anchor = occurrence row["anchor"]
                EventRange.Before anchor, [anchor.Pattern]
            | "after" ->
                let anchor = occurrence row["anchor"]
                EventRange.After anchor, [anchor.Pattern]
            | "between" ->
                let first, last = occurrence row["first"], occurrence row["last"]
                EventRange.Between(first, last), [first.Pattern; last.Pattern]
            | _ -> invalid "Unknown analysis event range."

    let private stat = function
        | "attack" -> AttackStat | "defense" -> DefenseStat | "speed" -> SpeedStat
        | "critical_rate" -> CriticalRateStat | "critical_damage" -> CriticalDamageStat | "penetration" -> PenetrationStat
        | "damage_increase" -> DamageIncreaseStat | "damage_reduction" -> DamageReductionStat
        | "critical_damage_reduction" -> CriticalDamageReductionStat | "final_damage_increase" -> FinalDamageIncreaseStat
        | "final_damage_reduction" -> FinalDamageReductionStat | "effectiveness" -> EffectivenessStat
        | "resilience" -> ResilienceStat | "gauge_gain_rate" -> GaugeGainRateStat
        | _ -> invalid "Unknown analysis stat."

    let private state (row: JsonObject) =
        let actor () = text "actorId" row
        let status modifier =
            let holder, statusId = actor (), text "statusId" row
            let source = optional "sourceId" text row
            let stacks =
                EventPattern.StatusStacksChanged
                    { ActorId = holder; StatusId = statusId; SourceId = source; InstanceId = None; Before = None; After = None }
            modifier holder statusId source, [EventPattern.StatusApplied(holder, statusId); EventPattern.StatusRemoved(holder, statusId); stacks]
        match text "field" row with
        | "hp" -> StateValue.Hp(actor ()), [EventPattern.HpChanged(actor ()); EventPattern.UnquantifiedContact]
        | "ap" -> StateValue.Ap(actor ()), []
        | "cp" -> StateValue.Cp(text "teamId" row), []
        | "gauge" -> StateValue.Gauge(actor ()), []
        | "cooldown" -> StateValue.Cooldown(actor (), text "skillId" row), []
        | "status_count" -> status (fun holder status -> function
            | Some source -> StateValue.StatusCountFrom(holder, status, source)
            | None -> StateValue.StatusCount(holder, status))
        | "status_stacks" -> status (fun holder status source -> StateValue.StatusStackSum(holder, status, source))
        | "status_value" ->
            status (fun holder status source ->
                let selection =
                    match source, optional "instanceId" statusInstanceId row with
                    | None, None -> StatusValueSelection.Only
                    | Some id, None -> StatusValueSelection.Source id
                    | None, Some instance -> StatusValueSelection.Instance instance
                    | _ -> invalid "Use sourceId or instanceId for status_value."
                StateValue.StatusValue(holder, status, selection))
        | "stat" -> StateValue.Stat(actor (), stat (text "stat" row)), []
        | _ -> invalid "Unknown analysis state field."

    let private metric node =
        let row = objectValue node
        match text "kind" row with
        | "count" ->
            let event = pattern row["event"]
            let interval, anchors = range row["range"]
            MetricExpr.Count(event, interval), event :: anchors
        | "state" ->
            let field, related = state row
            MetricExpr.State field, related
        | _ -> invalid "Unknown analysis metric."

    let private comparison = function
        | "eq" -> NumericComparison.Equal | "lt" -> NumericComparison.Less | "lte" -> NumericComparison.LessOrEqual
        | "gt" -> NumericComparison.Greater | "gte" -> NumericComparison.GreaterOrEqual
        | _ -> invalid "Unknown analysis comparison."

    let rec private expression node =
        let row = objectValue node
        match text "kind" row with
        | "occurs" ->
            let event = pattern row["event"]
            ConditionExpr.Occurs event, [event]
        | "precedes" ->
            let first, last = occurrence row["first"], occurrence row["last"]
            ConditionExpr.Precedes(first, last), [first.Pattern; last.Pattern]
        | "compare" ->
            let value, related = metric row["metric"]
            ConditionExpr.CompareValues(value, comparison (text "operator" row), rational row["value"]), related
        | ("and" | "or") as operator ->
            let operands, related = rows "items" 1 32 row |> List.map expression |> List.unzip
            (if operator = "and" then ConditionExpr.And operands else ConditionExpr.Or operands), List.concat related
        | "not" ->
            let operand, related = expression row["item"]
            ConditionExpr.Not operand, related
        | _ -> invalid "Unknown analysis condition."

    let private condition node : DiagnosticCondition =
        let row = objectValue node
        let ast, related = expression row["condition"]
        let scope =
            match optional "scope" text row with
            | None | Some "final" -> EvaluationScope.Final
            | Some "ever" -> EvaluationScope.Ever
            | Some "always" -> EvaluationScope.Always
            | _ -> invalid "Unknown analysis scope."
        let assess, related =
            match row["checkpointAfter"] with
            | null -> (AnalysisAst.assessHistory scope (fun _ -> true) ast >> fst), related
            | node when row["scope"] = null ->
                let anchor = occurrence node
                let assess history =
                    AnalysisAst.checkpointAfter anchor history
                    |> Option.map (AnalysisAst.assess ast)
                    |> Option.defaultValue Verdict.Unknown
                assess, anchor.Pattern :: related
            | _ -> invalid "Use scope or checkpointAfter."
        { Name = text "name" row; Assess = assess
          Related = fun event -> related |> List.exists (fun pattern -> AnalysisAst.matchesEvent pattern event) }

    let private assessAll conditions history =
        let verdicts = conditions |> List.map (fun condition -> condition.Assess history)
        if List.contains Verdict.No verdicts then Verdict.No
        elif List.contains Verdict.Unknown verdicts then Verdict.Unknown
        else Verdict.Yes

    let run engineVersion (scenario: Scenario) (request: JsonObject) =
        let goals = rows "goals" 1 16 request |> List.map condition
        let constraints =
            if request["constraints"] = null then [] else rows "constraints" 0 16 request |> List.map condition
        let names = goals @ constraints |> List.map _.Name
        if List.distinct names <> names then invalid "Analysis condition names must be distinct."
        let horizon = objectValue request["horizon"]
        let cap =
            if request["budget"] = null then JsonObject()
            else objectValue request["budget"]
        let budget key lower upper fallback = optional key (integer lower upper) cap |> Option.defaultValue fallback
        let limits = { MaxDepth = integer 0 250 "maxDepth" horizon; MaxNodes = Some(budget "maxNodes" 1 50000 5000) }
        let plan = RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive
        let settings = { SearchSettings.Default with Policies = [plan] }
        let output statistics examples =
            Projection.obj ["kind",Projection.str "analysis_conditions"; "engine",Projection.str engineVersion
                            "input",request.DeepClone(); "statistics",statistics
                            "counterexamples",Projection.array Projection.analysisCounterexample examples]
        let unwrap = function Ok value -> value | Error message -> raise (AnalysisExecutionError message)
        match text "mode" request with
        | "seed" ->
            if cap["maxAttempts"] <> null || cap["maxSplits"] <> null then invalid "Exact budgets require exact mode."
            let result = AnalysisDiagnostics.searchWithConstraints settings limits constraints goals scenario |> unwrap
            let stats = result.Statistics
            output (Projection.obj ["complete",Projection.flag stats.IsComplete; "visited",Projection.str(string stats.VisitedNodes)
                                    "completedPaths",Projection.intNode stats.CompletedPaths
                                    "incompletePaths",Projection.intNode stats.IncompletePaths
                                    "policyRejectedPaths",Projection.intNode stats.PolicyRejectedPaths
                                    "pathsWithUnquantifiedDamage",Projection.intNode stats.PathsWithUnquantifiedDamage
                                    "successPaths",Projection.intNode result.SuccessPaths; "failurePaths",Projection.intNode result.FailurePaths
                                    "indeterminatePaths",Projection.intNode result.IndeterminatePaths
                                    "constraintExcludedPaths",Projection.intNode result.ConstraintExcludedPaths
                                    "noValidActionPaths",Projection.intNode result.NoValidActionPaths])
                result.Counterexamples
        | "exact" ->
            let configured : Constraint =
                { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
            let caps = { MaxAttempts = Some(budget "maxAttempts" 1 50000 5000)
                         MaxSplits = Some(budget "maxSplits" 0 5000 128) }
            let exact =
                { Settings = settings; Mode = ExactMode.Single (fun view -> Seq.tryHead view.Choices)
                  Limits = limits; Budget = caps
                  Goal = configured; Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = true }
            let eligible = assessAll constraints
            let report = ExactAnalysis.runWithEligibility eligible (fun history -> assessAll goals history, None) exact scenario |> unwrap
            let summary = report.Summary.Value
            let examples =
                report.Leaves |> Seq.choose (fun leaf ->
                    let inspected =
                        match leaf.History with
                        | Some history when eligible history <> Verdict.Yes -> constraints
                        | _ -> goals
                    AnalysisDiagnostics.fromExactLeaf scenario inspected leaf)
                |> Seq.distinctBy _.Reason |> Seq.toList
            output (Projection.obj ["complete",Projection.flag summary.IsComplete; "determinate",Projection.flag summary.IsDeterminate
                                    "success",Projection.rational summary.Success; "failure",Projection.rational summary.Failure
                                    "indeterminate",Projection.rational summary.Indeterminate; "total",Projection.rational summary.Total
                                    "unexplored",Projection.rational summary.Unexplored; "error",Projection.rational summary.Error
                                    "policyRejected",Projection.rational summary.PolicyRejected
                                    "constraintExcluded",Projection.rational summary.ConstraintExcluded
                                    "successLowerBound",Projection.rational summary.SuccessLowerBound
                                    "successUpperBound",Projection.rational summary.SuccessUpperBound])
                examples
        | _ -> invalid "Analysis mode must be seed or exact."
