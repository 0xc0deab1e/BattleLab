namespace BattleLab.Engine

type HitOutcome = NormalHit | CriticalHit | MissedHit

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

    let calculate input =
        if input.DamageRate = 0I || input.HitFactor = 0I then 0I
        else
            let raw = input.AttackStat * input.SkillFactor * input.HitFactor / 1000I
            let defended = afterDefense raw input.Defense input.PiercePowerRate input.FlatPiercePower
            let rated = defended * input.DamageRate / 1000I
            let marked = if input.Marked then rated * 1150I / 1000I else rated
            let elemental = marked * input.ElementRate / 1000I
            let hit = if input.Outcome = MissedHit then elemental * 500I / 1000I else elemental
            let reduction = if List.isEmpty input.FinalReductions then 0I else List.max input.FinalReductions
            max 1I (hit * (1000I - reduction) / 1000I / 1000I)

    let internal toRequest damage =
        if damage < 0I || damage > bigint System.Int32.MaxValue then
            Error(DamageRequestOutOfRange(Rational.ofBigInt damage))
        else Ok(int damage)
