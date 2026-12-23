namespace BattleLab.Content

open System
open System.Collections.Generic
open System.Diagnostics
open BattleLab.Engine

type InitialGaugeRequest =
    { Seed: uint64
      WinTeam: TeamId
      MaxSamples: int
      MaxSensitivity: int
      MaxMilliseconds: int option
      Stratify: bool
      Limits: SearchLimits
      Policies: PolicyBinding list
      Select: PolicyContext -> ActionChoice option }

[<RequireQualifiedAccess>]
type InitialGaugeOutcome =
    | Won | Lost | Draw | Unresolved | Error of string

type InitialGaugeTrial =
    { Seed: uint64
      BonusPoints: int list
      PredictedFirst: string option
      Turns: string list
      Outcome: InitialGaugeOutcome
      UnquantifiedContacts: int
      Nodes: int64 }

type InitialGaugeStratum =
    { Orders: string list list
      GridPoints: int
      Trials: InitialGaugeTrial list }

type InitialGaugeProbe =
    { Kind: string
      Trial: InitialGaugeTrial
      ChangedOrder: bool
      ChangedOutcome: bool }

type InitialGaugeReport =
    { Actors: string list
      ReversiblePairs: (string * string) list
      Strategy: string
      GridPoints: int
      ClassificationAssignments: int
      Strata: InitialGaugeStratum list
      WinMass: Rational
      LossMass: Rational
      DrawMass: Rational
      UnrunMass: Rational
      UnresolvedMass: Rational
      ErrorMass: Rational
      Sensitivity: InitialGaugeProbe list
      UnrunSensitivity: int
      ClassificationTime: TimeSpan
      SamplingTime: TimeSpan
      SensitivityTime: TimeSpan }

[<RequireQualifiedAccess>]
module InitialGaugeAnalysis =
    [<Literal>]
    let MaxParticipants = 8

    let private size = InitialGaugeGrid.size
    let private maxBonus = size - 1
    let private levels = [|0 .. maxBonus|]
    let private zero = Rational.ofInt 0

    type private Actor =
        { Id: string
          Index: int
          Gauge: Rational
          Speed: Rational }

    type private Bucket =
        { Order: int list list
          Count: int
          Pick: int array -> (int -> int) -> unit }
        member bucket.Representative count =
            let bonuses = Array.zeroCreate count
            bucket.Pick bonuses (fun _ -> 0)
            bonuses

    let private ranks (actors: Actor array) =
        let options =
            [| for actor in actors do
                for bonus in levels do
                    let gauge = Rational.add actor.Gauge (Rational.ofInt bonus)
                    let time = GaugeSchedule.timeUntilReady actor.Speed gauge
                    // A positive ready time implies exactly 100 AG at that time.
                    let overflow = if time = zero then Rational.subtract gauge (Rational.ofInt 100) else zero
                    yield actor, bonus, time, overflow |]
        options |> Array.sortInPlaceWith (fun (a, _, t, g) (b, _, u, h) ->
            let time = Rational.compare t u
            if time <> 0 then time
            else
                let gauge = Rational.compare h g
                if gauge <> 0 then gauge
                else
                    let speed = Rational.compare b.Speed a.Speed
                    if speed <> 0 then speed else compare a.Index b.Index)
        let ranks = Array2D.zeroCreate actors.Length size
        options |> Array.iteri (fun rank (actor, bonus, _, _) -> ranks[actor.Index, bonus] <- rank)
        ranks

    let private pairsAndGroups count (rank: int[,]) =
        let connected = Array.init count id
        let pairs =
            [ for a in 0 .. count - 1 do
                for b in a + 1 .. count - 1 do
                    if rank[a, maxBonus] < rank[b, 0] && rank[b, maxBonus] < rank[a, 0] then
                        let fromGroup, toGroup = connected[b], connected[a]
                        for i in 0 .. count - 1 do
                            if connected[i] = fromGroup then connected[i] <- toGroup
                        yield a, b ]
        let groups = [|0 .. count - 1|] |> Array.groupBy (fun i -> connected[i]) |> Array.map snd
        pairs, groups |> Array.filter (fun group -> group.Length > 1)

    let private groupOrders (rank: int[,]) (group: int array) =
        let cells = Dictionary<int list, ResizeArray<int>>()
        let bonuses = Array.zeroCreate group.Length
        let count = pown size group.Length
        for cell in 0 .. count - 1 do
            for i in 0 .. group.Length - 1 do
                bonuses[i] <- cell / pown size i % size
            let order = Array.init group.Length id |> Array.sortBy (fun i -> rank[group[i], bonuses[i]])
            let key = order |> Array.map (fun i -> group[i]) |> Array.toList
            match cells.TryGetValue key with
            | true, rows -> rows.Add cell
            | false, _ -> cells.Add(key, ResizeArray [cell])
        cells |> Seq.sortBy (fun row -> row.Value[0]) |> Seq.map (fun row ->
            { Order = [row.Key]; Count = row.Value.Count
              Pick = fun bonuses pick ->
                let cell = row.Value[pick row.Value.Count]
                for i in 0 .. group.Length - 1 do
                    bonuses[group[i]] <- cell / pown size i % size }) |> Seq.toArray

    let private firstActors count (rank: int[,]) =
        [| for first in 0 .. count - 1 do
            let choices =
                levels |> Array.map (fun bonus ->
                    let allowed = Array.init count (fun i ->
                        if i = first then [|bonus|]
                        else levels |> Array.filter (fun other -> rank[first, bonus] < rank[i, other]))
                    allowed, (allowed |> Array.fold (fun n range -> n * range.Length) 1))
                |> Array.filter (snd >> ((<) 0))
            let mass = choices |> Array.sumBy snd
            if mass > 0 then
                yield
                    { Order = [[first]]; Count = mass
                      Pick = fun bonuses pick ->
                        let mutable ticket = pick mass
                        let mutable index = 0
                        while ticket >= snd choices[index] do
                            ticket <- ticket - snd choices[index]
                            index <- index + 1
                        let allowed = fst choices[index]
                        for i in 0 .. count - 1 do
                            bonuses[i] <- allowed[i][pick allowed[i].Length] } |]

    let private classify budget count rank (groups: int array array) =
        let upper = groups |> Array.fold (fun n group -> n * List.fold (*) 1 [1 .. group.Length]) 1
        let assignments = groups |> Array.sumBy (fun group -> pown size group.Length)
        // Bound both the number of conditional samples needed and the work used
        // to distinguish full orders. First-actor counting uses only local ranges.
        if upper > budget / 2 || assignments > budget * size * count then
            "first_actor", count * size, firstActors count rank
        else
            let grouped = groups |> Array.collect id |> Set.ofArray
            let free = [|0 .. count - 1|] |> Array.filter (fun i -> not (grouped.Contains i))
            let combine prior (group: int array) =
                let orders = groupOrders rank group
                [| for left in prior do
                    for right in orders do
                        yield
                            { Order = left.Order @ right.Order; Count = left.Count * right.Count
                              Pick = fun bonuses pick -> left.Pick bonuses pick; right.Pick bonuses pick } |]
            let initial =
                { Order = []; Count = pown size free.Length
                  Pick = fun bonuses pick -> for i in free do bonuses[i] <- pick size }
            "group_orders", assignments, Array.fold combine [|initial|] groups

    let private trial (request: InitialGaugeRequest) observe seed predicted simulation =
        let mutable outcome = InitialGaugeOutcome.Unresolved
        let mutable turns = []
        let mutable unquantified = 0
        let inspect (history: SearchHistory) =
            turns <- history.Checkpoints |> List.collect (fun point ->
                point.Events |> List.choose (function TurnAcquired turn -> Some turn.ActorId | _ -> None))
            unquantified <- history.Path.DamageCoverage.UnquantifiedContacts
            outcome <-
                match unquantified, history.Path.End with
                | 0, PathEnd.BattleFinished (Victory team) when team = request.WinTeam -> InitialGaugeOutcome.Won
                | 0, PathEnd.BattleFinished (Victory _) -> InitialGaugeOutcome.Lost
                | 0, PathEnd.BattleFinished Draw -> InitialGaugeOutcome.Draw
                | _ -> InitialGaugeOutcome.Unresolved
            observe outcome history
        let mutable bonuses = []
        let result =
            simulation |> Result.bind (fun (prepared: Simulation) ->
                bonuses <- prepared.InitialEvents |> List.choose (function InitialGaugeRolled(id, points, _) -> Some(id, points) | _ -> None)
                let settings = { SearchSettings.Default with Policies = request.Policies }
                Search.visitSelecting (Some request.Select) settings inspect inspect request.Limits (SearchStart.Simulation prepared)
                |> Result.mapError (sprintf "%A"))
        let nodes =
            match result with
            | Ok stats -> stats.VisitedNodes
            | Error message -> outcome <- InitialGaugeOutcome.Error message; 0L
        { Seed = seed; BonusPoints = []; PredictedFirst = predicted; Turns = turns; Outcome = outcome
          UnquantifiedContacts = unquantified; Nodes = nodes }, Map.ofList bonuses

    let private sensitivity request hasTime count pairs (buckets: Bucket array) run =
        let results = ResizeArray<InitialGaugeProbe>()
        let seen = HashSet<int list>()
        let mutable skipped = 0
        let mutable baseline: InitialGaugeTrial option = None
        let probe kind (bonus: int array) =
            if seen.Add(Array.toList bonus) then
                if results.Count >= request.MaxSensitivity || not (hasTime ()) then skipped <- skipped + 1
                else
                    let value = run bonus
                    let known = function
                        | InitialGaugeOutcome.Won | InitialGaugeOutcome.Lost | InitialGaugeOutcome.Draw -> true
                        | _ -> false
                    results.Add
                        { Kind = kind; Trial = value
                          ChangedOrder = baseline |> Option.exists (fun b -> b.Turns <> value.Turns)
                          ChangedOutcome = baseline |> Option.exists (fun b ->
                              known b.Outcome && known value.Outcome && b.Outcome <> value.Outcome) }
                    if baseline.IsNone then baseline <- Some value
        let single i value = Array.init count (fun j -> if i = j then value else 0)
        if request.MaxSensitivity > 0 then
            probe "baseline_off" (Array.zeroCreate count)
            for i in 0 .. count - 1 do probe "single_max" (single i maxBonus)
            for row in buckets |> Array.sortBy _.Count do
                probe "order_representative" (row.Representative count)
            let changed =
                results |> Seq.filter (fun p -> p.ChangedOutcome || p.ChangedOrder)
                |> Seq.map (fun probe -> probe.Trial.BonusPoints) |> Seq.toArray
            for bonus in changed do
                probe "combination_midpoint" (bonus |> List.map (fun value -> (value + 1) / 2) |> List.toArray)
            for level in [2; 3; 1; 4] do
                for i in 0 .. count - 1 do probe "single_interior" (single i level)
            for a, b in pairs do
                for level in [2; 3; 1; 4] do
                    probe "pair_interior" (Array.init count (fun i -> if i = a || i = b then level else 0))
        List.ofSeq results, skipped

    let runObserving observe (request: InitialGaugeRequest) (scenario: Scenario) =
        let timer = Stopwatch.StartNew()
        let hasTime () = request.MaxMilliseconds |> Option.forall (fun ms -> timer.Elapsed.TotalMilliseconds < float ms)
        if scenario.Units.Length > MaxParticipants then Error $"Initial gauge analysis supports at most {MaxParticipants} units."
        elif not scenario.RandomizeInitialGauge then Error "Initial gauge analysis requires initial_gauge_random on."
        elif request.MaxSamples < 1 || request.MaxSamples > 4096 || request.MaxSensitivity < 0 || request.MaxSensitivity > 256
             || Option.exists (fun ms -> ms < 1) request.MaxMilliseconds then Error "Invalid initial gauge analysis budget."
        elif not (scenario.Units |> List.exists (fun unit -> unit.Input.Participant.Team = request.WinTeam)) then Error "Unknown win team."
        else
            Scenario.build scenario |> Result.map (fun initial ->
                let state = initial.State
                let actors =
                    state.Order |> List.mapi (fun index id ->
                        let unit = state.Units[id]
                        { Id = id; Index = index; Gauge = unit.Gauge; Speed = EffectiveStats.value state unit SpeedStat })
                    |> List.toArray
                let count = actors.Length
                let grid = pown size count
                let rank = ranks actors
                let pairs, groups = pairsAndGroups count rank
                let actor i = actors[i].Id
                let strategy, assignments, buckets =
                    if request.Stratify && not (Array.isEmpty groups) then classify request.MaxSamples count rank groups
                    else "seed", 0, [|{ Order = []; Count = grid; Pick = fun _ _ -> () }|]
                // A single layer has the original distribution. Forcing its draws
                // adds work without changing the sampling allocation.
                let useSeed = buckets.Length = 1
                let strategy = if request.Stratify && useSeed then "seed_single_layer" else strategy
                let classified = timer.Elapsed
                let rows = buckets |> Array.map (fun _ -> ResizeArray<InitialGaugeTrial>())
                let indices = Array.init buckets.Length id |> Array.sortBy (fun i -> -buckets[i].Count, i)
                let mutable sampleRandom = BattleRandom.initialize (request.Seed ^^^ 0xD1B54A32D192ED03UL)
                let mutable seedRandom = BattleRandom.initialize request.Seed
                let pick (bound: int) =
                    let value, next = BattleRandom.sampleBelow (bigint bound) sampleRandom
                    sampleRandom <- next
                    int value
                let predict (bonuses: int array) =
                    if bonuses.Length <> count then None
                    else Some(actor ([0 .. count - 1] |> List.minBy (fun i -> rank[i, bonuses[i]])))
                let prepare seed mode = Scenario.enterWithInitialGauge seed mode initial
                let byId (bonus: int array) = actors |> Array.map (fun a -> a.Id, bonus[a.Index]) |> Map.ofArray
                let sample i =
                    let seed, next = BattleRandom.next seedRandom
                    seedRandom <- next
                    let forced = if useSeed then None else Some(Array.zeroCreate count)
                    forced |> Option.iter (fun bonus -> buckets[i].Pick bonus pick)
                    let mode = forced |> Option.map (fun bonus -> Choice2Of2(byId bonus, true)) |> Option.defaultValue (Choice1Of2 true)
                    let mutable witness = None
                    let inspect outcome history =
                        match outcome with
                        | InitialGaugeOutcome.Won | InitialGaugeOutcome.Lost -> witness <- Some history
                        | _ -> ()
                    let result, rolled = trial request inspect seed None (prepare seed mode)
                    let bonus =
                        match forced with
                        | Some values -> values
                        | None when rolled.Count = count -> actors |> Array.map (fun a -> rolled[a.Id])
                        | None -> [||]
                    let result = { result with BonusPoints = Array.toList bonus; PredictedFirst = predict bonus }
                    rows[i].Add result
                    witness |> Option.iter (observe (actors |> Array.map _.Id |> Array.toList) result)
                let queue = PriorityQueue<int, float * int>()
                let insert i =
                    let n = rows[i].Count
                    let priority = if n = 0 then -2.0 elif n = 1 then -1.0 else -float buckets[i].Count / float grid / float n
                    queue.Enqueue(i, (priority, Array.IndexOf(indices, i)))
                for i in indices do insert i
                let mutable executed = 0
                while executed < request.MaxSamples && hasTime () do
                    let i = queue.Dequeue()
                    sample i
                    executed <- executed + 1
                    insert i
                let sampled = timer.Elapsed
                let probe bonus =
                    let result, _ = trial request (fun _ _ -> ()) request.Seed (predict bonus) (prepare request.Seed (Choice2Of2(byId bonus, false)))
                    { result with BonusPoints = Array.toList bonus }
                let representatives =
                    if useSeed && request.MaxSensitivity > count + 1 then
                        firstActors count rank
                    else buckets
                let probes, skipped = sensitivity request hasTime count pairs representatives probe
                let strata =
                    buckets |> Array.mapi (fun i bucket ->
                        { Orders = bucket.Order |> List.map (List.map actor)
                          GridPoints = bucket.Count; Trials = List.ofSeq rows[i] }) |> Array.toList
                let mass predicate =
                    strata |> List.fold (fun sum layer ->
                        let trials = layer.Trials
                        let hits =
                            if trials.IsEmpty then (if predicate None then 1 else 0)
                            else trials |> List.sumBy (fun t -> if predicate (Some t.Outcome) then 1 else 0)
                        let fraction = Rational.tryCreate (bigint layer.GridPoints * bigint hits) (bigint grid * bigint (max 1 trials.Length))
                        Rational.add sum fraction.Value) zero
                { Actors = actors |> Array.map _.Id |> Array.toList
                  ReversiblePairs = pairs |> List.map (fun (a, b) -> actor a, actor b)
                  Strategy = strategy; GridPoints = grid; ClassificationAssignments = assignments; Strata = strata
                  WinMass = mass ((=) (Some InitialGaugeOutcome.Won)); LossMass = mass ((=) (Some InitialGaugeOutcome.Lost))
                  DrawMass = mass ((=) (Some InitialGaugeOutcome.Draw)); UnrunMass = mass Option.isNone
                  UnresolvedMass = mass ((=) (Some InitialGaugeOutcome.Unresolved))
                  ErrorMass = mass (function Some (InitialGaugeOutcome.Error _) -> true | _ -> false)
                  Sensitivity = probes; UnrunSensitivity = skipped
                  ClassificationTime = classified; SamplingTime = sampled - classified; SensitivityTime = timer.Elapsed - sampled })

    let run request scenario = runObserving (fun _ _ _ -> ()) request scenario
