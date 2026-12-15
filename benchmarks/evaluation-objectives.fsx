#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"
#r "BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Runtime

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let check condition message = if not condition then failwith message
let samples = 7
let measure name repetitions run =
    for _ in 1 .. 3 do run () |> GC.KeepAlive
    let gc = [| for generation in 0..2 -> GC.CollectionCount generation |]
    let timings = Array.init samples (fun _ ->
        let before = GC.GetAllocatedBytesForCurrentThread()
        let start = Stopwatch.GetTimestamp()
        let mutable last = Unchecked.defaultof<_>
        for _ in 1 .. repetitions do last <- run ()
        let elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds
        GC.KeepAlive last
        elapsed / float repetitions, (GC.GetAllocatedBytesForCurrentThread() - before) / int64 repetitions)
    {| Stage = name; Repetitions = repetitions
       Ms = timings |> Array.map fst |> Array.sort
       Bytes = timings |> Array.map snd |> Array.sort
       Collections = gc |> Array.mapi (fun i before -> GC.CollectionCount i - before) |}

let docs (request: JsonElement) =
    [ for row in request.GetProperty("documents").EnumerateArray() ->
        row.GetProperty("file").GetString(), row.GetProperty("source").GetString() ]

type Goals = { Team: string; Order: (string * string) array; Unit: string; Turn: int; Event: BattleEvent -> bool }
type Summary =
    { Win: bool; Order: bool; Sample: (int * Rational) option; Damage: DamageCoverage; Seen: bool }
type Work = { Advances: int; Submits: int; Turns: int; Events: int; Actions: int; Draws: string }
type Detail =
    { State: BattleState; Outcome: BattleOutcome; Events: BattleEvent list; Sample: (int * Rational) option; Work: Work }

let action = function
    | SkillUsed trace when trace.Action.Kind = Selected -> Some(trace.Action.ActorId, trace.Action.Choice.SkillId)
    | _ -> None

let snapshot goals (simulation: Simulation) =
    simulation.State.Units |> Map.tryFind goals.Unit |> Option.map (fun unit -> unit.ActionPoints, unit.Gauge)

let summarize (goals: Goals) (detail: Detail) =
    let order = detail.Events |> Seq.choose action |> Seq.truncate goals.Order.Length |> Seq.toArray
    { Win = detail.Outcome = Victory goals.Team; Order = order = goals.Order; Sample = detail.Sample
      Damage = DamageCoverage.ofEvents detail.Events; Seen = List.exists goals.Event detail.Events }

type Recorder(goals: Goals) =
    let mutable index = 0
    let mutable matches = true
    let mutable seen = false
    let mutable damage = DamageCoverage.empty
    member _.Add event =
        match action event with
        | Some value when matches && index < goals.Order.Length ->
            matches <- value = goals.Order[index]
            index <- index + 1
        | _ -> ()
        if not seen then seen <- goals.Event event
        damage <- DamageCoverage.record damage event
    member _.Decision =
        if not matches then Some false
        elif seen && index = goals.Order.Length then Some true
        else None
    member _.Summary(outcome, sample) =
        { Win = outcome = Victory goals.Team; Order = matches && index = goals.Order.Length
          Sample = sample; Damage = damage; Seen = seen }

let traverse (goals: Goals) (scenario: Scenario) (prepared: Simulation) keep early =
    let recorder = Recorder goals
    let mutable history = []
    let mutable sample = None
    let mutable advances, submits, generated, skillUses = 0, 0, 0, 0
    let consume events =
        if keep then history <- events :: history
        for event in events do
            generated <- generated + 1
            match event with SkillUsed _ -> skillUses <- skillUses + 1 | _ -> ()
            if early || not keep then recorder.Add event
    let emit (simulation: Simulation) =
        { Advances = advances; Submits = submits; Turns = simulation.TurnsCompleted; Events = generated
          Actions = skillUses; Draws = string simulation.State.Random.DrawCount }
    let detail (simulation: Simulation) =
        { State = simulation.State; Outcome = simulation.Result; Events = List.rev history |> List.concat
          Sample = sample; Work = emit simulation }
    let finish remaining (simulation: Simulation) =
        check (List.isEmpty remaining) "Unconsumed action"
        let summary =
            if keep then
                let log = detail simulation
                summarize goals log, Some log
            else recorder.Summary(simulation.Result, sample), None
        let result, detail = summary
        result, detail, result.Order && result.Seen, emit simulation
    let rec advance remaining simulation =
        advances <- advances + 1
        consumeStep remaining (Scenario.advance simulation |> ok)
    and consumeStep remaining = function
        | TurnAdvanced(next, events) ->
            consume events
            if next.TurnsCompleted = goals.Turn then sample <- snapshot goals next
            match early, recorder.Decision with
            | true, Some verdict ->
                let partialLog = if keep then Some(detail next) else None
                recorder.Summary(next.Result, sample), partialLog, verdict, emit next
            | _ -> advance remaining next
        | InputRequired decision ->
            match remaining with
            | (actor, choice) :: tail when actor = decision.Action.Turn.ActorId ->
                submits <- submits + 1
                consumeStep tail (Scenario.submit choice decision |> ok)
            | _ -> failwithf "No valid scripted choice for %s" decision.Action.Turn.ActorId
        | SimulationEnded(simulation, _) | TurnLimitReached simulation -> finish remaining simulation
    consume prepared.InitialEvents
    if goals.Turn = 0 then sample <- snapshot goals prepared
    advance scenario.Actions prepared

let synthetic depth =
    let acts = List.replicate depth "(act a hit)" |> String.concat " "
    let source = $"""(status mark)
(unit probe (stats (speed 100) (max_hp 100))
  (skill hit (input_targets none)
    (effect pay (sequence (each self (chance 50%% (ap 1) (ap 0))) (targets self (apply mark))))
    (effect chip (targets enemies (damage 1)))))
(unit dummy (stats (speed 1) (max_hp 60)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns {depth})
  (fighter a probe blue (gauge 100)) (fighter b dummy red) {acts})"""
    [ ("evaluation-objectives.battle", source) ]

let samplesFor (scenario: Scenario) (prepared: Simulation) =
    let advances, submits = ResizeArray<Simulation>(), ResizeArray<SimulationDecision * ActionChoice>()
    let rec advance simulation actions =
        advances.Add simulation
        step actions (Scenario.advance simulation |> ok)
    and step actions = function
        | TurnAdvanced(next, _) -> advance next actions
        | InputRequired decision ->
            match actions with
            | (actor, choice) :: remaining when actor = decision.Action.Turn.ActorId ->
                submits.Add(decision, choice)
                step remaining (Scenario.submit choice decision |> ok)
            | _ -> failwith "Invalid sample action plan"
        | SimulationEnded _ | TurnLimitReached _ -> check (List.isEmpty actions) "Invalid sample horizon"
    advance prepared scenario.Actions
    advances.ToArray(), submits.ToArray()

let objectiveJson (summary: Summary) =
    let ap = summary.Sample |> Option.map (fst >> Nullable) |> Option.defaultValue (Nullable())
    let gauge = summary.Sample |> Option.map (snd >> string) |> Option.defaultValue null
    JsonSerializer.Serialize(
        {| Win = summary.Win; Order = summary.Order; ActionPoints = ap; Gauge = gauge
           HpLost = summary.Damage.TotalHpLost |> Option.map Nullable |> Option.defaultValue (Nullable())
           ModeledHpLost = summary.Damage.ModeledHpLost; Unquantified = summary.Damage.UnquantifiedContacts
           EventSeen = summary.Seen |})

let battle id repetitions documents goalOverride expectedDepth batchSize =
    let load () = Dsl.loadMany documents |> ok
    let original = load ()
    let setup (scenario: Scenario) = Scenario.prepare scenario |> ok
    let variants = Array.init batchSize (fun index ->
        if batchSize = 1 then original else { original with Seed = uint64 index })
    let goals =
        match goalOverride with
        | Some goals -> goals
        | None ->
            let actor, first = List.head original.Actions
            { Team = "blue"; Unit = actor; Turn = expectedDepth
              Order = original.Actions |> List.truncate 2 |> List.map (fun (unitId, choice) -> unitId, choice.SkillId) |> List.toArray
              Event = (fun event -> action event = Some(actor, first.SkillId)) }
    let run keep early =
        variants |> Array.map (fun scenario -> traverse goals scenario (setup scenario) keep early)
    let full, streamed, early, loggedEarly = run true false, run false false, run false true, run true true
    for index in 0 .. variants.Length - 1 do
        let reference = Scenario.runDetailed variants[index] |> ok
        let summary, detail, verdict, work = full[index]
        let actual = detail.Value
        let projected, _, projectedVerdict, projectedWork = streamed[index]
        let _, _, earlyVerdict, earlyWork = early[index]
        check (actual.State = reference.State && actual.Outcome = reference.Outcome && actual.Events = reference.Events) id
        check (summary = projected && verdict = projectedVerdict && work = projectedWork) id
        let _, partialLog, loggedVerdict, loggedWork = loggedEarly[index]
        check (verdict = earlyVerdict && verdict = loggedVerdict && earlyWork = loggedWork && earlyWork.Turns <= work.Turns) id
        check (partialLog.Value.Events = List.take earlyWork.Events reference.Events) (id + " partial log mismatch")
        // The settled snapshot is independently available from a turn-limited product run.
        let observedState =
            if work.Turns = goals.Turn then Some reference.State
            elif goalOverride.IsSome && goals.Turn < work.Turns then
                let prefix = { variants[index] with MaxTurns = goals.Turn; Actions = List.take goals.Turn variants[index].Actions }
                Some((Scenario.runDetailed prefix |> ok).State)
            else None
        for state in Option.toList observedState do
            let unit = state.Units[goals.Unit]
            check (summary.Sample = Some(unit.ActionPoints, unit.Gauge)) id
    let rejectedGoals = { goals with Order = [| goals.Unit, "unreachable-skill" |] }
    for scenario in variants do
        let _, _, fullVerdict, _ = traverse rejectedGoals scenario (setup scenario) true false
        let _, _, stoppedVerdict, _ = traverse rejectedGoals scenario (setup scenario) false true
        check (not fullVerdict && not stoppedVerdict) (id + " order mismatch")
    let prepared = setup original
    let advanceSamples, submitSamples = samplesFor original prepared
    let state = prepared.State
    let actor = state.Units[goals.Unit]
    let update () =
        { state with Units = Map.add goals.Unit { actor with ActionPoints = actor.ActionPoints + 1 } state.Units }
    let cloneAndUpdate () =
        let copied = state.Units |> Map.toSeq |> Map.ofSeq
        { state with Units = Map.add goals.Unit { actor with ActionPoints = actor.ActionPoints + 1 } copied }
    check (update () = cloneAndUpdate ()) "Map strategies changed the updated state"
    let reducedJson = streamed |> Array.map (fun (summary, _, _, _) -> objectiveJson summary)
    let details = full |> Array.map (fun (_, detail, _, _) -> detail.Value)
    let sum (rows: (Summary * Detail option * bool * Work) array) =
        rows |> Array.map (fun (_, _, _, work) -> work)
        |> fun work -> {| Turns = Array.sumBy (fun (row: Work) -> row.Turns) work; Actions = Array.sumBy (fun (row: Work) -> row.Actions) work
                          Events = Array.sumBy (fun (row: Work) -> row.Events) work; Submits = Array.sumBy (fun (row: Work) -> row.Submits) work
                          Advances = Array.sumBy (fun (row: Work) -> row.Advances) work; Draws = work |> Array.sumBy (fun row -> Int64.Parse row.Draws) |}
    {| Id = id; Battles = batchSize; FullWork = sum full; EarlyWork = sum early
       Wins = full |> Array.sumBy (fun (summary, _, _, _) -> if summary.Win then 1 else 0)
       EventAndOrder = full |> Array.sumBy (fun (_, _, verdict, _) -> if verdict then 1 else 0)
       ModeledHpLost = full |> Array.sumBy (fun (summary, _, _, _) -> summary.Damage.ModeledHpLost)
       Unquantified = full |> Array.sumBy (fun (summary, _, _, _) -> summary.Damage.UnquantifiedContacts)
       ReducedJsonBytes = reducedJson |> Array.sumBy Text.Encoding.UTF8.GetByteCount
       Costs = [ measure "dsl-load" repetitions load
                 measure "unit-map-persistent-update-probe" 500 update
                 measure "unit-map-copy-then-update-probe" 500 cloneAndUpdate
                 measure "advance-from-validated-states" repetitions (fun () ->
                     advanceSamples |> Array.map (Scenario.advance >> ok))
                 measure "submit-from-validated-decisions" repetitions (fun () ->
                     submitSamples |> Array.map (fun (decision, choice) -> Scenario.submit choice decision |> ok))
                 measure "objective-json-from-existing-summary" repetitions (fun () ->
                     streamed |> Array.map (fun (summary, _, _, _) -> objectiveJson summary))
                 measure "initial-state-and-entry" repetitions (fun () -> setup original)
                 measure "prepared-turns-and-streamed-goals" repetitions (fun () -> traverse goals original prepared false false)
                 measure "goals-over-existing-log" repetitions (fun () -> details |> Array.map (summarize goals))
                 measure "engine-full-log" repetitions (fun () -> variants |> Array.map (Scenario.runDetailed >> ok))
                 measure "full-log-and-goals" repetitions (fun () -> run true false)
                 measure "streamed-goals" repetitions (fun () -> run false false)
                 measure "logged-event-and-order-stop" repetitions (fun () -> run true true)
                 measure "streamed-event-and-order-stop" repetitions (fun () -> run false true) ] |}

let arguments = fsi.CommandLineArgs |> Array.skip 1
check (arguments.Length = 2) "Usage: evaluation-objectives.fsx R5_FIXTURES_JSON D27_REQUEST_JSON"
let fixtures = JsonDocument.Parse(File.ReadAllText arguments[0])
let d27 = JsonDocument.Parse(File.ReadAllText arguments[1])
let entries =
    fixtures.RootElement.EnumerateArray()
    |> Seq.map (fun row -> row.GetProperty("id").GetString(), row.GetProperty("request"))
    |> Map.ofSeq
let reports =
    [ yield battle "d27-ame-split" 3 (docs d27.RootElement) None 3 1
      yield battle "d16-reactions" 3 (docs entries["battle-reaction"]) None 3 1
      yield battle "d16-polar-7" 3 (docs entries["battle-7"]) None 7 1
      for depth, seeds in [ 4, 1; 16, 8; 48, 32; 60, 1 ] do
          let goals =
              { Team = "blue"; Unit = "a"; Turn = min depth 5; Order = [| "a", "hit"; "a", "hit" |]
                Event = (function StatusApplied("a", "mark", _) -> true | _ -> false) }
          yield battle $"synthetic-{depth}-{seeds}" 1 (synthetic depth) (Some goals) depth seeds ]
let runtimeRows =
    [ for id in ["battle-1"; "battle-7"; "seed-1"; "seed-8"; "seed-32"; "exact-1"; "exact-3"; "exact-6"; "gear-2-slots"; "gear-4-slots"; "party-2"; "party-8"] do
        let runtime = RuntimeSession()
        let payload = entries[id].GetRawText()
        let run () = runtime.Handle payload
        let response = run ()
        use envelope = JsonDocument.Parse response
        check (envelope.RootElement.GetProperty("ok").GetBoolean()) response
        let data = envelope.RootElement.GetProperty("data")
        let fields =
            [ for name in ["statistics"; "legalAssignments"; "slotProduct"; "assignmentNodes"; "candidateCount"; "complete"; "isProvenOptimal"] do
                match data.TryGetProperty name with
                | true, value -> yield name, value.Clone()
                | _ -> () ] |> dict
        let evidence =
            [ for name in ["baseline"; "candidates"] do
                match data.TryGetProperty name with
                | true, value when value.ValueKind = JsonValueKind.Array -> yield! value.EnumerateArray()
                | true, value when value.ValueKind = JsonValueKind.Object -> yield value
                | _ -> () ]
            |> List.choose (fun row -> match row.TryGetProperty "evidence" with true, value -> Some value | _ -> None)
        let sum (name: string) =
            evidence |> List.sumBy (fun row ->
                match row.TryGetProperty name with
                | true, value when value.ValueKind = JsonValueKind.Number -> value.GetInt64()
                | true, value when value.ValueKind = JsonValueKind.String -> Int64.Parse(value.GetString())
                | true, value when value.ValueKind = JsonValueKind.Array -> int64 (value.GetArrayLength())
                | _ -> 0L)
        let work =
            {| EvidenceRows = evidence.Length; Attempts = sum "attempts"; Splits = sum "splits"
               Seeds = sum "samples"; ChoiceNodes = sum "choiceNodes" |}
        let phaseSamples =
            [ for _ in 1..samples do
                use sample = JsonDocument.Parse(run ())
                yield sample.RootElement.GetProperty("timings").Clone() ]
        yield {| Id = id; Runtime = measure "request-execute-response" 3 run; PhaseSamples = phaseSamples
                 ResponseDecode = measure "response-json-parse" 3 (fun () ->
                     use parsed = JsonDocument.Parse response
                     parsed.RootElement.ValueKind)
                 Data = fields; Work = work; ResponseBytes = Text.Encoding.UTF8.GetByteCount response |} ]
check (reports |> List.exists (fun row -> row.Wins > 0)) "Expected a victorious fixture"
let proc = Process.GetCurrentProcess()
printfn "%s" (JsonSerializer.Serialize(
    {| Framework = RuntimeInformation.FrameworkDescription; OS = RuntimeInformation.OSDescription
       Samples = samples; PeakWorkingSet = proc.PeakWorkingSet64; Battles = reports; Runtime = runtimeRows |},
    JsonSerializerOptions(WriteIndented = true)))
