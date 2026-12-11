#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Collections.Generic
open System.Diagnostics
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let fraction numerator denominator = Rational.tryCreate numerator denominator |> Option.get
let add (a: Rational) (b: Rational) = fraction (a.Numerator*b.Denominator + b.Numerator*a.Denominator) (a.Denominator*b.Denominator)
let subtract (a: Rational) (b: Rational) = fraction (a.Numerator*b.Denominator - b.Numerator*a.Denominator) (a.Denominator*b.Denominator)
let multiply (a: Rational) count = fraction (a.Numerator * bigint (count: int)) a.Denominator

let combatants =
    [ { Id = "a"; Name = "A"; Speed = 200m; InitialGauge = 0m }
      { Id = "b"; Name = "B"; Speed = 100m; InitialGauge = 0m } ]

let repeatPattern (comparer: IEqualityComparer<GaugeSnapshot list>) limit =
    let seen = Dictionary<GaugeSnapshot list, int>(comparer)
    let trace = ResizeArray<Turn>()
    let mutable simulation = TurnSimulator.initialize combatants |> ok
    let initial = combatants |> List.map (fun actor -> { CombatantId = actor.Id; Gauge = Rational.ofDecimal actor.InitialGauge })
    let mutable cycle = None
    seen.Add(initial, 0)
    while trace.Count < limit && cycle.IsNone do
        let turn, next = TurnSimulator.step simulation |> ok
        trace.Add turn
        simulation <- next
        match seen.TryGetValue turn.After with
        | true, before -> cycle <- Some before
        | _ -> seen.Add(turn.After, trace.Count)
    trace.ToArray(), cycle

let collisions =
    { new IEqualityComparer<GaugeSnapshot list> with
        member _.GetHashCode _ = 0
        member _.Equals(a, b) = a = b }

let trace, start = repeatPattern HashIdentity.Structural 1000
let collidingTrace, collidingStart = repeatPattern collisions 1000
assert (trace = collidingTrace && start = collidingStart && start.IsSome)
let first = start.Value
let length = trace.Length - first
let period = subtract trace[trace.Length - 1].Time (if first = 0 then Rational.ofInt 0 else trace[first - 1].Time)
let fastTurn index =
    if index < first then trace[index]
    else
        let cycles, offset = (index - first) / length, (index - first) % length
        let template = trace[first + offset]
        { template with Number = int64 index + 1L; Time = add template.Time (multiply period cycles) }
let turns = 20000
let reference = TurnSimulator.simulate turns combatants |> ok |> List.toArray
assert (reference = Array.init turns fastTurn)
let stepMetrics count =
    TurnSimulator.simulate count combatants |> ok |> List.countBy _.ActorId |> Map.ofList
let rewindMetrics count =
    let repeated = max 0 (count - first)
    let cycles, leftover = repeated / length, repeated % length
    trace |> Array.indexed |> Array.fold (fun totals (index, event) ->
        let contribution =
            if index < first then (if index < count then 1 else 0)
            else cycles + (if index - first < leftover then 1 else 0)
        if contribution = 0 then totals
        else Map.change event.ActorId (fun before -> Some(defaultArg before 0 + contribution)) totals) Map.empty
for count in [0; 1; 2; 3; 7; 32; turns] do assert (stepMetrics count = rewindMetrics count)

// A metric suffices to cache this terminal query. Other goals need an appropriate key.
let path = IO.Path.Combine(__SOURCE_DIRECTORY__, "../examples/analysis/seed-coin.battle")
let originalCoin = Dsl.load path (IO.File.ReadAllText path) |> ok
let coin = { originalCoin with MaxTurns = 2 }
let exact =
    { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun view -> Seq.tryHead view.Choices)
      Limits = { MaxDepth = 2; MaxNodes = None }
      Budget = { MaxAttempts = None; MaxSplits = None }
      Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
      Constraints = []; Metric = (fun context -> decimal context.State.Units["a"].ActionPoints)
      RetainLeaves = true }
let exactCoin = ExactAnalysis.run exact coin |> ok
let mass = Dictionary<decimal, Rational>()
for leaf in exactCoin.Leaves do
    match leaf.Disposition with
    | ExactDisposition.Succeeded ap ->
        let old = match mass.TryGetValue ap with true, value -> value | _ -> Rational.ofInt 0
        mass[ap] <- add old leaf.Weight
    | _ -> failwith "Expected completed coin outcome."
assert (mass.Values |> Seq.fold add (Rational.ofInt 0) = Rational.ofInt 1)
assert ((mass |> Seq.map (fun pair -> pair.Key, pair.Value) |> Seq.sortBy fst |> Seq.toList) = exactCoin.Summary.Value.Distribution)
assert (exactCoin.Leaves.Length = 4 && mass[1m] = fraction 1I 2I)

let comboSource = """
(unit solo (stats (speed 100) (max_hp 100))
  (skill open (input_targets none) (effect continue (targets self (extra_turn))))
  (skill reply (input_targets none) (effect continue (targets self (extra_turn)))))
(unit wait (stats (speed 1) (max_hp 100)) (skill pass (input_targets none)))
(scenario (seed 42) (max_turns 6)
  (fighter a solo blue (gauge 100)) (fighter b wait red)
  (act a open) (act a reply) (act a open) (act a reply) (act a open) (act a reply))
"""
let combo = Dsl.load "repeat-combo.battle" comboSource |> ok
let replay = Scenario.run combo |> ok
let selected = replay.Events |> List.choose (function SkillUsed trace -> Some(trace.Action.Choice.SkillId) | _ -> None)
let shortestPeriod =
    [1..selected.Length / 2] |> List.find (fun period ->
        selected.Length % period = 0 &&
        (selected |> List.indexed |> List.forall (fun (index, skill) -> selected[index % period] = skill)))
assert (shortestPeriod = 2 && selected.Length = 6)

let measure label work =
    work turns |> GC.KeepAlive
    let samples = Array.init 9 (fun _ ->
        let start = Stopwatch.GetTimestamp()
        let bytes = GC.GetAllocatedBytesForCurrentThread()
        work turns |> GC.KeepAlive
        Stopwatch.GetElapsedTime(start).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - bytes)
    let times = samples |> Array.map fst |> Array.sort
    let bytes = samples |> Array.map snd |> Array.sort
    printfn "%s median=%.4fms range=%.4f–%.4fms bytes=%d" label times[4] times[0] times[8] bytes[4]
printfn "prefix=%d period-turns=%d exact-leaves=%d verified-turns=%d battle-action-period=%d" first length exactCoin.Leaves.Length turns shortestPeriod
measure "Reference scheduler and actor counts" stepMetrics
measure "Cached cycle actor counts" rewindMetrics
measure "Cycle discovery" (fun _ -> repeatPattern HashIdentity.Structural 1000)
