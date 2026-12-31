namespace BattleLab.Engine

type TeamId = string

type BattleStatus =
    { RemainingTurns: int
      BlocksAction: bool
      TurnStartDamage: int }

type BattleParticipant =
    { Combatant: Combatant
      Team: TeamId
      MaxHp: int
      BattleType: string option }

type ActivationUsage =
    | BattleActivationCount of int
    | TurnActivationHistory of int64 list

type StatusCategory = Buff | Debuff | Unique

type ApplicationKind =
    | StatusEffect of statusId: string
    | GaugeReduction
    | CooldownIncrease
    | BuffDispel
    | ActionPointReduction
    | BuffSteal
    | OtherApplication of effectId: string

type ImmunityRule =
    | DebuffImmunity
    | ImmuneToEffect of ApplicationKind
    | ImmuneToStatusGroup of string

type ApplicationProfile =
    { Effectiveness: Rational
      Resilience: Rational
      InnateImmunities: Set<ImmunityRule>
      Restrictions: Set<ApplicationKind> }

[<RequireQualifiedAccess>]
module ApplicationProfile =
    let defaults =
        { Effectiveness = Rational.ofInt 0
          Resilience = Rational.ofInt 0
          InnateImmunities = Set.empty
          Restrictions = Set.empty }
type StatusEndEvent = HolderDied | SourceDied | HolderRevived | ChainEnded
type Duration = OwnerTurnStart of int | OwnerTurnEnd of int | UntilEvent of StatusEndEvent | Permanent
type DurationTickPolicy = TickOnBoundary | SkipHolderGrantTurn

type StackPolicy = Replace | ReplacePerSource | RefreshDuration | AddStacks of maximum: int | Independent

type ModifierStat =
    | AttackStat | DefenseStat | SpeedStat
    | CriticalRateStat | CriticalDamageStat | PenetrationStat
    | DamageIncreaseStat | DamageReductionStat | CriticalDamageReductionStat
    | FinalDamageIncreaseStat | FinalDamageReductionStat
    | EffectivenessStat | ResilienceStat
    | GaugeGainRateStat
type LostHpStatBasis = BaseStat | CharacterSpeed | PercentagePointBasis
type ModifierAmount =
    | Flat of Rational
    | Rate of Rational
    | LostHpRate of rate: Rational * fullEfficiencyLoss: Rational * basis: LostHpStatBasis
type ModifierCondition = Always | HasLivingOtherAlly | NonBasicSkillAttack | OnApplication of ModifierCondition
type ModifierRefreshPolicy = KeepApplicationConditions | RecheckApplicationConditions

type Modifier =
    { Stat: ModifierStat
      Amount: ModifierAmount
      Condition: ModifierCondition }

type DamageKind = AttackDamageKind | PeriodicDamage | AdditionalDamage | SharedDamage

type SuppressedResponse = SuppressCounter | SuppressRevenge | SuppressSwiftResponse

type DamagePolicy =
    { IsArea: bool
      PreventsRevival: bool
      PenetrationBonus: Rational
      SuppressedResponses: Set<SuppressedResponse> }

type DamagePolicyPatch =
    | SetArea of bool
    | SetRevivalBlocked of bool
    | SetPenetrationBonus of Rational
    | AddSuppressedResponses of Set<SuppressedResponse>
    | RemoveSuppressedResponses of Set<SuppressedResponse>
    | ReplaceSuppressedResponses of Set<SuppressedResponse>

[<RequireQualifiedAccess>]
module DamagePolicy =
    let standard =
        { IsArea = false; PreventsRevival = false; PenetrationBonus = Rational.ofInt 0
          SuppressedResponses = Set.empty }

    let apply policy patches =
        patches |> List.fold (fun current patch ->
            match patch with
            | SetArea area -> { current with IsArea = area }
            | SetRevivalBlocked blocked -> { current with PreventsRevival = blocked }
            | SetPenetrationBonus bonus -> { current with PenetrationBonus = bonus }
            | AddSuppressedResponses responses -> { current with SuppressedResponses = Set.union current.SuppressedResponses responses }
            | RemoveSuppressedResponses responses -> { current with SuppressedResponses = Set.difference current.SuppressedResponses responses }
            | ReplaceSuppressedResponses responses -> { current with SuppressedResponses = responses }) policy

type DamageProfile =
    { Kind: DamageKind
      IsAttackHit: bool
      IsCritical: bool
      CanKill: bool
      Policy: DamagePolicy
      DotFamily: string option }

[<RequireQualifiedAccess>]
module DamageProfile =
    let attack critical = { Kind = AttackDamageKind; IsAttackHit = true; IsCritical = critical; CanKill = true; Policy = DamagePolicy.standard; DotFamily = None }
    let additional = { Kind = AdditionalDamage; IsAttackHit = false; IsCritical = false; CanKill = true; Policy = DamagePolicy.standard; DotFamily = None }
    let periodic = { additional with Kind = PeriodicDamage }

type DamageBasis = FixedAmount | StatFormula | SharedAllocation

type DamageScope = Incoming | OtherAllyIncoming | EnemyIncoming

type DamageCondition =
    | HolderIsOnlyLivingBattleType of string
    | AnyDamage
    | DamageKindIs of DamageKind
    | DamageSourceElementIs of Element
    | DamageTargetElementIs of Element
    | DamageDotFamilyIs of string
    | DamageFromStatusSource
    | DamageFromHolderAlly
    | DamageBasisIs of DamageBasis
    | DamageFromChain of bool
    | DamageHasAction of bool
    | DamageIsAttackHit of bool
    | DamageIsCritical of bool
    | DamageIsArea of bool
    | DamageAtLeast of int
    | AllDamageConditions of DamageCondition list

type DamageBudgetBasis = HpLoss | HpLossAndShield

type DamageBudgetPolicy =
    { MaxHpFraction: Rational
      Basis: DamageBudgetBasis
      CappedKinds: Set<DamageKind>
      ConsumingKinds: Set<DamageKind> }

type DamageIntervention =
    | AddDamage of int
    | ScaleDamage of Rational
    | BlockDamage
    | ShareDamage of Rational
    | ShareDamageByMaxHp of Rational
    | AbsorbWithStatusValue
    | RetainHp of minimum: int
    | CapIncomingRequest of maximum: int
    | SharedTurnBudget of DamageBudgetPolicy

type DamageInterceptor =
    { Scope: DamageScope
      Condition: DamageCondition
      Priority: int
      Intervention: DamageIntervention }

[<RequireQualifiedAccess>]
module DamageInterceptor =
    let incoming intervention =
        { Scope = Incoming; Condition = AnyDamage; Priority = 0; Intervention = intervention }

type BuffChange = NewBuff | RefreshBuff | AddBuffStack | ExtendBuffDuration

type DotTiming = DotTurnStart | DotTurnEnd
type DotSelector = DotStatus of string | DotFamily of string

type DotBasis =
    | DotConstant of int
    | DotValue
    | DotRemainingTurns
    | DotSourceAttack
    | DotSourceMaxHp
    | DotHolderMaxHp

type StatusDotPolicy =
    { Family: string
      Timing: DotTiming
      Basis: DotBasis
      Factor: int
      PerStack: bool
      Snapshot: bool
      UseDefense: bool
      UsePierce: bool
      UseReduction: bool }

type StatusDotStats =
    { Basis: bigint
      Defense: bigint
      Penetration: bigint
      Reduction: bigint }

type StatusPolicy =
    { Id: string
      Category: StatusCategory
      SemanticGroup: string option
      BlocksAction: bool
      BlocksReactionSkills: bool
      Stealthed: bool
      SelectBasicSkillOnly: bool
      ProvokeToSource: bool
      BlocksHealing: bool
      BlocksSurvivalEffects: bool
      BlockedBuffChanges: Set<BuffChange>
      TurnStartDamage: int
      PeriodicDamage: StatusDotPolicy option
      Duration: Duration
      DurationTick: DurationTickPolicy
      EndsOnHolderDeath: bool
      EndsOnSourceDeath: bool
      UsesAttackContactCharges: bool
      LethalRecovery: Rational option
      StackPolicy: StackPolicy
      Modifiers: Modifier list
      ModifierRefresh: ModifierRefreshPolicy
      ElementOverride: Element option
      AttackAdvantageAgainst: Set<Element>
      Immunities: Set<ImmunityRule>
      Interceptors: DamageInterceptor list
      ReceivedAttackMultiplier: int
      Dispellable: bool
      BurstCostReduction: Rational }

[<RequireQualifiedAccess>]
module StatusPolicy =
    let create id =
        { Id = id
          Category = Unique
          SemanticGroup = None
          BlocksAction = false
          BlocksReactionSkills = false
          Stealthed = false
          SelectBasicSkillOnly = false
          ProvokeToSource = false
          BlocksHealing = false
          BlocksSurvivalEffects = false
          BlockedBuffChanges = Set.empty
          TurnStartDamage = 0
          PeriodicDamage = None
          Duration = Permanent
          DurationTick = TickOnBoundary
          EndsOnHolderDeath = false
          EndsOnSourceDeath = false
          UsesAttackContactCharges = false
          LethalRecovery = None
          StackPolicy = Replace
          Modifiers = []
          ModifierRefresh = KeepApplicationConditions
          ElementOverride = None
          AttackAdvantageAgainst = Set.empty
          Immunities = Set.empty
          Interceptors = []
          ReceivedAttackMultiplier = 1000
          Dispellable = true
          BurstCostReduction = Rational.ofInt 0 }

type StatusInstance =
    { InstanceId: int64
      Definition: StatusPolicy
      SourceId: string
      HolderId: string
      RemainingTurns: int option
      LastGrantedOnHolderTurn: int64 option
      ActiveApplicationModifiers: Set<int>
      Stacks: int
      Value: Rational
      DotSnapshot: StatusDotStats option
      Activations: Map<string, ActivationUsage> }

[<RequireQualifiedAccess>]
module StatusInstance =
    let internal duration = function
        | OwnerTurnStart turns | OwnerTurnEnd turns -> Some turns
        | UntilEvent _ | Permanent -> None

    let create instanceId source holder definition value =
        { InstanceId = instanceId
          Definition = definition
          SourceId = source
          HolderId = holder
          RemainingTurns = duration definition.Duration
          LastGrantedOnHolderTurn = None
          ActiveApplicationModifiers = Set.empty
          Stacks = 1
          Value = value
          DotSnapshot = None
          Activations = Map.empty }

    let legacy instanceId source holder statusId (status: BattleStatus) =
        let definition =
            { StatusPolicy.create statusId with
                BlocksAction = status.BlocksAction
                TurnStartDamage = status.TurnStartDamage
                Duration = OwnerTurnEnd status.RemainingTurns }
        create instanceId source holder definition (Rational.ofInt 0)

    let internal tryFind (binding: StatusInstance) statuses =
        Map.tryFind binding.Definition.Id statuses
        |> Option.bind (List.tryFind (fun instance -> instance.InstanceId = binding.InstanceId))

    let all statuses = statuses |> Map.values |> Seq.collect id

type CombatTag = Boss | Irregular | GlicysUnderling

type SkillSlot = UltimateSlot | NumberedSlot of int

type LethalForm =
    { Id: string
      EntrySkill: string
      RemovedStatuses: Set<string> }

type RageTrigger = OwnTurns of int | HpThreshold of int

type RageExpiry = BeforeOwnTurn | AfterOwnTurn

type RageDefinition =
    { Trigger: RageTrigger
      OwnTurnDuration: int
      Expiry: RageExpiry
      Repeat: bool
      CancelOnBreak: bool
      EntrySkill: string option
      ExitSkill: string option }

type RageState =
    { Rule: RageDefinition
      ExpiresAtOwnTurn: int64 option
      HasEntered: bool
      WasBelowThreshold: bool }

type RageEndReason = RageExpired | RageBroken | RageDied

type WeaknessGauge = { Current: int; Maximum: int }

type TeamStatEffect = TeamMaxHpRate | TeamStatRate of ModifierStat | TeamStatAdd of ModifierStat

type TeamStatOption = { SourceId: int; Effect: TeamStatEffect; Permille: int }

type BattleUnit =
    { Id: string
      Team: TeamId
      Hp: int
      MaxHp: int
      Attack: int
      Defense: int
      DamageStats: DamageStats
      CombatTags: Set<CombatTag>
      Application: ApplicationProfile
      BattleType: string option
      ActionPoints: int
      MaxActionPoints: int option
      WeaknessGauge: WeaknessGauge option
      IsBreakActive: bool
      Rage: RageState option
      IsDead: bool
      RevivalProhibited: bool
      Speed: Rational
      CharacterBaseSpeed: Rational
      Gauge: Rational
      Cooldowns: Map<string, int>
      UltimateSkill: string option
      Statuses: Map<string, StatusInstance list>
      DeathCount: int64
      Form: string option
      LethalForm: LethalForm option
      EntryActionPoints: int
      BaseMaxHp: int
      TeamReceivedHealing: int
      EnemyAttackReductionPermille: int
      TeamStatOptions: TeamStatOption list
      TurnsConsumed: int64 }
    member unit.IsRageActive =
        not unit.IsDead && unit.Hp > 0 && (unit.Rage |> Option.exists (fun rage -> rage.ExpiresAtOwnTurn.IsSome))
    member unit.EffectiveElement =
        unit.Statuses
        |> StatusInstance.all
        |> Seq.sortByDescending _.InstanceId
        |> Seq.tryPick (fun instance -> instance.Definition.ElementOverride)
        |> Option.defaultValue unit.DamageStats.Element

[<RequireQualifiedAccess>]
module internal SurvivalReception =
    let private hasBlock predicate (target: BattleUnit) =
        target.Statuses |> StatusInstance.all |> Seq.exists (fun status -> predicate status.Definition)

    let blocked target = hasBlock _.BlocksSurvivalEffects target

    let healingBlocked target =
        hasBlock (fun definition -> definition.BlocksHealing || definition.BlocksSurvivalEffects) target

    let protectsHp = function
        | AbsorbWithStatusValue | BlockDamage -> true
        | RetainHp minimum -> minimum > 0
        | _ -> false

    let rejectsStatus target (definition: StatusPolicy) =
        let protectsHolder rule = rule.Scope = Incoming && protectsHp rule.Intervention
        (definition.LethalRecovery.IsSome || List.exists protectsHolder definition.Interceptors)
        && blocked target

[<RequireQualifiedAccess>]
module internal BuffApplication =
    let blocked (target: BattleUnit) category changes =
        if category <> Buff then None
        else
            target.Statuses
            |> StatusInstance.all
            |> Seq.collect (fun status -> status.Definition.BlockedBuffChanges)
            |> Set.ofSeq
            |> Set.intersect changes
            |> Seq.tryHead

    let application (target: BattleUnit) (definition: StatusPolicy) =
        let changes =
            match definition.StackPolicy, Map.tryFind definition.Id target.Statuses with
            | RefreshDuration, Some (_ :: _) -> Set.singleton RefreshBuff
            | AddStacks limit, Some (prior :: _) when prior.Stacks < limit -> Set.ofList [RefreshBuff; AddBuffStack]
            | AddStacks _, Some (_ :: _) -> Set.singleton RefreshBuff
            | _ -> Set.singleton NewBuff
        blocked target definition.Category changes

type BattleMode = PvE | PvP

type BattleState =
    { Mode: BattleMode
      Units: Map<string, BattleUnit>
      TeamStatRates: Map<string, Map<TeamStatEffect, int>>
      TeamChainPoints: Map<TeamId, int>
      TeamChainPointLimits: Map<TeamId, int>
      Order: string list
      Time: Rational
      TurnsConsumed: int64
      Activations: Map<string * string, ActivationUsage>
      NextStatusId: int64
      Random: RandomState
      ExtraTurn: string option }

type BattleOutcome =
    | Ongoing
    | Victory of TeamId
    | Draw
    | StageTurnLimitFailed

type TurnSource =
    | Normal
    | Extra

type BattleTurn =
    { ActorId: string
      Source: TurnSource }

type ActionChoice =
    { SkillId: string
      BurstLevel: int
      Targets: string list }

type ActionKind =
    | Selected
    | Invoked
    | FollowUp
    | Counter
    | Revenge
    | SwiftResponse
    | Reaction
    | DeathReaction
    | Assist
    | ChainMember

type LifeFilter = LivingOnly | DeadOnly | AnyLifeState

[<RequireQualifiedAccess>]
module LifeFilter =
    let matches life (unit: BattleUnit) =
        match life with
        | LivingOnly -> not unit.IsDead
        | DeadOnly -> unit.IsDead
        | AnyLifeState -> true

type ReactionEligibility =
    { Life: LifeFilter
      RequiresAction: bool
      RequiresCooldown: bool
      RequiresRevivalAllowed: bool }

[<RequireQualifiedAccess>]
module ReactionEligibility =
    let standard = { Life = LivingOnly; RequiresAction = true; RequiresCooldown = true; RequiresRevivalAllowed = false }

type CooldownPolicy =
    | FromSkillEffect
    | KeepCooldown
    | SetCooldownOnUse of turns: int

type ActionPayload =
    | UseSkill of CooldownPolicy
    | ExecuteEffect

type PendingAction =
    { ActorId: string
      Kind: ActionKind
      Choice: ActionChoice
      Payload: ActionPayload
      Eligibility: ReactionEligibility
      AssistDamageRate: int }

[<RequireQualifiedAccess>]
module PendingAction =
    let create actor kind choice payload =
        { ActorId = actor; Kind = kind; Choice = choice; Payload = payload
          Eligibility = ReactionEligibility.standard; AssistDamageRate = 0 }

    let usesSkill action =
        match action.Payload with UseSkill _ -> true | ExecuteEffect -> false

    let usesSkillId id action = usesSkill action && action.Choice.SkillId = id

    let isAutomaticSkill action = usesSkill action && action.Kind <> Selected

type ActionId =
    { TurnNumber: int64
      Ordinal: int }

type SkillClassification = AttackSkill | NonAttackSkill

type ChainParticipation =
    { ChainId: ActionId
      Position: int
      Count: int
      PreviousActorId: string option
      NextActorId: string option
      ReservedActorIds: string list
      ExecutedCount: int
      PreviousExecutedActorId: string option }

type ActionTrace =
    { Id: ActionId
      Action: PendingAction
      ParentAction: ActionId option
      Chain: ChainParticipation option
      IsChainOpener: bool
      IsBasicSkill: bool
      TriggerId: string option
      PreventsEnemyResponses: bool
      IsArea: bool
      DamagePolicy: DamagePolicy option
      SkillClassification: SkillClassification option }

type ChainMemberResult =
    { ReservedAction: PendingAction
      ActionId: ActionId
      Executed: bool }

type ChainCompletion =
    { Opener: ActionTrace
      Participants: ChainMemberResult list }
    member chain.Id = chain.Opener.Id

type DamageId =
    { TurnNumber: int64
      Index: int64 }

type DamageTransfer =
    { ParentId: DamageId
      FromTargetId: string }

type DamageContext =
    { Id: DamageId
      SourceId: string
      TargetId: string
      Origin: ActionTrace option
      Profile: DamageProfile
      Basis: DamageBasis
      ResolvedElementMultiplier: Rational option
      Requested: int
      CurrentAmount: int
      Transfer: DamageTransfer option }

type ShieldAbsorption =
    { Instance: StatusInstance
      Amount: int
      Remaining: Rational }

type DamageResult =
    { Context: DamageContext
      Modified: int
      Blocked: int
      Shared: int
      SharedWith: string option
      Absorbed: int
      HpAttempted: int
      HpFloor: int
      Limited: int
      HpLost: int
      Overkill: int
      HpBefore: int
      HpAfter: int }

type DamageSource =
    | AttackDamage of ActionTrace * critical: bool
    | TurnDamage of actorId: string
    | EffectDamage of ActionTrace option * DamageKind

type DamageInfo =
    { Source: DamageSource
      TargetId: string
      Damage: int
      HpLost: int
      ClipLandedHits: int64 option
      Result: DamageResult }

type HpChange =
    { TargetId: string
      Before: int
      After: int
      MaxHp: int }

type ActionSkipReason = DeadActor | ActionBlocked | NoAvailableSkill

type StatusRemoval = Expired | EndCondition | Dispelled | Forced | Depleted | SourceDeath | Inverted | Detonated | Transferred

type DamageConsequence =
    | DamageHpChanged of HpChange
    | DamageDeath
    | DamageStatusRemoved of holderId: string * statusId: string * instanceId: int64

type DamageFormulaTrace =
    { DamageId: DamageId
      SourceId: string
      TargetId: string
      ActionId: ActionId option
      ReferenceInput: IntegerDamageInput
      ReceivedAttackMultiplier: int
      FinalDamageIncrease: bigint
      Clip: ClipDamage }

type ApplicationId =
    { CauseAction: ActionId option
      AttemptOrdinal: int64 }

type ApplicationRestriction = InvalidApplicationTarget | TargetRestriction | FailedRequirement | BuffApplicationBlocked of BuffChange

[<RequireQualifiedAccess>]
module internal StatusApplication =
    let restriction target definition =
        if SurvivalReception.rejectsStatus target definition then Some TargetRestriction
        else BuffApplication.application target definition |> Option.map BuffApplicationBlocked

type ApplicationResult =
    | PassedApplication
    | RestrictedApplication of ApplicationRestriction
    | ImmuneApplication
    | ActivationFailed
    | ResistedApplication

type ApplicationTrace =
    { Id: ApplicationId
      Kind: ApplicationKind
      SourceId: string
      TargetId: string
      TriggerId: string option
      ChecksActivation: bool
      ChecksResistance: bool
      IgnoresImmunity: bool
      ActivationRate: Rational option
      Effectiveness: Rational option
      Resilience: Rational option
      ResistancePassRate: Rational option
      Result: ApplicationResult }

type ChanceSource =
    | EffectChance | TriggerChance | CriticalHitChance of DamageId | CriticalContactChance of ordinal: int64
    | ClipEvadeChance of DamageId * group: int
    | ClipCriticalChance of DamageId * group: int
    | ApplicationActivationChance of ApplicationId
    | ApplicationResistanceChance of ApplicationId

type RandomOutcome =
    | ChanceDecided of ChanceSource * ChanceResult
    | TargetSelected of candidateCount: int * index: int
    | BuffSelected of candidateCount: int * index: int * instanceId: int64

type RandomTrace =
    { SourceId: string
      TargetId: string option
      ActionId: ActionId option
      TriggerId: string option
      StatusInstanceId: int64 option
      DrawsBefore: bigint
      DrawsAfter: bigint
      Outcome: RandomOutcome }

type ProbabilityTrace =
    { SourceId: string
      TargetId: string option
      ActionId: ActionId option
      TriggerId: string option
      StatusInstanceId: int64 option
      Outcome: RandomOutcome }

type BattleEvent =
    | RandomDecision of RandomTrace
    | ProbabilityDecision of ProbabilityTrace
    | DamageCalculated of DamageFormulaTrace
    | EffectApplicationChecked of ApplicationTrace
    | EffectResisted of ApplicationTrace
    | ActionPointsChanged of unitId: string * before: int * after: int
    | WeaknessGaugeChanged of unitId: string * before: int * after: int * action: ActionId option
    | RageEntered of unitId: string
    | RageEnded of unitId: string * reason: RageEndReason
    | BreakEntered of unitId: string
    | BreakRecovered of unitId: string
    | ChainPointsChanged of team: TeamId * before: int * after: int
    | EnteredBattle of unitId: string
    | InitialGaugeRolled of unitId: string * bonus: int * gauge: Rational
    | TurnAcquired of BattleTurn
    | TurnStarted of BattleTurn
    | ActionSkipped of BattleTurn * ActionSkipReason
    | ActionStarted of PendingAction
    | SkillUsed of ActionTrace
    | EffectActivated of ActionTrace
    | ActionCancelled of PendingAction
    | ActionFinished of PendingAction
    | ChainFinished of ChainCompletion
    | Hit of targetId: string * damage: int * hpLost: int
    | UnquantifiedAttackHit of ActionTrace * targetId: string * preventsCounter: bool
    | CriticalAttackContact of ActionTrace * targetId: string * preventsCounter: bool * critical: bool
    | PolicyAttackContact of ActionTrace * targetId: string * preventsCounter: bool * critical: bool option * DamagePolicy
    | AttackHit of DamageInfo
    | DamageApplied of DamageInfo
    | DamageResolved of DamageResult
    | DamageConsequence of DamageContext * DamageConsequence
    | DamageBlocked of DamageResult
    | DamageShared of DamageResult
    | ShieldAbsorbed of DamageContext * ShieldAbsorption
    | Healed of HpChange
    | HpCostPaid of HpChange
    | HpChanged of HpChange
    | FormChanged of unitId: string * formId: string
    | StatusApplied of targetId: string * statusId: string * StatusInstance
    | StatusReplaced of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusRefreshed of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusDurationExtended of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusDurationReduced of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusStacksChanged of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusRemoved of targetId: string * statusId: string * StatusInstance * StatusRemoval
    | Died of targetId: string
    | RevivalProhibited of DamageContext
    | RevivalAttemptBlocked of targetId: string * PendingAction option
    | Defeated of targetId: string * cause: string * ActionTrace option
    | AttackVariantDeclared of ActionTrace * variant: string
    | Revived of targetId: string
    | TurnEnding of BattleTurn
    | TurnConsumed of BattleTurn
    | TurnEnded of BattleTurn

/// Coverage of damage settlement in an event stream, independent of traversal completeness.
type DamageCoverage =
    { ResolvedRequests: int
      UnquantifiedContacts: int
      ModeledHpLost: int64 }
    member coverage.TotalHpLost =
        if coverage.UnquantifiedContacts = 0 then Some coverage.ModeledHpLost else None

[<RequireQualifiedAccess>]
module DamageCoverage =
    let empty = { ResolvedRequests = 0; UnquantifiedContacts = 0; ModeledHpLost = 0L }

    let unquantifiedTarget = function
        | UnquantifiedAttackHit(_, target, _) | CriticalAttackContact(_, target, _, _)
        | PolicyAttackContact(_, target, _, _, _) -> Some target
        | _ -> None

    let isUnquantified event = unquantifiedTarget event |> Option.isSome

    let record coverage = function
        | DamageResolved result ->
            { coverage with ResolvedRequests = coverage.ResolvedRequests + 1
                            ModeledHpLost = coverage.ModeledHpLost + int64 result.HpLost }
        | event when isUnquantified event ->
            { coverage with UnquantifiedContacts = coverage.UnquantifiedContacts + 1 }
        | _ -> coverage

    let ofEvents events = Seq.fold record empty events

exception internal ProbabilityEventBoundary of Rational * BattleEvent list

type ActionBoundaryTargets =
    { ResolvedIds: string list
      IsAttack: bool
      IsArea: bool }

type ActionDispel =
    { ActionId: ActionId
      SourceId: string
      TargetId: string
      Category: StatusCategory }

type TriggerEvent =
    { Event: BattleEvent
      TurnSource: TurnSource option
      SourceId: string option
      TargetId: string option
      Origin: ActionTrace option
      ActionTargets: ActionBoundaryTargets option
      ActionDispels: ActionDispel list
      Damage: DamageContext option }

type WeaknessRounding = RoundDown | RoundUp

type WeaknessAdjustment =
    | AddWeakness of Rational
    | ScaleWeakness of WeaknessRounding * Rational

type EffectRoles =
    { TurnActorId: string option
      OwnerId: string
      TriggerEvent: TriggerEvent option
      Chain: ChainParticipation option
      ActionDamagePolicy: DamagePolicy option
      ParentAction: ActionTrace option
      QueuedWeakness: WeaknessAdjustment list
      Status: StatusInstance option
      ActionId: ActionId option
      TriggerId: string option }

type ActivationTurnScope = OwnerTurns | AllyTurns | EnemyTurns | AllTurns

type ActivationLimit =
    | Unlimited
    | PerTurns of ActivationTurnScope * turns: int * activations: int
    | PerAction of activations: int
    | PerActionTarget of activations: int
    | PerBattle of activations: int

type TriggerBoundary = AfterAction | AfterTurnSettlement


type EffectEvaluationError =
    | DivisionByZero
    | ExpectedSingleTarget of count: int
    | MissingEffectTarget
    | UnknownEffectActor of actorId: string
    | MissingEffectRole of role: string
    | MissingHpChange
    | MissingDamageEvent
    | UnquantifiedDamageInScope
    | RandomEvaluationFailed of RandomError
    | RandomTargetOutsideExecution
    | InvalidEffectValue of parameter: string * Rational

type DamageRateContribution =
    | IncreaseDamageRate of bigint
    | IncreaseNonCriticalDamageRate of bigint
    | ReduceDamageRate of bigint

type DamageRateEvaluator = EffectRoles -> PendingAction -> bool -> bool -> BattleState -> BattleUnit -> Result<DamageRateContribution list, EffectEvaluationError>

type TargetResolution =
    { TargetIds: string list
      Random: RandomState
      Traces: RandomTrace list }

type TargetContractMode = PreserveInputContract | ReplaceInputContract

type SkillInvocation =
    { PerformerId: string
      SkillId: string
      Eligibility: ReactionEligibility
      TargetOverride: (BattleState -> Result<TargetResolution, EffectEvaluationError>) option
      TargetContract: TargetContractMode }

type BattleOperation =
    | Damage of targetId: string * amount: int
    | Strike of targetId: string * amount: int * critical: bool
    | InflictDamage of targetId: string * amount: int * DamageProfile
    | ApplyScaledDamage of targetId: string * ScaledDamagePlan * DamagePolicy
    | ApplyDotDamage of targetId: string * DotDamageInput
    | DetonateDots of targetId: string * DotSelector * sourceId: string option * permille: int * consume: bool * shorten: int
    | Heal of targetId: string * amount: int
    | SpendHp of actorId: string * amount: int
    | Revive of targetId: string * hp: int
    | Defeat of targetId: string * cause: string
    | DeclareAttackVariant of variant: string
    | ModifyActionPoints of targetId: string * delta: int
    | ReduceWeaknessGauge of targetId: string * amount: int
    | RestoreWeaknessGauge of targetId: string
    | RecoverWeaknessGauge of targetId: string * amount: int
    | ModifyChainPoints of unitId: string * delta: int
    | ModifyGauge of targetId: string * delta: Rational
    | SetGauge of targetId: string * value: Rational
    | GrantExtraTurn of targetId: string
    | ApplyStatus of targetId: string * statusId: string * BattleStatus
    | ApplyDefinedStatus of targetId: string * statusId: string * sourceId: string * value: Rational
    | InvertBuffInstance of holder: string * buff: string * debuff: string * sourceId: string * value: Rational
    | ApplyDefinedStatusFor of targetId: string * statusId: string * sourceId: string * value: Rational * turns: int
    | TransferBuff of holder: string * recipient: string * statusId: string
    | TransferAllBuffs of holder: string * recipient: string
    | TransferRandomBuffs of holder: string * recipient: string * count: int
    | TransferBuffsToRandomAllies of holder: string * actor: string * count: int option
    | CopyBuffInstances of holder: string * recipient: string * turns: int option
    | ExtendStatusDuration of targetId: string * statusId: string * turns: int
    | ReduceDebuffDurations of targetId: string * turns: int
    | RemoveStatus of targetId: string * statusId: string
    | RemoveDebuffs of targetId: string * count: int option
    | RemoveBuffs of targetId: string * count: int option
    | ExtendFiniteBuffs of targetId: string * turns: int
    | ExtendFiniteDebuffs of targetId: string * turns: int
    | ReduceBuffDurations of targetId: string * turns: int
    | RecordUnquantifiedHit of targetId: string * preventsCounter: bool * preventsOtherResponses: bool * policy: DamagePolicy option
    | RecordCriticalContact of targetId: string * preventsCounter: bool * preventsOtherResponses: bool * criticalRate: Rational * policy: DamagePolicy option
    | ForceRemoveStatus of targetId: string * statusId: string
    | SetCooldown of targetId: string * skillId: string * turns: int
    | ReduceCooldown of targetId: string * skillId: string * turns: int
    | ReduceAllCooldowns of targetId: string * turns: int
    | IncreaseCooldown of targetId: string * skillId: string * turns: int
    | IncreaseAllCooldowns of targetId: string * turns: int * includeReady: bool
    | IncreaseUltimateCooldown of targetId: string * turns: int
    | ResetCooldown of targetId: string * skillId: string
    | ResetAllCooldowns of targetId: string
    | QueueFollowUp of actorId: string * ActionChoice
    | QueueSkill of SkillInvocation
    | QueueAssist of actorId: string * targetId: string * damageRate: int
    | WithQueuedWeakness of WeaknessAdjustment * BattleOperation
    | QueueChainMember of actorId: string * skillId: string * targetIds: string list * targetOverride: (BattleState -> Result<TargetResolution, EffectEvaluationError>) option
    | RunEffectProgram of EffectProgram

and EffectProgram =
    internal | EffectProgram of (EffectRuntime -> BattleState -> Result<EffectBatch, EffectEvaluationError>)

and EffectRuntime =
    internal
        { Roles: EffectRoles
          IsBasicSkill: bool
          StatusPolicyOf: string -> StatusPolicy option
          ResolveSkillSlot: BattleUnit -> SkillSlot -> string option
          DamageRatesFor: BattleUnit -> DamageRateEvaluator list
          NextApplicationOrdinal: int64 }

and EffectBatch =
    { Operations: BattleOperation list
      Random: RandomState
      Traces: RandomTrace list
      ApplicationCheck: ApplicationTrace option
      Continue: BattleEvent list -> EffectProgram option }

// Each step receives the state and events produced by preceding steps of the same action.
type EffectStep = BattleState -> BattleEvent list -> BattleOperation list

type internal TriggerPlan =
    { OwnerId: string
      Id: string
      Action: PendingAction
      Limit: ActivationLimit
      UsesBasicCounter: bool
      IsEquipmentCounter: bool
      Boundary: TriggerBoundary
      Status: StatusInstance option
      RequiresStatus: bool
      TargetContract: TargetContractMode
      OwnerEligible: BattleUnit -> bool
      Observe: BattleState -> EffectRoles -> Result<PendingAction option, EffectEvaluationError>
      Probability: (BattleState -> PendingAction -> EffectRoles -> Result<Rational, EffectEvaluationError>) option
      Targets: (BattleState -> PendingAction -> EffectRoles -> Result<TargetResolution, EffectEvaluationError>) option
      BeforeSkillEffects: bool
      Effects: (PendingAction -> EffectStep list) option }

type internal CompiledStatus =
    { Policy: StatusPolicy
      Triggers: TriggerPlan list
      DamageRates: DamageRateEvaluator option }

type BattleTriggers = internal BattleTriggers of TriggerPlan list * CompiledStatus list

type BattleRules =
    { Choices: BattleState -> string -> ActionChoice list
      Effects: PendingAction -> EffectStep list
      // Keep or replace reserved targets, or return None to cancel the action.
      ResolveTargets: BattleState -> PendingAction -> string list option
      OnEvent: BattleState -> PendingAction option -> BattleEvent -> PendingAction list }

type ActionContract =
    { HasSkill: ActionKind -> string -> string -> bool
      IsChainOpener: string -> ActionChoice -> bool
      SelectionAllowed: BattleState -> BattleTurn -> ActionChoice -> Result<bool, EffectEvaluationError>
      BasicSkill: string -> string option
      AssistSkill: string -> string option
      SkillMetadata: BattleState -> PendingAction -> Result<bool * SkillClassification option * DamagePolicy option, EffectEvaluationError>
      SkillEffects: (BattleState -> PendingAction -> EffectStep list) option
      SkillTargets: BattleState -> PendingAction -> EffectRoles -> ActionBoundaryTargets
      SkillInSlot: string -> int -> string option
      EquipmentDamageRates: DamageRateEvaluator list
      CooldownSkills: string -> string list
      PreventsEnemyResponses: string -> ActionChoice -> bool
      BurstCost: BattleState -> string -> string -> int -> int option
      InputTargets: BattleState -> string -> ActionChoice -> Result<int option * string list, EffectEvaluationError> }

type BattleError =
    | SkillAvailabilityEvaluationFailed of actorId: string * skillId: string * EffectEvaluationError
    | UnsupportedProvocation of actorId: string * sources: string list
    | ScheduleError of SimulationError
    | InvalidTeam of actorId: string
    | InvalidTeamCount of actual: int
    | InvalidMaxHp of actorId: string
    | InsufficientHpForCost of actorId: string * available: int * cost: int
    | InvalidChoice of ActionChoice
    | UnknownSkill of actorId: string * skillId: string
    | UnavailableBurst of actorId: string * ActionChoice
    | UnavailableSkill of actorId: string * skillId: string
    | InvalidActionTargets of actorId: string * ActionChoice
    | InputTargetEvaluationFailed of actorId: string * skillId: string * EffectEvaluationError
    | PendingActionLimitExceeded of BattleTurn * limit: int
    | EffectFailed of PendingAction * EffectEvaluationError
    | CriticalRollFailed of RandomError
    | ClipRollFailed of RandomError
    | DamageCalculationFailed of targetId: string * DamageFormulaError
    | InvalidTrigger of ownerId: string * triggerId: string
    | InvalidStatusDefinition of statusId: string
    | InvalidStatusDurationOverride of statusId: string
    | UnknownStatusDefinition of statusId: string
