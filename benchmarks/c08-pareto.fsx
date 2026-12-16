#r "FParsecCS.dll"
#r "FParsec.dll"
#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"
#r "BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Runtime

type Candidate = { Attack: int; Front: bool; Gear: bool }
type Interval = { Low: float; Point: float; High: float }
let ok = function Ok data -> data | Error error -> failwithf "%A" error
let number (value: Rational) = float value.Numerator / float value.Denominator
let exactPoint value = { Low = value; Point = value; High = value }
let directions = [|1.; 1.; 1.; -1.|]
let oriented direction interval =
    if direction = 1. then interval else { Low = -interval.High; Point = -interval.Point; High = -interval.Low }
let dominates (left: float array) (right: float array) =
    Array.forall2 (>=) left right && Array.exists2 (>) left right
let relation (left: Interval array) (right: Interval array) =
    if dominates (Array.map _.Low left) (Array.map _.High right) then "certain"
    elif dominates (Array.map _.Point left) (Array.map _.Point right) then "provisional"
    else "incomparable"
let frontier (rows: (int * float array) array) =
    rows |> Array.filter (fun (id, vector) ->
        rows |> Array.forall (fun (other, rival) -> other = id || not (dominates rival vector))) |> Array.map fst
let weighted weights (rows: (int * float array) array) =
    let score vector = Array.map2 (*) weights vector |> Array.sum
    rows |> Array.maxBy (snd >> score) |> fst

let nonConvex = [|0, [|10.; 0.|]; 1, [|4.; 4.|]; 2, [|0.; 10.|]|]
let weightGrid = [| for x in 0 .. 100 -> [|float x / 100.; 1. - float x / 100.|] |]
let weightedWitness = weightGrid |> Array.map (fun weights -> weighted weights nonConvex) |> Array.distinct
assert (frontier nonConvex = [|0; 1; 2|] && not (Array.contains 1 weightedWitness))
let uncertain = [|{ Low = 0.4; Point = 0.7; High = 1. }|]
let observed = [|exactPoint 0.6|]
assert (relation uncertain observed = "provisional" && relation observed uncertain = "incomparable")
assert (relation [|exactPoint 0.8|] observed = "certain")

let source seed candidate =
    let hp, risk = if candidate.Front then 100, 50 else 75, 5
    let gear = if candidate.Gear then "(equipment booster)" else ""
    $"""(status tuned)
    (equipment booster (passive (trigger boost entered_battle owner 1 (targets self (apply tuned)))))
    (unit attacker (stats (speed 100) (max_hp {hp}) (attack {candidate.Attack}))
      (skill attack (input_targets enemies 1)
        (effect harm (each chosen (chance 50%%
          (damage (+ (stat actor attack) (if (has_status actor tuned) 20 0)))
          (damage (/ (stat actor attack) 2)))))
        (effect exposed (targets self (damage {risk})))))
    (unit defender (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
    (scenario (seed {seed}) (max_turns 1) (fighter a attacker blue (gauge 101) {gear})
      (fighter b defender red) (act a attack b))"""

let runtime = RuntimeSession()
let sample (seed: uint64) candidate =
    let request = JsonSerializer.Serialize {| op = "batch"; documents = [|{| file = "pareto.battle"; source = source seed candidate |}|] |}
    let reply = JsonNode.Parse(runtime.Handle request)
    if not (reply["ok"].GetValue<bool>()) then failwith (reply.ToJsonString())
    let data = reply["data"]
    let state = data["state"]
    let units = state["units"].AsArray() |> Seq.toArray
    let hp (unit: JsonNode) = unit["hp"].GetValue<int>()
    let targetHp = hp units[1]
    [| (if targetHp = 0 then 1. else 0.); 1. - float targetHp / 100.; float (hp units[0]) / 100.;
       (if candidate.Gear then 1. else 0.) |]

let exact maxSplits candidate =
    let scenario = Dsl.load "pareto.battle" (source 0UL candidate) |> ok
    let active (point: EvaluationContext) = point.State.Units["b"].IsDead
    let result = ExactAnalysis.run
                    { Settings = SearchSettings.Default; Mode = ExactMode.Single (fun context -> Seq.tryHead context.Choices)
                      Limits = { MaxDepth = 1; MaxNodes = Some 64 }
                      Budget = { MaxAttempts = Some 32; MaxSplits = Some maxSplits }
                      Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = active }
                      Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = true } scenario |> ok
    let summary = result.Summary.Value
    let available = result.Leaves |> List.choose (fun branch ->
        match branch.Disposition, branch.History with
        | (ExactDisposition.Succeeded _ | ExactDisposition.Failed _), Some history ->
            let units = history.Path.FinalState.Units
            let hp = units["b"].Hp
            Some(number branch.Weight, [|(if hp = 0 then 1. else 0.); 1. - float hp / 100.; float units["a"].Hp / 100.|])
        | _ -> None)
    let missing = number summary.Unexplored + number summary.Indeterminate + number summary.Error
    if number summary.Total <> 1. || (available |> List.sumBy fst) + missing <> 1. then failwith "Incomplete mass accounting."
    let axes = Array.init 3 (fun axis ->
        let low = available |> List.sumBy (fun (mass, vector) -> mass * vector[axis])
        { Low = low; Point = low + missing / 2.; High = low + missing })
    Array.append axes [|exactPoint (if candidate.Gear then 1. else 0.)|], missing, result.Attempts

let measure run =
    let before = GC.GetAllocatedBytesForCurrentThread()
    let timer = Stopwatch.StartNew()
    let data = run ()
    timer.Stop()
    data, timer.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before

let pool = [| for attack in [60; 80; 100; 120; 140; 160; 180; 200] do
                 for front in [true; false] do
                     for gear in [false; true] do yield { Attack = attack; Front = front; Gear = gear } |]
// Hard constraint belongs outside dominance. Changing it changes who enters the objective comparison.
let eligible limit = pool |> Array.indexed |> Array.filter (fun (_, candidate) -> not candidate.Gear || limit = 1)
sample 42UL pool[0] |> ignore
exact 1 pool[0] |> ignore
let repeats, confidence = 24, 0.95
let seedGenerator = Random 20261216
let seeds = Array.init repeats (fun _ -> uint64 (seedGenerator.NextInt64()) * 2UL + uint64 (seedGenerator.Next 2))
let (rows, exactMs, exactBytes) = measure (fun () -> eligible 1 |> Array.map (fun (id, candidate) ->
    let known, missing, attempts = exact 1 candidate
    if missing <> 0. then failwith "Exact reference is incomplete."
    let bounded, unknown, limitedAttempts = exact 0 candidate
    if unknown <> 1. then failwith "Expected unobserved coin branch."
    id, candidate, known, bounded, attempts, limitedAttempts))
let (samples, seedMs, seedBytes) = measure (fun () -> rows |> Array.map (fun (id, candidate, expected, _, _, _) ->
    let observations = seeds |> Array.map (fun seed -> sample seed candidate)
    let radius = sqrt (log (2. * float (pool.Length * 3) / (1. - confidence)) / (2. * float repeats))
    let estimates = Array.init 4 (fun axis ->
        let mean = observations |> Array.averageBy (fun vector -> vector[axis])
        if axis = 3 then exactPoint mean else { Low = max 0. (mean - radius); Point = mean; High = min 1. (mean + radius) })
    if observations |> Array.exists (fun vector -> vector[2] <> expected[2].Point || vector[3] <> expected[3].Point) then
        failwith "Runtime Seed and Exact deterministic axes differ."
    {| id = id; observations = observations; estimates = estimates |}))

let experiments =
    [| for count in [8; 16; 32] do
        for axes in [2; 3; 4] do
         for maximumGear in [0; 1] do
          let chosen = eligible maximumGear |> Array.map fst |> Set.ofArray
          let vectors = rows |> Array.choose (fun (id, _, values, _, _, _) ->
              if id < count && chosen.Contains id then
                  Some(id, Array.map2 oriented directions values |> Array.take axes |> Array.map _.Point)
              else None)
          let (reference, comparisonMs, comparisonBytes) = measure (fun () -> frontier vectors)
          let inverted = vectors |> Array.map (fun (id, values) -> id, values |> Array.mapi (fun axis x -> if axis = 0 then -x else x))
          for budget in [min vectors.Length 4; vectors.Length] |> List.distinct do
            let available = vectors |> Array.take budget
            let single = [| weighted (Array.init axes (fun axis -> if axis = 0 then 1. else 0.)) available |]
            let scores = [| for emphasis in 0 .. axes - 1 do
                                let weights = Array.init axes (fun axis -> if axis = emphasis then 4. else 1.)
                                yield weighted weights available |] |> Array.distinct
            let found = frontier available
            let recall ids = float (Array.filter (fun id -> Array.contains id ids) reference |> Array.length) / float reference.Length
            if budget = vectors.Length && found <> reference then failwith "Exhaustive frontier mismatch."
            yield {| candidates = vectors.Length; axes = axes; maximumGear = maximumGear; budget = budget
                     reference = reference; inverted = frontier inverted; single = single; weighted = scores; pareto = found
                     recall = [|recall single; recall scores; recall found|]; comparisonMs = comparisonMs; comparisonBytes = comparisonBytes |} |]

let output = {| environment = RuntimeInformation.FrameworkDescription + " " + RuntimeInformation.OSDescription
                referenceMain = "e547d2f99860e117ea41072a35a9d5e418500e12"
                measurements = {| exactMs = exactMs; exactBytes = exactBytes; seedMs = seedMs; seedBytes = seedBytes
                                  runtimeCalls = samples.Length * repeats; exactEvaluations = 2 * rows.Length |}
                candidates = rows |> Array.map (fun (id, candidate, values, bounds, attempts, limitedAttempts) ->
                    {| id = id; input = candidate; exact = values; limited = bounds; attempts = attempts; limitedAttempts = limitedAttempts |})
                seedSamples = samples; seedInputs = Array.map string seeds; confidence = confidence
                nonConvex = {| reference = frontier nonConvex; weighted = weightedWitness |}; experiments = experiments |}
let path = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c08-pareto.json"
File.WriteAllText(path, JsonSerializer.Serialize(output, JsonSerializerOptions(WriteIndented = true)))
printfn "C08: %d candidates, %d Runtime evaluations, %d comparisons" rows.Length (samples.Length * repeats) experiments.Length
