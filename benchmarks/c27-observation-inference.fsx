#r "FParsecCS.dll"
#r "FParsec.dll"
#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

let require condition message = if not condition then failwith message
let ok = function Ok result -> result | Error problem -> failwithf "%A" problem
let invariant (value: decimal) = value.ToString(CultureInfo.InvariantCulture)
let integer (value: Rational) = int (value.Numerator / value.Denominator)
let ratio (value: Rational) = $"{value.Numerator}/{value.Denominator}"

type Probe<'Candidate> =
    { Name: string
      Predict: 'Candidate -> string
      Observed: string
      Difference: string -> string -> int
      Tolerance: int }

let observe name predict difference tolerance truth =
    { Name = name; Predict = predict; Observed = predict truth; Difference = difference; Tolerance = tolerance }

let categorical actual predicted = if actual = predicted then 0 else 1
let numeric actual predicted = abs (Int32.Parse actual - Int32.Parse predicted)

let infer stopAtMismatch limit probes candidates =
    let start = Stopwatch.GetTimestamp()
    let before = GC.GetAllocatedBytesForCurrentThread()
    let mutable forwardCalls = 0
    let rows, untested = candidates |> Array.splitAt (min limit candidates.Length)
    let score candidate =
        let rec visit fits residual = function
            | [] -> fits, residual
            | probe :: rest ->
                forwardCalls <- forwardCalls + 1
                let difference = probe.Difference probe.Observed (probe.Predict candidate)
                let fits = fits && difference <= probe.Tolerance
                if stopAtMismatch && not fits then false, residual + difference
                else visit fits (residual + difference) rest
        let fits, residual = visit true 0 probes
        candidate, fits, residual
    let scores = Array.map score rows
    let compatible = scores |> Array.choose (fun (candidate, fits, _) -> if fits then Some candidate else None)
    let best =
        if stopAtMismatch || scores.Length = 0 then [||]
        else
            let _, _, minimum = scores |> Array.minBy (fun (_, _, residual) -> residual)
            scores |> Array.choose (fun (candidate, _, residual) -> if residual = minimum then Some candidate else None)
    compatible, untested, best,
    {| candidatesExamined = rows.Length; forwardCalls = forwardCalls
       ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
       allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |}

let compareMethods key fields truth domain label budget probes =
    // Warm both implementations before measuring the complete and bounded runs.
    infer false 1 probes domain |> ignore
    infer true 1 probes domain |> ignore
    let actual, _, bestFit, reference = infer false domain.Length probes domain
    let all, _, _, earlyExit = infer true domain.Length probes domain
    let found, untested, _, bounded = infer true budget probes domain
    require (actual = all) $"{label} short-circuit eliminated a compatible candidate"
    let expected = Set.ofArray (Array.map key actual)
    let discovered = Set.ofArray (Array.map key found)
    let identification =
        match actual.Length, untested.Length, found.Length with
        | _, remaining, matches when remaining > 0 && matches > 1 -> "ambiguous_incomplete"
        | _, remaining, _ when remaining > 0 -> "unresolved"
        | 0, _, _ -> "no_solution"
        | 1, _, _ -> "unique"
        | _ -> "ambiguous"
    {| name = label; identification = identification
       observations = probes |> List.map (fun probe -> {| name = probe.Name; value = probe.Observed; tolerance = probe.Tolerance |})
       reference = reference; shortCircuit = earlyExit; bounded = bounded
       compatible = expected; found = discovered; bestFit = Array.map key bestFit
       untested = Array.map key untested
       missedByBudget = Set.difference expected discovered; additional = Set.difference discovered expected
       trueInReference = Set.contains (key truth) expected; trueFound = Set.contains (key truth) discovered
       distinctValues = fields |> List.map (fun (name, get) -> name, (actual |> Array.map get |> Array.distinct |> Array.length))
       |}, actual

let discriminate probes candidates =
    probes
    |> List.map (fun probe ->
        let groups = candidates |> Array.countBy probe.Predict
        {| probe = probe.Name; distinctOutcomes = groups.Length
           largestRemaining = if groups.Length = 0 then 0 else groups |> Array.maxBy snd |> snd
           observedRemaining = candidates |> Array.filter (fun candidate ->
               probe.Difference probe.Observed (probe.Predict candidate) <= probe.Tolerance) |> Array.length |})
    |> List.sortBy _.largestRemaining

type Gauge = { Speed: int; Initial: int }
let gaugeTruth = { Speed = 110; Initial = 55 }
let gaugeDomain =
    [| for speed in 90 .. 5 .. 130 do
        for initial in 35 .. 5 .. 75 do
            { Speed = speed; Initial = initial } |]
let gaugeKey row = $"{row.Speed}/{row.Initial}"
let gaugeFields = ["speed", (fun row -> string row.Speed); "initialGauge", (fun row -> string row.Initial)]
let turns referenceGauge candidate =
    let actors =
        [{ Id = "p"; Name = "P"; Speed = decimal candidate.Speed; InitialGauge = decimal candidate.Initial }
         { Id = "r"; Name = "R"; Speed = 100m; InitialGauge = referenceGauge }]
    TurnSimulator.simulate 3 actors |> ok
let snapshot (turn: Turn) = turn.Before |> List.find (fun row -> row.CombatantId = "r") |> _.Gauge
let finalActor = observe "last actor" (turns 50m >> List.last >> _.ActorId) categorical 0 gaugeTruth
let order = observe "three actors" (turns 50m >> List.map _.ActorId >> String.concat ",") categorical 0 gaugeTruth
let displayedGauge = observe "reference gauge at turn 1 (integer)" (turns 50m >> List.head >> snapshot >> integer >> string) numeric 0 gaugeTruth
let exactGauge = observe "reference gauge at turn 1 (exact)" (turns 50m >> List.head >> snapshot >> ratio) categorical 0 gaugeTruth
let extraGauge = observe "turn 2 time with reference starting at 72" (turns 72m >> List.item 1 >> _.Time >> ratio) categorical 0 gaugeTruth
let gaugeHoldout = observe "turn 3 time with reference starting at 20" (turns 20m >> List.last >> _.Time >> ratio) categorical 0 gaugeTruth
let badGauge = { displayedGauge with Observed = string (Int32.Parse displayedGauge.Observed + 1) }
let gauge label budget probes = compareMethods gaugeKey gaugeFields gaugeTruth gaugeDomain label budget probes
let gaugeFinal, _ = gauge "final only" 81 [finalActor]
let gaugeOrder, _ = gauge "order only" 81 [order]
let gaugeShown, displayedCandidates = gauge "order and displayed gauge" 81 [order; displayedGauge]
let gaugeExact, _ = gauge "order and exact intermediate gauge" 81 [order; exactGauge]
let gaugeRepeated, repeatedGauge = gauge "repeat with controlled reference" 81 [order; displayedGauge; extraGauge]
let gaugeIncorrect, _ = gauge "biased display with strict tolerance" 81 [order; badGauge]
let gaugeTolerant, _ = gauge "biased display with tolerance 1" 81 [order; { badGauge with Tolerance = 1 }]
let gaugeBudget, _ = gauge "bounded search" 25 [order; displayedGauge; extraGauge]
require (gaugeOrder.compatible.Count > 1 && gaugeShown.compatible.Count < gaugeOrder.compatible.Count)
    "gauge observation must separate candidates"
require (not gaugeIncorrect.trueInReference && gaugeTolerant.trueInReference) "strict bias must exclude truth"
require (gaugeBudget.identification = "unresolved" && not gaugeBudget.trueFound) "budget omitted truth"
require (gaugeRepeated.identification = "unique" && gaugeRepeated.trueFound) "repeat must identify both gauge inputs on this grid"

type Damage = { Attack: int; Defense: int; Multiplier: decimal }
let damageTruth = { Attack = 110; Defense = 125; Multiplier = 1m }
let damageDomain =
    [| for attack in 100 .. 5 .. 120 do
        for defense in 0 .. 25 .. 300 do
            for multiplier in [0.9m; 1m; 1.1m] do
                { Attack = attack; Defense = defense; Multiplier = multiplier } |]
let damageKey row = $"{row.Attack}/{row.Defense}/{invariant row.Multiplier}"
let damageFields =
    ["attack", (fun row -> string row.Attack); "defense", (fun row -> string row.Defense)
     "multiplier", (fun row -> invariant row.Multiplier)]
let formula attackDelta defenseDelta baseBonus cap candidate =
    let zero = Rational.ofInt 0
    let input =
        { ScalingStat = Rational.ofInt (candidate.Attack + attackDelta)
          Defense = Rational.ofInt (candidate.Defense + defenseDelta)
          SkillMultiplier = Rational.ofDecimal candidate.Multiplier
          BaseBonus = Rational.ofInt baseBonus; Penetration = zero; CriticalDamage = Rational.ofInt 1
          DamageIncrease = zero; DamageReduction = zero; CriticalDamageReduction = zero
          AttackerElement = Neutral; DefenderElement = Neutral; FinalDamageIncrease = zero; FinalDamageReduction = zero }
    let requested = (DamageFormula.calculate false input |> ok).RequestedDamage
    min requested cap
let battleDamage attackDelta defenseDelta baseBonus cap candidate =
    let source = $"""
    (unit striker (stats (attack {candidate.Attack + attackDelta}) (speed 100) (max_hp 500))
      (skill hit (input_targets enemies 1)
        (effect damage (targets chosen (scaled_damage (stat actor attack) {invariant candidate.Multiplier}
          (base_bonus {baseBonus}) (critical never))))))
    (unit rival (stats (defense {candidate.Defense + defenseDelta}) (speed 1) (max_hp 500))
      (skill wait (input_targets none) (effect idle (targets self (heal 1)))))
    (scenario (seed 23) (max_turns 1) (fighter p striker blue (gauge 100))
      (fighter r rival red (hp {cap})) (act p hit r))
    """
    let result = Dsl.load "c27-damage.battle" source |> ok |> Scenario.run |> ok
    let damage = result.Events |> List.pick (function DamageResolved damage -> Some damage | _ -> None)
    require (damage.HpLost = cap - result.State.Units["r"].Hp) "damage event and settled HP disagree"
    damage.HpLost
let damageProbe name a d b cap = observe name (formula a d b cap >> string) numeric 0 damageTruth
let clipped = damageProbe "clipped HP loss" 0 0 0 70
let loss = damageProbe "settled HP loss" 0 0 0 500
let defenseChange = damageProbe "settled loss with defense increased" 0 175 0 500
let attackChange = damageProbe "settled loss with attack increased" 50 0 0 500
let bonusChange = damageProbe "settled loss with base bonus" 0 0 43 500
let damageHoldout = damageProbe "held-out attack and defense" 20 260 13 500
let impossibleDamage = { loss with Observed = "500" }
let damage label budget probes = compareMethods damageKey damageFields damageTruth damageDomain label budget probes
let damageClipped, _ = damage "HP censoring" 195 [clipped]
let damageSingle, fitDamage = damage "single integer damage" 195 [loss]
let damageMultiple, repeatedDamage = damage "controlled repeated damage" 195 [loss; defenseChange; attackChange; bonusChange]
let damageImpossible, _ = damage "out-of-model damage" 195 [impossibleDamage]
let bias = { loss with Observed = string (int loss.Observed + 1) }
let damageBiased, _ = damage "biased loss" 195 [bias]
let damageTolerant, _ = damage "biased loss with tolerance 1" 195 [{ bias with Tolerance = 1 }]
require (damageClipped.compatible.Count > damageSingle.compatible.Count && damageSingle.compatible.Count > 1)
    "censoring and truncation must retain ambiguity"
require (damageMultiple.identification = "unique" && damageMultiple.trueFound) "controlled damage must identify truth on this grid"
require (damageImpossible.identification = "no_solution" && damageImpossible.bestFit.Length > 0) "best fit must not imply compatibility"
require (not damageBiased.trueInReference && damageTolerant.trueInReference) "damage tolerance must recover truth"
for candidate in fitDamage do
    for a, d, b, cap in [0, 0, 0, 500; 20, 260, 13, 500; 0, 0, 0, 70] do
        require (battleDamage a d b cap candidate = formula a d b cap candidate) "formula disagrees with engine settlement"

let ruleDomain = [|1; 2; 3|]
let ruleTruth = 3
let ruleBattle count hp duration =
    let source = $"""
    (status prepared (category buff) (duration owner_turn_end {duration}))
    (unit striker (stats (speed 100) (max_hp 500))
      (skill setup (input_targets none) (effect setup (targets self (apply prepared))))
      (skill hit (input_targets enemies 1)
        (effect damage (targets chosen (damage (if (has_status actor prepared) 20 10))))))
    (unit rival (stats (speed 1) (max_hp 500))
      (skill wait (input_targets none) (effect idle (targets self (heal 1)))))
    (scenario (seed 23) (max_turns {count}) (fighter p striker blue (gauge 100))
      (fighter r rival red (hp {hp})) (act p setup) {String.replicate (count - 1) "(act p hit r)"})
    """
    Dsl.load "c27-rule-hypothesis.battle" source |> ok |> Scenario.run |> ok
let ruleFinal = observe "end at target HP 10" (ruleBattle 2 10 >> _.Outcome >> string) categorical 0 ruleTruth
let ruleOrder =
    let selected result =
        result.Events |> List.choose (function SkillUsed trace -> Some trace.Action.Choice.SkillId | _ -> None) |> String.concat ","
    observe "ordered selected skills" (ruleBattle 2 10 >> selected) categorical 0 ruleTruth
let ruleIntermediate =
    observe "prepared at turn 2 completion" (ruleBattle 2 500 >> fun result ->
        result.State.Units["p"].Statuses.ContainsKey "prepared" |> string) categorical 0 ruleTruth
let ruleHoldout = observe "target HP on later validation hit" (ruleBattle 3 200 >> fun result -> string result.State.Units["r"].Hp) numeric 0 ruleTruth
let rule label probes = compareMethods string [("duration", string)] ruleTruth ruleDomain label 3 probes
let rulesFinal, _ = rule "final only" [ruleFinal]
let rulesOrder, fitRules = rule "final and ordered skill events" [ruleFinal; ruleOrder]
let rulesState, fitRuleState = rule "add intermediate status" [ruleFinal; ruleOrder; ruleIntermediate]
let rulesValidated, _ = rule "include independent later hit" [ruleFinal; ruleOrder; ruleIntermediate; ruleHoldout]
require (fitRules.Length = 3 && fitRuleState.Length < fitRules.Length) "status must distinguish competing rules"
require (rulesValidated.identification = "unique" && rulesValidated.trueFound) "holdout must separate rules"

let validate key probe candidates =
    {| observation = probe.Name; observed = probe.Observed
       predictions = candidates |> Array.map (fun candidate ->
           let value = probe.Predict candidate
           {| candidate = key candidate; value = value; fits = probe.Difference probe.Observed value <= probe.Tolerance |}) |}
let noiseDelta name clean measured =
    {| comparison = name; lost = Set.difference clean measured; added = Set.difference measured clean |}
let output =
    {| source = "synthetic; BattleLab main d6b27c4a3a1635ab4beed797b32bf7c39a4a06f6; no game observations in the fitted data"
       runtime = RuntimeInformation.FrameworkDescription; os = RuntimeInformation.OSDescription
       gauge = [gaugeFinal; gaugeOrder; gaugeShown; gaugeExact; gaugeRepeated; gaugeIncorrect; gaugeTolerant; gaugeBudget]
       gaugeDiscrimination = discriminate [exactGauge; extraGauge; gaugeHoldout] displayedCandidates
       gaugeValidation = validate gaugeKey gaugeHoldout repeatedGauge
       damage = [damageClipped; damageSingle; damageMultiple; damageImpossible; damageBiased; damageTolerant]
       damageDiscrimination = discriminate [defenseChange; attackChange; bonusChange; damageHoldout] fitDamage
       damageValidation = [validate damageKey damageHoldout fitDamage; validate damageKey damageHoldout repeatedDamage]
       rules = [rulesFinal; rulesOrder; rulesState; rulesValidated]
       ruleDiscrimination = discriminate [ruleIntermediate; ruleHoldout] fitRules
       ruleValidation = [validate string ruleHoldout fitRules; validate string ruleHoldout fitRuleState]
       noiseComparison =
           [noiseDelta "gauge bias" gaugeShown.compatible gaugeIncorrect.compatible
            noiseDelta "gauge bias with tolerance" gaugeShown.compatible gaugeTolerant.compatible
            noiseDelta "damage bias" damageSingle.compatible damageBiased.compatible
            noiseDelta "damage bias with tolerance" damageSingle.compatible damageTolerant.compatible] |}
let path = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c27-observation-inference.json"
File.WriteAllText(path, JsonSerializer.Serialize(output, JsonSerializerOptions(WriteIndented = true)) + Environment.NewLine)
printfn "Gauge %d → %d, damage %d → %d, rule %d → %d"
    gaugeShown.compatible.Count gaugeRepeated.compatible.Count damageSingle.compatible.Count damageMultiple.compatible.Count
    rulesOrder.compatible.Count rulesValidated.compatible.Count
