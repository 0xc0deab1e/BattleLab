namespace BattleLab.Engine

/// Data-only syntax. Target.create materializes the default targeting policy.
module EffectAst =
    type LifeFilter = LivingOnly | DeadOnly | AnyLifeState

    type HitScope = PreviousEffect | CurrentAction

    type TargetSource =
        | Self
        | Allies
        | OtherAllies
        | Enemies
        | Chosen
        | PreviousTargets
        | HitTargets of HitScope

    type Stat = Hp | MaxHp | Gauge | Speed | Attack
    type Rank = Highest | Lowest
    type Comparison = Less | LessOrEqual | Equal | GreaterOrEqual | Greater | NotEqual

    type Target =
        { Source: TargetSource
          Life: LifeFilter
          Filters: Condition list
          RankBy: (Stat * Rank) option
          Limit: int option }

    and UnitReference =
        | Actor
        | CurrentTarget
        | Single of Target

    and Value =
        | Number of Rational
        | StatOf of UnitReference * Stat
        | HpRatio of UnitReference
        | TargetCount of Target
        | DistinctHitCount of HitScope
        | HitCount of HitScope
        | TotalDamage of HitScope
        | TotalHpLost of HitScope
        | Add of Value * Value
        | Subtract of Value * Value
        | Multiply of Value * Value
        | Divide of Value * Value
        | IfValue of Condition * Value * Value

    and Condition =
        | IsAlive of UnitReference
        | HasStatus of UnitReference * statusId: string
        | SkillIs of skillId: string
        | Compare of Value * Comparison * Value
        | IsEmpty of Target
        | And of Condition * Condition
        | Or of Condition * Condition
        | Not of Condition

    [<RequireQualifiedAccess>]
    module Target =
        let create source =
            { Source = source
              Life = LivingOnly
              Filters = []
              RankBy = None
              Limit = None }

    type Operation =
        | DealDamage of Value
        | RestoreHp of Value
        | Resurrect of Value
        | ChangeGauge of Value
        | AssignGauge of Value
        | ExtraTurn
        | AddStatus of statusId: string * turns: Value * blocksAction: bool * turnStartDamage: Value
        | ClearStatus of statusId: string
        | AssignCooldown of skillId: string * turns: Value
        | LowerCooldown of skillId: string * turns: Value
        | ClearCooldown of skillId: string
        | FollowUpSkill of skillId: string * targets: Target

    type Effect =
        | ForTargets of Target * Operation
        | When of Condition * Effect
        | Sequence of Effect list

    let number value = Number(Rational.ofInt value)
