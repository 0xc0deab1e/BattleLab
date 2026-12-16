#r "FParsecCS.dll"
#r "FParsec.dll"
#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

#load "C09Preparation.fs"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Engine.EffectAst

open BattleLab.Research.C09Preparation

let ok = function Ok result -> result | Error failure -> failwithf "%A" failure
let file name = name, File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "..", name))

let synthetic = file "benchmarks/fixtures/c09-effect-ir.battle" ||> Dsl.load |> ok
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
