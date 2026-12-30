namespace BattleLab.Runtime

open System
open System.Collections.Generic
open System.Diagnostics
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

type private Metadata =
    { Definitions: Map<string,string>
      Seed: uint64
      Limit: int
      StageTurnLimit: StageTurnLimit option
      DamageEvidenceReversed: BattleEvent list
      Presentation: Map<string, (string * int option * string option) list> option }

type private Stored =
    | SimulationValue of Metadata * Simulation
    | DecisionValue of Metadata * SimulationDecision

exception private RequestError of code: string * message: string * location: JsonNode

module private DslLimits =
    let maxDocuments =
        use stream = typeof<Metadata>.Assembly.GetManifestResourceStream("BattleLab.Runtime.dsl-limits.json")
        use limits = JsonDocument.Parse(stream)
        limits.RootElement.GetProperty("maxDocuments").GetInt32()

/// One store per host instance. Calls are synchronous and serialized by the host.
type RuntimeSession() =
    let values = Dictionary<string,Stored>()
    let epoch = Guid.NewGuid().ToString("N")
    let mutable nextId = 0L
    let storeLimit = 256
    let maxTurns = 250
    let maxUnits = 32
    let maxSourceChars = 250000
    let engineVersion =
        [ typeof<BattleState>.Module; typeof<Scenario>.Module; typeof<BattleLab.Dsl.Catalog>.Module; typeof<RuntimeSession>.Module ]
        |> List.map (fun moduleInfo -> moduleInfo.ModuleVersionId.ToString("N"))
        |> String.concat "."

    let fail code message = raise(RequestError(code,message,null))

    let save value =
        if values.Count >= storeLimit then fail "store_limit" "Release an existing handle before creating another."
        nextId <- nextId + 1L
        let id = $"{epoch}-{nextId}"
        values.Add(id,value)
        id

    let get id =
        match values.TryGetValue id with
        | true,value -> value
        | _ -> fail "unknown_handle" "The handle was released or belongs to another runtime."

    let asObject (value: JsonNode) =
        match value with
        | :? JsonObject as item -> item
        | _ -> fail "invalid_request" "Expected an object."

    let text (key: string) (value: JsonObject) =
        match value[key] with
        | :? JsonValue as item ->
            let mutable result = ""
            if item.TryGetValue<string>(&result) && not (isNull result) then result
            else fail "invalid_request" $"Expected string field {key}."
        | _ -> fail "invalid_request" $"Expected string field {key}."

    let items (key: string) (value: JsonObject) : JsonNode list =
        match value[key] with
        | :? JsonArray as entries -> Seq.toList entries
        | _ -> fail "invalid_request" $"Expected array field {key}."

    let error code message location =
        Projection.obj ["code",Projection.str code; "message",Projection.str message; "location",location]

    let engineCode = function
        | UnknownSkill _ -> "unknown_skill"
        | UnavailableBurst _ -> "unavailable_burst"
        | UnavailableSkill _ -> "unavailable_skill"
        | InvalidActionTargets _ | InvalidChoice _ -> "invalid_action"
        | InputTargetEvaluationFailed _ -> "input_target_evaluation_failed"
        | SkillAvailabilityEvaluationFailed _ -> "skill_availability_evaluation_failed"
        | UnsupportedProvocation _ -> "unsupported_provocation"
        | EffectFailed(_, UnquantifiedDamageInScope) -> "unquantified_damage"
        | PendingActionLimitExceeded _ -> "pending_action_limit"
        | _ -> "engine_error"

    let engine = function
        | Ok value -> value
        | Error err -> fail (engineCode err) (sprintf "%A" err)

    let metadata presentation (scenario: Scenario) =
        { Definitions = scenario.Units |> List.map (fun u -> u.Input.Participant.Combatant.Id,u.DefinitionId) |> Map.ofList
          Seed = scenario.Seed; Limit = scenario.MaxTurns; StageTurnLimit = scenario.StageTurnLimit
          DamageEvidenceReversed = []; Presentation = presentation }

    let validateDepth (source: string) =
        let mutable depth = 0
        let mutable comment = false
        for c in source do
            if c = '\n' || c = '\r' then comment <- false
            elif c = ';' then comment <- true
            elif not comment && c = '(' then
                depth <- depth + 1
                if depth > 128 then fail "document_limit" "DSL nesting exceeds 128 levels."
            elif not comment && c = ')' then depth <- max (depth - 1) 0

    let documents (request: JsonObject) =
        let documents = items "documents" request
        if documents.IsEmpty || documents.Length > DslLimits.maxDocuments then
            fail "document_limit" $"Supply 1–{DslLimits.maxDocuments} documents."
        let sources =
            documents |> List.map (fun item ->
                let node = asObject item
                text "file" node, text "source" node)
        if sources |> List.sumBy (snd >> String.length) > maxSourceChars then
            fail "document_limit" "Combined document text exceeds 250,000 characters."
        for _,source in sources do validateDepth source
        sources

    let compile result =
        match result with
        | Error d ->
            let location =
                Projection.obj ["file",Projection.str d.File; "line",Projection.str(string d.Line)
                                "column",Projection.str(string d.Column)]
            raise(RequestError(d.Code,d.Message,location))
        | Ok output -> output

    let checkScenario (scenario: Scenario) =
        match scenario with
        | scenario when scenario.MaxTurns > maxTurns || scenario.Units.Length > maxUnits ->
            fail "scenario_limit" "Runtime supports at most 250 turns and 32 units."
        | scenario -> scenario

    let load request = documents request |> Dsl.loadMany |> compile |> checkScenario

    let diagnose (request: JsonObject) =
        let count (key: string) minimum maximum (node: JsonObject) =
            match node[key] with
            | :? JsonValue as item ->
                match item.TryGetValue<int>() with
                | true, value when value >= minimum && value <= maximum -> value
                | _ -> fail "invalid_request" $"Invalid {key}."
            | _ -> fail "invalid_request" $"Expected integer field {key}."
        let scenario = load request
        let depth = count "depth" 0 5 request
        let goals = items "goals" request
        if goals.IsEmpty || goals.Length > 16 then fail "analysis_limit" "Supply one to sixteen diagnostic goals."
        let read row =
            let row = asObject row
            let name = text "name" row
            let pattern, related =
                match text "event" row with
                | "skill_used" ->
                    let actor = text "actorId" row
                    let skill = if row["skillId"] = null then None else Some(text "skillId" row)
                    EventPattern.SkillUsed(actor, skill, None), EventPattern.SkillUsed(actor, None, None)
                | "status_applied" ->
                    let event = EventPattern.StatusApplied(text "actorId" row, text "statusId" row)
                    event, event
                | "status_removed" ->
                    let event = EventPattern.StatusRemoved(text "actorId" row, text "statusId" row)
                    event, event
                | "unquantified_contact" -> EventPattern.UnquantifiedContact, EventPattern.UnquantifiedContact
                | _ -> fail "invalid_request" "Unknown diagnostic goal event."
            let minimum = if row["minimum"] = null then 1 else count "minimum" 1 Int32.MaxValue row
            let quantified =
                match row["requireQuantifiedDamage"] with
                | null -> false
                | :? JsonValue as value ->
                    match value.TryGetValue<bool>() with
                    | true, required -> required
                    | _ -> fail "invalid_request" "Expected Boolean requireQuantifiedDamage."
                | _ -> fail "invalid_request" "Expected Boolean requireQuantifiedDamage."
            let effect = ConditionExpr.Compare(MetricExpr.Count(pattern, EventRange.ThroughCheckpoint), CountComparison.AtLeast minimum)
            AnalysisDiagnostics.fromExpression name quantified (AnalysisAst.matchesEvent related)
                EvaluationScope.Final (fun _ -> true) effect
        let conditions = List.map read goals
        if (conditions |> List.distinctBy _.Name |> List.length) <> conditions.Length then
            fail "invalid_request" "Diagnostic goal names must be distinct."
        let plan = RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive
        let settings = { SearchSettings.Default with Policies = [plan] }
        let limits = { MaxDepth = depth; MaxNodes = Some 5000 }
        let result stats examples =
            Projection.obj ["kind",Projection.str "analysis_diagnostics"; "engine",Projection.str engineVersion
                            "input",request.DeepClone(); "statistics",stats
                            "counterexamples",Projection.array Projection.analysisCounterexample examples]
        let unwrap = function Ok value -> value | Error message -> fail "analysis_error" message
        match text "mode" request with
        | "seed" ->
            let report = AnalysisDiagnostics.search settings limits conditions scenario |> unwrap
            let stats = report.Statistics
            result (Projection.obj ["complete",Projection.flag stats.IsComplete; "visited",Projection.str(string stats.VisitedNodes)
                                    "completedPaths",Projection.intNode stats.CompletedPaths
                                    "incompletePaths",Projection.intNode stats.IncompletePaths
                                    "policyRejectedPaths",Projection.intNode stats.PolicyRejectedPaths
                                    "pathsWithUnquantifiedDamage",Projection.intNode stats.PathsWithUnquantifiedDamage])
                report.Counterexamples
        | "exact" ->
            let configured : Constraint =
                { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
            let exact =
                { Settings = settings; Mode = ExactMode.Single (fun view -> Seq.tryHead view.Choices)
                  Limits = limits; Budget = { MaxAttempts = Some 5000; MaxSplits = Some 128 }
                  Goal = configured; Constraints = []; Metric = (fun _ -> 0m)
                  RetainLeaves = true }
            let report = ExactAnalysis.runAssessing (fun history -> AnalysisDiagnostics.assess conditions history, None) exact scenario |> unwrap
            let summary = report.Summary.Value
            let examples =
                report.Leaves |> Seq.choose (AnalysisDiagnostics.fromExactLeaf scenario conditions)
                |> Seq.distinctBy _.Reason |> Seq.toList
            result (Projection.obj ["complete",Projection.flag summary.IsComplete
                                    "determinate",Projection.flag summary.IsDeterminate
                                    "success",Projection.rational summary.Success; "failure",Projection.rational summary.Failure
                                    "unexplored",Projection.rational summary.Unexplored; "error",Projection.rational summary.Error
                                    "policyRejected",Projection.rational summary.PolicyRejected
                                    "constraintExcluded",Projection.rational summary.ConstraintExcluded
                                    "indeterminate",Projection.rational summary.Indeterminate; "total",Projection.rational summary.Total
                                    "successLowerBound",Projection.rational summary.SuccessLowerBound
                                    "successUpperBound",Projection.rational summary.SuccessUpperBound])
                examples
        | _ -> fail "invalid_request" "Diagnostic mode must be seed or exact."

    let analyze (request: JsonObject) =
        let participants = items "participants" request
        if participants.Length < 1 || participants.Length > 8 then
            fail "analysis_limit" "Turn analysis requires 1–8 participants."
        let count =
            match request["actionCount"] with
            | :? JsonValue as v ->
                let mutable count = 0
                if v.TryGetValue<int>(&count) && count >= 0 && count <= 250 then count
                else fail "analysis_limit" "Analysis supports 0–250 actions."
            | _ -> fail "invalid_request" "Expected integer field actionCount."
        let read key row =
            let value = text key row
            let culture = System.Globalization.CultureInfo.InvariantCulture
            let styles = System.Globalization.NumberStyles.AllowLeadingSign ||| System.Globalization.NumberStyles.AllowDecimalPoint
            let mutable result = 0m
            if not (System.Text.RegularExpressions.Regex.IsMatch(value, @"^[+-]?[0-9]+(\.[0-9]{1,28})?$"))
               || value.Replace(".","").TrimStart('+','-','0').Length > 28
               || not (Decimal.TryParse(value, styles, culture, &result)) then
                fail "invalid_number" $"Expected exact decimal for {key}."
            result
        let rows =
            participants |> List.map (fun item ->
                let row = asObject item
                let id = text "id" row
                let actor = { Id = id; Name = id; Speed = read "speed" row; InitialGauge = read "gauge" row }
                actor, text "team" row)
        let actors = rows |> List.map fst
        let turns =
            match TurnSimulator.simulate count actors with
            | Ok turns -> turns
            | Error error -> fail "invalid_analysis" (sprintf "%A" error)
        let r = Projection.rational
        let gauges = Projection.array (fun (gauge: GaugeSnapshot) ->
            Projection.obj ["id",Projection.str gauge.CombatantId; "gauge",r gauge.Gauge])
        let finalGauge =
            match List.tryLast turns with
            | Some turn -> turn.After |> List.map (fun row -> row.CombatantId,row.Gauge) |> Map.ofList
            | None -> actors |> List.map (fun actor -> actor.Id,Rational.ofDecimal actor.InitialGauge) |> Map.ofList
        let totals = turns |> List.countBy _.ActorId |> Map.ofList
        let summary (actor: Combatant, team) =
            let gauge = finalGauge[actor.Id]
            let delay = TurnSimulator.nextReadyIn actor.Speed gauge |> Option.get
            Projection.obj ["id",Projection.str actor.Id; "team",Projection.str team
                            "actions",Projection.intNode (Map.tryFind actor.Id totals |> Option.defaultValue 0)
                            "nextIn",r delay; "gauge",r gauge]
        let turn (turn: Turn) =
            Projection.obj ["number",Projection.str(string turn.Number); "actorId",Projection.str turn.ActorId
                            "time",r turn.Time; "elapsed",r turn.Elapsed; "before",gauges turn.Before; "after",gauges turn.After]
        Projection.obj ["kind",Projection.str "turn_analysis"; "turns",Projection.array turn turns
                        "participants",Projection.array summary rows]

    let battle meta state = Projection.state meta.Definitions meta.Seed meta.Limit state

    let stageBattle meta state outcome =
        let projected = battle meta state
        meta.StageTurnLimit |> Option.iter (fun limit ->
            projected["stage"] <-
                Projection.obj ["limit",Projection.stageTurnLimit limit
                                "countedTurns",Projection.str (string (StageTurnLimit.count limit state))
                                match StageTurnLimit.result limit outcome with
                                | Some result -> "result",Projection.stageResult result
                                | None -> ()])
        projected

    let describe meta (decision: SimulationDecision) =
        let ordering =
            meta.Presentation |> Option.map (fun units ->
                units |> Map.tryFind meta.Definitions[decision.Action.Turn.ActorId] |> Option.defaultValue [])
        Projection.decision ordering decision

    let observed (request: JsonObject) =
        match request["observe"] with
        | :? JsonValue as value -> value.TryGetValue<bool>() = (true, true)
        | _ -> false

    let scenarioErrorCode = function
        | ScenarioRunError.Preparation _ -> "prepare_error"
        | ScenarioRunError.MissingAction _ -> "missing_action"
        | ScenarioRunError.ActionOrderMismatch _ -> "action_order_mismatch"
        | ScenarioRunError.UnconsumedAction _ -> "unconsumed_action"
        | ScenarioRunError.Engine error -> engineCode error

    let batchResult meta (result: ScenarioResult) =
        Projection.obj ["kind",Projection.str (if result.Outcome = Ongoing then "turn_limit" else "simulation_ended")
                        "state",stageBattle meta result.State result.Outcome; "outcome",Projection.outcome result.Outcome
                        "damageCoverage",result.Events |> DamageCoverage.ofEvents |> Projection.damageCoverage
                        "events",Projection.array Projection.event result.Events]

    let readAction request =
        let targets =
            items "targets" request |> List.map (fun node ->
                match node with
                | :? JsonValue as v ->
                    let mutable id = ""
                    if v.TryGetValue<string>(&id) && not (isNull id) then id
                    else fail "invalid_request" "Targets must be strings."
                | _ -> fail "invalid_request" "Targets must be strings.")
        let burst =
            let mutable node: JsonNode = null
            match request.TryGetPropertyValue("burstLevel", &node), node with
            | false, _ -> 0
            | true, (:? JsonValue as value) ->
                match value.TryGetValue<int>() with
                | true, level when level >= 0 && level <= 3 -> level
                | _ -> fail "invalid_request" "Burst level must be an integer from 0 to 3."
            | _ -> fail "invalid_request" "Burst level must be an integer from 0 to 3."
        { SkillId = text "skillId" request; BurstLevel = burst; Targets = targets }

    let capture enabled offset =
        let points = ResizeArray<int * string * BattleState>()
        let mutable index = offset
        let observe event state =
            index <- index + 1
            match event with
            | ActionFinished _ -> points.Add(index, "action", state)
            | Died _ -> points.Add(index, "settled", state)
            | _ -> ()
        (if enabled then Some observe else None), points

    let attach meta enabled points (frame: JsonNode) =
        if enabled then
            frame["observations"] <- Projection.array (fun (index, kind, state) ->
                Projection.obj ["afterEvent",Projection.intNode index; "kind",Projection.str kind; "state",battle meta state]) points
        frame

    let withDamageEvidence (meta: Metadata) events =
        let evidence =
            events |> List.fold (fun prior event ->
                match event with
                | SkillUsed _ | Died _ | Revived _ when not (List.isEmpty prior) -> event :: prior
                | _ when DamageCoverage.isUnquantified event -> event :: prior
                | _ -> prior) meta.DamageEvidenceReversed
        { meta with DamageEvidenceReversed = evidence }

    let simulationFrame kind (meta: Metadata) (simulation: Simulation) events =
        let id = save (SimulationValue(withDamageEvidence meta events,simulation))
        Projection.obj ["kind",Projection.str kind; "simulationId",Projection.str id
                        "state",stageBattle meta simulation.State simulation.Result; "outcome",Projection.outcome simulation.Result
                        "events",Projection.array Projection.event events]

    let decisionFrame (meta: Metadata) (decision: SimulationDecision) events =
        let id = save (DecisionValue(withDamageEvidence meta events,decision))
        Projection.obj ["kind",Projection.str "input_required"; "decisionId",Projection.str id
                        "state",stageBattle meta decision.Action.State Ongoing; "decision",describe meta decision
                        "events",Projection.array Projection.event events
                        "decisionEvents",Projection.array Projection.event decision.Action.Events]

    let frame meta automatic = function
        | InputRequired decision -> decisionFrame meta decision automatic
        | TurnAdvanced(simulation,events) -> simulationFrame "turn_advanced" meta simulation events
        | SimulationEnded(simulation,_) -> simulationFrame "simulation_ended" meta simulation automatic
        | TurnLimitReached simulation -> simulationFrame "turn_limit" meta simulation automatic

    member _.EngineVersion = engineVersion

    member _.Handle(json: string) =
        let total = Stopwatch.StartNew()
        let timings = JsonObject()
        let measure (key: string) execute =
            let timer = Stopwatch.StartNew()
            let value = execute ()
            timings[key] <- Projection.floatNode timer.Elapsed.TotalMilliseconds
            value
        let response key value success =
            Projection.obj ["version",Projection.intNode 1; "ok",Projection.flag success; key,value
                            "timings",timings :> JsonNode; "runtimeMs",Projection.floatNode total.Elapsed.TotalMilliseconds]
        let result =
            try
                if isNull json || json.Length > OuterplaneImport.maxRequestChars then fail "request_limit" "Request exceeds the JSON limit."
                let request = JsonNode.Parse(json) |> asObject
                let operation = text "op" request
                if not (List.contains operation ["import_outerplane"; "optimize_gear"; "optimize_joint"; "optimize_multi_party"; "evaluate_opponent_team_specs"]) && json.Length > 2000000 then
                    fail "request_limit" "Request exceeds the JSON limit."
                let data =
                    match operation with
#if C05
                    | "research_c05" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        measure "analysisMs" (fun () ->
                            try C05Protocol.run scenario request
                            with :? InvalidOperationException as error -> fail "c05_verification" error.Message)
#endif
                    | "ping" -> Projection.obj ["kind",Projection.str "ready"; "engine",Projection.str engineVersion]
                    | "import_outerplane" ->
                        measure "importMs" (fun () ->
                            try OuterplaneImport.run request
                            with
                            | :? ArgumentException as error -> fail "import_error" error.Message
                            | :? OverflowException -> fail "import_error" "Import values exceed the supported numeric range.")
                    | "catalog" -> measure "catalogMs" (fun () -> documents request |> Dsl.loadCatalog |> compile |> Projection.catalog)
                    | "analyze_turn_order" -> measure "analysisMs" (fun () -> analyze request)
                    | "initial_gauge_analysis" ->
                        let scenario = measure "parseMs" (fun () ->
                            let scenario = documents request |> Dsl.loadMany |> compile
                            if scenario.Units.Length > InitialGaugeAnalysis.MaxParticipants then
                                fail "scenario_limit" $"Initial gauge analysis supports at most {InitialGaugeAnalysis.MaxParticipants} units."
                            checkScenario scenario)
                        measure "analysisMs" (fun () ->
                            try InitialGaugeProtocol.run scenario request
                            with AnalysisProtocolError message -> fail "invalid_analysis" message)
                    | "optimize_multi_party" ->
                        measure "analysisMs" (fun () ->
                            let evaluate (battle: JsonObject) =
                                let scenario, assemble = documents battle |> Dsl.prepareParty |> compile
                                JointProtocol.runWithResources engineVersion validateDepth (checkScenario scenario) assemble battle
                            try MultiPartyProtocol.run engineVersion evaluate request
                            with
                            | AnalysisProtocolError message -> fail "invalid_analysis" message
                            | :? ArgumentException as error -> fail "import_error" error.Message
                            | :? OverflowException as error -> fail "import_error" error.Message)
                    | "optimize_joint" ->
                        let scenario, assemble = measure "parseMs" (fun () -> documents request |> Dsl.prepareParty |> compile)
                        let scenario = checkScenario scenario
                        measure "analysisMs" (fun () ->
                            try JointProtocol.run engineVersion validateDepth scenario assemble request
                            with
                            | AnalysisProtocolError message -> fail "invalid_analysis" message
                            | :? ArgumentException as error -> fail "import_error" error.Message
                            | :? OverflowException as error -> fail "import_error" error.Message)
                    | "evaluate_opponents" | "evaluate_opponent_team_specs" ->
                        let scenario, assemble = measure "parseMs" (fun () -> documents request |> Dsl.prepareParty |> compile)
                        let scenario = checkScenario scenario
                        measure "analysisMs" (fun () ->
                            try
                                if operation = "evaluate_opponents" then HypothesisProtocol.run engineVersion validateDepth scenario assemble request
                                else OpponentSpecProtocol.run engineVersion validateDepth scenario assemble request
                            with
                            | AnalysisProtocolError message -> fail "invalid_analysis" message
                            | :? ArgumentException as error -> fail "import_error" error.Message
                            | :? OverflowException as error -> fail "import_error" error.Message)
                    | "optimize_party" ->
                        let scenario, assemble = measure "parseMs" (fun () -> documents request |> Dsl.prepareParty |> compile)
                        let scenario = checkScenario scenario
                        measure "analysisMs" (fun () ->
                            try PartyProtocol.run engineVersion validateDepth scenario assemble request
                            with AnalysisProtocolError message -> fail "invalid_analysis" message)
                    | "optimize_gear" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        measure "analysisMs" (fun () ->
                            try GearProtocol.run engineVersion scenario request
                            with
                            | AnalysisProtocolError message -> fail "invalid_analysis" message
                            | :? ArgumentException as error -> fail "import_error" error.Message
                            | :? OverflowException -> fail "import_error" "Inventory values exceed the supported numeric range.")
                    | "find_battle_boundaries" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        measure "analysisMs" (fun () ->
                            try BoundaryProtocol.run engineVersion scenario request
                            with AnalysisProtocolError message -> fail "invalid_analysis" message)
                    | "analyze_conditions" | "inverse_search" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        measure "analysisMs" (fun () ->
                            try
                                if operation = "inverse_search" then AnalysisProtocol.invert engineVersion scenario request
                                else AnalysisProtocol.run engineVersion scenario request
                            with
                            | AnalysisProtocolError message -> fail "invalid_analysis" message
                            | AnalysisExecutionError message -> fail "analysis_error" message)
                    | "search_policy" | "search_policy_from_decision" ->
                        let start, prior, definitions =
                            if operation = "search_policy_from_decision" then
                                match get (text "decisionId" request) with
                                | DecisionValue(meta, decision) ->
                                    let prior = { SearchSettings.Default.PriorHistory with Events = List.rev meta.DamageEvidenceReversed }
                                    ExactStart.Decision decision, prior, meta.Definitions
                                | _ -> fail "invalid_handle" "A decision handle is required."
                            else
                                let scenario = measure "parseMs" (fun () -> load request)
                                let definitions = (metadata None scenario).Definitions
                                match request["prefix"] with
                                | null -> ExactStart.Scenario scenario, SearchSettings.Default.PriorHistory, definitions
                                | _ ->
                                    let length =
                                        try AnalysisProtocol.integer 0 scenario.Actions.Length "prefix" request
                                        with AnalysisProtocolError message -> fail "invalid_analysis" message
                                    match RecordedPlan.restoreDecision length scenario with
                                    | Ok(decision, prior) -> ExactStart.Decision decision, prior, definitions
                                    | Error message -> fail "recorded_plan_mismatch" message
                        measure "analysisMs" (fun () ->
                            try AnalysisProtocol.searchPolicy engineVersion definitions start prior request
                            with
                            | AnalysisProtocolError message -> fail "invalid_analysis" message
                            | AnalysisExecutionError message -> fail "analysis_error" message)
                    | "diagnose_analysis" -> measure "analysisMs" (fun () -> diagnose request)
                    | "analyze_prefix" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        let count (key: string) maximum =
                            match request[key] with
                            | :? JsonValue as value ->
                                match value.TryGetValue<int>() with
                                | true, number when number >= 0 && number <= maximum -> number
                                | _ -> fail "invalid_request" $"Invalid {key}."
                            | _ -> fail "invalid_request" $"Expected integer {key}."
                        let prefix = count "prefix" scenario.Actions.Length
                        let depth = count "depth" 5
                        let decision, prior =
                            RecordedPlan.restoreDecision prefix scenario
                            |> function Ok restored -> restored | Error message -> fail "recorded_plan_mismatch" message
                        let result =
                            Search.runWith { SearchSettings.Default with PriorHistory = prior }
                                { MaxDepth = depth; MaxNodes = Some 5000 } (SearchStart.Decision decision)
                            |> function Ok report -> report | Error error -> fail "search_error" (sprintf "%A" error)
                        Projection.obj ["kind",Projection.str "prefix_analysis"; "actor",Projection.str decision.Action.Turn.ActorId
                                        "visited",Projection.str(string result.VisitedNodes); "paths",Projection.intNode result.CompletedPaths
                                        "pathsWithUnquantifiedDamage",Projection.intNode result.PathsWithUnquantifiedDamage
                                        "complete",Projection.flag result.IsComplete]
                    | "validate" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        Projection.obj ["kind",Projection.str "validated"; "seed",Projection.str(string scenario.Seed)
                                        "turnLimit",Projection.intNode scenario.MaxTurns; "unitCount",Projection.intNode scenario.Units.Length]
#if C09
                    | "research_c09" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        let prepared =
                            match text "variant" request with
                            | "baseline" -> scenario
                            | "flatten" ->
                                measure "prepareMs" (fun () ->
                                    let openPasses =
                                        let openSet = Set.ofList [BattleLab.Research.C09Preparation.Fold
                                                                  BattleLab.Research.C09Preparation.Specialize
                                                                  BattleLab.Research.C09Preparation.Flatten]
                                        openSet
                                    let transformed, _, _ = BattleLab.Research.C09Preparation.prepare openPasses scenario
                                    transformed)
                            | _ -> fail "invalid_request" "Unknown C09 variant."
                        if request["mode"] = null then
                            let result = measure "executeMs" (fun () ->
                                match Scenario.runDetailed prepared with
                                | Ok result -> result
                                | Error error -> fail (scenarioErrorCode error) (Scenario.describeRunError error))
                            measure "projectionMs" (fun () -> batchResult (metadata None prepared) result)
                        else
                            measure "analysisMs" (fun () ->
                                try AnalysisProtocol.run engineVersion prepared request
                                with AnalysisProtocolError message -> fail "invalid_analysis" message)
#endif
                    | "batch" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        let result =
                            measure "executeMs" (fun () ->
                                match Scenario.runDetailed scenario with
                                | Ok result -> result
                                | Error error -> fail (scenarioErrorCode error) (Scenario.describeRunError error))
                        measure "projectionMs" (fun () -> batchResult (metadata None scenario) result)
                    | "batch_plans" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        let plans = items "plans" request
                        if plans.IsEmpty || plans.Length > 32 then fail "invalid_request" "Expected 1 to 32 plans."
                        let plans =
                            plans |> List.map (fun node ->
                                let row = asObject node
                                items "actions" row |> List.map (fun node ->
                                    let action = asObject node
                                    text "actorId" action, readAction action)) |> List.toArray
                        if plans |> Array.exists (fun plan -> plan.Length > maxTurns) then
                            fail "invalid_request" "Plan exceeds the action limit."
                        let report = measure "executeMs" (fun () -> Scenario.runPlans scenario plans)
                        let meta = metadata None scenario
                        measure "projectionMs" (fun () ->
                            let rows =
                                report.Results |> Projection.array (function
                                    | Ok result -> Projection.obj ["ok",Projection.flag true; "data",batchResult meta result]
                                    | Error error -> Projection.obj ["ok",Projection.flag false
                                                                     "code",Projection.str (scenarioErrorCode error)
                                                                     "message",Projection.str (Scenario.describeRunError error)])
                            let count value = Projection.str (string value)
                            Projection.obj ["kind",Projection.str "plan_batch"; "results",rows
                                            "statistics",Projection.obj [
                                               "advances",Projection.intNode report.Advances
                                               "submissions",Projection.intNode report.Submissions
                                               "settledTurns",Projection.intNode report.SettledTurns
                                               "generatedEvents",count report.GeneratedEvents
                                               "reusedSubmissions",count report.ReusedSubmissions
                                               "reusedAdvances",count report.ReusedAdvances]])
                    | "prepare" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        let enabled = observed request
                        let presentation = if enabled then Some(documents request |> Dsl.skillPresentation |> compile) else None
                        let meta = metadata presentation scenario
                        let observe, points = capture enabled 0
                        let simulation =
                            measure "prepareMs" (fun () ->
                                match Scenario.prepareObserved observe scenario with
                                | Ok value -> value
                                | Error message -> fail "prepare_error" message)
                        measure "projectionMs" (fun () ->
                            let result = simulationFrame "prepared" meta simulation simulation.InitialEvents |> attach meta enabled points
                            if enabled then result["engine"] <- Projection.str engineVersion
                            result)
                    | "advance" ->
                        match get (text "simulationId" request) with
                        | SimulationValue(meta,simulation) ->
                            let enabled = observed request
                            let observe, points = capture enabled 0
                            let step,automatic = measure "executeMs" (fun () ->
                                if enabled then (Scenario.advanceObserved observe simulation |> engine), []
                                else Scenario.advanceUntilInput simulation |> engine)
                            measure "projectionMs" (fun () -> frame meta automatic step |> attach meta enabled points)
                        | _ -> fail "wrong_handle_type" "Expected a simulation handle."
                    | "submit" ->
                        match get (text "decisionId" request) with
                        | DecisionValue(meta,decision) ->
                            let choice = readAction request
                            let enabled = observed request
                            let observe, points = capture enabled (if enabled then decision.Action.Events.Length else 0)
                            let step = measure "executeMs" (fun () -> Scenario.submitObserved observe choice decision |> engine)
                            measure "projectionMs" (fun () -> frame meta [] step |> attach meta enabled points)
                        | _ -> fail "wrong_handle_type" "Expected a decision handle."
                    | "inspect" ->
                        let id = text "id" request
                        match get id with
                        | SimulationValue(meta,simulation) ->
                            Projection.obj ["kind",Projection.str "simulation"; "simulationId",Projection.str id
                                            "state",stageBattle meta simulation.State simulation.Result; "outcome",Projection.outcome simulation.Result]
                        | DecisionValue(meta,decision) ->
                            Projection.obj ["kind",Projection.str "decision"; "decisionId",Projection.str id
                                            "state",stageBattle meta decision.Action.State Ongoing; "decision",describe meta decision
                                            "decisionEvents",Projection.array Projection.event decision.Action.Events]
                    | "release" ->
                        let id = text "id" request
                        get id |> ignore
                        values.Remove id |> ignore
                        Projection.obj ["kind",Projection.str "released"]
                    | _ -> fail "unknown_operation" "Unknown runtime operation."
                response "data" data true
            with
            | RequestError(code,message,location) -> response "error" (error code message location) false
            | :? JsonException -> response "error" (error "invalid_json" "Malformed JSON." null) false

        result.ToJsonString()
