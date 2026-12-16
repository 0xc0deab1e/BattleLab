module BattleLab.Research.C09Preparation

open BattleLab.Content
open BattleLab.Engine
open BattleLab.Engine.EffectAst

type Pass = Fold | Specialize | Flatten
type Instruction = Apply of Target * Operation | Original of Effect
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

