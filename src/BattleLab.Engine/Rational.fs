namespace BattleLab.Engine

open System
open System.Numerics

[<StructuralEquality; NoComparison>]
type Rational =
    private
        { numerator: bigint
          denominator: bigint }

    member value.Numerator = value.numerator
    member value.Denominator = value.denominator

[<RequireQualifiedAccess>]
module Rational =
    let private create numerator denominator =
        let numerator, denominator = if denominator < 0I then -numerator, -denominator else numerator, denominator
        let divisor = BigInteger.GreatestCommonDivisor(numerator, denominator)

        { numerator = numerator / divisor
          denominator = denominator / divisor }

    let tryCreate numerator denominator =
        if denominator = 0I then None else Some(create numerator denominator)

    let internal ofBigInt value =
        { numerator = value
          denominator = 1I }

    let ofInt (value: int) = ofBigInt (bigint value)

    let ofDecimal (value: decimal) =
        let bits = Decimal.GetBits(value)
        let scale = (bits[3] >>> 16) &&& 0xff

        let magnitude =
            bigint (uint32 bits[0])
            + (bigint (uint32 bits[1]) <<< 32)
            + (bigint (uint32 bits[2]) <<< 64)

        let numerator = if bits[3] < 0 then -magnitude else magnitude
        create numerator (BigInteger.Pow(10I, scale))

    let internal compare left right =
        compare (left.numerator * right.denominator) (right.numerator * left.denominator)

    let internal add left right =
        create
            (left.numerator * right.denominator + right.numerator * left.denominator)
            (left.denominator * right.denominator)

    let internal subtract left right =
        create
            (left.numerator * right.denominator - right.numerator * left.denominator)
            (left.denominator * right.denominator)

    let internal multiply left right =
        create (left.numerator * right.numerator) (left.denominator * right.denominator)

    let private divide left right =
        create (left.numerator * right.denominator) (left.denominator * right.numerator)

    let internal divideByPositive left right = divide left right

    let internal tryDivide left right =
        if right.numerator = 0I then None else Some(divide left right)
