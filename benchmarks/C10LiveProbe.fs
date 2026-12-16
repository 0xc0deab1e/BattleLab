namespace BattleLab.Runtime

open System
open System.Diagnostics
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Engine

module internal C10LiveProbe =
    let private ok = function Ok data -> data | Error error -> failwithf "%A" error
    let private require condition label = if not condition then invalidOp label

    let private canonical (state: BattleState) =
        let map = state.Units.Pairs |> Seq.map (fun (id, unit) ->
            id, { unit with Statuses = unit.Statuses.Pairs |> Map.ofSeq |> C10Statuses.canonical }) |> Map.ofSeq
        { state with Units = C10Units.ofMap map }

    let private choice preferred (choices: seq<ActionChoice>) =
        preferred |> Option.bind (fun selected -> choices |> Seq.tryFind ((=) selected))
        |> Option.orElseWith (fun () -> Seq.tryHead choices)

    let private seeded (input: Scenario) =
        let initial = Scenario.prepare input |> ok
        let rec walk checkpoint depth (sim: Simulation) = receive checkpoint depth (Scenario.advance sim |> ok)
        and receive prior depth = function
            | InputRequired pending ->
                let preferred =
                    input.Actions |> List.tryItem depth |> Option.bind (fun (actor, move) ->
                        if actor = pending.Action.Turn.ActorId then Some move else None)
                let selected = choice preferred (Battle.enumerateChoices pending.Action) |> Option.get
                receive prior (depth + 1) (Scenario.submit selected pending |> ok)
            | TurnAdvanced(next, events) -> walk ((next.State, events) :: prior) depth next
            | SimulationEnded(ending, outcome) -> ending.State, outcome, List.rev prior
            | TurnLimitReached ending -> ending.State, ending.Result, List.rev prior
        walk [initial.State, initial.InitialEvents] 0 initial

    let private exact cap (input: Scenario) =
        let select (view: PolicyContext) =
            let preferred = input.Actions |> List.tryItem view.Depth |> Option.bind (fun (actor, move) ->
                if actor = view.Turn.ActorId then Some move else None)
            choice preferred view.Choices
        let assess (history: SearchHistory) =
            (if history.Path.DamageCoverage.UnquantifiedContacts > 0 then Verdict.Unknown else Verdict.Yes), None
        ExactAnalysis.runAssessing assess
            { Settings = SearchSettings.Default; Mode = ExactMode.Single select
              Limits = { MaxDepth = input.MaxTurns; MaxNodes = Some 512 }
              Budget = { MaxAttempts = Some 768; MaxSplits = Some cap }
              Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
              Constraints = []; Metric = (fun view -> view.State.Units.Pairs |> Seq.sumBy (fun (_, unit) -> decimal unit.Hp))
              RetainLeaves = true } input |> ok

    let private canonicalRun (state, outcome, checkpoints) =
        canonical state, outcome, checkpoints |> List.map (fun (point, events) -> canonical point, events)

    let private canonicalExact (report: ExactReport) =
        let normalize (history: SearchHistory) =
            let path = { history.Path with FinalState = canonical history.Path.FinalState }
            let points = history.Checkpoints |> List.map (fun point -> { point with State = canonical point.State })
            { history with Path = path; Checkpoints = points }
        let leaves = report.Leaves |> List.map (fun leaf -> { leaf with History = Option.map normalize leaf.History })
        report.Summary, report.Attempts, report.ChoiceNodes, report.Splits, report.ErrorMessages, leaves,
        (report.AttemptLimitReached, report.SplitLimitReached, report.NodeLimitReached, report.MaxDepthReached)

    let private siblingCheck (input: Scenario) =
        let simulation = Scenario.prepare input |> ok
        match Scenario.advance simulation |> ok with
        | InputRequired decision ->
            let snapshot = canonical decision.Action.State
            let test selected =
                match Scenario.submit selected decision |> ok with
                | TurnAdvanced(next, events) -> canonical next.State, events
                | other -> failwithf "Unexpected branch output: %A" other
            let choices = Battle.enumerateChoices decision.Action |> Seq.truncate 2 |> Seq.toArray
            let left = test choices[0]
            if choices.Length = 2 then test choices[1] |> ignore
            require (test choices[0] = left && canonical decision.Action.State = snapshot) "Shared branch was mutated."
            choices.Length
        | _ -> 0

    let private timed iterations run =
        run () |> GC.KeepAlive
        Array.init 5 (fun _ ->
            let start = Stopwatch.GetTimestamp()
            let before = GC.GetAllocatedBytesForCurrentThread()
            for _ in 1 .. iterations do run () |> GC.KeepAlive
            {| ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
               allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |})

    let private observation (input: Scenario) ((state, outcome, checkpoints), exactRun: ExactReport) =
        let definitions =
            input.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit.DefinitionId) |> Map.ofList
        let project = Projection.state definitions input.Seed input.MaxTurns
        let node = Projection.obj [
            "state", project state
            "ending", Projection.outcome outcome
            "points", checkpoints |> Projection.array (fun (point, events) ->
                Projection.obj ["state", project point; "events", Projection.array Projection.event events
                                "rng", Projection.str (sprintf "%A" point.Random)])
            "attempts", Projection.str (string exactRun.Attempts)
            "leaves", exactRun.Leaves |> Projection.array (fun leaf ->
                Projection.obj [
                    "route", leaf.Route |> Projection.array Projection.label
                    "weight", Projection.rational leaf.Weight
                    "disposition", Projection.label leaf.Disposition
                    "history", leaf.History |> Projection.optional (fun history ->
                        Projection.obj [
                            "ending", Projection.label history.Path.End
                            "state", project history.Path.FinalState
                            "checkpoints", history.Checkpoints |> Projection.array (fun point ->
                                Projection.obj ["state", project point.State; "events", Projection.array Projection.event point.Events
                                                "rng", Projection.str (sprintf "%A" point.State.Random)])
                        ]) ])
        ]
        node

    let private runConfigured (input: Scenario) (request: JsonObject) =
        let cap = request["splits"].GetValue<int>()
        let cases = [|"baseline"; "units"; "status-record"; "statuses"; "mask"; "queue"; "combined"|]
        C10Mode.configure "baseline"
        let baseSeed = seeded input
        let baseExact = exact cap input
        let expectedSeed, expectedExact = canonicalRun baseSeed, canonicalExact baseExact
        let summary = baseExact.Summary.Value
        require (summary.Total = Rational.ofInt 1 && baseExact.ErrorMessages.IsEmpty) "Invalid Exact coverage."
        let raw = observation input (baseSeed, baseExact)
        let rows = cases |> Array.map (fun variant ->
            C10Mode.configure variant
            let seeds = [|input.Seed; 23UL; 39UL|]
            for seed in seeds do
                let world = { input with Seed = seed }
                let candidate = seeded world |> canonicalRun
                C10Mode.configure "baseline"
                let control = if seed = input.Seed then expectedSeed else seeded world |> canonicalRun
                require (candidate = control) (variant + " seeded divergence.")
                C10Mode.configure variant
            let branchCount = siblingCheck input
            let observed = exact cap input
            require (canonicalExact observed = expectedExact) (variant + " Exact divergence.")
            C10Mode.reset ()
            try
                C10Mode.counting <- true
                exact cap input |> GC.KeepAlive
            finally C10Mode.counting <- false
            {| variant = variant; siblingChoices = branchCount; exactOperations = C10Mode.counts ()
               instrumentedExactMs = C10Mode.milliseconds ()
               heapAfterBytes = GC.GetTotalMemory false
               seeded = timed 5 (fun () -> seeded input)
               exact = timed 2 (fun () -> exact cap input)
               canonical = timed 5 (fun () -> canonicalExact observed) |})
        C10Mode.configure "baseline"
        let ratio (value: Rational) = $"{value.Numerator}/{value.Denominator}"
        let _, _, points = expectedSeed
        let events = points |> List.collect snd
        let maxBurst =
            events |> List.fold (fun prior event ->
                match event with
                | SkillUsed trace -> max prior trace.Action.Choice.BurstLevel
                | _ -> prior) 0
        let metadata =
            {| seed = string input.Seed; units = input.Units.Length; turns = input.MaxTurns; maxSplits = cap
               attempts = baseExact.Attempts; splits = baseExact.Splits; leaves = baseExact.Leaves.Length
               unexplored = ratio summary.Unexplored; indeterminate = ratio summary.Indeterminate
               unquantifiedDamage = ratio summary.UnquantifiedDamageMass
               stableEvents = events.Length; maxBurst = maxBurst
               samples = rows |}
        Projection.obj ["metadata", JsonNode.Parse(JsonSerializer.Serialize metadata); "observation", raw]

    let run input request =
        try runConfigured input request
        finally
            C10Mode.counting <- false
            C10Mode.configure "baseline"
