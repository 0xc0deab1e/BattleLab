namespace BattleLab.Engine

[<RequireQualifiedAccess>]
module EffectResistance =
    let passRate effectiveness resilience =
        let zero = Rational.ofInt 0
        let scale = Rational.ofInt 100
        let gap = Rational.subtract resilience effectiveness
        let positiveGap = if Rational.compare gap zero > 0 then gap else zero
        Rational.divideByPositive scale (Rational.add scale positiveGap)
