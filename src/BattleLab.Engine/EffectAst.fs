namespace BattleLab.Engine

/// Data-only syntax. Target.create materializes the default targeting policy.
module EffectAst =

    type HitScope = PreviousEffect | CurrentAction
    type Stat =
        | Hp | MaxHp | HpRatioStat | Gauge | Speed | Attack | Defense
        | CriticalRate | CriticalDamage | Penetration
        | DamageIncrease | DamageReduction | CriticalDamageReduction
        | FinalDamageIncrease | FinalDamageReduction
        | Effectiveness | Resilience
    type Rank = Highest | Lowest
    type Comparison = Less | LessOrEqual | Equal | GreaterOrEqual | Greater | NotEqual
    type StatusEnding = RemovedAs of StatusRemoval | ReplacedEnding
    type EndedStatusField = PreviousValue | PreviousStacks | PreviousTurns

    type TargetSource =
        | Self
        | Allies
        | OtherAllies
        | Enemies
        | Chosen
        | ChosenPlus of Target
        | EventActionTargets
        | EventActionSelected
        | PreviousTargets
        | PreviousChainMember
        | NextChainMember
        | PreviousExecutedChainMember
        | ReservedChainMembers
        | ExecutedChainMembers
        | CancelledChainMembers
        | HitTargets of HitScope
        | ContactTargets of HitScope
        | RoleTarget of UnitReference

    and Target =
        { Source: TargetSource
          Life: LifeFilter
          Filters: Condition list
          RankBy: (Stat * Rank) option
          RandomOrder: bool
          Limit: int option }

    and UnitReference =
        | Actor
        | TurnActor
        | ActionActor
        | EffectOwner
        | StatusSource
        | EventSource
        | EventTarget
        | ParentActor
        | CurrentTarget
        | Single of Target

    and Value =
        | Number of Rational
        | StatOf of UnitReference * Stat
        | BaseStatOf of UnitReference * ModifierStat
        | StatusValue
        | StatusStacks
        | StatusValueAtEvent
        | StatusStacksAtEvent
        | StatusStacksOf of UnitReference * statusId: string
        | StatusCount of UnitReference * StatusCategory
        | DotCount of UnitReference * string * UnitReference option
        | HpRatio of UnitReference
        | TargetCount of Target
        | DeathCount of Target
        | BurstLevel
        | EventBurstLevel
        | ParentBurstLevel
        | ChainPosition
        | ChainCount
        | ChainExecutedCount
        | DispelledEnemyBuffCount of HitScope
        | ContactCount of HitScope
        | DistinctHitCount of HitScope
        | HitCount of HitScope
        | TotalDamage of HitScope
        | TotalHpLost of HitScope
        | EventHpBefore
        | EventHpAfter
        | EventHpBeforeRatio
        | EventHpAfterRatio
        | EndedStatus of EndedStatusField
        | ShieldRemaining of UnitReference
        | EventAbsorbedDamage
        | EventHpLost
        | EventClipHits
        | Add of Value * Value
        | Subtract of Value * Value
        | Multiply of Value * Value
        | Divide of Value * Value
        | IfValue of Condition * Value * Value

    and Condition =
        | HasElementAdvantage of UnitReference * UnitReference
        | SameElement of UnitReference * UnitReference
        | OpposingTeams of UnitReference * UnitReference
        | IsAlive of UnitReference
        | IsRageActive of UnitReference
        | IsBreakActive of UnitReference
        | HasStatus of UnitReference * statusId: string
        | HasStatusGroup of UnitReference * group: string
        | FormIs of UnitReference * form: string
        | SkillIs of skillId: string
        | EventWasLandedAttackHit
        | EventWasCritical
        | EventResolvedAdvantage
        | EventWasArea
        | ActionIsArea
        | ActionIsBasicSkill
        | BattleModeIs of BattleMode
        | EventActionHasSingleTarget
        | EventActionIsAttack
        | EventActionDispelled of StatusCategory * Target
        | EventActionIsArea
        | EventHasSingleTarget
        | EventSkillClassifiedAs of SkillClassification
        | EventWasAttackDefeat
        | OwnerIsTurnActor
        | EventStatusIs of statusId: string
        | EventStatusExpired of statusId: string
        | EventStatusEndedAs of StatusEnding
        | EventActionKindIs of ActionKind
        | EventChainOpener
        | ActionKindIs of ActionKind
        | EventTurnSourceIs of TurnSource
        | BattleTypeIs of UnitReference * string
        | HasCombatTag of UnitReference * CombatTag
        | ElementIs of UnitReference * Element
        | EventSkillIs of skillId: string
        | EventIsBasicSkill
        | ParentSkillIs of skillId: string
        | ParentActionKindIs of ActionKind
        | HasParentAction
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
              RandomOrder = false
              Limit = None }

        let rec private validTarget actionPolicy scoped target =
            not target.RandomOrder
            && (match target.Source with
                | Self | Allies | OtherAllies | Enemies -> true
                | RoleTarget role -> validRole actionPolicy scoped role
                | _ -> false)
            && List.forall (validCondition actionPolicy true) target.Filters
        and private validRole actionPolicy scoped = function
            | Actor | ActionActor | EffectOwner -> true
            | CurrentTarget -> scoped
            | Single target -> validTarget actionPolicy scoped target
            | _ -> false
        and private validValue actionPolicy scoped = function
            | Number _ -> true
            | BurstLevel -> actionPolicy
            | StatOf(role,_) | BaseStatOf(role,_) | HpRatio role -> validRole actionPolicy scoped role
            | StatusStacksOf(role,_) | ShieldRemaining role -> validRole actionPolicy scoped role
            | StatusCount(role,_) -> validRole actionPolicy scoped role
            | DotCount(role,_,source) -> validRole actionPolicy scoped role && Option.forall (validRole actionPolicy scoped) source
            | TargetCount target | DeathCount target -> validTarget actionPolicy scoped target
            | Add(a,b) | Subtract(a,b) | Multiply(a,b) | Divide(a,b) ->
                validValue actionPolicy scoped a && validValue actionPolicy scoped b
            | IfValue(test,a,b) ->
                validCondition actionPolicy scoped test && validValue actionPolicy scoped a && validValue actionPolicy scoped b
            | _ -> false
        and private validCondition actionPolicy scoped = function
            | ActionKindIs _ | SkillIs _ -> actionPolicy
            | IsRageActive role
            | IsBreakActive role
            | IsAlive role | HasStatus(role,_) | HasStatusGroup(role,_) | FormIs(role,_) | BattleTypeIs(role,_) | HasCombatTag(role,_) | ElementIs(role,_) -> validRole actionPolicy scoped role
            | HasElementAdvantage(a,b) | SameElement(a,b) | OpposingTeams(a,b) ->
                validRole actionPolicy scoped a && validRole actionPolicy scoped b
            | Compare(a,_,b) -> validValue actionPolicy scoped a && validValue actionPolicy scoped b
            | IsEmpty target -> validTarget actionPolicy scoped target
            | And(a,b) | Or(a,b) -> validCondition actionPolicy scoped a && validCondition actionPolicy scoped b
            | Not test -> validCondition actionPolicy scoped test
            | _ -> false

        let isInputSelector target = validTarget false false target
        let isInputCondition test = validCondition false false test
        let isActionPolicyCondition test = validCondition true false test
        let isDamageRateCondition test = validCondition true true test
        let isDamageRateValue expression = validValue true true expression

    type DamagePolicyRule = { Condition: Condition option; Patches: DamagePolicyPatch list }

    type WeaknessAmount = FlatWeakness of Value | RelativeWeakness of WeaknessRounding * Value
    type WeaknessScope = OwnWeakness | OtherAlliesWeakness | ReceivedOrdinaryWeakness

    type SkillDamageBonus =
        | BonusPenetration of Value
        | BonusCriticalRate of Value
        | BonusCriticalDamage of Value
        | BonusDamageIncrease of Value
        | BonusFinalDamageIncrease of Value

    type DamageRateScope = OwnDamageRate | OwnNonCriticalDamageRate | OtherAlliesDamageRate | ReceivedDamageReduction
    type DamageRateModifier = { Condition: Condition; Amount: Value }

    type DamageRateBonus =
        | AddDamageRate of Value
        | AddStatDamageRate of stat: Value * factor: Value
        | AddMissingTargetsDamageRate of targetsHit: Value * factor: Value

    type DefenseBypass = KeepDefense | IgnoreDefense | IgnoreDefenseFor of Target

    type SkillDamageBasis =
        | UseAttack
        | ReplaceAttack of stat: Value * proportional: bool * adjustment: Value
        | ScaleValue of scaling: Value * multiplier: Value * baseBonus: Value option

    type SkillDamage =
        { AttackBasis: SkillDamageBasis
          Factor: Value
          FlatPierce: Value
          PierceRateBonus: Value
          DefenseBypass: DefenseBypass
          Decision: HitDecision
          EvadeChance: Value
          Marked: bool
          Bonuses: SkillDamageBonus list
          RateBonuses: DamageRateBonus list
          Hits: (int * int * HitDecision option) list }

    [<RequireQualifiedAccess>]
    module SkillDamage =
        let create basis factor decision =
            let zero = Number(Rational.ofInt 0)
            { AttackBasis = basis; Factor = factor; FlatPierce = zero; PierceRateBonus = zero
              DefenseBypass = KeepDefense; Decision = decision; EvadeChance = zero; Marked = false
              Bonuses = []; RateBonuses = []; Hits = [] }

    type SlotCooldownChange = SetSlotCooldown of Value | RaiseSlotCooldown of Value | LowerSlotCooldown of Value | ClearSlotCooldown

    type Operation =
        | MarkUnquantifiedHit of preventsCounter: bool
        | MarkResponseProtectedHit
        | MarkCriticalContact of preventsCounter: bool * preventsOtherResponses: bool * criticalBonuses: Value list
        | MarkAttackVariant of variant: string
        | ExtendBuffs of Value
        | ExtendDebuffs of Value
        | ShortenBuffs of Value
        | ChangeActionPoints of Value
        | DealWeaknessDamage of Value
        | RestoreWeakness
        | RecoverWeakness of Value
        | ChangeChainPoints of Value
        | DealDamage of Value
        | DealCriticalDamage of Value
        | DealDamageWith of DamageProfile * Value
        | DealScaledDamage of SkillDamage
        | WithDamagePolicy of DamagePolicyPatch list * Operation
        | WithQueuedWeaknessModifier of WeaknessAmount * Operation
        | DealDotDamage of scaling: Value * permille: Value * flatPierce: Value
        | ExplodeDots of DotSelector * UnitReference option * permille: Value * consume: bool * shorten: Value
        | RestoreHp of Value
        | PayHpCost of Value
        | Resurrect of Value
        | DefeatTarget of cause: string
        | ChangeGauge of Value
        | AssignGauge of Value
        | ExtraTurn
        | AddStatus of statusId: string * turns: Value * blocksAction: bool * turnStartDamage: Value
        | ApplyDefined of statusId: string * value: Value
        | InvertBuff of buff: string * debuff: string * value: Value
        | ApplyDefinedFor of statusId: string * value: Value * turns: Value
        | StealBuff of statusId: string
        | StealAllBuffs
        | StealRandomBuffs of Value
        | TransferBuffsToAllies of count: Value option
        | CopyBuffs of turns: Value option
        | ExtendDefinedStatus of statusId: string * turns: Value
        | ShortenDebuffs of turns: Value
        | ClearStatus of statusId: string
        | ClearDebuffs of count: int option
        | ClearBuffs of count: int option
        | ForceClearStatus of statusId: string
        | AssignCooldown of skillId: string * turns: Value
        | LowerCooldown of skillId: string * turns: Value
        | LowerAllCooldowns of turns: Value
        | RaiseCooldown of skillId: string * turns: Value
        | RaiseAllCooldowns of turns: Value * includeReady: bool
        | RaiseUltimateCooldown of turns: Value
        | ClearCooldown of skillId: string
        | ClearAllCooldowns
        | ChangeSlotCooldown of SkillSlot * SlotCooldownChange
        | FollowUpSkill of skillId: string * targets: Target
        | FollowUpUsingSkill of skillId: string
        | InvokeSkill of skillId: string * targets: Target option * ReactionEligibility
        | InvokeSkillWithContract of skillId: string * targets: Target * ReactionEligibility * TargetContractMode
        | AssistAttack of damageRate: Value
        | UseChainMember of skillId: string * targets: Target option

    type ApplicationPolicy =
        { Kind: ApplicationKind
          TargetLife: LifeFilter
          Requirement: Condition option
          Activation: Value option
          ResistanceBonus: Value option
          IgnoreImmunity: bool
          DebuffImmunityApplies: bool option }

    [<RequireQualifiedAccess>]
    module ApplicationPolicy =
        let create kind =
            { Kind = kind
              TargetLife = LivingOnly
              Requirement = None
              Activation = None
              ResistanceBonus = None
              IgnoreImmunity = false
              DebuffImmunityApplies = None }

    type TargetEffect =
        | Execute of Operation
        | TargetSequence of TargetEffect list
        | TargetWhen of Condition * TargetEffect
        | TargetChance of probability: Value * success: TargetEffect * failure: TargetEffect
        | Attempt of ApplicationPolicy * TargetEffect

    type Effect =
        | ForTargets of Target * Operation
        | Choose of Condition * Effect * Effect
        | When of Condition * Effect
        | Sequence of Effect list
        | Chance of probability: Value * success: Effect * failure: Effect
        | ForEachTarget of Target * TargetEffect

    type EventKind =
        | OnEnteredBattle | OnAttackContact
        | OnRageEntered | OnRageEnded
        | OnBreakEntered | OnBreakRecovered
        | OnTurnAcquired | OnTurnStarted | BeforeTurnConsumed | OnTurnConsumed | OnTurnEnded | OnActionSkipped
        | OnActionStarted | OnActionFinished | OnActionCancelled | OnCounterSkillFinished | OnChainFinished
        | OnBeforeSkillEffects | OnSkillUsed | OnEffectActivated
        | OnAttackHit | OnDamageApplied | OnDamageBlocked | OnDamageShared | OnShieldAbsorbed | OnHealed | OnHpChanged
        | OnStatusApplied | OnStatusReplaced | OnStatusRefreshed | OnStatusDurationExtended | OnStatusStacksChanged | OnStatusRemoved
        | OnDebuffApplied | OnStatusDurationReduced
        | OnDeath | OnRevival | OnEffectResisted

    type EventSubject = AnySubject | Owner | Ally | OtherAlly | Enemy

    type TriggerPayload =
        | IndependentEffect of Effect
        | ReferencedSkill of skillId: string * CooldownPolicy
        | BasicCounter
        | EquipmentCounter

    type Trigger =
        { Id: string
          Event: EventKind
          Source: EventSubject
          Target: EventSubject
          Condition: Condition option
          Probability: Value option
          Limit: ActivationLimit
          Kind: ActionKind
          Performer: UnitReference
          Boundary: TriggerBoundary
          OwnerLife: LifeFilter option
          RequiresStatus: bool
          TargetContract: TargetContractMode
          Eligibility: ReactionEligibility
          Targets: Target option
          Payload: TriggerPayload }

    [<RequireQualifiedAccess>]
    module Trigger =
        let private define id event payload =
            { Id = id
              Event = event
              Source = AnySubject
              Target = AnySubject
              Condition = None
              Probability = None
              Limit = Unlimited
              Kind = Reaction
              Performer = EffectOwner
              Boundary = AfterAction
              OwnerLife = None
              RequiresStatus = true
              TargetContract = PreserveInputContract
              Eligibility = ReactionEligibility.standard
              Targets = None
              Payload = payload }

        let create id event effect = define id event (IndependentEffect effect)
        let useSkill id event skillId cooldown = define id event (ReferencedSkill(skillId, cooldown))
        let basicCounter id event = define id event BasicCounter
        let equipmentCounter id = define id OnAttackContact EquipmentCounter

    type StatusDefinition =
        { Policy: StatusPolicy
          Triggers: Trigger list
          DamageRateModifiers: DamageRateModifier list }

    [<RequireQualifiedAccess>]
    module Activation =
        let perTurns turns activations = PerTurns(OwnerTurns, turns, activations)

    let number value = Number(Rational.ofInt value)
    let percent value = Divide(Number(Rational.ofDecimal value), number 100)
