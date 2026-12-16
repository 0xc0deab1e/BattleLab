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

    let objectValue (node: JsonNode) =
        match node with
        | :? JsonObject as row -> row
        | _ -> invalid "Expected analysis object."

    let text (key: string) (row: JsonObject) =
        match row[key] with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, data when not (String.IsNullOrEmpty data) -> data
            | _ -> invalid $"Expected string {key}."
        | _ -> invalid $"Expected string {key}."

    let optional (key: string) read (row: JsonObject) =
        if row[key] = null then None else Some(read key row)

    let integer low high (key: string) (row: JsonObject) =
        match row[key] with
        | :? JsonValue as value ->
            match value.TryGetValue<int>() with
            | true, number when number >= low && number <= high -> number
            | _ -> invalid $"Invalid integer {key}."
        | _ -> invalid $"Expected integer {key}."

    let rows (key: string) minCount maxCount (row: JsonObject) =
        match row[key] with
        | :? JsonArray as data when data.Count >= minCount && data.Count <= maxCount -> Seq.toList data
        | _ -> invalid $"Invalid array {key}."

    let rational (node: JsonNode) =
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
            let fallback () =
                match optional "fallback" text row with
                | None -> false
                | Some "battle_end" -> true
                | Some _ -> invalid "Unknown analysis event range fallback."
            match text "kind" row with
            | "through_checkpoint" -> EventRange.ThroughCheckpoint, []
            | "before" ->
                let anchor = occurrence row["anchor"]
                let interval = if fallback () then EventRange.BeforeOrBattleEnd anchor else EventRange.Before anchor
                interval, [anchor.Pattern]
            | "after" ->
                let anchor = occurrence row["anchor"]
                EventRange.After anchor, [anchor.Pattern]
            | "between" ->
                let first, last = occurrence row["first"], occurrence row["last"]
                let interval =
                    if fallback () then EventRange.BetweenOrBattleEnd(first, last)
                    else EventRange.Between(first, last)
                interval, [first.Pattern; last.Pattern]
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
        | "damage" ->
            let participant node =
                match node with
                | null -> None
                | _ ->
                    let value = objectValue node
                    match optional "actorId" text value, optional "teamId" text value with
                    | Some actor, None -> Some(DamageParticipant.Actor actor)
                    | None, Some team -> Some(DamageParticipant.Team team)
                    | _ -> invalid "A damage participant requires one actorId or teamId."
            let interval, anchors = range row["range"]
            MetricExpr.Damage(participant row["source"], participant row["target"], interval),
            EventPattern.ResolvedDamage :: EventPattern.UnquantifiedContact :: anchors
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
        | "action_prefix" ->
            let actions =
                rows "actions" 1 32 row |> List.map (fun node ->
                    let action = objectValue node
                    text "actorId" action, text "skillId" action)
            ConditionExpr.ActionPrefix actions, (actions |> List.map (fun (actor, skill) ->
                EventPattern.SkillUsed(actor, Some skill, Some Selected)))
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

    type private ProofInput =
        { Last: Lazy<EvaluationContext>
          Points: Lazy<EvaluationContext array> }

    let private conditionAndProof node =
        let row = objectValue node
        let ast, related = expression row["condition"]
        let scope =
            match optional "scope" text row with
            | None | Some "final" -> EvaluationScope.Final
            | Some "ever" -> EvaluationScope.Ever
            | Some "always" -> EvaluationScope.Always
            | _ -> invalid "Unknown analysis scope."
        let assess, related, proof =
            match row["checkpointAfter"] with
            | null ->
                let proof =
                    match scope with
                    | EvaluationScope.Final when AnalysisAst.canProveFinal ast ->
                        Some(fun input -> AnalysisAst.proveFinal ast input.Last.Value)
                    | EvaluationScope.Final -> None
                    | EvaluationScope.Ever | EvaluationScope.Always ->
                        let decisive = if scope = EvaluationScope.Ever then Verdict.Yes else Verdict.No
                        Some(fun input ->
                            if Array.exists (fun point -> AnalysisAst.assess ast point = decisive) input.Points.Value then Some decisive
                            else None)
                (AnalysisAst.assessHistory scope (fun _ -> true) ast >> fst), related, proof
            | node when row["scope"] = null ->
                let anchor = occurrence node
                let assess history =
                    AnalysisAst.checkpointAfter anchor history
                    |> Option.map (AnalysisAst.assess ast)
                    |> Option.defaultValue Verdict.Unknown
                let proof input =
                    AnalysisAst.checkpointAfterIn anchor input.Points.Value |> Option.map (AnalysisAst.assess ast)
                assess, anchor.Pattern :: related, Some proof
            | _ -> invalid "Use scope or checkpointAfter."
        { Name = text "name" row; Assess = assess
          Related = fun event -> related |> List.exists (fun pattern -> AnalysisAst.matchesEvent pattern event) }, proof

    let private assessAll conditions history =
        let verdicts = conditions |> List.map (fun condition -> condition.Assess history)
        if List.contains Verdict.No verdicts then Verdict.No
        elif List.contains Verdict.Unknown verdicts then Verdict.Unknown
        else Verdict.Yes

    let private readConditionsAndProofs request =
        let goals = rows "goals" 1 16 request |> List.map conditionAndProof
        let constraints =
            if request["constraints"] = null then [] else rows "constraints" 0 16 request |> List.map conditionAndProof
        let names = goals @ constraints |> List.map (fst >> _.Name)
        if List.distinct names <> names then invalid "Analysis condition names must be distinct."
        goals, constraints

    let private readConditions request =
        let goals, constraints = readConditionsAndProofs request
        List.map fst goals, List.map fst constraints

    let private prefixDecision goals constraints =
        let collect proofs =
            if List.forall Option.isSome proofs then Some(List.choose id proofs) else None
        match collect goals, collect constraints with
        | Some goalProofs, Some constraintProofs ->
            Some(fun prior checkpoints ->
                let input =
                    { Last = lazy (Analysis.prefixContext prior checkpoints)
                      Points = lazy (Analysis.prefixCheckpoints prior checkpoints |> Seq.toArray) }
                let assess proofs =
                    let verdicts = List.map (fun prove -> prove input) proofs
                    if List.exists Option.isNone verdicts then None
                    elif List.contains (Some Verdict.No) verdicts then Some Verdict.No
                    elif List.contains (Some Verdict.Unknown) verdicts then Some Verdict.Unknown
                    else Some Verdict.Yes
                match assess goalProofs, assess constraintProofs with
                | Some goal, Some eligibility -> Some(eligibility, goal)
                | _ -> None)
        | _ -> None

    let run engineVersion (scenario: Scenario) (request: JsonObject) =
        let namedGoals, namedConstraints = readConditionsAndProofs request
        let goals, constraints = List.map fst namedGoals, List.map fst namedConstraints
        let detail = optional "conditionResult" text request
        if detail |> Option.exists (fun value -> value <> "goal_only") then invalid "Unknown conditionResult."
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
        | "exact" when detail = Some "goal_only" ->
            let caps = { MaxAttempts = Some(budget "maxAttempts" 1 50000 5000)
                         MaxSplits = Some(budget "maxSplits" 0 5000 128) }
            let decide = prefixDecision (List.map snd namedGoals) (List.map snd namedConstraints)
            let report =
                ExactAnalysis.runGoalOnly decide (assessAll constraints) (fun history -> assessAll goals history, None)
                    settings (fun view -> Seq.tryHead view.Choices) limits caps scenario |> unwrap
            let count value = Projection.str (string value)
            output (Projection.obj [
                "complete",Projection.flag report.Complete; "determinate",Projection.flag report.Determinate
                "success",Projection.rational report.Success; "failure",Projection.rational report.Failure
                "indeterminate",Projection.rational report.Indeterminate; "total",Projection.rational report.Total
                "unexplored",Projection.rational report.Unexplored; "error",Projection.rational report.Error
                "policyRejected",Projection.rational report.PolicyRejected; "constraintExcluded",Projection.rational report.ConstraintExcluded
                "successLowerBound",Projection.rational report.Lower; "successUpperBound",Projection.rational report.Upper
                "stoppedMass",Projection.rational report.StoppedMass; "attempts",count report.Attempts
                "splits",count report.Splits; "choiceNodes",count report.ChoiceNodes
                "settledTurns",count report.SettledTurns; "settledEvents",count report.SettledEvents ]) []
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

    let private decimalValue (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<decimal>() with
            | true, number when abs number <= decimal Int32.MaxValue -> number
            | _ -> invalid "Expected a bounded decimal candidate."
        | _ -> invalid "Expected a numeric candidate."

    let variableWith readAdditional node =
        let row = objectValue node
        let field =
            match text "field" row with
            | "speed" -> InputField.Stat SpeedStat
            | "initial_gauge" -> InputField.InitialGauge
            | "initial_ap" -> InputField.InitialAp
            | "attack" -> InputField.Stat AttackStat
            | "defense" -> InputField.Stat DefenseStat
            | "skill_level" -> InputField.SkillLevel(text "skillId" row)
            | field -> readAdditional field row
        let values =
            match row["values"], row["range"] with
            | _, null -> rows "values" 1 64 row |> List.map decimalValue |> InputValues.Discrete
            | null, range ->
                let range = objectValue range
                let first, last, step = decimalValue range["start"], decimalValue range["end"], decimalValue range["step"]
                if first > last || step <= 0m then invalid "Expected an ascending range and positive step."
                let values =
                    (first, 0) |> List.unfold (fun (value, count) ->
                        if value > last then None
                        elif count = 64 then invalid "An axis supports at most 64 values."
                        else
                            let next = value + step
                            if next <= value then invalid "The range step does not advance."
                            Some(value, (next, count + 1)))
                InputValues.Discrete values
            | _ -> invalid "Use values or range for each inverse search variable."
        { ActorId = text "actorId" row; Field = field; Values = values }

    let private variable = variableWith (fun _ _ -> invalid "Unsupported inverse search field.")

    let private inversePolicy (scenario: Scenario) node =
        let row = objectValue node
        let selectFirst (view: PolicyContext) = Seq.tryHead view.Choices
        match text "kind" row with
        | "first_legal" -> [], selectFirst
        | "recorded" -> [RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive], selectFirst
        | "priorities" ->
            let units = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id) |> Set.ofList
            let priorities =
                rows "actors" 1 32 row |> List.map (fun node ->
                    let actor = objectValue node
                    let id = text "actorId" actor
                    if not (units.Contains id) then invalid "Unknown policy actor."
                    let choices =
                        rows "choices" 1 16 actor |> List.map (fun node ->
                            let choice = objectValue node
                            let targets =
                                rows "targets" 0 32 choice |> List.map (fun node ->
                                    match node with
                                    | :? JsonValue as value ->
                                        match value.TryGetValue<string>() with
                                        | true, target when units.Contains target -> target
                                        | _ -> invalid "Unknown policy target."
                                    | _ -> invalid "Expected a policy target ID.")
                            { SkillId = text "skillId" choice; BurstLevel = integer 0 3 "burstLevel" choice; Targets = targets })
                    id, choices)
            let byActor = Map.ofList priorities
            if byActor.Count <> priorities.Length then invalid "Policy actors must be distinct."
            [], fun view ->
                match Map.tryFind view.Turn.ActorId byActor with
                | None -> selectFirst view
                | Some choices -> choices |> List.tryFind (fun choice -> Seq.contains choice view.Choices)
        | _ -> invalid "Unknown inverse search action policy."

    let private inverseValues = Projection.array (fun (value: decimal) -> Projection.str (value.ToString(Globalization.CultureInfo.InvariantCulture)))

    let summarizeEvidence (request: JsonObject) =
        match optional "evidenceDetail" text request with
        | None -> false
        | Some "summary" -> true
        | _ -> invalid "Unknown evidenceDetail."

    let private sampleStatus = function
        | InverseSampleOutcome.Success -> "success", None
        | InverseSampleOutcome.Failure -> "failure", None
        | InverseSampleOutcome.Undetermined -> "undetermined", None
        | InverseSampleOutcome.ConstraintExcluded -> "constraint_excluded", None
        | InverseSampleOutcome.PolicyRejected -> "policy_rejected", None
        | InverseSampleOutcome.Error message -> "error", Some message

    let inverseEvidence summary = function
        | InverseEvidence.SeedResults report when summary ->
            let counts = Collections.Generic.SortedDictionary<string, int * uint64>(StringComparer.Ordinal)
            for seed, outcome in report.Samples do
                let status, _ = sampleStatus outcome
                match counts.TryGetValue status with
                | true, (count, first) -> counts[status] <- count + 1, first
                | _ -> counts.Add(status, (1, seed))
            let groups =
                counts |> Projection.array (fun (KeyValue(status, (count, seed))) ->
                    Projection.obj ["status",Projection.str status; "count",Projection.intNode count
                                    "representativeSeed",Projection.str (string seed)])
            Projection.obj ["kind",Projection.str "seed_summary"; "complete",Projection.flag report.Complete
                            "sampleCount",Projection.intNode report.Samples.Length; "groups",groups
                            "unrunSeedCount",Projection.intNode report.UnrunSeeds.Length
                            "firstUnrunSeed",Projection.optional (string >> Projection.str) (List.tryHead report.UnrunSeeds)
                            "successLowerBound",Projection.rational report.SuccessLowerBound
                            "successUpperBound",Projection.rational report.SuccessUpperBound]
        | InverseEvidence.SeedResults report ->
            let samples =
                report.Samples |> Projection.array (fun (seed, outcome) ->
                    let status, error = sampleStatus outcome
                    Projection.obj ["seed",Projection.str (string seed); "status",Projection.str status
                                    "error",Projection.optional Projection.str error])
            Projection.obj ["kind",Projection.str "seed"; "complete",Projection.flag report.Complete
                            "samples",samples; "unrunSeeds",Projection.array (string >> Projection.str) report.UnrunSeeds
                            "successLowerBound",Projection.rational report.SuccessLowerBound
                            "successUpperBound",Projection.rational report.SuccessUpperBound]
        | InverseEvidence.ExactResult report ->
            let summary = report.Summary.Value
            Projection.obj ["kind",Projection.str "exact"; "complete",Projection.flag summary.IsComplete
                            "success",Projection.rational summary.Success; "failure",Projection.rational summary.Failure
                            "indeterminate",Projection.rational summary.Indeterminate; "total",Projection.rational summary.Total
                            "unexplored",Projection.rational summary.Unexplored; "error",Projection.rational summary.Error
                            "policyRejected",Projection.rational summary.PolicyRejected; "constraintExcluded",Projection.rational summary.ConstraintExcluded
                            "successLowerBound",Projection.rational summary.SuccessLowerBound
                            "successUpperBound",Projection.rational summary.SuccessUpperBound
                            "attempts",Projection.str (string report.Attempts); "choiceNodes",Projection.str (string report.ChoiceNodes)
                            "splits",Projection.str (string report.Splits); "attemptLimitReached",Projection.flag report.AttemptLimitReached
                            "nodeLimitReached",Projection.flag report.NodeLimitReached; "splitLimitReached",Projection.flag report.SplitLimitReached
                            "errors",Projection.array Projection.str report.ErrorMessages]
        | InverseEvidence.Error message ->
            Projection.obj ["kind",Projection.str "error"; "complete",Projection.flag false; "message",Projection.str message]
        | _ -> invalidOp "Expected detailed inverse search evidence."

    let verdictLabel verdict evidence =
        if InverseSearch.isConstraintExcluded { Values = []; Verdict = verdict; Evidence = evidence } then "constraint_excluded"
        else
            match verdict with
            | Verdict.Yes -> "success"
            | Verdict.No -> "failure"
            | Verdict.Unknown -> "undetermined"

    let private damageObjective (request: JsonObject) =
        match request["objective"] with
        | null -> None
        | node ->
            let row = objectValue node
            if text "kind" row <> "damage" then None
            else
                let direction =
                    match text "direction" row with
                    | "maximize" -> OptimizationDirection.Maximize
                    | "minimize" -> OptimizationDirection.Minimize
                    | _ -> invalid "Expected damage objective direction maximize or minimize."
                match metric row["metric"] |> fst with
                | MetricExpr.Damage _ as damage -> Some(direction, damage)
                | _ -> invalid "A damage objective requires a damage metric."

    let damageScore = function
        | InverseEvidence.SeedResults seed -> seed.MeanNonnegativeMetric
        | InverseEvidence.ExactResult report ->
            let summary = report.Summary.Value
            if summary.Distribution |> List.exists (fun (value, _) -> value < 0m) then None
            else summary.ExpectedValue
        | _ -> None

    let improves direction (left: Rational) (right: Rational) =
        let order = compare (left.Numerator * right.Denominator) (right.Numerator * left.Denominator)
        if direction = OptimizationDirection.Minimize then order < 0 else order > 0

    type Evaluation =
        | SeedEvaluation of SeedRequest * measureDamage: bool
        | ExactEvaluation of ExactRequest

    let readEvaluation scenario (request: JsonObject) combinations =
        let goals, constraints = readConditions request
        let horizon = objectValue request["horizon"]
        let cap = if request["budget"] = null then JsonObject() else objectValue request["budget"]
        let budget key low high fallback = optional key (integer low high) cap |> Option.defaultValue fallback
        let depth = integer 0 250 "maxDepth" horizon
        let nodes = budget "maxNodes" 1 5000 500
        let limits = { MaxDepth = depth; MaxNodes = Some nodes }
        let threshold = rational request["minSuccess"]
        if threshold.Numerator <= 0I || threshold.Numerator > threshold.Denominator then
            invalid "minSuccess must be greater than zero and at most one."
        let policies, select = inversePolicy scenario request["policy"]
        let eligible = assessAll constraints
        let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
        let objective = damageObjective request
        let metric point =
            match objective with
            | None -> 0m
            | Some(_, damage) ->
                // HP loss is nonnegative. Keep unavailable observations separate
                // from zero damage and from the eligibility/goal probability.
                AnalysisAst.tryValue damage point |> Option.map (fun amount -> decimal amount.Numerator) |> Option.defaultValue -1m
        let mode = text "mode" request
        let evaluation =
            match mode with
            | "seed" ->
                if cap["maxAttempts"] <> null || cap["maxSplits"] <> null then invalid "Exact budgets require exact mode."
                let seeds =
                    rows "seeds" 1 64 request |> List.map (fun node ->
                        match node with
                        | :? JsonValue as value ->
                            match value.TryGetValue<string>() with
                            | true, raw ->
                                match UInt64.TryParse(raw, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
                                | true, seed -> seed
                                | _ -> invalid "Invalid unsigned Seed string."
                            | _ -> invalid "Expected Seed string."
                        | _ -> invalid "Expected Seed string.")
                if List.distinct seeds <> seeds then invalid "Seeds must be distinct."
                let maxSeeds = min seeds.Length (budget "maxSeeds" 1 64 64)
                if int64 combinations * int64 maxSeeds * int64 nodes > 2000000L then
                    invalid "Inverse Seed execution budget exceeds 2,000,000 candidate-Seed nodes."
                let experiment =
                    { Seeds = SeedSet.Explicit seeds; MaxSeeds = Some maxSeeds; Mode = SeedMode.Single select
                      Policies = policies; Window = None; Limits = limits; Goal = goal; Constraints = []
                      Objective = { Direction = OptimizationDirection.Minimize; Metric = metric }; Quantiles = [] }
                SeedEvaluation(experiment, objective.IsSome)
            | "exact" ->
                if request["seeds"] <> null || cap["maxSeeds"] <> null then invalid "Seed inputs require Seed mode."
                let attempts = budget "maxAttempts" 1 5000 500
                if int64 combinations * int64 attempts * int64 nodes > 20000000L then
                    invalid "Inverse Exact execution budget exceeds 20,000,000 candidate-attempt nodes."
                let exact =
                    { Settings = { SearchSettings.Default with Policies = policies }; Mode = ExactMode.Single select; Limits = limits
                      Budget = { MaxAttempts = Some attempts; MaxSplits = Some(budget "maxSplits" 0 1000 128) }
                      Goal = goal; Constraints = []; Metric = metric; RetainLeaves = false }
                ExactEvaluation exact
            | _ -> invalid "Inverse search mode must be seed or exact."
        threshold, goals, eligible, evaluation, (objective |> Option.map fst)

    let evaluate scenario threshold (goals: DiagnosticCondition list) eligible evaluation =
        let observed = Collections.Generic.Dictionary<string, Set<Verdict>>()
        let assess history =
            let outcomes = goals |> List.map (fun goal ->
                let result = goal.Assess history
                let previous = match observed.TryGetValue goal.Name with true, data -> data | _ -> Set.empty
                observed[goal.Name] <- Set.add result previous
                result)
            let verdict =
                if List.contains Verdict.No outcomes then Verdict.No
                elif List.contains Verdict.Unknown outcomes then Verdict.Unknown
                else Verdict.Yes
            verdict, None
        let result =
            match evaluation with
            | SeedEvaluation(seed, false) -> InverseSearch.evaluateSeeds threshold eligible assess seed scenario
            | SeedEvaluation(seed, true) -> InverseSearch.evaluateSeedsWithMetric threshold eligible assess seed scenario
            | ExactEvaluation exact -> InverseSearch.evaluateExact threshold eligible assess exact scenario
        result |> Result.map (fun (verdict, evidence) ->
            let labels =
                goals |> List.map (fun goal ->
                    let seen = match observed.TryGetValue goal.Name with true, data -> Set.toList data | _ -> []
                    Projection.obj ["name",Projection.str goal.Name; "observed",Projection.array Projection.verdict seen])
            verdict, evidence, Projection.array id labels)

    let invert engineVersion (scenario: Scenario) (request: JsonObject) =
        let summary = summarizeEvidence request
        let variables = rows "variables" 1 6 request |> List.map variable
        let gridCount =
            variables |> List.fold (fun count variable ->
                match variable.Values with
                | InputValues.Discrete values -> count * bigint (List.distinct values).Length
                | _ -> invalidOp "Expected bounded candidates.") 1I
        if gridCount > 256I then invalid "The full inverse grid supports at most 256 combinations."
        let cap = if request["budget"] = null then JsonObject() else objectValue request["budget"]
        let combinations = min (int gridCount) (optional "maxCombinations" (integer 1 256) cap |> Option.defaultValue 32)
        let threshold, goals, eligible, evaluation, direction = readEvaluation scenario request combinations
        let assess history = assessAll goals history, None
        let report =
            match evaluation with
            | SeedEvaluation(experiment, measure) ->
                let sweep =
                    { Variables = variables; MaxCombinations = Some combinations; Experiment = experiment
                      Threshold = 0.0; Direction = OptimizationDirection.Minimize; Score = (fun _ -> None) }
                let run = if measure then InverseSearch.seedsWithMetric else InverseSearch.seedsWithEligibility
                run threshold eligible assess sweep scenario
            | ExactEvaluation exact ->
                InverseSearch.exactWithEligibility threshold eligible assess variables (Some combinations) exact scenario
            |> function Ok report -> report | Error message -> invalid message
        let candidate (row: InverseCandidate) =
            Projection.obj [
                "values",inverseValues row.Values; "verdict",Projection.str (verdictLabel row.Verdict row.Evidence)
                "evidence",inverseEvidence summary row.Evidence
                if direction.IsSome then "objective",Projection.optional Projection.rational (damageScore row.Evidence) ]
        let axisIndex variable = variables |> List.findIndex ((=) variable)
        let boundary row =
            Projection.obj ["axis",Projection.intNode (axisIndex row.Variable)
                            "passing",inverseValues row.Passing; "failing",inverseValues row.Failing]
        let candidates = report.Candidates |> List.map candidate
        let complete = report.UntestedCount = 0I && report.Candidates |> List.forall (fun row ->
            match row.Evidence with
            | InverseEvidence.SeedResults sample -> sample.Complete
            | InverseEvidence.ExactResult exact -> exact.Summary.Value.IsComplete
            | _ -> false)
        let best =
            direction |> Option.bind (fun direction ->
                report.Candidates |> List.indexed |> List.fold (fun best (index, row) ->
                    match row.Verdict, damageScore row.Evidence, best with
                    | Verdict.Yes, Some value, None -> Some(index, value)
                    | Verdict.Yes, Some value, Some(_, prior) when improves direction value prior -> Some(index, value)
                    | _ -> best) None)
        Projection.obj ["kind",Projection.str "inverse_search"; "engine",Projection.str engineVersion; "input",request.DeepClone()
                        "axes",Projection.array (snd >> inverseValues) report.Grid; "candidates",Projection.array id candidates
                        "minimumObserved",Projection.optional (fun (row: InverseCandidate) -> inverseValues row.Values) report.MinimumObserved
                        "isProvenMinimumOnGrid",Projection.flag report.IsProvenMinimumOnGrid
                        "boundaries",Projection.array boundary report.Boundaries
                        "untested",Projection.array inverseValues report.Untested
                        "untestedCount",Projection.str (string report.UntestedCount); "complete",Projection.flag complete
                        if direction.IsSome then
                            "bestIndex",Projection.optional (fst >> Projection.intNode) best
                            "isProvenOptimal",Projection.flag (report.UntestedCount = 0I && best.IsSome &&
                                (report.Candidates |> List.forall (fun row ->
                                    row.Verdict = Verdict.No || (row.Verdict = Verdict.Yes && (damageScore row.Evidence).IsSome)))) ]
