#r "FParsecCS.dll"
#r "FParsec.dll"
#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Engine.EffectAst

type Pass = Fold | Specialize | Flatten
type Instruction = Apply of Target * Operation | Original of Effect
let ok = function Ok result -> result | Error failure -> failwithf "%A" failure
let file name = name, File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "..", name))
let rec fold = function
    | Add (a, b) -> binary Add (fun a b c d -> a * d + c * b, b * d) a b
    | Subtract (a, b) -> binary Subtract (fun a b c d -> a * d - c * b, b * d) a b
    | Multiply (a, b) -> binary Multiply (fun a b c d -> a * c, b * d) a b
    | Divide (a, b) -> binary Divide (fun a b c d -> a * d, b * c) a b
    | value -> value
and binary construct evaluate left right =
    let a, b = fold left, fold right
    match a, b with
    | Number x, Number y ->
        evaluate x.Numerator x.Denominator y.Numerator y.Denominator ||> Rational.tryCreate
        |> Option.map Number |> Option.defaultValue (construct(a, b))
    | _ -> construct(a, b)

let constant = function
    | Compare (left, operation, right) ->
        match fold left, fold right with
        | Number a, Number b ->
            let order = compare (a.Numerator * b.Denominator) (b.Numerator * a.Denominator)
            Some(match operation with Equal -> order = 0 | NotEqual -> order <> 0
                                      | Less -> order < 0 | LessOrEqual -> order <= 0
                                      | Greater -> order > 0 | GreaterOrEqual -> order >= 0)
        | _ -> None
    | _ -> None

let compile passes effect =
    let read = if Set.contains Fold passes then fold else id
    let rec emit = function
        | Sequence effects when Set.contains Flatten passes -> List.collect emit effects
        | When (test, effect) as original when Set.contains Specialize passes ->
            match constant test with Some true -> emit effect | Some false -> [] | None -> [Original original]
        | Choose (test, yes, no) as original when Set.contains Specialize passes ->
            match constant test with Some true -> emit yes | Some false -> emit no | None -> [Original original]
        | ForTargets (target, operation) ->
            let command =
                match operation with
                | DealDamage value -> DealDamage (read value)
                | ChangeGauge value -> ChangeGauge (read value)
                | ChangeActionPoints value -> ChangeActionPoints (read value)
                | other -> other
            [Apply(target, command)]
        | Chance (probability, yes, no) -> [Original (Chance(read probability, yes, no))]
        | other -> [Original other]
    emit effect

let lower instructions =
    let effect = function Apply (target, operation) -> ForTargets(target, operation) | Original ast -> ast
    match instructions with [single] -> effect single | many -> Sequence(List.map effect many)

let prepare passes (scenario: Scenario) =
    let mutable retained, lowered = 0, 0
    let convert effect =
        let instructions = compile passes effect
        for instruction in instructions do
            match instruction with Apply _ -> lowered <- lowered + 1 | Original _ -> retained <- retained + 1
        lower instructions
    let skill (value: Skill) =
        let change = function PutEffect(name, ast) -> PutEffect(name, convert ast) | original -> original
        { value with Effects = value.Effects |> List.map (fun (name, ast) -> name, convert ast)
                     Burst = value.Burst |> List.map (fun tier -> { tier with Changes = List.map change tier.Changes }) }
    { scenario with Units = scenario.Units |> List.map (fun unit -> { unit with Skills = Map.map (fun _ -> skill) unit.Skills }) }, lowered, retained

let synthetic = Dsl.load "c09.battle" """
(status marker (category buff))
(unit tester (stats (max_hp 100) (speed 100) (attack 8))
  (skill move (input_targets enemies 1)
    (effect prepare (sequence
      (targets self (ap (+ 1 2))) (targets self (ap -2))
      (when (< 2 1) (targets chosen (damage (/ 1 (stat actor defense)))))
      (targets self (apply marker))))
    (effect branch (if (= (+ 1 2) 3)
      (each chosen (chance (+ 25% 25%) (damage (stat actor attack)) (attack_contact)))
      (targets chosen (damage 90))))
    (effect dynamic (targets (where self (has_status target marker)) (force_remove marker)))
    (effect next (targets self (follow_up follow))))
  (skill follow (selectable false) (input_targets enemies 1) (effect hit (targets chosen (damage (+ 1 2))))))
(unit responder (stats (max_hp 100) (speed 1))
  (passive (trigger response attack_contact enemy 1 (target owner) (counter_basic)))
  (skill reply (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 1)))))
(scenario (seed 19) (max_turns 1) (fighter a tester blue (gauge 101) (ap 2) (max_ap 4))
  (fighter b responder red) (act a move b))""" |> ok
let publicContent =
    ["examples/content/relay.battle"; "examples/scenarios/relay.battle"] |> List.map file |> Dsl.loadMany |> ok
let ame =
    let statuses = Directory.GetFiles(Path.Combine(__SOURCE_DIRECTORY__, "../content/packs/outerplane/statuses"), "*.battle") |> Array.sort
    let inputs = ["content/packs/outerplane/units/mystic-sage-ame.battle"
                  "content/packs/outerplane/equipment/talisman-mages-charm.battle"
                  "content/packs/outerplane/rules/class-ap-gv1.11.801.battle"
                  "content/packs/synthetic/units/reserve.battle"; "examples/recipes/d5-ame-class-ap.battle"]
    (Array.toList statuses @ inputs) |> List.map file |> Dsl.loadMany |> ok

let seeded seed (scenario: Scenario) = Scenario.run { scenario with Seed = seed } |> ok
let exact (scenario: Scenario) =
    let request =
        { Settings = { SearchSettings.Default with Policies = [RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive] }
          Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits = { MaxDepth = min 8 scenario.MaxTurns; MaxNodes = Some 512 }
          Budget = { MaxAttempts = Some 512; MaxSplits = Some 64 }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
          Constraints = []; Metric = (fun context -> decimal context.State.TurnsConsumed); RetainLeaves = true }
    let result = ExactAnalysis.run request scenario |> ok
    result.Summary, result.Leaves, result.Attempts, result.Splits

let timed action =
    action () |> ignore
    Array.init 7 (fun _ ->
        let start = Stopwatch.GetTimestamp()
        let before = GC.GetAllocatedBytesForCurrentThread()
        action () |> GC.KeepAlive
        {| milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds; allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |})

let variants = ["fold", set [Fold]; "specialize", set [Fold; Specialize]; "flatten", set [Fold; Specialize; Flatten]]
let rows = [| for (name, scenario) in ["synthetic", synthetic; "relay", publicContent; "ame", ame] do
                let baseRuns = Array.init 32 (fun seed -> seeded (uint64 seed) scenario)
                let baseExact = exact scenario
                for (variant, passes) in variants do
                    let prepared, operations, retained = prepare passes scenario
                    for seed in 0 .. baseRuns.Length - 1 do
                        if seeded (uint64 seed) prepared <> baseRuns[seed] then failwithf "Seed divergence: %s %s %d" name variant seed
                    if exact prepared <> baseExact then failwithf "Exact divergence: %s %s" name variant
                    yield {| name = name; variant = variant; operations = operations; retained = retained; seeds = baseRuns.Length
                             prepare = timed (fun () -> prepare passes scenario)
                             baseline = timed (fun () -> seeded 19UL scenario)
                             execution = timed (fun () -> seeded 19UL prepared) |} |]

let witness = seeded 19UL synthetic
let fuse (skill: Skill) =
    let effects = skill.Effects |> List.map (function
        | "prepare", Sequence (_ :: _ :: remaining) ->
            "prepare", Sequence(ForTargets(Target.create Self, ChangeActionPoints(Number(Rational.ofInt 0))) :: remaining)
        | row -> row)
    { skill with Effects = effects }
let fusedUnits = synthetic.Units |> List.map (fun unit ->
    let skills = Map.change "move" (Option.map fuse) unit.Skills
    { unit with Skills = skills })
let fused = { synthetic with Units = fusedUnits }
let fusedWitness = seeded 19UL fused
if witness.State <> fusedWitness.State || witness.Events = fusedWitness.Events then failwith "Expected event-only fusion divergence."

let result = {| referenceMain = "e547d2f99860e117ea41072a35a9d5e418500e12"
                environment = RuntimeInformation.FrameworkDescription + " " + RuntimeInformation.OSDescription
                experiments = rows; fusionWitness = [|witness.Events.Length; fusedWitness.Events.Length|] |}
let path = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c09-content-effect-ir.json"
File.WriteAllText(path, JsonSerializer.Serialize(result, JsonSerializerOptions(WriteIndented = true)))
printfn "C09: %d variants checked" rows.Length
