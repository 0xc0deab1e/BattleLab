#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Engine.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Content.dll"
#r "../src/BattleLab.Console/bin/Release/net11.0/BattleLab.Dsl.dll"

open System
open System.Diagnostics
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Engine.EffectAst

// Compile only operations whose target, event boundary and rounding stay intact.
type Instruction =
    | Apply of Target * Operation
    | Delegate of Effect

let rationalOp operation (left: Rational) (right: Rational) =
    operation left.Numerator left.Denominator right.Numerator right.Denominator
    ||> Rational.tryCreate

let rec foldValue value =
    let fold constructor operation left right =
        let l, r = foldValue left, foldValue right
        match l, r with
        | Number a, Number b -> rationalOp operation a b |> Option.map Number |> Option.defaultValue (constructor(l, r))
        | _ -> constructor(l, r)
    match value with
    | Add(l, r) -> fold Add (fun a b c d -> a*d+b*c, b*d) l r
    | Subtract(l, r) -> fold Subtract (fun a b c d -> a*d-b*c, b*d) l r
    | Multiply(l, r) -> fold Multiply (fun a b c d -> a*c, b*d) l r
    | Divide(l, r) -> fold Divide (fun a b c d -> a*d, b*c) l r
    | other -> other

let constantCondition = function
    | Compare(left, op, right) ->
        match foldValue left, foldValue right with
        | Number a, Number b ->
            let order = compare (a.Numerator * b.Denominator) (b.Numerator * a.Denominator)
            Some(
                match op with
                | Less -> order < 0 | LessOrEqual -> order <= 0 | Equal -> order = 0
                | GreaterOrEqual -> order >= 0 | Greater -> order > 0 | NotEqual -> order <> 0)
        | _ -> None
    | _ -> None

let compile effect =
    let instructions = ResizeArray<Instruction>()
    let rec emit = function
        | Sequence children -> List.iter emit children
        | When(condition, child) as effect ->
            match constantCondition condition with
            | Some true -> emit child
            | Some false -> ()
            | None -> instructions.Add(Delegate effect)
        | Choose(condition, yes, no) as effect ->
            match constantCondition condition with
            | Some true -> emit yes
            | Some false -> emit no
            | None -> instructions.Add(Delegate effect)
        | ForTargets(target, operation) ->
            let folded =
                match operation with
                | ChangeActionPoints value -> ChangeActionPoints(foldValue value)
                | ChangeGauge value -> ChangeGauge(foldValue value)
                | DealDamage value -> DealDamage(foldValue value)
                | other -> other
            instructions.Add(Apply(target, folded))
        | Chance(probability, yes, no) -> instructions.Add(Delegate(Chance(foldValue probability, yes, no)))
        | other -> instructions.Add(Delegate other)
    emit effect
    instructions.ToArray()

// Keep every leaf batch and the Interpreter's previous-target/event context.
let lower instructions =
    instructions |> Array.map (function Apply(target, command) -> ForTargets(target, command) | Delegate effect -> effect)
    |> Array.toList |> Sequence

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let source = """
 (unit caster (stats (speed 100) (max_hp 100)) (skill act (input_targets none)))
 (unit foe (stats (speed 1) (max_hp 100))
   (passive (trigger counter attack_contact enemy (per_action 1) (target owner) (targets enemies (ap 1))))
   (skill idle (input_targets none)))
 (scenario (seed 42) (max_turns 2)
   (fighter a caster blue (gauge 100) (ap 2) (max_ap 4)) (fighter b foe red)
   (act a act) (act a act))
 """
let baseline = Dsl.load "effect-ir.battle" source |> ok
let n = Rational.ofInt >> Number
let half = Number(Rational.tryCreate 1I 2I |> Option.get)
let apply target operation = ForTargets(Target.create target, operation)
let ap value = apply Self (ChangeActionPoints value)
let damage value = apply Enemies (DealDamage value)
let effect =
    Sequence [
        Sequence [ap (Add(n 1, n 2)); ap (n -2); Sequence []]
        When(Compare(n 2, Less, n 1), damage (n 99))
        Choose(Compare(Add(n 1, n 2), Equal, n 3), damage half, damage (n 99))
        damage half
        Chance(Add(half, Number(Rational.ofInt 0)), damage (n 3), damage (n 1))
        apply Self ExtraTurn
    ]

let configure effect =
    let patch (unit: ConfiguredUnit) =
        if unit.Input.Participant.Combatant.Id <> "a" then unit
        else
            let skills = unit.Skills |> Map.change "act" (Option.map (fun skill -> { skill with Effects = [("probe", effect)] }))
            { unit with Skills = skills }
    { baseline with Units = List.map patch baseline.Units }

let original, compiled = configure effect, configure (compile effect |> lower)
let run scenario = Scenario.run scenario |> ok
let check original compiled =
    if original.State <> compiled.State || original.Events <> compiled.Events || original.Outcome <> compiled.Outcome then
        failwith "IR changed state, event order, or RNG."
for seed in 0UL .. 31UL do
    check (run { original with Seed = seed }) (run { compiled with Seed = seed })
if not ((run original).Events |> List.exists (function ActionStarted action when action.Choice.SkillId = "counter" -> true | _ -> false)) then
    failwith "Expected a contact reaction before comparing the traces."
let exact scenario =
    let request =
        { Settings = { SearchSettings.Default with Policies = [RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive] }
          Mode = ExactMode.Single(fun view -> Seq.tryHead view.Choices)
          Limits = { MaxDepth = 2; MaxNodes = Some 64 }
          Budget = { MaxAttempts = Some 128; MaxSplits = Some 16 }
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
          Constraints = []; Metric = (fun checkpoint -> decimal checkpoint.State.Units["b"].Hp); RetainLeaves = true }
    ExactAnalysis.run request scenario |> ok
let a, b = exact original, exact compiled
if a.Summary <> b.Summary || a.Leaves <> b.Leaves || a.Splits <> b.Splits || a.Summary.Value.Total <> Rational.ofInt 1 then
    failwith "IR changed exact branches, traces, or probability mass."
let rejectedFusion = configure (Sequence [ap (n 1); damage (n 1); Chance(half, damage (n 3), damage (n 1)); apply Self ExtraTurn])
if (run original).Events = (run rejectedFusion).Events then failwith "Unsafe fusion was expected to change the trace."
let overkill = damage (Add(n 120, n 12))
let single effect = { configure effect with Actions = List.take 1 baseline.Actions }
let capped = run (single overkill)
check capped (run (single (compile overkill |> lower)))
assert (capped.State.Units["b"].Hp = 0)

let timed (scenario: Scenario) =
    let before = GC.GetAllocatedBytesForCurrentThread()
    let clock = Stopwatch.StartNew()
    for _ in 1 .. 100 do run scenario |> GC.KeepAlive
    clock.Elapsed.TotalMilliseconds / 100.0, (GC.GetAllocatedBytesForCurrentThread() - before) / 100L
let pairs =
    Array.init 9 (fun i ->
        if i % 2 = 0 then
            let x = timed original
            x, timed compiled
        else
            let y = timed compiled
            timed original, y)
let print label measurements =
    let timings = measurements |> Array.map fst |> Array.sort
    let bytes = measurements |> Array.map snd |> Array.sort
    printfn "%s median=%.3fms range=%.3f–%.3fms allocated=%dB/op" label timings[4] timings[0] timings[8] bytes[4]
print "AST" (pairs |> Array.map fst)
print "IR lowering + reference battle execution" (pairs |> Array.map snd)
printfn "32 seeds, %d exact leaves, %d splits, %d verified events" a.Leaves.Length a.Splits (run original).Events.Length
