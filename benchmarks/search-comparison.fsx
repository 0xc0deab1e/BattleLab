#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Collections.Generic
open System.Diagnostics
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let file = IO.Path.Combine(__SOURCE_DIRECTORY__, "../examples/analysis/expectiminimax-pvp.battle")
let scenario = Dsl.load file (IO.File.ReadAllText file) |> ok
let metric (checkpoint: EvaluationContext) = decimal checkpoint.State.Units["a"].ActionPoints
let objective = { Direction = OptimizationDirection.Maximize; Metric = metric }
let request : ExpectiminimaxRequest =
    { Settings = SearchSettings.Default
      Roles = [ { Scope = PolicyScope.Team "blue"; Role = RolePolicy.Max }; { Scope = PolicyScope.Team "red"; Role = RolePolicy.Min } ]
      Other = (fun view -> Seq.tryHead view.Choices); Limits = { MaxDepth = 2; MaxNodes = Some 100 }
      Budget = { MaxAttempts = Some 100; MaxSplits = Some 30 }
      Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
      Constraints = []; Purpose = ExpectimaxPurpose.Metric(objective, 0m, 0m, Some(0m, 100m)) }
let reference = Expectiminimax.run request scenario |> ok
assert (reference.IsProvenOptimal && reference.OptimalValue = Some(Rational.ofInt 60))
let fixedOpponent =
    { Settings = request.Settings; Optimize = PolicyScope.Team "blue"; Other = request.Other
      Limits = request.Limits; Budget = request.Budget; Goal = request.Goal
      Constraints = []; Purpose = request.Purpose }
let expected = Expectimax.run fixedOpponent scenario |> ok
assert (expected.OptimalValue = Some(Rational.ofInt 100))
let seeded = Search.run request.Limits (Scenario.prepare scenario |> ok) |> ok
assert seeded.IsComplete

type Tree =
    | Leaf of decimal
    | Max of Tree list
    | Min of Tree list
    | Chance of (decimal * Tree) list

let rec freeze node =
    match node.Step with
    | ExpectimaxStep.Terminal leaf ->
        match leaf.Disposition with
        | ExactDisposition.Succeeded value -> Leaf value
        | disposition -> failwithf "Unresolved outcome %A" disposition
    | ExpectimaxStep.Chance(_, children) ->
        Chance(children |> List.map (fun (_, weight, child) ->
            decimal weight.Numerator / decimal weight.Denominator, freeze child))
    | ExpectimaxStep.Decision point ->
        let children = point.Candidates |> List.map (snd >> freeze)
        match point.Role with
        | DecisionRole.Max -> Max children
        | DecisionRole.Min -> Min children
        | DecisionRole.Fixed -> point.Candidates |> List.find (fst >> (=) point.Selected) |> snd |> freeze

let tree = freeze reference.Root
let evaluate visit = function
    | Leaf reward -> reward
    | Max nodes -> nodes |> List.map visit |> List.max
    | Min nodes -> nodes |> List.map visit |> List.min
    | Chance nodes -> nodes |> List.sumBy (fun (weight, node) -> weight * visit node)

let dfs memo root =
    let mutable visits = 0
    let cache = Dictionary<Tree, decimal>()
    let rec walk node =
        match cache.TryGetValue node with
        | true, result -> result
        | _ ->
            visits <- visits + 1
            let result = evaluate walk node
            if memo then cache[node] <- result
            result
    let result = walk root
    result, visits

let bfs root =
    let pending = Queue<int * Tree>()
    let reverse = ResizeArray<unit -> unit>()
    let values = Dictionary<int, decimal>()
    let mutable next = 1
    let enqueue tree =
        let id = next
        next <- next + 1
        pending.Enqueue(id, tree)
        id
    pending.Enqueue(0, root)
    while pending.Count > 0 do
        let id, node = pending.Dequeue()
        let children = function
            | Leaf _ -> []
            | Max items | Min items -> items
            | Chance items -> List.map snd items
        let ids = children node |> List.map enqueue
        reverse.Add(fun () ->
            let mutable index = 0
            values[id] <- evaluate (fun _ -> let value = values[ids[index]] in index <- index + 1; value) node)
    for i = reverse.Count - 1 downto 0 do reverse[i] ()
    values[0], reverse.Count

let rec modal = function
    | Chance children -> children |> List.maxBy fst |> snd |> modal
    | Max nodes -> Max(List.map modal nodes)
    | Min nodes -> Min(List.map modal nodes)
    | leaf -> leaf

let alphaBeta root =
    let mutable visits = 0
    let rec solve alpha beta node =
        visits <- visits + 1
        match node with
        | Leaf result -> result
        | Max nodes ->
            let rec loop best = function
                | child :: rest when best < beta -> loop (max best (solve (max alpha best) beta child)) rest
                | _ -> best
            loop Decimal.MinValue nodes
        | Min nodes ->
            let rec loop best = function
                | child :: rest when alpha < best -> loop (min best (solve alpha (min beta best) child)) rest
                | _ -> best
            loop Decimal.MaxValue nodes
        | Chance _ -> invalidOp "Alpha-beta only accepts deterministic branches."
    solve Decimal.MinValue Decimal.MaxValue root, visits

let bounded root =
    // Within this fixed two-decision tree, every terminal payoff is in [0, 100].
    let mutable visits = 0
    let rec upper cutoff node =
        visits <- visits + 1
        match node with
        | Min nodes ->
            let rec loop best = function
                | child :: rest when best > cutoff -> loop (min best (upper cutoff child)) rest
                | _ -> best
            loop 100m nodes
        | Chance nodes ->
            let rec loop sum mass = function
                | (weight, child) :: rest when sum + mass * 100m > cutoff ->
                    loop (sum + weight * upper -1m child) (mass - weight) rest
                | _ -> sum + mass * 100m
            loop 0m 1m nodes
        | Max nodes -> nodes |> List.rev |> List.fold (fun best child -> max best (upper best child)) 0m
        | Leaf result -> result
    upper -1m root, visits

let monteCarlo rollouts seed root =
    let rng = Random seed
    let table = Dictionary<Tree, int * float>()
    let read node = match table.TryGetValue node with true, stats -> stats | _ -> 0, 0.
    let mutable visits = 0
    let pick sign parent children =
        let count, _ = read parent
        children |> List.maxBy (fun child ->
            let n, sum = read child
            if n = 0 then Double.PositiveInfinity
            else sign * (sum / float n) / 100. + sqrt (2. * log (float (max 1 count)) / float n))
    let rec sample node =
        visits <- visits + 1
        let reward =
            match node with
            | Leaf value -> float value
            | Max nodes -> sample (pick 1. node nodes)
            | Min nodes -> sample (pick -1. node nodes)
            | Chance nodes ->
                let draw = decimal (rng.NextDouble())
                let rec choose remaining = function
                    | [_, child] -> child
                    | (weight, child) :: _ when remaining < weight -> child
                    | (weight, _) :: rest -> choose (remaining - weight) rest
                    | [] -> failwith "Expected chance outcomes."
                sample (choose draw nodes)
        let n, sum = read node
        table[node] <- n + 1, sum + reward
        reward
    for _ in 1 .. rollouts do sample root |> ignore
    let average node = let n, sum = read node in if n = 0 then 0. else sum / float n
    match root with
    | Max nodes ->
        let best = nodes |> List.maxBy average
        let risky = nodes |> List.minBy (fst << dfs false)
        decimal (average best), fst (dfs false best), decimal (average risky), fst (dfs false risky), visits
    | _ -> failwith "Expected a root action decision."

let (exact, _) = dfs false tree
assert (exact = 60m && fst (bfs tree) = exact && fst (dfs true tree) = exact && fst (bounded tree) = exact)
let deterministic = modal tree
assert (fst (alphaBeta deterministic) = fst (dfs false deterministic))
let beam =
    match reference.Root.Step with
    | ExpectimaxStep.Decision point ->
        // Width one: estimate an action by attacker AP at the next decision, ahead of the defender.
        let optimistic (_, child) =
            match child.Step with
            | ExpectimaxStep.Decision reply -> reply.State.Units["a"].ActionPoints
            | _ -> 0
        point.Candidates |> List.maxBy optimistic |> snd |> freeze
    | _ -> failwith "Expected root choices."
let report label run =
    let result, visits = run ()
    for _ in 1 .. 1000 do run () |> ignore
    let times = Array.init 7 (fun _ ->
        let start = Stopwatch.GetTimestamp()
        for _ in 1 .. 1000 do run () |> ignore
        Stopwatch.GetElapsedTime(start).TotalMicroseconds / 1000.) |> Array.sort
    printfn "%s payoff=%M nodes=%d median=%.3fus range=%.3f–%.3fus" label result visits times[3] times[0] times[6]
report "Exact DFS" (fun () -> dfs false tree)
report "Exact BFS" (fun () -> bfs tree)
report "Exact DFS with transpositions" (fun () -> dfs true tree)
report "Bounded exact" (fun () -> bounded tree)
report "Width-one root beam" (fun () -> dfs false beam)
report "Deterministic modal DFS" (fun () -> dfs false deterministic)
report "Deterministic modal alpha-beta" (fun () -> alphaBeta deterministic)
for budget in [16; 64; 512] do
    let estimate, actual, riskyEstimate, riskyActual, nodes = monteCarlo budget 17 tree
    let times = Array.init 7 (fun _ ->
        let clock = Stopwatch.StartNew()
        monteCarlo budget 17 tree |> ignore
        clock.Elapsed.TotalMilliseconds) |> Array.sort
    printfn "MCTS rollouts=%d estimate=%.4M true=%M risky-error=%.4M regret=%M nodes=%d median=%.3fms"
        budget estimate actual (abs (riskyEstimate-riskyActual)) (exact-actual) nodes times[3]
printfn "Reference choices=%d random splits=%d Seed-path nodes=%d fixed-opponent value=%A"
    reference.Statistics.ChoiceNodes reference.Statistics.Splits seeded.VisitedNodes expected.OptimalValue

if fsi.CommandLineArgs.Length = 2 then
    use data = JsonDocument.Parse(IO.File.ReadAllText fsi.CommandLineArgs[1])
    let result = data.RootElement
    let original = result.GetProperty("input").GetProperty("objective")
    assert (original.GetProperty("kind").GetString() = "attack")
    let rows =
        result.GetProperty("candidates").EnumerateArray() |> Seq.indexed |> Seq.map (fun (index, row) ->
            let objective = row.GetProperty("objective")
            let attack = Decimal.Parse(objective.GetProperty("numerator").GetString()) /
                         Decimal.Parse(objective.GetProperty("denominator").GetString())
            index, attack, row) |> Seq.toArray
    let passes (_, _, row: JsonElement) =
        match row.GetProperty("verdict").GetString() with
        | "success" -> true
        | "failure" | "constraint_excluded" -> false
        | status -> failwithf "Incomplete gear oracle (%s)" status
    let order (index, attack, _) = -attack, index
    let exhaustive = rows |> Array.filter passes |> Array.sortBy order
    let best, _, _ = exhaustive[0]
    assert (rows.Length = result.GetProperty("legalAssignments").GetInt32())
    assert (result.GetProperty("isProvenOptimal").GetBoolean() && result.GetProperty("bestIndex").GetInt32() = best)
    let sorted = rows |> Array.sortBy order
    let boundedChecks = sorted |> Array.findIndex passes |> (+) 1
    let boundedBest, _, _ = sorted[boundedChecks - 1]
    assert (boundedBest = best)
    printfn "A5 oracle: %s raw tuples, %d legal, %d goal passes, %d/%d goal checks with exact assembled attack bound"
        (result.GetProperty("slotProduct").GetString()) rows.Length exhaustive.Length boundedChecks rows.Length
