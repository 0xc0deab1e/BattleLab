namespace BattleLab.Engine

type HitOutcome = NormalHit | CriticalHit | MissedHit

type HitDecision = ResolveHitAs of HitOutcome | RollHit

type IntegerDamageInput =
    { AttackStat: bigint
      SkillFactor: bigint
      HitFactor: bigint
      Defense: bigint
      PiercePowerRate: bigint
      FlatPiercePower: bigint
      DamageRate: bigint
      ElementRate: bigint
      FinalReductions: bigint list
      Marked: bool
      Outcome: HitOutcome }

type ClipDamage =
    { TotalFactor: bigint
      ReferenceDamage: bigint
      RequestedDamage: bigint
      HitRuns: (bigint * int) list
      LandedHits: int64
      LastHitCorrection: bigint }

type ScaledDamagePlan =
    { Input: IntegerDamageInput
      CriticalDamageRate: bigint
      FinalDamageIncrease: bigint
      EvadeChance: Rational
      CriticalChance: Rational
      OpeningDecision: HitDecision
      Hits: (int * int * HitDecision option) list }

type DotDamageInput =
    { StatValue: bigint
      AttackRate: bigint
      Defense: bigint
      PiercePowerRate: bigint
      FlatPiercePower: bigint
      DamageReduction: bigint }

[<RequireQualifiedAccess>]
module QuantifiedDamage =
    let modelId = "stat-damage-v2"

    let replaceAttackStat proportional (effectiveStat: bigint) value =
        if proportional then effectiveStat * value / 1000I else effectiveStat + value

    let damageRate immune outcome (criticalDamage: bigint) criticalReduction increases reductions =
        if immune then 0I
        else
            let baseRate = if outcome = CriticalHit then criticalDamage - criticalReduction else 1000I
            max 300I (baseRate + List.sum increases - List.sum reductions)

    let private afterDefense (damage: bigint) defense penetration flatPierce =
        let term = max (-999000I) (defense * (1000I - min 1000I penetration) - flatPierce * 1000I)
        damage * 1000000I / (1000000I + term)

    let finalReduction input =
        if List.isEmpty input.FinalReductions then 0I else List.max input.FinalReductions

    let private calculateHit finalIncrease receivedMultiplier input =
        if input.DamageRate = 0I || input.HitFactor = 0I then 0I
        else
            let raw = input.AttackStat * input.SkillFactor * input.HitFactor / 1000I
            let defended = afterDefense raw input.Defense input.PiercePowerRate input.FlatPiercePower
            let rated = defended * input.DamageRate / 1000I
            let multiplier = if input.Marked then max 1150I receivedMultiplier else receivedMultiplier
            let received = if multiplier = 1000I then rated else rated * multiplier / 1000I
            let elemental = received * input.ElementRate / 1000I
            let hit = if input.Outcome = MissedHit then elemental * 500I / 1000I else elemental
            let reduction = finalReduction input
            max 1I (hit * (1000I + finalIncrease - reduction) / 1000I / 1000I)

    let calculate input = calculateHit 0I 1000I input

    /// HitRuns preserve execution order. Apply LastHitCorrection to the final positive-factor hit.
    let internal calculateScaledClip finalIncrease (receivedMultiplier: int) baseline (hits: (IntegerDamageInput * int) list) =
        let calculate = calculateHit finalIncrease (bigint receivedMultiplier)
        let hits = hits |> List.map (fun (input, count) -> input, max 1 count)
        let factor = hits |> List.sumBy (fun (input, count) -> input.HitFactor * bigint count)
        let reference = calculate { baseline with HitFactor = factor }
        let runs = hits |> List.map (fun (input, count) -> calculate input, count)
        let actual = runs |> List.sumBy (fun (damage, count) -> damage * bigint count)
        let landed = hits |> List.sumBy (fun (input, count) ->
            if input.HitFactor > 0I && input.Outcome <> MissedHit then int64 count else 0L)
        let correction = max 0I (reference - actual)
        { TotalFactor = factor; ReferenceDamage = reference; RequestedDamage = actual + correction
          HitRuns = runs; LandedHits = landed; LastHitCorrection = correction }

    let calculateClip baseline hits = calculateScaledClip 0I 1000 baseline hits

    let statDamageRate (stat: bigint) factor = min 1000I (stat * factor / 1000I)

    let missingTargetDamageRate (targetsHit: bigint) factor =
        if targetsHit < 1I || targetsHit > 4I then None
        else Some(factor * (4I - targetsHit))

    let calculateDot (input: DotDamageInput) =
        let raw = input.StatValue * input.AttackRate
        let defended = afterDefense raw input.Defense input.PiercePowerRate input.FlatPiercePower
        defended * (1000I - min 900I input.DamageReduction) / 1000I / 1000I

    let internal toRequest damage =
        if damage < 0I || damage > bigint System.Int32.MaxValue then
            Error(DamageRequestOutOfRange(Rational.ofBigInt damage))
        else Ok(int damage)
