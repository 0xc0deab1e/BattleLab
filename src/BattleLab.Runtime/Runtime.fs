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
      Limit: int }

type private Stored =
    | SimulationValue of Metadata * Simulation
    | DecisionValue of Metadata * SimulationDecision

exception private RequestError of code: string * message: string * location: JsonNode

/// One store per host instance. Calls are synchronous and serialized by the host.
type RuntimeSession() =
    let values = Dictionary<string,Stored>()
    let epoch = Guid.NewGuid().ToString("N")
    let mutable nextId = 0L
    let storeLimit = 256
    let maxTurns = 250
    let maxUnits = 32
    let maxSourceChars = 250000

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

    let engine = function
        | Ok value -> value
        | Error err ->
            let code =
                match err with
                | UnknownSkill _ -> "unknown_skill"
                | UnavailableSkill _ -> "unavailable_skill"
                | InvalidActionTargets _ | InvalidChoice _ -> "invalid_action"
                | InputTargetEvaluationFailed _ -> "input_target_evaluation_failed"
                | PendingActionLimitExceeded _ -> "pending_action_limit"
                | _ -> "engine_error"
            fail code (sprintf "%A" err)

    let metadata (scenario: Scenario) =
        { Definitions = scenario.Units |> List.map (fun u -> u.Input.Participant.Combatant.Id,u.DefinitionId) |> Map.ofList
          Seed = scenario.Seed; Limit = scenario.MaxTurns }

    let load (request: JsonObject) =
        let documents = items "documents" request
        if documents.IsEmpty || documents.Length > 32 then fail "document_limit" "Supply 1–32 documents."
        let sources =
            documents |> List.map (fun item ->
                let node = asObject item
                text "file" node, text "source" node)
        if sources |> List.sumBy (snd >> String.length) > maxSourceChars then
            fail "document_limit" "Combined document text exceeds 250,000 characters."
        for _,source in sources do
            let mutable depth = 0
            let mutable comment = false
            for c in source do
                if c = '\n' || c = '\r' then comment <- false
                elif c = ';' then comment <- true
                elif not comment && c = '(' then
                    depth <- depth + 1
                    if depth > 128 then fail "document_limit" "DSL nesting exceeds 128 levels."
                elif not comment && c = ')' then depth <- max (depth - 1) 0
        match Dsl.loadMany sources with
        | Error d ->
            let location =
                Projection.obj ["file",Projection.str d.File; "line",Projection.str(string d.Line)
                                "column",Projection.str(string d.Column)]
            raise(RequestError("dsl_" + d.Stage,d.Message,location))
        | Ok scenario when scenario.MaxTurns > maxTurns || scenario.Units.Length > maxUnits ->
            fail "scenario_limit" "Runtime supports at most 250 turns and 32 units."
        | Ok scenario -> scenario

    let battle meta state = Projection.state meta.Definitions meta.Seed meta.Limit state

    let simulationFrame kind (meta: Metadata) (simulation: Simulation) events =
        let id = save (SimulationValue(meta,simulation))
        Projection.obj ["kind",Projection.str kind; "simulationId",Projection.str id
                        "state",battle meta simulation.State; "outcome",Projection.outcome simulation.Result
                        "events",Projection.array Projection.event events]

    let decisionFrame (meta: Metadata) (decision: SimulationDecision) events =
        let id = save (DecisionValue(meta,decision))
        Projection.obj ["kind",Projection.str "input_required"; "decisionId",Projection.str id
                        "state",battle meta decision.Action.State; "decision",Projection.decision decision
                        "events",Projection.array Projection.event events
                        "decisionEvents",Projection.array Projection.event decision.Action.Events]

    let frame meta automatic = function
        | InputRequired decision -> decisionFrame meta decision automatic
        | TurnAdvanced(simulation,events) -> simulationFrame "turn_advanced" meta simulation events
        | SimulationEnded(simulation,_) -> simulationFrame "simulation_ended" meta simulation automatic
        | TurnLimitReached simulation -> simulationFrame "turn_limit" meta simulation automatic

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
                if isNull json || json.Length > 2000000 then fail "request_limit" "Request exceeds the JSON limit."
                let request = JsonNode.Parse(json) |> asObject
                let data =
                    match text "op" request with
                    | "ping" -> Projection.obj ["kind",Projection.str "ready"]
                    | "validate" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        Projection.obj ["kind",Projection.str "validated"; "seed",Projection.str(string scenario.Seed)
                                        "turnLimit",Projection.intNode scenario.MaxTurns; "unitCount",Projection.intNode scenario.Units.Length]
                    | "batch" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        let result =
                            measure "executeMs" (fun () ->
                                match Scenario.run scenario with
                                | Ok result -> result
                                | Error message ->
                                    let code =
                                        if message.StartsWith("Missing action") || message.StartsWith("Action order mismatch") ||
                                           message.StartsWith("Unconsumed action") then "action_plan_error"
                                        elif message.StartsWith("Invalid targets") then "invalid_action"
                                        elif message.StartsWith("Unavailable skill") then "unavailable_skill"
                                        elif message.StartsWith("Unknown runtime skill") then "unknown_skill"
                                        else "engine_error"
                                    fail code message)
                        measure "projectionMs" (fun () ->
                            Projection.obj ["kind",Projection.str (if result.Outcome = Ongoing then "turn_limit" else "simulation_ended")
                                            "state",battle (metadata scenario) result.State
                                            "outcome",Projection.outcome result.Outcome
                                            "events",Projection.array Projection.event result.Events])
                    | "prepare" ->
                        let scenario = measure "parseMs" (fun () -> load request)
                        let simulation =
                            measure "prepareMs" (fun () ->
                                match Scenario.prepare scenario with
                                | Ok value -> value
                                | Error message -> fail "prepare_error" message)
                        measure "projectionMs" (fun () -> simulationFrame "prepared" (metadata scenario) simulation [])
                    | "advance" ->
                        match get (text "simulationId" request) with
                        | SimulationValue(meta,simulation) ->
                            let step,automatic = measure "executeMs" (fun () -> Scenario.advanceUntilInput simulation |> engine)
                            measure "projectionMs" (fun () -> frame meta automatic step)
                        | _ -> fail "wrong_handle_type" "Expected a simulation handle."
                    | "submit" ->
                        match get (text "decisionId" request) with
                        | DecisionValue(meta,decision) ->
                            let targets =
                                items "targets" request |> List.map (fun node ->
                                    match node with
                                    | :? JsonValue as v ->
                                        let mutable id = ""
                                        if v.TryGetValue<string>(&id) && not (isNull id) then id
                                        else fail "invalid_request" "Targets must be strings."
                                    | _ -> fail "invalid_request" "Targets must be strings.")
                            let choice = { SkillId = text "skillId" request; Targets = targets }
                            let step = measure "executeMs" (fun () -> Scenario.submit choice decision |> engine)
                            measure "projectionMs" (fun () -> frame meta [] step)
                        | _ -> fail "wrong_handle_type" "Expected a decision handle."
                    | "inspect" ->
                        let id = text "id" request
                        match get id with
                        | SimulationValue(meta,simulation) ->
                            Projection.obj ["kind",Projection.str "simulation"; "simulationId",Projection.str id
                                            "state",battle meta simulation.State; "outcome",Projection.outcome simulation.Result]
                        | DecisionValue(meta,decision) ->
                            Projection.obj ["kind",Projection.str "decision"; "decisionId",Projection.str id
                                            "state",battle meta decision.Action.State; "decision",Projection.decision decision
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
