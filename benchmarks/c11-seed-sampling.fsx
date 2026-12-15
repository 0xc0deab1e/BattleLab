#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let rational (value: Rational) = float value.Numerator / float value.Denominator
let scenarios = [| "aligned"; "opposed"; "shifted" |]
let profiles = [| 0.25; 0.75 |]
let gate = Rational.tryCreate 1I 64I |> Option.get
let goal predicate = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = predicate }
let win (state: BattleState) = state.Units["b"].IsDead
let rare (state: BattleState) = state.Units["a"].ActionPoints >= 10
let metric (point: EvaluationContext) = if win point.State then 1m else 0m
let limits = { MaxDepth = 1; MaxNodes = Some 64 }
let action = { SkillId = "attack"; Targets = ["b"]; BurstLevel = 0 }
let select _ = Some action

let scenario mode candidate profile =
    let ordinary =
        match mode, candidate with
        | _, 0 -> "(chance 48.4375% (targets chosen (damage 120)) (targets chosen (damage 60)))"
        | "opposed", _ -> "(chance 48.4375% (targets chosen (damage 60)) (targets chosen (damage 120)))"
        | "shifted", _ -> "(chance 50% (targets self (ap 0)) (targets self (ap 1))) (chance 51.5625% (targets chosen (damage 120)) (targets chosen (damage 60)))"
        | _ -> "(chance 51.5625% (targets chosen (damage 120)) (targets chosen (damage 60)))"
    let hp = if profile = 0 then 60 else 100
    let source =
        $"""(unit offense (stats (speed 100) (max_hp 100))
            (skill attack (input_targets enemies 1)
              (effect attack (chance 1.5625%%
                (chance 50%% (sequence (targets chosen (damage 120)) (targets self (ap 10))) (targets chosen (damage 0)))
                (sequence {ordinary})))))
            (unit defense (stats (speed 1) (max_hp {hp})) (skill wait (input_targets none)))
            (scenario (seed 0) (max_turns 1) (fighter a offense blue (gauge 100)) (fighter b defense red)
              (act a attack b))"""
    Dsl.load "c11.battle" source |> ok

let exact world predicate =
    let result =
        ExactAnalysis.run
            { Settings = SearchSettings.Default; Mode = ExactMode.Single select; Limits = limits
              Budget = { MaxAttempts = Some 128; MaxSplits = Some 32 }; Goal = goal (fun p -> predicate p.State)
              Constraints = []; Metric = metric; RetainLeaves = true } world |> ok
    let summary = result.Summary.Value
    if not summary.IsDeterminate || rational summary.Total <> 1. || rational summary.Error <> 0. then
        failwith "Incomplete Exact reference."
    rational summary.SuccessLowerBound

let run world seed =
    let result = Scenario.runDetailed { world with Seed = seed } |> ok
    let victory = result.Outcome = Victory "blue"
    if victory <> win result.State then failwith "Unexpected battle outcome."
    victory, rare result.State, int result.State.Random.DrawCount

let randomSeed (rng: Random) =
    (uint64 (rng.NextInt64(0L, 1L <<< 32)) <<< 32) ||| uint64 (rng.NextInt64(0L, 1L <<< 32))

let conditionalSeed desired (rng: Random) =
    let rec choose probes =
        let seed = randomSeed rng
        let roll, _ = BattleRandom.roll gate (BattleRandom.initialize seed) |> ok
        if roll.Succeeded = desired then seed, probes + 1 else choose (probes + 1)
    choose 0

let sample (values: float array) =
    let average = Array.average values
    let variance = values |> Array.sumBy (fun value -> pown (value - average) 2)
    average, variance / float (values.Length - 1)

type Trial =
    { Scenario: string; Method: string; BudgetPerCandidate: int; Replicate: int
      Win: float array; Rare: float array; Difference: float; DifferenceVariance: float
      Covered: bool array; RareCovered: bool array; DifferenceCovered: bool; Detected: bool array
      Correct: bool; ReplicateSeed: int; SeedProbes: int; Draws: int array; Ms: float }

let interval mean variance target =
    let width = 1.959963984540054 * sqrt variance
    abs (mean - target) <= width + 1e-14

let truth mode worlds =
    let conditional =
        worlds |> Array.map (Array.map (fun world -> [| exact world win; exact world rare |]))
    for candidate in 0..1 do
        let ordinary = if candidate = 0 then 31. / 64. else 33. / 64.
        for profile in 0..1 do
            let expected = (if profile = 0 then 1. else ordinary) * (63. / 64.) + 1. / 128.
            if conditional[candidate][profile] <> [| expected; 1. / 128. |] then
                failwithf "Unexpected Exact mass: %s %A" mode conditional
    let mix metric =
        conditional |> Array.map (fun rows -> Array.map2 (fun weight (values: float array) -> weight * values[metric]) profiles rows |> Array.sum)
    mix 0, mix 1, conditional

let trial mode (worlds: Scenario array array) (winTruth: float array) (rareTruth: float array) methodIndex budget replicate seed =
    let timer = Stopwatch.StartNew()
    let rng = Random seed
    let methods = [| "independent"; "common"; "stratified"; "conditional" |]
    let strata =
        match methodIndex with
        | 0 | 1 -> [| 1., budget, None, None |]
        | 2 -> profiles |> Array.mapi (fun i weight -> weight, budget / 2, Some i, None)
        | _ ->
            [| for profile in 0..1 do
                for passed in [false; true] do
                    yield profiles[profile] * (if passed then 1. / 64. else 63. / 64.), budget / 4, Some profile, Some passed |]
    let draws = [| 0; 0 |]
    let detections = [| false; false |]
    let mutable probes = 0
    let profileOrDraw = function Some profile -> profile | None -> if rng.NextDouble() < profiles[0] then 0 else 1
    let observations =
        strata |> Array.map (fun (weight, count, profile, condition) ->
            let collect () =
                let result = match condition with Some desired -> conditionalSeed desired rng | None -> randomSeed rng, 1
                probes <- probes + snd result
                fst result
            let rows =
                Array.init count (fun _ ->
                    let firstProfile, firstSeed = profileOrDraw profile, collect ()
                    let secondProfile, secondSeed =
                        if methodIndex = 0 then profileOrDraw profile, collect () else firstProfile, firstSeed
                    [| run (worlds[0][firstProfile]) firstSeed; run (worlds[1][secondProfile]) secondSeed |]
                    |> Array.mapi (fun i (won, found, consumed) ->
                        draws[i] <- draws[i] + consumed
                        detections[i] <- detections[i] || found
                        (if won then 1. else 0.), (if found then 1. else 0.)))
            weight, rows)
    let estimate project =
        observations |> Array.fold (fun (mean, variance) (weight, rows) ->
            let localMean, localVariance = rows |> Array.map project |> sample
            mean + weight * localMean, variance + weight * weight * localVariance / float rows.Length) (0., 0.)
    let wins = [| for i in 0..1 -> estimate (fun (rows: (float * float) array) -> fst rows[i]) |]
    let rares = [| for i in 0..1 -> estimate (fun (rows: (float * float) array) -> snd rows[i]) |]
    let difference, differenceVariance = estimate (fun rows -> fst rows[1] - fst rows[0])
    { Scenario = mode; Method = methods[methodIndex]; BudgetPerCandidate = budget; Replicate = replicate
      Win = Array.map fst wins; Rare = Array.map fst rares; Difference = difference; DifferenceVariance = differenceVariance
      Covered = Array.map2 (fun (mean, variance) target -> interval mean variance target) wins winTruth
      RareCovered = Array.map2 (fun (mean, variance) target -> interval mean variance target) rares rareTruth
      DifferenceCovered = interval difference differenceVariance (winTruth[1] - winTruth[0])
      Detected = detections; Correct = difference > 0.; ReplicateSeed = seed; SeedProbes = probes; Draws = draws; Ms = timer.Elapsed.TotalMilliseconds }

let summarize (rows: Trial array) (target: float array) (rareTarget: float array) =
    let rate values = values |> Array.averageBy (function true -> 1. | false -> 0.)
    let stats truth coverage values =
        let average, variance = sample values
        {| Mean = average; Bias = average - truth; Variance = variance
           Rmse = values |> Array.averageBy (fun x -> pown (x - truth) 2) |> sqrt; Coverage = rate coverage |}
    {| Win = [| for i in 0..1 -> stats (target[i]) (Array.map (fun row -> row.Covered[i]) rows) (Array.map (fun row -> row.Win[i]) rows) |]
       Rare = [| for i in 0..1 -> stats (rareTarget[i]) (Array.map (fun row -> row.RareCovered[i]) rows) (Array.map (fun row -> row.Rare[i]) rows) |]
       Difference = stats (target[1] - target[0]) (Array.map _.DifferenceCovered rows) (Array.map _.Difference rows)
       Detected = [| for i in 0..1 -> rows |> Array.map (fun row -> row.Detected[i]) |> rate |]
       SelectionAccuracy = rows |> Array.map _.Correct |> rate
       AverageMs = rows |> Array.averageBy _.Ms; AverageSeedProbes = rows |> Array.averageBy (fun row -> float row.SeedProbes) |}

let repetitions = Int32.Parse fsi.CommandLineArgs[1]
let budgets = fsi.CommandLineArgs[2].Split(',') |> Array.map Int32.Parse
if repetitions < 2 || Array.exists (fun n -> n < 8 || n % 4 <> 0) budgets then invalidArg "budget" "Require >=2 repetitions and budgets divisible by 4 and >=8."
let master = Random 20261215
let report =
    [| for mode in scenarios do
        let worlds = Array.init 2 (fun candidate -> Array.init 2 (scenario mode candidate))
        let wins, rares, exact = truth mode worlds
        // Check SeedAnalysis and repeated execution on each exact input before timing.
        for world in Array.concat worlds do
            let baseline =
                SeedAnalysis.run
                    { Seeds = SeedSet.Consecutive(0UL, 8); MaxSeeds = None; Mode = SeedMode.Single select; Policies = []
                      Window = None; Limits = limits; Goal = goal (fun p -> win p.State); Constraints = []
                      Objective = { Direction = OptimizationDirection.Maximize; Metric = metric }; Quantiles = [] } world |> ok
            for row in baseline.Samples do
                let a, b, c = run world row.Seed
                if run world row.Seed <> (a, b, c) || (row.Evaluation |> ok).Exists <> (if a then Verdict.Yes else Verdict.No) then
                    failwith "Seed replay or baseline mismatch."
        let probeRng = Random 17
        for desired in [false; true] do
            for world in Array.concat worlds do
                let seed, _ = conditionalSeed desired probeRng
                let result = Scenario.runDetailed { world with Seed = seed } |> ok
                let first = result.Events |> List.pick (function RandomDecision trace -> Some trace.Outcome | _ -> None)
                match first with
                | ChanceDecided(_, roll) when roll.Probability = gate && roll.Succeeded = desired -> ()
                | _ -> failwith "Prescreened first RNG site does not match live battle."
        let trials =
            [| for budget in budgets do
                for replicate in 0 .. repetitions - 1 do
                    for methodIndex in 0..3 do
                        yield trial mode worlds wins rares methodIndex budget replicate (master.Next()) |]
        let summary = trials |> Array.groupBy (fun row -> row.BudgetPerCandidate, row.Method)
                            |> Array.map (fun ((budget, methodName), rows) ->
                                {| Budget = budget; Method = methodName; Statistics = summarize rows wins rares |})
        yield {| Scenario = mode; Win = wins; Rare = rares; ExactByCandidateAndProfile = exact; Trials = trials; Summary = summary |} |]
let output =
    {| Base = "b55d6487c81cd8314ca96979ae597ecc184deba9"; MasterSeed = 20261215; Repetitions = repetitions
       Profiles = profiles; Cases = report; Framework = RuntimeInformation.FrameworkDescription; OS = RuntimeInformation.OSDescription
       PeakBytes = Process.GetCurrentProcess().PeakWorkingSet64 |}
File.WriteAllText(fsi.CommandLineArgs[3], JsonSerializer.Serialize(output, JsonSerializerOptions(WriteIndented = true)))
