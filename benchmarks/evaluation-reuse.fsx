#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let check predicate message = if not predicate then failwith message
let choice id targets = { SkillId = id; BurstLevel = 0; Targets = targets }
let selected = function
    | SkillUsed trace when trace.Action.Kind = Selected -> Some(trace.Action.ActorId, trace.Action.Choice.SkillId)
    | _ -> None

type ResultRow =
    { State: BattleState; Outcome: BattleOutcome; Events: BattleEvent list; OrderGoal: bool; Damage: DamageCoverage }

type Work() =
    member val Preparations = 0 with get, set
    member val Advances = 0 with get, set
    member val Submits = 0 with get, set
    member val Turns = 0 with get, set
    member val Events = 0 with get, set
    member val Actions = 0 with get, set
    member val PrefixHits = 0 with get, set
    member val PrefixLookups = 0 with get, set
    member val TailHits = 0 with get, set
    member val TailLookups = 0 with get, set
    member this.Report =
        {| Preparations = this.Preparations; Advances = this.Advances; Submits = this.Submits; Turns = this.Turns; Actions = this.Actions; Events = this.Events
           PrefixHits = this.PrefixHits; PrefixLookups = this.PrefixLookups; TailHits = this.TailHits; TailLookups = this.TailLookups |}

let count (work: Work) events =
    work.Events <- work.Events + List.length events
    work.Actions <- work.Actions + (events |> List.sumBy (function SkillUsed _ -> 1 | _ -> 0))

let takeStep (work: Work) (simulation: Simulation) (actor, actionChoice) =
    work.Advances <- work.Advances + 1
    match Scenario.advance simulation |> ok with
    | InputRequired decision ->
        check (decision.Action.Turn.ActorId = actor) $"Expected actor {actor}"
        work.Submits <- work.Submits + 1
        match Scenario.submit actionChoice decision |> ok with
        | TurnAdvanced(next, events) ->
            work.Turns <- work.Turns + 1
            count work events
            next, events
        | step -> failwithf "Unexpected submit result %A" step
    | step -> failwithf "Unexpected advance result %A" step

let takeSteps work start script =
    let final, reversed =
        ((start, []), script) ||> List.fold (fun (simulation, history) step ->
            let next, events = takeStep work simulation step
            next, events :: history)
    final, List.rev reversed |> List.concat

type Prefix = { Simulation: Simulation; Events: BattleEvent list }
type Tail = { State: BattleState; Outcome: BattleOutcome; Events: BattleEvent list }
type Candidate = { Branch: (string * ActionChoice) list; Tail: (string * ActionChoice) list }

// Lifetime is one exact scenario and one fixed prefix. Remaining choices are
// immutable, including target order. The key is only used after a settled turn.
type Key = { State: BattleState; Completed: int; Limit: int; Remaining: (string * ActionChoice) list }
let key (simulation: Simulation) remaining =
    { State = simulation.State; Completed = simulation.TurnsCompleted; Limit = simulation.TurnLimit; Remaining = remaining }

let tail (simulation: Simulation) events = { State = simulation.State; Outcome = simulation.Result; Events = events }
let report orderGoal (tail: Tail) events =
    { State = tail.State; Outcome = tail.Outcome; Events = events
      OrderGoal = List.exists (fun event -> selected event = Some orderGoal) events
      Damage = DamageCoverage.ofEvents events }

let run orderGoal (scenario: Scenario) prefixScript (candidates: Candidate array) prefixReuse tailReuse =
    let work = Work()
    let mutable prefix = None
    let tails = Dictionary<Key, Tail>()
    let prepare () =
        work.Preparations <- work.Preparations + 1
        let initial = Scenario.prepare scenario |> ok
        count work initial.InitialEvents
        let simulation, events = takeSteps work initial prefixScript
        { Simulation = simulation; Events = initial.InitialEvents @ events }
    let results =
        candidates |> Array.map (fun candidate ->
            let start =
                if prefixReuse then
                    work.PrefixLookups <- work.PrefixLookups + 1
                    match prefix with
                    | Some cached ->
                        work.PrefixHits <- work.PrefixHits + 1
                        cached
                    | None ->
                        let cached = prepare ()
                        prefix <- Some cached
                        cached
                else prepare ()
            let branch, events = takeSteps work start.Simulation candidate.Branch
            let execute () =
                let final, tailEvents = takeSteps work branch candidate.Tail
                tail final tailEvents
            let suffix =
                if tailReuse then
                    work.TailLookups <- work.TailLookups + 1
                    let lookup = key branch candidate.Tail
                    match tails.TryGetValue lookup with
                    | true, cached ->
                        work.TailHits <- work.TailHits + 1
                        cached
                    | _ ->
                        let cached = execute ()
                        tails.Add(lookup, cached)
                        cached
                else execute ()
            report orderGoal suffix (start.Events @ events @ suffix.Events))
    {| Results = results; Work = work.Report; TailEntries = tails.Count
       RetainedCacheEvents = (prefix |> Option.map (fun checkpoint -> checkpoint.Events.Length) |> Option.defaultValue 0)
                             + (tails.Values |> Seq.sumBy (fun row -> row.Events.Length))
       RootedCaches = ref (Some(box (prefix, tails))) |}

let synthetic depth =
    $"""(unit probe (stats (speed 100) (max_hp 100))
  (skill wait (input_targets none))
  (skill left (input_targets none) (effect idle (targets self (ap 0))))
  (skill right (input_targets none) (effect idle (targets self (ap 0))))
  (skill roll (input_targets none) (effect consume (each self (chance 50%% (ap 0) (ap 0)))))
  (skill charge (input_targets none) (effect pay (targets self (ap 1)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 77) (max_turns {depth}) (fighter a probe blue (gauge 100) (attack 10)) (fighter b dummy red))"""

let source id text = Dsl.load id text |> ok
let probe id = "a", choice id []
let candidate scout suffix = { Branch = [probe scout]; Tail = suffix }

let measurements run =
    for _ in 1 .. 3 do run () |> GC.KeepAlive
    let gc = [| for generation in 0..2 -> GC.CollectionCount generation |]
    let samples = Array.init 7 (fun _ ->
        let bytes = GC.GetAllocatedBytesForCurrentThread()
        let start = Stopwatch.GetTimestamp()
        let result = run ()
        let elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds
        GC.KeepAlive result
        elapsed, GC.GetAllocatedBytesForCurrentThread() - bytes)
    {| Ms = samples |> Array.map fst |> Array.sort; Bytes = samples |> Array.map snd |> Array.sort
       Collections = gc |> Array.mapi (fun i before -> GC.CollectionCount i - before) |}

let experiment id goal scenario prefix candidates =
    let runMode prefixReuse tailReuse () = run goal scenario prefix candidates prefixReuse tailReuse
    let baseline = runMode false false ()
    for candidate, output in Array.zip candidates baseline.Results do
        let reference = Scenario.runDetailed { scenario with Actions = prefix @ candidate.Branch @ candidate.Tail } |> ok
        check (reference.State = output.State && reference.Events = output.Events && reference.Outcome = output.Outcome) id
    if id = "synthetic-4-6" then
        let left, right = baseline.Results[0], baseline.Results[1]
        check (left.State = right.State && left.OrderGoal && not right.OrderGoal)
            "Converged states must preserve separate objective histories"
    let modes =
        [ for label, prefixReuse, tailReuse in ["none", false, false; "prefix", true, false; "state", false, true; "both", true, true] do
            let execute = runMode prefixReuse tailReuse
            let measured = execute ()
            check (measured.Results = baseline.Results) (id + "/" + label)
            let timing = measurements execute
            let rooted = GC.GetTotalMemory(true)
            measured.RootedCaches.Value <- None
            let released = GC.GetTotalMemory(true)
            GC.KeepAlive measured.Results
            yield {| Mode = label; Timing = timing; Work = measured.Work; ManagedAfterReleaseDelta = rooted - released
                     TailEntries = measured.TailEntries; RetainedCacheEvents = measured.RetainedCacheEvents |} ]
    {| Id = id; Candidates = candidates.Length; Modes = modes |}

let verifyKeys () =
    let text = synthetic 4
    let scenario = source "reuse.battle" text
    let changed = source "changed-attack.battle" (text.Replace("(attack 10)", "(attack 11)"))
    let checkpoint world branch =
        let work = Work()
        let at, _ = takeSteps work (Scenario.prepare world |> ok) [probe "wait"; probe branch]
        at
    let left, right, rolled = checkpoint scenario "left", checkpoint scenario "right", checkpoint scenario "roll"
    let different = checkpoint changed "left"
    let remaining = [probe "wait"; probe "charge"]
    let leftKey, rightKey, rolledKey = key left remaining, key right remaining, key rolled remaining
    check (leftKey = rightKey) "Expected convergence after distinct actions"
    check (left.State.Random <> rolled.State.Random) "RNG must distinguish the roll"
    check (left.State.Units = rolled.State.Units && leftKey <> rolledKey) "Projected unit equality is unsafe"
    check (key different remaining <> leftKey) "Same seed cannot hide a changed stat"
    check (key left (List.rev remaining) <> leftKey) "Remaining policy is part of the key"
    let comparisons = 10000
    let hash () = for _ in 1..comparisons do hash (key left remaining) |> GC.KeepAlive
    let equal () = for _ in 1..comparisons do (leftKey = rightKey) |> GC.KeepAlive
    let miss () = for _ in 1..comparisons do (leftKey = rolledKey) |> GC.KeepAlive
    let changedStatsMiss () =
        let work = Work()
        let entries = Dictionary<Key, unit>()
        for attack in 10..41 do
            let world = source "same-seed.battle" (text.Replace("(attack 10)", $"(attack {attack})"))
            let next, _ = takeSteps work (Scenario.prepare world |> ok) [probe "wait"; probe "left"]
            check (entries.TryAdd(key next remaining, ())) "Distinct initial attack produced a cache hit"
        entries.Count
    let statRows = changedStatsMiss ()
    {| Comparisons = comparisons; Hash = measurements hash; Equal = measurements equal; RandomMiss = measurements miss
       DistinctStats = statRows; StatsHits = 0; StatsControl = measurements changedStatsMiss |}

let arguments = fsi.CommandLineArgs |> Array.skip 1
check (arguments.Length = 1) "Usage: evaluation-reuse.fsx D27_REQUEST_JSON"
let d27Documents =
    use request = JsonDocument.Parse(File.ReadAllText arguments[0])
    [ for row in request.RootElement.GetProperty("documents").EnumerateArray() ->
        row.GetProperty("file").GetString(), row.GetProperty("source").GetString() ]
let d27 = Dsl.loadMany d27Documents |> ok
let d27Prefix = List.take 2 d27.Actions
let d27Candidates =
    let checkpoint, _ = takeSteps (Work()) (Scenario.prepare d27 |> ok) d27Prefix
    match Scenario.advance checkpoint |> ok with
    | InputRequired decision ->
        check (decision.Action.Turn.ActorId = "blue") "D27 next selected actor"
        let choices =
            [ for option in decision.Options do
                if option.Available then
                    match option.Policy with
                    | InputTargetPolicy.NoInput ->
                        yield { SkillId = option.SkillId; BurstLevel = option.BurstLevel; Targets = [] }
                    | InputTargetPolicy.SelectTargets (_, 1) when List.contains "red" option.EligibleTargets ->
                        yield { SkillId = option.SkillId; BurstLevel = option.BurstLevel; Targets = ["red"] }
                    | _ -> () ]
        check (choices.Length >= 2) "Need several legal D27 policies"
        [| for _ in 1..8 do for next in choices -> { Branch = []; Tail = [("blue", next)] } |]
    | _ -> failwith "D27 choice required"
let speedWitness redSpeed =
    let input =
        d27Documents |> List.map (fun (file, text) ->
            if file.EndsWith("ame-split.battle", StringComparison.Ordinal) then
                file, text.Replace("(speed 270)", "(speed 240)").Replace("(speed 171)", $"(speed {redSpeed})")
            else file, text)
    let world = Dsl.loadMany input |> ok
    let at, _ = takeSteps (Work()) (Scenario.prepare world |> ok) (List.take 2 world.Actions)
    match Scenario.advance at |> ok with
    | InputRequired decision -> decision.Action.Turn.ActorId, key at []
    | _ -> failwith "Expected input after the D27 prefix"
let speedControl () =
    let blue, prior = speedWitness 165
    let red, next = speedWitness 168
    check (blue = "blue" && red = "red" && prior <> next) "D27 #429 transition witness changed"
    [| blue; red |]
let speedActors = speedControl ()
let keys = verifyKeys ()
let cases =
    [ yield experiment "d27-ame-split" ("blue", "moonlight-slash") d27 d27Prefix d27Candidates
      for depth, count in [4, 6; 12, 24; 32, 96] do
          let scenario = source "reuse.battle" (synthetic depth)
          let prefix = List.replicate (depth / 2) (probe "wait")
          let candidates = Array.init count (fun i ->
              let branch = [| "left"; "right"; "roll" |][i % 3]
              let suffix = List.init (depth - prefix.Length - 1) (fun j -> probe (if (i / 3 + j) % 2 = 0 then "charge" else "wait"))
              candidate branch suffix)
          yield experiment $"synthetic-{depth}-{count}" ("a", "left") scenario prefix candidates
      let diverse = Array.init 24 (fun index ->
          let tail = List.init 5 (fun bit -> probe (if index &&& (1 <<< bit) = 0 then "wait" else "charge"))
          candidate "left" tail)
      yield experiment "synthetic-8-24-no-tail-hits" ("a", "left")
                (source "reuse.battle" (synthetic 8)) [probe "wait"; probe "wait"] diverse ]
let proc = Process.GetCurrentProcess()
printfn "%s" (JsonSerializer.Serialize(
    {| Framework = RuntimeInformation.FrameworkDescription; OS = RuntimeInformation.OSDescription
       Samples = 7; PeakWorkingSet = proc.PeakWorkingSet64; Keys = keys; D27SpeedActors = speedActors; Cases = cases |},
    JsonSerializerOptions(WriteIndented = true)))
