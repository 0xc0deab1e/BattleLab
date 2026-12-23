namespace BattleLab.Engine

type RandomError =
    | InvalidProbability of Rational
    | InvalidRandomBound of bigint

module internal InitialGaugeGrid =
    let size = 6

type ProbabilitySite =
    { Kind: string
      SourceId: string
      TargetId: string option
      Action: (int64 * int) option
      TriggerId: string option
      StatusInstanceId: int64 option }

[<RequireQualifiedAccess>]
type ProbabilityRequest =
    | Bernoulli of ProbabilitySite * Rational
    | ChooseTarget of ProbabilitySite * string list
    | InitialGauge of ProbabilitySite

[<RequireQualifiedAccess>]
type ProbabilityOutcome =
    | Pass of bool
    | Target of string
    | GaugeBonus of int

type ProbabilityAnswer =
    { Request: ProbabilityRequest
      Outcome: ProbabilityOutcome }

exception internal ProbabilityRequired of ProbabilityRequest
exception internal ProbabilityReplayMismatch of string

#if C05
type C05Mode = Replay | Continuation | Frame

// Request-scoped instrumentation. A fresh cursor still owns each answer list.
type internal C05Counter(mode: C05Mode) =
    member _.Mode = mode
    member val ProgramEvaluations = 0L with get, set
    member val Operations = 0L with get, set
    member val Captures = 0L with get, set
    member val Resumes = 0L with get, set
    member val Fallbacks = 0L with get, set
    member val MaximumPending = 0 with get, set
#endif

// A cursor belongs to one execution attempt of one boundary. It is never returned in a settled state.
type internal ReplayCursor(answers: ProbabilityAnswer list, stopEvent: (obj -> bool) option) =
    let mutable remaining = answers

    member _.Take request =
        match remaining with
        | [] -> raise (ProbabilityRequired request)
        | answer :: rest when answer.Request = request ->
            remaining <- rest
            answer.Outcome
        | _ -> raise (ProbabilityReplayMismatch "The replayed probability request changed.")

#if C05
    member val Research: C05Counter option = None with get, set
    member _.Remaining = remaining
#endif

    member _.IsConsumed = remaining.IsEmpty
    member _.StopsAt event = stopEvent |> Option.exists (fun stop -> stop event)

type RandomState =
    private
        { Stream: uint64
          Count: bigint
          Replay: ReplayCursor option }

    member state.DrawCount = state.Count

type ChanceResult =
    { Probability: Rational
      Sample: bigint option
      Succeeded: bool }

[<RequireQualifiedAccess>]
module BattleRandom =
    let initialize seed = { Stream = seed; Count = 0I; Replay = None }
    let internal attach cursor state = { state with Replay = Some cursor }
    let internal detach state = { state with Replay = None }
#if C05
    let internal c05Cursor state =
        state.Replay |> Option.bind (fun cursor -> cursor.Research |> Option.map (fun counter -> cursor, counter))
#endif
    let internal isReplaying state = state.Replay.IsSome
    let internal stopsAt event state = state.Replay |> Option.exists (fun cursor -> cursor.StopsAt event)

    let private mask64 = (1I <<< 64) - 1I
    let private wrap64 (value: bigint) = uint64 (value &&& mask64)
    let private multiply (a: uint64) (b: uint64) = wrap64 (bigint a * bigint b)

    let next state =
        let stream = wrap64 (bigint state.Stream + bigint 0x9E3779B97F4A7C15UL)
        let first = multiply (stream ^^^ (stream >>> 30)) 0xBF58476D1CE4E5B9UL
        let second = multiply (first ^^^ (first >>> 27)) 0x94D049BB133111EBUL
        let value = second ^^^ (second >>> 31)
        value, { state with Stream = stream; Count = state.Count + 1I }

    let internal sampleBelow (bound: bigint) state =
        let bits = (bound - 1I).GetBitLength()
        let rec read remaining value current =
            if remaining = 0L then value, current
            else
                let word, updated = next current
                let n = int (min 64L remaining)
                let chunk = bigint word &&& ((1I <<< n) - 1I)
                read (remaining - int64 n) ((value <<< n) ||| chunk) updated

        let rec accept current =
            let candidate, updated = read bits 0I current
            if candidate < bound then candidate, updated
            else accept updated

        accept state

    let nextBelow (bound: bigint) state =
        if bound <= 0I then Error(InvalidRandomBound bound)
        else Ok(sampleBelow bound state)

    let roll (probability: Rational) state =
        let numerator, denominator = probability.Numerator, probability.Denominator
        if numerator < 0I || numerator > denominator then Error(InvalidProbability probability)
        elif numerator = 0I || numerator = denominator then
            Ok({ Probability = probability; Sample = None; Succeeded = numerator = denominator }, state)
        else
            let sample, updated = sampleBelow denominator state
            Ok({ Probability = probability; Sample = Some sample; Succeeded = sample < numerator }, updated)

    let internal rollAt site (probability: Rational) state =
        match state.Replay with
        | Some cursor when probability.Numerator > 0I && probability.Numerator < probability.Denominator ->
            match cursor.Take(ProbabilityRequest.Bernoulli(site, probability)) with
            | ProbabilityOutcome.Pass passes -> Ok({ Probability = probability; Sample = None; Succeeded = passes }, state)
            | _ -> raise (ProbabilityReplayMismatch "Expected a Bernoulli outcome.")
        | _ -> roll probability state

    let internal chooseAt site (ids: string list) state =
        match state.Replay with
        | Some cursor when ids.Length > 1 ->
            match cursor.Take(ProbabilityRequest.ChooseTarget(site, ids)) with
            | ProbabilityOutcome.Target id ->
                match List.tryFindIndex ((=) id) ids with
                | Some index -> Ok(index, state)
                | None -> raise (ProbabilityReplayMismatch "The chosen target is no longer available.")
            | _ -> raise (ProbabilityReplayMismatch "Expected a target outcome.")
        | _ -> nextBelow (bigint ids.Length) state |> Result.map (fun (index, updated) -> int index, updated)

    let internal rollInitialGauge site state =
        match state.Replay with
        | Some cursor ->
            match cursor.Take(ProbabilityRequest.InitialGauge site) with
            | ProbabilityOutcome.GaugeBonus points when points >= 0 && points < InitialGaugeGrid.size -> points, state
            | _ -> raise (ProbabilityReplayMismatch "Expected an initial gauge bonus between 0 and 5.")
        | None ->
            let points, random = sampleBelow (bigint InitialGaugeGrid.size) state
            int points, random

[<RequireQualifiedAccess>]
module ProbabilityRequest =
    let outcomes = function
        | ProbabilityRequest.Bernoulli(_, rate) ->
            [ ProbabilityOutcome.Pass true, rate
              ProbabilityOutcome.Pass false, Rational.subtract (Rational.ofInt 1) rate ]
            |> List.filter (fun (_, weight) -> weight.Numerator > 0I)
        | ProbabilityRequest.ChooseTarget(_, ids) ->
            let weight = Rational.tryCreate 1I (bigint ids.Length)
            match weight with
            | Some weight -> ids |> List.map (fun id -> ProbabilityOutcome.Target id, weight)
            | None -> []
        | ProbabilityRequest.InitialGauge _ ->
            let weight = Rational.tryCreate 1I (bigint InitialGaugeGrid.size) |> Option.get
            [ for points in 0 .. InitialGaugeGrid.size - 1 -> ProbabilityOutcome.GaugeBonus points, weight ]
