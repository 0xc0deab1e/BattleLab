namespace BattleLab.Engine

type RandomError =
    | InvalidProbability of Rational
    | InvalidRandomBound of bigint

type RandomState =
    private
        { Stream: uint64
          Count: bigint }

    member state.DrawCount = state.Count

type ChanceResult =
    { Probability: Rational
      Sample: bigint option
      Succeeded: bool }

[<RequireQualifiedAccess>]
module BattleRandom =
    let initialize seed = { Stream = seed; Count = 0I }

    let private mask64 = (1I <<< 64) - 1I
    let private wrap64 (value: bigint) = uint64 (value &&& mask64)
    let private multiply (a: uint64) (b: uint64) = wrap64 (bigint a * bigint b)

    let next state =
        let stream = wrap64 (bigint state.Stream + bigint 0x9E3779B97F4A7C15UL)
        let first = multiply (stream ^^^ (stream >>> 30)) 0xBF58476D1CE4E5B9UL
        let second = multiply (first ^^^ (first >>> 27)) 0x94D049BB133111EBUL
        let value = second ^^^ (second >>> 31)
        value, { Stream = stream; Count = state.Count + 1I }

    let private sampleBelow (bound: bigint) state =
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
