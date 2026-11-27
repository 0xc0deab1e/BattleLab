module BattleLab.ConsoleApp

open System
open System.Globalization
open System.Numerics
open BattleLab.Engine

let private culture = CultureInfo.InvariantCulture
let private decimalStyle = NumberStyles.AllowLeadingSign ||| NumberStyles.AllowDecimalPoint
let private defaultTurnCount = 8

let private example =
    [ { Id = "A"; Name = "A"; Speed = 200m; InitialGauge = 0m }
      { Id = "B"; Name = "B"; Speed = 150m; InitialGauge = 0m }
      { Id = "C"; Name = "C"; Speed = 100m; InitialGauge = 0m } ]

let private usage =
    "Usage: BattleLab.Console [--turns N] [--actor ID:NAME:SPEED:GAUGE]...\n"
    + "With no --actor arguments, runs the A/B/C example. Default turns: 8."

let private tryParseExactDecimal (input: string) =
    match Decimal.TryParse(input, decimalStyle, culture) with
    | false, _ -> None
    | true, value ->
        // TryParse can round excess digits. Compare the normalized input to the stored value.
        let parts = input.TrimStart('+', '-').Split('.')
        let integral = parts[0].TrimStart('0')
        let fractional = if parts.Length = 2 then parts[1].TrimEnd('0') else ""
        let whole = if integral = "" then "0" else integral
        let magnitude = if fractional = "" then whole else $"{whole}.{fractional}"
        let normalized = if input[0] = '-' && magnitude <> "0" then "-" + magnitude else magnitude

        if value.ToString("0.############################", culture) = normalized then Some value else None

let private parseCombatant (input: string) =
    match input.Split(':', StringSplitOptions.TrimEntries) with
    | [| id; name; speedText; gaugeText |] ->
        match tryParseExactDecimal speedText, tryParseExactDecimal gaugeText with
        | Some speed, Some gauge ->
            Ok { Id = id; Name = name; Speed = speed; InitialGauge = gauge }
        | _ -> Error $"Invalid speed or gauge in --actor '{input}'. Use numbers exactly representable as .NET decimals, with a dot."
    | _ -> Error $"Invalid --actor '{input}'. Expected ID:NAME:SPEED:GAUGE."

let private parseArguments arguments =
    let rec parse turnCount combatants remaining =
        match remaining with
        | [] ->
            let scenario = if List.isEmpty combatants then example else List.rev combatants
            Ok(defaultArg turnCount defaultTurnCount, scenario)
        | "--turns" :: value :: rest ->
            if Option.isSome turnCount then
                Error "--turns can be specified once."
            else
                match Int32.TryParse(value, NumberStyles.Integer, culture) with
                | true, count -> parse (Some count) combatants rest
                | false, _ -> Error $"Invalid turn count '{value}'."
        | "--actor" :: input :: rest ->
            match parseCombatant input with
            | Ok combatant -> parse turnCount (combatant :: combatants) rest
            | Error message -> Error message
        | [ "--turns" ] -> Error "--turns requires a count."
        | [ "--actor" ] -> Error "--actor requires ID:NAME:SPEED:GAUGE."
        | argument :: _ -> Error $"Unknown argument '{argument}'."

    parse None [] arguments

let private formatError error =
    match error with
    | InvalidCombatantCount count -> $"Expected 1 to 8 combatants, received {count}."
    | MissingCombatantId position -> $"Combatant {position} needs a nonblank ID."
    | MissingCombatantName id -> $"Combatant '{id}' needs a nonblank name."
    | DuplicateCombatantId id -> $"Duplicate combatant ID '{id}'."
    | InvalidSpeed(id, speed) -> $"Combatant '{id}' needs a positive speed. Received {speed.ToString(culture)}."
    | InvalidInitialGauge(id, gauge) ->
        $"Combatant '{id}' needs a nonnegative gauge. Received {gauge.ToString(culture)}."
    | InvalidTurnCount count -> $"Expected a nonnegative turn count, received {count}."
    | NoReadyActor -> "No actor was ready after advancing time."

let private formatFixed places (value: Rational) =
    let scale = BigInteger.Pow(10I, places)
    let scaled = value.Numerator * scale
    let quotient, remainder = BigInteger.DivRem(scaled, value.Denominator)
    // All displayed times and gauges are nonnegative. Round halfway values up.
    let rounded = if remainder * 2I >= value.Denominator then quotient + 1I else quotient
    let whole, fractional = BigInteger.DivRem(rounded, scale)
    whole.ToString(culture) + "." + fractional.ToString(culture).PadLeft(places, '0')

let private printScenario (combatants: Combatant list) (turns: Turn list) =
    let formatGauges snapshots =
        snapshots
        |> List.map (fun snapshot -> $"{snapshot.CombatantId}={formatFixed 2 snapshot.Gauge}")
        |> String.concat ", "

    printfn "Model: continuous-time turn gauge hypothesis (unverified in OUTERPLANE)."
    printfn "\nScenario"

    for combatant in combatants do
        let speed = combatant.Speed.ToString(culture)
        let gauge = combatant.InitialGauge.ToString(culture)
        printfn "%s [%s]: Speed=%s, Gauge=%s" combatant.Name combatant.Id speed gauge

    printfn "\nTurn  Time        Elapsed     Actor | Before | After"

    for turn in turns do
        let actor = if turn.ActorName = turn.ActorId then turn.ActorId else $"{turn.ActorName} [{turn.ActorId}]"
        printfn "%4d  %-10s  %-10s  %s | %s | %s"
            turn.Number (formatFixed 4 turn.Time) (formatFixed 4 turn.Elapsed) actor
            (formatGauges turn.Before) (formatGauges turn.After)

    let order = turns |> List.map (fun turn -> turn.ActorId) |> String.concat " -> "
    printfn "\nTurn Order"
    printfn "%s" (if List.isEmpty turns then "(none)" else order)

[<EntryPoint>]
let main args =
    match Array.toList args with
    | [ "--help" ] | [ "-h" ] ->
        printfn "%s" usage
        0
    | arguments ->
        match parseArguments arguments with
        | Error message ->
            eprintfn "%s\n%s" message usage
            2
        | Ok(count, combatants) ->
            match TurnSimulator.simulate count combatants with
            | Ok turns ->
                printScenario combatants turns
                0
            | Error error ->
                eprintfn "%s" (formatError error)
                if error = NoReadyActor then 1 else 2
