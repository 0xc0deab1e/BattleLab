#r "FParsecCS.dll"
#r "FParsec.dll"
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
let file name = name, File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "..", name))
let syntheticSource turns cooldown decay plan =
    $"""
    (unit attacker (stats (speed 100) (max_hp 1000))
      (skill repeat (input_targets none) (cooldown {cooldown})
        (effect update (sequence {decay} (targets self (extra_turn)))) )
      (skill wait (input_targets none) (effect loop (targets self (extra_turn)))))
    (unit target (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 13) (max_turns {turns})
      (fighter a attacker blue (gauge 100)) (fighter b target red) {plan})"""
let synthetic turns cooldown decay = Dsl.load "repeat-turns.battle" (syntheticSource turns cooldown decay "") |> ok

let ameDocuments =
    let statusPath = Path.Combine(__SOURCE_DIRECTORY__, "../content/packs/outerplane/statuses")
    let ameFiles = ["content/packs/outerplane/units/mystic-sage-ame.battle"
                    "content/packs/outerplane/equipment/talisman-mages-charm.battle"
                    "content/packs/outerplane/rules/class-ap-gv1.11.801.battle"
                    "content/packs/synthetic/units/reserve.battle"; "examples/recipes/d5-ame-class-ap.battle"]
    [ yield! Directory.GetFiles(statusPath, "*.battle") |> Array.sort |> Array.map file; yield! List.map file ameFiles ]
let actual = Dsl.loadMany ameDocuments |> ok

let run (scenario: Scenario) =
    let simulation = Scenario.prepare scenario |> ok
    let points = ResizeArray<BattleState * BattleEvent list>()
    points.Add(simulation.State, simulation.InitialEvents)
    let rec advance (sim: Simulation) plan =
        match Scenario.advance sim |> ok with
        | InputRequired pending ->
            let selected, remaining =
                match plan with
                | (actor, choice) :: rest when actor = pending.Action.Turn.ActorId -> choice, rest
                | [] -> pending.Action.Choices.Head, []
                | _ -> failwith "Recorded policy diverged."
            receive (Scenario.submit selected pending |> ok) remaining
        | step -> receive step plan
    and receive step plan =
        match step with
        | TurnAdvanced(next, events) -> points.Add(next.State, events); advance next plan
        | SimulationEnded(next, outcome) -> next.State, string outcome, points.ToArray()
        | TurnLimitReached next -> next.State, "turn_limit", points.ToArray()
        | InputRequired _ -> failwith "Unexpected input after a submit."
    advance simulation scenario.Actions

let repeats (comparer: IEqualityComparer<'key>) key states =
    let seen = Dictionary<'key, int>(comparer)
    states |> Array.mapi (fun index (state, _) ->
        let signature = key state
        match seen.TryGetValue signature with
        | true, prior -> Some(prior, index)
        | false, _ -> seen.Add(signature, index); None) |> Array.choose id

let full = HashIdentity.Structural<BattleState>
let colliding =
    { new IEqualityComparer<BattleState> with
        member _.GetHashCode _ = 0
        member _.Equals(left, right) = left = right }
let visible (state: BattleState) =
    state.ExtraTurn, state.Order |> List.map (fun id ->
        let unit = state.Units[id]
        unit.Hp, unit.ActionPoints, unit.Gauge, unit.Cooldowns)
let work run =
    run () |> ignore
    Array.init 7 (fun _ ->
        let before = GC.GetAllocatedBytesForCurrentThread()
        let start = Stopwatch.GetTimestamp()
        run () |> GC.KeepAlive
        {| milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds
           bytes = GC.GetAllocatedBytesForCurrentThread() - before |})

let sources = [|"short", synthetic 48 1 "(targets self (ap 0))"
                "long", synthetic 96 14 "(targets self (ap 0))"
                "no-repeat", synthetic 96 1 "(targets self (ap 1))"
                "probability", synthetic 48 1 "(chance 50% (targets self (ap 0)) (targets self (ap 1)))"
                "ame-recipe", actual|]
let rows = sources |> Array.map (fun (label, scenario) ->
    let state, ending, snapshots = run scenario
    let same = repeats full id snapshots
    let collisionTest = repeats colliding id snapshots
    if same <> collisionTest then failwith "Hash collision was accepted as equality."
    let similar = repeats HashIdentity.Structural visible snapshots
    let examples = similar |> Array.truncate 4 |> Array.map (fun (first, later) ->
        let oldState, _ = snapshots[first]
        let newState, _ = snapshots[later]
        {| first = first; later = later; turnsElapsed = newState.TurnsConsumed - oldState.TurnsConsumed
           drawsElapsed = string (newState.Random.DrawCount - oldState.Random.DrawCount)
           sameFullState = oldState = newState |})
    let events = snapshots |> Array.collect (snd >> List.toArray)
    if label = "ame-recipe" then
        let replay = Scenario.run scenario |> ok
        if replay.State <> state || replay.Events <> Array.toList events then failwith "Stepped Ame differs from batch."
    {| label = label; ending = ending; snapshots = snapshots.Length; events = events.Length
       exactRepeats = same.Length; projectedRepeats = similar.Length
       collisionsChecked = snapshots.Length; examples = examples
       baseline = work (fun () -> run scenario); structural = work (fun () -> repeats full id snapshots)
       allHashCollisions = work (fun () -> repeats colliding id snapshots)
       projected = work (fun () -> repeats HashIdentity.Structural visible snapshots) |})
if rows |> Array.exists (fun row -> row.exactRepeats <> 0) then failwith "Expected monotonically advancing full battle counters."
if rows[0].projectedRepeats = 0 || rows[2].projectedRepeats <> 0 then failwith "Reduced-key controls did not separate."

let _, _, short = run (snd sources[0])
let countMoves start stop = short[start .. stop] |> Array.sumBy (snd >> List.sumBy (function SkillUsed _ -> 1 | _ -> 0))
let first, last = repeats HashIdentity.Structural visible short |> Array.head
let length = last - first
let remaining = short.Length - first - 1
let estimated = countMoves 0 first + remaining / length * countMoves (first + 1) last
                + countMoves (first + 1) (first + remaining % length)
let observed = countMoves 0 (short.Length - 1)
if observed <> estimated then failwith "Synthetic cycle count disagrees with the event baseline."

let exactLimit splits =
    let request =
        { Settings = SearchSettings.Default; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = { MaxDepth = 3; MaxNodes = Some 64 }; Budget = { MaxAttempts = Some 64; MaxSplits = Some splits }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
          Constraints = []; Metric = (fun context -> decimal context.State.Units["a"].ActionPoints); RetainLeaves = true }
    let actual = ExactAnalysis.run request { snd sources[3] with MaxTurns = 3 } |> ok
    let summary = actual.Summary.Value
    if summary.Total <> Rational.ofInt 1 then failwith "Unexpected lost Exact mass."
    {| attempts = actual.Attempts; splits = actual.Splits; success = string summary.Success
       unexplored = string summary.Unexplored; distribution = summary.Distribution |> List.map (fun (ap, weight) -> [|string ap; string weight|]) |}

let results = {| environment = RuntimeInformation.FrameworkDescription + " " + RuntimeInformation.OSDescription
                 referenceMain = "e547d2f99860e117ea41072a35a9d5e418500e12"; inputs = rows
                 countComposition = {| prefix = first; period = length; observed = observed; estimated = estimated |}
                 exact = [|exactLimit 12; exactLimit 1|] |}
let path = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c12-repeat-battle.json"
File.WriteAllText(path, JsonSerializer.Serialize(results, JsonSerializerOptions(WriteIndented = true)))
match fsi.CommandLineArgs |> Array.tryItem 2 with
| Some hostInputs ->
    let probe id documents =
        {| id = id; request = {| op = "batch"; documents = documents |> List.map (fun (file, source) -> {| file = file; source = source |}) |} |}
    let plans = String.replicate 48 "(act a repeat) "
    let statuses, recipe = ameDocuments |> List.partition (fun (path, _) -> Path.GetFileName(Path.GetDirectoryName(path)) = "statuses")
    let recipeDocs = ("ame-statuses.battle", statuses |> List.map snd |> String.concat "\n") ::
                     (recipe |> List.map (fun (path, source) -> Path.GetFileName(path), source))
    let inputs = [|probe "c12-short" [("repeat-turns.battle", syntheticSource 48 1 "(targets self (ap 0))" plans)]; probe "c12-ame" recipeDocs|]
    File.WriteAllText(hostInputs, JsonSerializer.Serialize inputs)
| None -> ()
printfn "C12: compared %d engine cases" rows.Length
