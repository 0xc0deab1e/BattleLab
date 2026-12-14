#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Engine.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Content.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Dsl.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.CompilerServices
open System.Text.Json
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl

let unwrap = function Ok value -> value | Error error -> failwithf "%A" error
let check condition message = if not condition then failwith message
let one = Rational.ofInt 1
let zero = Rational.ofInt 0
let half = Rational.tryCreate 1I 2I |> Option.get
let fraction numerator denominator = Rational.tryCreate numerator denominator |> Option.get
let add (a: Rational) (b: Rational) =
    fraction (a.Numerator * b.Denominator + b.Numerator * a.Denominator) (a.Denominator * b.Denominator)
let multiply (a: Rational) (b: Rational) =
    fraction (a.Numerator * b.Numerator) (a.Denominator * b.Denominator)
let args = fsi.CommandLineArgs |> Array.skip 1
let checkOnly = args.Length = 2 && args[1] = "--check"
if args.Length <> 1 && args.Length <> 3 && not checkOnly then
    failwith "Usage: dotnet fsi benchmarks/exact-resume.fsx R5_FIXTURES_JSON [--check | PROFILE_CASE ITERATIONS]"

let stats (values: float array) =
    let sorted = Array.sort values
    let mean = Array.average sorted
    let sd = sqrt (Array.sumBy (fun value -> (value - mean) ** 2.0) sorted / float (sorted.Length - 1))
    {| Min = sorted[0]; Median = sorted[sorted.Length / 2]; Max = Array.last sorted; StdDev = sd |}

let current = Process.GetCurrentProcess()
let peak () =
    current.Refresh()
    current.PeakWorkingSet64

// Alternate measured variants under the same workload and process.
let measureTimed variants =
    let collections () = Array.init 3 GC.CollectionCount
    let readings = variants |> Array.map (fun _ -> ResizeArray<float * float>())
    let gc = variants |> Array.map (fun _ -> Array.zeroCreate<int> 3)
    let peaks = variants |> Array.map (fun _ -> 0L)
    for _ in 1 .. 2 do
        for _, run in variants do run () |> GC.KeepAlive
    for sample in 0 .. 6 do
        for offset in 0 .. variants.Length - 1 do
            let index = (sample + offset) % variants.Length
            let _, run = variants[index]
            let beforeGc = collections ()
            let before = GC.GetAllocatedBytesForCurrentThread()
            let start = Stopwatch.GetTimestamp()
            let result = run ()
            let elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds
            let bytes = GC.GetAllocatedBytesForCurrentThread() - before
            GC.KeepAlive result
            readings[index].Add(elapsed, float bytes)
            gc[index] <- Array.map3 (fun total after prior -> total + after - prior) gc[index] (collections ()) beforeGc
            peaks[index] <- peak ()
    variants |> Array.mapi (fun i (name, _) ->
        {| Mode = name; Ms = readings[i] |> Seq.map fst |> Seq.toArray |> stats
           Bytes = readings[i] |> Seq.map snd |> Seq.toArray |> stats
           Collections = gc[i]; ProcessPeakWorkingSet = peaks[i] |})

let measure variants = if checkOnly then [||] else measureTimed variants

let exact scenario depth maxAttempts maxSplits actor retain =
    let plan = RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive
    let request =
        { Settings = { SearchSettings.Default with Policies = [plan] }
          Mode = ExactMode.Single (fun view -> Seq.tryHead view.Choices)
          Limits = { MaxDepth = depth; MaxNodes = Some 4096 }
          Budget = { MaxAttempts = Some maxAttempts; MaxSplits = Some maxSplits }
          Goal =
            { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
              Predicate = (fun point -> point.State.Units[actor].ActionPoints >= 51) }
          Constraints = []; Metric = (fun point -> decimal point.State.Units[actor].ActionPoints)
          RetainLeaves = retain }
    ExactAnalysis.run request scenario |> unwrap

let verifiedReport (report: ExactReport) =
    let summary = report.Summary.Value
    let sum weights = Seq.fold add zero weights
    check (summary.Total = one && (report.Leaves |> Seq.map _.Weight |> sum) = one) "Lost probability mass"
    let unexplored =
        report.Leaves |> Seq.choose (fun leaf ->
            match leaf.Disposition with ExactDisposition.Unexplored _ -> Some leaf.Weight | _ -> None) |> sum
    check (unexplored = summary.Unexplored) "Unexplored mass differs from leaves"
    check (report.ErrorMessages.IsEmpty && summary.Error = zero) (sprintf "Invalid benchmark: %A" report.ErrorMessages)
    let events =
        report.Leaves |> List.collect (fun leaf ->
            leaf.History |> Option.map (fun history -> history.Checkpoints |> List.collect _.Events) |> Option.defaultValue [])
    let sites =
        report.Leaves |> List.collect (fun leaf ->
            leaf.Route |> List.choose (function
                | ExactStep.Random({ Request = ProbabilityRequest.Bernoulli(site, _) }, _)
                | ExactStep.Random({ Request = ProbabilityRequest.ChooseTarget(site, _) }, _) ->
                    Some (site.Kind, site.TriggerId)
                | _ -> None)) |> List.distinct
    {| Attempts = report.Attempts; Nodes = report.ChoiceNodes; Splits = report.Splits
       Leaves = report.Leaves.Length; RetainedEvents = events.Length
       Sites = sites; Complete = summary.IsComplete; Unexplored = string summary.Unexplored
       AttemptLimit = report.AttemptLimitReached; SplitLimit = report.SplitLimitReached
       UnquantifiedMass = string summary.UnquantifiedDamageMass |}

// A restricted AP instruction stream. Lifecycle frames come from the no-op engine action.
// The experimental continuation owns the program counter and the action-local state/event prefix.
type Instruction =
    | SelfAp of int
    | AlliesAp of int
    | Roll

type Frame =
    { Pc: int
      State: BattleState
      Events: BattleEvent list }

type Stop =
    | Complete of Frame
    | ReplayNeeded of pc: int * ProbabilityRequest
    | Paused of Frame * ProbabilityRequest

exception NeedAnswer of int * ProbabilityRequest

type Mode = ReplayException | ReplayReturn | ResumeShared | ResumeClosure | ResumeCopy

type Resume =
    | Snapshot of Frame * ProbabilityAnswer
    | Continuation of (unit -> Stop)

type Synthetic =
    { Id: string
      Rolls: int
      PrefixPairs: int
      GapPairs: int
      Units: int
      MaxAttempts: int
      MaxSplits: int
      MultiTarget: bool
      Clip: bool }

let createCase id rolls prefix gap units =
    { Id = id; Rolls = rolls; PrefixPairs = prefix; GapPairs = gap; Units = units
      MaxAttempts = 4096; MaxSplits = 1024; MultiTarget = false; Clip = false }

let synthetic =
    [ createCase "roll-0" 0 0 0 2
      createCase "roll-1" 1 0 0 2
      createCase "roll-3" 3 0 0 2
      createCase "roll-6" 6 0 0 2
      createCase "roll-8" 8 0 0 2
      createCase "prefix-12" 6 12 0 2
      createCase "gap-4" 6 0 4 2
      createCase "wide" 6 0 0 8
      { createCase "wide-targets" 6 4 2 8 with MultiTarget = true }
      { createCase "clipped-ap" 3 0 0 2 with Clip = true }
      { createCase "split-cap" 6 0 2 2 with MaxSplits = 8 }
      { createCase "attempt-cap" 6 0 2 2 with MaxAttempts = 17 } ]

let program item =
    let ap = if item.MultiTarget then AlliesAp else SelfAp
    let pairs n = List.replicate n [ap 1; ap -1] |> List.concat
    [ yield! pairs item.PrefixPairs
      if item.Clip then yield! [SelfAp 500; SelfAp -900; SelfAp 50]
      for index in 1 .. item.Rolls do
          if index > 1 then yield! pairs item.GapPairs
          yield Roll ]
    |> Array.ofList

let scenarioWithStatuses statusCount withTriggers item instructions =
    let render = function
        | SelfAp amount -> $"(targets self (ap {amount}))"
        | AlliesAp amount -> $"(targets allies (ap {amount}))"
        | Roll -> "(each self (chance 50% (ap 1) (ap 0)))"
    let body = instructions |> Array.map render |> String.concat " "
    let extra =
        [ for i in 2 .. item.Units - 1 -> $"(fighter reserve-{i} observer blue (ap 50))" ]
        |> String.concat " "
    let statuses =
        [ for i in 1 .. statusCount do
            let trigger =
                if withTriggers then
                    $"(trigger r8-tick-{i} action_finished owner 1 (when (event_skill toss)) (targets self (ap 1)))"
                else ""
            yield $"(status r8-guard-{i} (duration owner_turn_end 1) {trigger})" ]
        |> String.concat "\n"
    let entry =
        if statusCount = 0 then ""
        else
            let effects = [ for i in 1 .. statusCount -> $"(targets self (apply r8-guard-{i}))" ] |> String.concat " "
            $"(passive (trigger r8-enter entered_battle owner 1 (sequence {effects})))"
    let source =
        $"""{statuses}
            (unit coin (stats (speed 100) (max_hp 100)) {entry}
              (skill toss (input_targets none) (effect roll (sequence {body}))))
            (unit observer (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
            (scenario (seed 0) (max_turns 1) (fighter a coin blue (gauge 100) (ap 50))
              (fighter b observer red) {extra})"""
    Dsl.load $"{item.Id}.battle" source |> unwrap

let scenario = scenarioWithStatuses 0 false

let setup item instructions =
    let template = exact (scenario item [| SelfAp 0 |]) 1 32 32 "a" true
    let templateLeaf = List.exactlyOne template.Leaves
    let history = templateLeaf.History.Value
    let point = history.Checkpoints |> List.find (fun checkpoint ->
        checkpoint.Events |> List.exists (function SkillUsed trace -> trace.Action.Choice.SkillId = "toss" | _ -> false))
    let prefix, tail =
        point.Events |> List.splitAt ((point.Events |> List.findIndex (function SkillUsed _ -> true | _ -> false)) + 1)
    let action =
        prefix |> List.pick (function SkillUsed trace -> Some trace.Id | _ -> None)
    let site =
        { Kind = "effect"; SourceId = "a"; TargetId = Some "a"
          Action = Some(action.TurnNumber, action.Ordinal); TriggerId = None; StatusInstanceId = None }
    let context =
        { Pc = 0; State = history.Path.FinalState; Events = [] }
    let restore frame =
        let checkpoints =
            history.Checkpoints |> List.map (fun checkpoint ->
                if checkpoint = point then { checkpoint with State = frame.State; Events = prefix @ (List.rev frame.Events @ tail) }
                else checkpoint)
        { history with Path = { history.Path with FinalState = frame.State }; Checkpoints = checkpoints }
    let product = scenario item instructions
    let run retain () = exact product 1 item.MaxAttempts item.MaxSplits "a" retain
    context, action, site, restore, templateLeaf.Route, run

// Both interpreters preserve the same DFS order, mass accounting and budget charges.
let experiment item (instructions: Instruction array) (start: Frame) (action: ActionId) site restore initialRoute mode =
    let mutable attempts = 0
    let mutable splits = 0
    let mutable checkpointCount = 0
    let mutable restores = 0
    let mutable instructionsRun = 0L
    let mutable repeated = 0L
    let mutable requests = 0
    let mutable revalidated = 0
    let mutable generated = 0L
    let mutable stateWrites = 0L
    let mutable reported = 0L
    let mutable unexplored = zero
    let mutable success = zero
    let mutable completed = 0
    let mutable frontierDepth = 0
    let leaves = ResizeArray<ExactLeaf>()
    let allies =
        start.State.Order |> List.filter (fun id -> start.State.Units[id].Team = start.State.Units["a"].Team)
    let addEvent event (frame: Frame) =
        generated <- generated + 1L
        { frame with Events = event :: frame.Events }
    let apply id amount (frame: Frame) =
        let unit = frame.State.Units[id]
        let maximum = int64 (defaultArg unit.MaxActionPoints Int32.MaxValue)
        let value = int (max 0L (min maximum (int64 unit.ActionPoints + int64 amount)))
        if value = unit.ActionPoints then frame
        else
            stateWrites <- stateWrites + 1L
            let updated =
                { frame with State = { frame.State with Units = Map.add id { unit with ActionPoints = value } frame.State.Units } }
            addEvent (ActionPointsChanged(id, unit.ActionPoints, value)) updated
    let take (answer: ProbabilityAnswer) frame =
        let passes = match answer.Outcome with ProbabilityOutcome.Pass value -> value | _ -> failwith "Expected Bernoulli"
        let trace =
            { SourceId = "a"; TargetId = Some "a"; ActionId = Some action; TriggerId = None; StatusInstanceId = None
              Outcome = ChanceDecided(EffectChance, { Probability = half; Sample = None; Succeeded = passes }) }
        let next = addEvent (ProbabilityDecision trace) frame
        apply "a" (if passes then 1 else 0) { next with Pc = frame.Pc + 1 }
    let rec execute replayUntil (answers: ProbabilityAnswer list) frame =
        if frame.Pc = instructions.Length then
            check (List.isEmpty answers) "Unused answers"
            Complete frame
        else
            instructionsRun <- instructionsRun + 1L
            if frame.Pc < replayUntil then repeated <- repeated + 1L
            match instructions[frame.Pc] with
            | SelfAp amount -> execute replayUntil answers (apply "a" amount { frame with Pc = frame.Pc + 1 })
            | AlliesAp amount ->
                let next = allies |> List.fold (fun current id -> apply id amount current) frame
                execute replayUntil answers { next with Pc = frame.Pc + 1 }
            | Roll ->
                requests <- requests + 1
                let request = ProbabilityRequest.Bernoulli({ site with Kind = site.Kind }, half)
                match answers with
                | head :: tail ->
                    revalidated <- revalidated + 1
                    check (head.Request = request) "Replayed request changed"
                    execute replayUntil tail (take head frame)
                | [] ->
                    match mode with
                    | ReplayException -> raise (NeedAnswer(frame.Pc, request))
                    | ReplayReturn -> ReplayNeeded(frame.Pc, request)
                    | _ -> Paused(frame, request)
    let finish (route: ExactStep list) weight disposition history =
        leaves.Add { Route = initialRoute @ List.rev route; Weight = weight; Disposition = disposition; History = history }
    let cut route weight reason =
        unexplored <- add unexplored weight
        finish route weight (ExactDisposition.Unexplored reason) None
    let rec visit depth weight route answers replayUntil resume =
        frontierDepth <- max frontierDepth depth
        // The real engine charges enter, advance and select before the first submit.
        if attempts + 3 >= item.MaxAttempts then cut route weight ExactCutoff.Attempts
        else
            attempts <- attempts + 1
            let stopped =
                try
                    match resume with
                    | None -> execute replayUntil (List.rev answers) start
                    | Some(Continuation next) ->
                        restores <- restores + 1
                        next ()
                    | Some(Snapshot(frame, answer)) ->
                        restores <- restores + 1
                        let frame =
                            if mode = ResumeCopy then
                                { frame with State = { frame.State with Units = frame.State.Units |> Map.toSeq |> Map.ofSeq } }
                            else frame
                        execute 0 [] (take answer frame)
                with NeedAnswer(pc, request) -> ReplayNeeded(pc, request)
            match stopped with
            | Complete frame ->
                completed <- completed + 1
                reported <- reported + int64 frame.Events.Length
                let ap = frame.State.Units["a"].ActionPoints
                let disposition =
                    if ap >= 51 then
                        success <- add success weight
                        ExactDisposition.Succeeded(decimal ap)
                    else ExactDisposition.Failed(decimal ap)
                finish route weight disposition (Some(restore frame))
            | stopped ->
                let pc, snapshot, request =
                    match stopped with
                    | ReplayNeeded(pc, request) -> pc, None, request
                    | Paused(frame, request) -> frame.Pc, Some frame, request
                    | Complete _ -> invalidOp "An already completed segment cannot branch"
                if splits >= item.MaxSplits then cut route weight ExactCutoff.Splits
                else
                    splits <- splits + 1
                    if mode <> ReplayException && mode <> ReplayReturn then checkpointCount <- checkpointCount + 1
                    for outcome, chance in ProbabilityRequest.outcomes request do
                        let answer = { Request = request; Outcome = outcome }
                        let next = ExactStep.Random(answer, chance) :: route
                        let resume =
                            snapshot |> Option.map (fun frame ->
                                if mode = ResumeClosure then Continuation(fun () -> execute 0 [] (take answer frame))
                                else Snapshot(frame, answer))
                        let answers = if resume.IsSome then [] else answer :: answers
                        visit (depth + 1) (multiply weight chance) next answers pc resume
    visit 0 one [] [] 0 None
    let total = leaves |> Seq.fold (fun mass leaf -> add mass leaf.Weight) zero
    check (total = one) "Experimental tree lost mass"
    List.ofSeq leaves,
    {| Attempts = attempts; Splits = splits; Leaves = completed; LogicalDepth = frontierDepth
       Instructions = instructionsRun; RepeatedInstructions = repeated; Requests = requests
       Revalidated = revalidated; Checkpoints = checkpointCount; Restores = restores
       GeneratedEvents = generated; RetainedEvents = reported; StateWrites = stateWrites
       Success = success; Unexplored = unexplored |}

let inspect item =
    let instructions = program item
    let start, action, probability, restore, route, native = setup item instructions
    let expected = native true ()
    let evidence = verifiedReport expected
    let aggregate = native false ()
    check (aggregate.Summary = expected.Summary && aggregate.Attempts = expected.Attempts)
        $"{item.Id}: product retention changed aggregate results"
    let modes = [| ReplayException; ReplayReturn; ResumeShared; ResumeClosure; ResumeCopy |]
    let run = experiment item instructions start action probability restore route
    let counts = modes |> Array.map (fun mode ->
        let leaves, counters = run mode
        check (leaves = expected.Leaves) $"{item.Id} {mode}: route, full checkpoint or final state, events, mass or disposition mismatch"
        check (counters.Success = expected.Summary.Value.Success && counters.Unexplored = expected.Summary.Value.Unexplored)
            $"{item.Id} {mode}: summary mismatch"
        check (int64 (counters.Attempts + 3) = expected.Attempts && int64 counters.Splits = expected.Splits)
            $"{item.Id} {mode}: budget charges mismatch"
        {| Mode = string mode; Attempts = counters.Attempts; Splits = counters.Splits; Leaves = counters.Leaves
           Depth = counters.LogicalDepth; Instructions = counters.Instructions; Repeated = counters.RepeatedInstructions
           Requests = counters.Requests; Revalidated = counters.Revalidated
           Checkpoints = counters.Checkpoints; Restores = counters.Restores
           GeneratedEvents = counters.GeneratedEvents; RetainedEvents = counters.RetainedEvents; StateWrites = counters.StateWrites |})
    let variants =
        [| yield "ProductExact", (fun () -> native true () |> box)
           yield "ProductAggregate", (fun () -> native false () |> box)
           for mode in modes -> string mode, (fun () -> run mode |> box) |]
    {| Input = item; Engine = evidence; Model = counts; Measurements = measure variants |}

let productInputs =
    use json = JsonDocument.Parse(File.ReadAllText args[0])
    let wanted =
        [ "exact-lisha", "exact-lisha", 2, 128, 32, "l"
          "battle-reaction", "battle-reaction", 3, 256, 32, "notia"
          "battle-counter", "battle-counter", 2, 128, 32, "a"
          "battle-7", "battle-7", 7, 256, 32, "luna"
          "battle-7-capped", "battle-7", 7, 96, 8, "luna" ]
    [ for id, fixture, depth, attempts, splits, actor in wanted do
        let row = json.RootElement.EnumerateArray() |> Seq.find (fun row -> row.GetProperty("id").GetString() = fixture)
        let documents =
            row.GetProperty("request").GetProperty("documents").EnumerateArray()
            |> Seq.map (fun doc -> doc.GetProperty("file").GetString(), doc.GetProperty("source").GetString()) |> List.ofSeq
        let product = Dsl.loadMany documents |> unwrap
        yield id, (fun retain () -> exact product depth attempts splits actor retain)
      for count, triggers in [4, false; 4, true; 12, true] do
          let item = createCase $"density-{count}-{triggers}" 6 0 0 2
          let product = scenarioWithStatuses count triggers item (program item)
          yield item.Id, (fun retain () -> exact product 1 256 64 "a" retain) ]

let clippingWitness () =
    let plain = synthetic |> List.find (fun item -> item.Id = "roll-3")
    let clipped = synthetic |> List.find (fun item -> item.Clip)
    let run item = exact (scenario item (program item)) 1 item.MaxAttempts item.MaxSplits "a" true
    let ordinary = (run plain).Leaves
    let atFloor = (run clipped).Leaves
    let state (leaf: ExactLeaf) = leaf.History.Value.Path.FinalState
    let events (leaf: ExactLeaf) = leaf.History.Value.Checkpoints |> List.collect _.Events
    check (List.forall2 (fun a b -> a.Route = b.Route && a.Weight = b.Weight && state a = state b) ordinary atFloor)
        "Counterexample does not end in the same states"
    check (List.forall2 (fun a b -> events a <> events b) ordinary atFloor) "Counterexample lost its extra events"
    {| Routes = ordinary.Length; OrdinaryFirstLeafEvents = (events ordinary.Head).Length
       ClippedFirstLeafEvents = (events atFloor.Head).Length |}

[<MethodImpl(MethodImplOptions.NoInlining)>]
let profileLoop iterations execute =
    let start = Stopwatch.GetTimestamp()
    for _ in 1 .. iterations do execute () |> GC.KeepAlive
    Stopwatch.GetElapsedTime(start).TotalMilliseconds

let options = JsonSerializerOptions(WriteIndented = true)
match args with
| [| _; id; count |] ->
    let run = productInputs |> List.find (fst >> (=) id) |> snd
    let iterations = Int32.Parse count
    for _ in 1 .. 10 do run true () |> GC.KeepAlive
    printfn "%s" (JsonSerializer.Serialize({| Case = id; Iterations = iterations; Ms = profileLoop iterations (run true) |}, options))
| _ ->
    let restricted = synthetic |> List.map inspect
    let observed =
        productInputs |> List.map (fun (id, run) ->
            let reference = run true ()
            let info = verifiedReport reference
            let aggregate = run false ()
            check (reference.Summary = aggregate.Summary && reference.Splits = aggregate.Splits) $"{id}: retained and aggregated results differ"
            let cost = measure [| "ProductExact", (fun () -> run true () |> box); "ProductAggregate", (fun () -> run false () |> box) |]
            check (reference.Leaves = (run true ()).Leaves) $"{id}: nondeterministic traces"
            {| Id = id; Engine = info; Measurements = cost |})
    printfn "%s" (JsonSerializer.Serialize({| Restricted = restricted; Product = observed; Counterexample = clippingWitness () |}, options))
