namespace BattleLab.Engine

type Element = Neutral | Fire | Water | Earth | Light | Dark

type DamageStats =
    { CriticalRate: Rational
      CriticalDamage: Rational
      Penetration: Rational
      DamageIncrease: Rational
      DamageReduction: Rational
      CriticalDamageReduction: Rational
      FinalDamageIncrease: Rational
      FinalDamageReduction: Rational
      Element: Element }

[<RequireQualifiedAccess>]
module DamageStats =
    let defaults =
        let zero = Rational.ofInt 0
        { CriticalRate = zero
          CriticalDamage = Rational.ofDecimal 1.5m
          Penetration = zero
          DamageIncrease = zero
          DamageReduction = zero
          CriticalDamageReduction = zero
          FinalDamageIncrease = zero
          FinalDamageReduction = zero
          Element = Neutral }

type CriticalPolicy = RollCritical | NeverCritical | AlwaysCritical

type DamageFormulaInput =
    { ScalingStat: Rational
      SkillMultiplier: Rational
      BaseBonus: Rational
      Defense: Rational
      Penetration: Rational
      CriticalDamage: Rational
      DamageIncrease: Rational
      DamageReduction: Rational
      CriticalDamageReduction: Rational
      AttackerElement: Element
      DefenderElement: Element
      FinalDamageIncrease: Rational
      FinalDamageReduction: Rational }

type DamageFormulaError =
    | NegativeFormulaInput of parameter: string * Rational
    | DamageRequestOutOfRange of Rational

type DamageCalculation =
    { FormulaId: string
      Input: DamageFormulaInput
      BaseDamage: Rational
      IsCritical: bool
      DamageMultiplierBeforeFloor: Rational
      DamageMultiplier: Rational
      FloorApplied: bool
      EffectivePenetration: Rational
      EffectiveDefense: Rational
      DefenseMultiplier: Rational
      ElementMultiplier: Rational
      FinalMultiplier: Rational
      ExactDamage: Rational
      RequestedDamage: int }

[<RequireQualifiedAccess>]
module DamageFormula =
    let private zero = Rational.ofInt 0
    let private one = Rational.ofInt 1
    let private floor = Rational.ofDecimal 0.3m
    let private defenseConstant = Rational.ofInt 1000

    let private atLeast minimum value =
        if Rational.compare value minimum < 0 then minimum else value

    let internal clampRate value =
        if Rational.compare value one > 0 then one else atLeast zero value

    let internal advantageMultiplier = Rational.ofDecimal 1.2m

    let internal elementMultiplier attacker defender =
        match attacker, defender with
        | Fire, Earth | Earth, Water | Water, Fire | Light, Dark | Dark, Light -> advantageMultiplier
        | Earth, Fire | Water, Earth | Fire, Water -> Rational.ofDecimal 0.8m
        | _ -> one

    let private finalMultiplier (input: DamageFormulaInput) =
        Rational.subtract (Rational.add one input.FinalDamageIncrease) input.FinalDamageReduction
        |> atLeast zero

    let internal calculateWithElementMultiplier element critical (input: DamageFormulaInput) =
        let baseDamage = Rational.add (Rational.multiply input.ScalingStat input.SkillMultiplier) input.BaseBonus
        let invalid =
            [ "scaling stat", input.ScalingStat; "skill multiplier", input.SkillMultiplier
              "defense", input.Defense; "base damage", baseDamage ]
            |> List.tryFind (fun (_, value) -> Rational.compare value zero < 0)

        match invalid with
        | Some (name, value) -> Error(NegativeFormulaInput(name, value))
        | None ->
            let penetration = clampRate input.Penetration
            let effectiveDefense = Rational.multiply input.Defense (Rational.subtract one penetration)
            let defense = Rational.divideByPositive defenseConstant (Rational.add defenseConstant effectiveDefense)
            let startingMultiplier = if critical then input.CriticalDamage else one
            let criticalReduction = if critical then input.CriticalDamageReduction else zero
            let additive =
                Rational.add startingMultiplier input.DamageIncrease
                |> fun value -> Rational.subtract value input.DamageReduction
                |> fun value -> Rational.subtract value criticalReduction
            let multiplier = atLeast floor additive
            let final = finalMultiplier input
            let exact = List.fold Rational.multiply baseDamage [ multiplier; defense; element; final ]
            let requested = exact.Numerator / exact.Denominator

            if requested > bigint System.Int32.MaxValue then Error(DamageRequestOutOfRange exact)
            else
                Ok
                    { FormulaId = "stat-damage-v1"
                      Input = input
                      BaseDamage = baseDamage
                      IsCritical = critical
                      DamageMultiplierBeforeFloor = additive
                      DamageMultiplier = multiplier
                      FloorApplied = Rational.compare additive floor < 0
                      EffectivePenetration = penetration
                      EffectiveDefense = effectiveDefense
                      DefenseMultiplier = defense
                      ElementMultiplier = element
                      FinalMultiplier = final
                      ExactDamage = exact
                      RequestedDamage = int requested }

    let calculate critical (input: DamageFormulaInput) =
        calculateWithElementMultiplier (elementMultiplier input.AttackerElement input.DefenderElement) critical input
