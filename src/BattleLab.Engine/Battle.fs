namespace BattleLab.Engine

type TeamId = string

type BattleStatus =
    { RemainingTurns: int
      BlocksAction: bool
      TurnStartDamage: int }

type BattleParticipant =
    { Combatant: Combatant
      Team: TeamId
      MaxHp: int }

type ActivationUsage =
    | BattleActivationCount of int
    | TurnActivationHistory of int64 list

type StatusCategory = Buff | Debuff | Unique
type StatusEndEvent = HolderDied | SourceDied | HolderRevived
type Duration = OwnerTurnStart of int | OwnerTurnEnd of int | UntilEvent of StatusEndEvent | Permanent
type StackPolicy = Replace | RefreshDuration | AddStacks of maximum: int | Independent

type ModifierStat = AttackStat | DefenseStat | SpeedStat
type ModifierAmount = Flat of Rational | Rate of Rational
type ModifierCondition = Always | HasLivingOtherAlly

type Modifier =
    { Stat: ModifierStat
      Amount: ModifierAmount
      Condition: ModifierCondition }

type StatusPolicy =
    { Id: string
      Category: StatusCategory
      BlocksAction: bool
      TurnStartDamage: int
      Duration: Duration
      StackPolicy: StackPolicy
      Modifiers: Modifier list
      Dispellable: bool }

[<RequireQualifiedAccess>]
module StatusPolicy =
    let create id =
        { Id = id
          Category = Unique
          BlocksAction = false
          TurnStartDamage = 0
          Duration = Permanent
          StackPolicy = Replace
          Modifiers = []
          Dispellable = true }

type StatusInstance =
    { InstanceId: int64
      Definition: StatusPolicy
      SourceId: string
      HolderId: string
      RemainingTurns: int option
      Stacks: int
      Value: Rational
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
          Stacks = 1
          Value = value
          Activations = Map.empty }

    let legacy instanceId source holder statusId (status: BattleStatus) =
        let definition =
            { StatusPolicy.create statusId with
                BlocksAction = status.BlocksAction
                TurnStartDamage = status.TurnStartDamage
                Duration = OwnerTurnEnd status.RemainingTurns }
        create instanceId source holder definition (Rational.ofInt 0)

    let all statuses = statuses |> Map.values |> Seq.collect id

type BattleUnit =
    { Id: string
      Team: TeamId
      Hp: int
      MaxHp: int
      Attack: int
      Defense: int
      IsDead: bool
      Speed: Rational
      Gauge: Rational
      Cooldowns: Map<string, int>
      Statuses: Map<string, StatusInstance list>
      TurnsConsumed: int64 }

type BattleState =
    { Units: Map<string, BattleUnit>
      Order: string list
      Time: Rational
      TurnsConsumed: int64
      Activations: Map<string * string, ActivationUsage>
      NextStatusId: int64
      ExtraTurn: string option }

type BattleOutcome =
    | Ongoing
    | Victory of TeamId
    | Draw

type TurnSource =
    | Normal
    | Extra

type BattleTurn =
    { ActorId: string
      Source: TurnSource }

type ActionChoice =
    { SkillId: string
      Targets: string list }

type ActionKind =
    | Selected
    | FollowUp
    | Counter
    | Reaction
    | DeathReaction

type PendingAction =
    { ActorId: string
      Kind: ActionKind
      Choice: ActionChoice }

type ActionId =
    { TurnNumber: int64
      Ordinal: int }

type ActionTrace =
    { Id: ActionId
      Action: PendingAction }

type DamageSource =
    | AttackDamage of ActionTrace * critical: bool
    | TurnDamage of actorId: string

type DamageInfo =
    { Source: DamageSource
      TargetId: string
      Damage: int
      HpLost: int }

type HpChange =
    { TargetId: string
      Before: int
      After: int
      MaxHp: int }

type ActionSkipReason = DeadActor | ActionBlocked | NoAvailableSkill

type StatusRemoval = Expired | EndCondition | Dispelled | Forced

type BattleEvent =
    | TurnAcquired of BattleTurn
    | TurnStarted of BattleTurn
    | ActionSkipped of BattleTurn * ActionSkipReason
    | ActionStarted of PendingAction
    | ActionCancelled of PendingAction
    | ActionFinished of PendingAction
    | Hit of targetId: string * damage: int * hpLost: int
    | AttackHit of DamageInfo
    | DamageApplied of DamageInfo
    | Healed of HpChange
    | HpChanged of HpChange
    | StatusApplied of targetId: string * statusId: string * StatusInstance
    | StatusReplaced of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusRefreshed of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusStacksChanged of targetId: string * statusId: string * previous: StatusInstance * current: StatusInstance
    | StatusRemoved of targetId: string * statusId: string * StatusInstance * StatusRemoval
    | Died of targetId: string
    | Revived of targetId: string
    | TurnEnding of BattleTurn
    | TurnConsumed of BattleTurn
    | TurnEnded of BattleTurn

type TriggerEvent =
    { Event: BattleEvent
      SourceId: string option
      TargetId: string option
      Origin: ActionTrace option }

type EffectRoles =
    { TurnActorId: string option
      OwnerId: string
      TriggerEvent: TriggerEvent option
      Status: StatusInstance option }

type ActivationTurnScope = OwnerTurns | AllyTurns | EnemyTurns | AllTurns

type ActivationLimit =
    | Unlimited
    | PerTurns of ActivationTurnScope * turns: int * activations: int
    | PerAction of activations: int
    | PerBattle of activations: int

type TriggerBoundary = AfterAction | AfterTurnSettlement

type ReactionEligibility =
    { RequiresAction: bool
      RequiresCooldown: bool }

type EffectEvaluationError =
    | DivisionByZero
    | ExpectedSingleTarget of count: int
    | MissingEffectTarget
    | UnknownEffectActor of actorId: string
    | MissingEffectRole of role: string
    | MissingHpChange
    | InvalidEffectValue of parameter: string * Rational

type BattleOperation =
    | Damage of targetId: string * amount: int
    | Strike of targetId: string * amount: int * critical: bool
    | Heal of targetId: string * amount: int
    | Revive of targetId: string * hp: int
    | ModifyGauge of targetId: string * delta: Rational
    | SetGauge of targetId: string * value: Rational
    | GrantExtraTurn of targetId: string
    | ApplyStatus of targetId: string * statusId: string * BattleStatus
    | ApplyDefinedStatus of targetId: string * statusId: string * sourceId: string * value: Rational
    | RemoveStatus of targetId: string * statusId: string
    | ForceRemoveStatus of targetId: string * statusId: string
    | SetCooldown of targetId: string * skillId: string * turns: int
    | ReduceCooldown of targetId: string * skillId: string * turns: int
    | ResetCooldown of targetId: string * skillId: string
    | QueueFollowUp of actorId: string * ActionChoice
    | RunEffectProgram of EffectProgram

and EffectProgram =
    internal | EffectProgram of (EffectRoles -> BattleState -> Result<EffectBatch, EffectEvaluationError>)

and EffectBatch =
    { Operations: BattleOperation list
      Continue: BattleEvent list -> EffectProgram option }

// Each step receives the state and events produced by preceding steps of the same action.
type EffectStep = BattleState -> BattleEvent list -> BattleOperation list

type internal TriggerPlan =
    { OwnerId: string
      Id: string
      Choice: ActionChoice
      Kind: ActionKind
      Limit: ActivationLimit
      Boundary: TriggerBoundary
      Status: StatusInstance option
      RequiresStatus: bool
      OwnerEligible: BattleUnit -> bool
      Eligibility: ReactionEligibility
      Observe: BattleState -> EffectRoles -> Result<PendingAction option, EffectEvaluationError>
      Targets: BattleState -> PendingAction -> EffectRoles -> Result<string list option, EffectEvaluationError>
      Effects: PendingAction -> EffectStep list }

type internal CompiledStatus =
    { Policy: StatusPolicy
      Triggers: TriggerPlan list }

type BattleTriggers = internal BattleTriggers of TriggerPlan list * CompiledStatus list

type BattleRules =
    { Choices: BattleState -> string -> ActionChoice list
      Effects: PendingAction -> EffectStep list
      // Keep or replace reserved targets, or return None to cancel the action.
      ResolveTargets: BattleState -> PendingAction -> string list option
      OnEvent: BattleState -> PendingAction option -> BattleEvent -> PendingAction list }

type BattleError =
    | ScheduleError of SimulationError
    | InvalidTeam of actorId: string
    | InvalidMaxHp of actorId: string
    | InvalidChoice of ActionChoice
    | PendingActionLimitExceeded of BattleTurn * limit: int
    | EffectFailed of PendingAction * EffectEvaluationError
    | InvalidTrigger of ownerId: string * triggerId: string
    | InvalidStatusDefinition of statusId: string
    | UnknownStatusDefinition of statusId: string

type private GaugeChange =
    | AddGauge of Rational
    | ReplaceGauge of Rational

type private PendingReaction =
    { Action: PendingAction
      Trigger: (TriggerPlan * TriggerEvent) option }

type private TurnExecution =
    { State: BattleState
      Turn: BattleTurn
      Events: BattleEvent list
      GaugeChanges: Map<string, GaugeChange>
      Number: int64
      NextActionOrdinal: int
      Triggers: TriggerPlan list
      StatusDefinitions: Map<string, CompiledStatus>
      ActionActivations: Map<string * string * int64 option * ActionId, int>
      Failure: BattleError option
      IsSettled: bool
      PendingDeaths: (string * ActionTrace option) list
      FollowUps: PendingAction list
      Reactions: PendingReaction list
      PendingActionsProcessed: int }

type ActionDecision =
    private
        { Execution: TurnExecution
          Rules: BattleRules
          Options: ActionChoice list }

    member decision.State = decision.Execution.State
    member decision.Turn = decision.Execution.Turn
    member decision.Events = List.rev decision.Execution.Events
    member decision.Choices = decision.Options

type BattleProgress =
    | AwaitAction of ActionDecision
    | TurnCompleted of BattleState * BattleEvent list * BattleOutcome
    | BattleEnded of BattleOutcome

[<RequireQualifiedAccess>]
module EffectiveStats =
    let baseValue (unit: BattleUnit) = function
        | AttackStat -> Rational.ofInt unit.Attack
        | DefenseStat -> Rational.ofInt unit.Defense
        | SpeedStat -> unit.Speed

    let value (state: BattleState) (unit: BattleUnit) stat =
        let zero = Rational.ofInt 0
        let one = Rational.ofInt 1
        let baseStat = baseValue unit stat
        let condition = function
            | Always -> true
            | HasLivingOtherAlly ->
                state.Units |> Map.exists (fun id ally -> id <> unit.Id && ally.Team = unit.Team && not ally.IsDead)

        let flat, rate =
            unit.Statuses
            |> StatusInstance.all
            |> Seq.fold (fun sums instance ->
                instance.Definition.Modifiers
                |> List.fold (fun (flat, rate) modifier ->
                    if modifier.Stat <> stat || not (condition modifier.Condition) then flat, rate
                    else
                        let scaled amount = Rational.multiply (Rational.ofInt instance.Stacks) amount
                        match modifier.Amount with
                        | Flat amount -> Rational.add flat (scaled amount), rate
                        | Rate amount -> flat, Rational.add rate (scaled amount)) sums) (zero, zero)

        let total = Rational.multiply (Rational.add baseStat flat) (Rational.add one rate)
        let minimum =
            if stat = SpeedStat then
                if Rational.compare baseStat one < 0 then baseStat else one
            else zero
        if Rational.compare total zero <= 0 then minimum else total

[<RequireQualifiedAccess>]
module Battle =
    let private zero = Rational.ofInt 0
    let private pendingActionLimit = 1024

    let initializeWithStats (attackByUnit: Map<string, int>) (defenseByUnit: Map<string, int>) (participants: BattleParticipant list) =
        participants
        |> List.map (fun participant -> participant.Combatant)
        |> TurnSimulator.initialize
        |> Result.mapError ScheduleError
        |> Result.bind (fun _ ->
            match participants |> List.tryFind (fun p -> System.String.IsNullOrWhiteSpace p.Team || p.MaxHp <= 0) with
            | Some p when System.String.IsNullOrWhiteSpace p.Team -> Error(InvalidTeam p.Combatant.Id)
            | Some p -> Error(InvalidMaxHp p.Combatant.Id)
            | None ->
                let units =
                    participants
                    |> List.map (fun p ->
                        let c = p.Combatant
                        c.Id,
                        { Id = c.Id
                          Team = p.Team
                          Hp = p.MaxHp
                          MaxHp = p.MaxHp
                          Attack = Map.tryFind c.Id attackByUnit |> Option.defaultValue 0
                          Defense = Map.tryFind c.Id defenseByUnit |> Option.defaultValue 0
                          IsDead = false
                          Speed = Rational.ofDecimal c.Speed
                          Gauge = Rational.ofDecimal c.InitialGauge
                          Cooldowns = Map.empty
                          Statuses = Map.empty
                          TurnsConsumed = 0L })

                Ok
                    { Units = Map.ofList units
                      Order = List.map fst units
                      Time = zero
                      TurnsConsumed = 0L
                      Activations = Map.empty
                      NextStatusId = 0L
                      ExtraTurn = None })

    let initializeWithAttack attackByUnit participants = initializeWithStats attackByUnit Map.empty participants
    let initialize participants = initializeWithAttack Map.empty participants

    let private alive (unit: BattleUnit) = not unit.IsDead

    let private canAct unit =
        alive unit && not (unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksAction))

    let private readySkill skillId unit =
        (Map.tryFind skillId unit.Cooldowns |> Option.defaultValue 0) = 0

    let private outcome state =
        match state.Units |> Map.values |> Seq.filter alive |> Seq.map _.Team |> Seq.distinct |> Seq.toList with
        | [] -> Draw
        | [ team ] -> Victory team
        | _ -> Ongoing

    let private updateUnit id update execution =
        let units = execution.State.Units |> Map.change id (Option.map update)
        { execution with State = { execution.State with Units = units } }

    let private findStatus (state: BattleState) (status: StatusInstance) =
        Map.tryFind status.HolderId state.Units
        |> Option.bind (fun unit -> Map.tryFind status.Definition.Id unit.Statuses)
        |> Option.bind (List.tryFind (fun instance -> instance.InstanceId = status.InstanceId))

    let private setStatusGroup holder id instances execution =
        updateUnit holder (fun unit ->
            let statuses = if List.isEmpty instances then Map.remove id unit.Statuses else Map.add id instances unit.Statuses
            { unit with Statuses = statuses }) execution

    let private deleteStatus (status: StatusInstance) execution =
        let remaining =
            execution.State.Units[status.HolderId].Statuses[status.Definition.Id]
            |> List.filter (fun instance -> instance.InstanceId <> status.InstanceId)
        setStatusGroup status.HolderId status.Definition.Id remaining execution

    let private permitsReaction (origin: ActionTrace option) event (action: PendingAction) =
        match action.Kind with
        | Reaction -> true
        | Counter ->
            match event with
            | ActionCancelled { Kind = Counter } -> false
            | _ -> origin |> Option.forall (fun parent -> parent.Action.Kind <> Counter)
        | DeathReaction ->
            match event with
            | Died id -> id = action.ActorId
            | _ -> false
        | _ -> false

    let private describeEvent (turn: BattleTurn) (origin: ActionTrace option) event =
        let source =
            match event with
            | ActionStarted action | ActionFinished action | ActionCancelled action -> action.ActorId
            | _ -> origin |> Option.map (fun trace -> trace.Action.ActorId) |> Option.defaultValue turn.ActorId

        let target =
            match event with
            | Hit(id, _, _) | Died id | Revived id
            | StatusApplied(id, _, _) | StatusRemoved(id, _, _, _)
            | StatusReplaced(id, _, _, _) | StatusRefreshed(id, _, _, _) | StatusStacksChanged(id, _, _, _) -> Some id
            | AttackHit info | DamageApplied info -> Some info.TargetId
            | HpChanged change | Healed change -> Some change.TargetId
            | _ -> None

        { Event = event; SourceId = Some source; TargetId = target; Origin = origin }

    let private effectRoles execution owner triggerEvent status =
        { TurnActorId = Some execution.Turn.ActorId
          OwnerId = owner
          TriggerEvent = triggerEvent
          Status = status }

    let private reserve (plan: TriggerPlan) (signal: TriggerEvent) execution =
        let state = execution.State
        let owner = state.Units[plan.OwnerId]
        let key = plan.OwnerId, plan.Id

        let previous =
            match plan.Status with
            | None -> Map.tryFind key state.Activations
            | Some binding ->
                findStatus state binding |> Option.bind (fun instance -> Map.tryFind plan.Id instance.Activations)

        let record usage =
            match plan.Status with
            | None -> Some { execution with State = { state with Activations = Map.add key usage state.Activations } }
            | Some binding ->
                let instances =
                    owner.Statuses[binding.Definition.Id]
                    |> List.map (fun instance ->
                        if instance.InstanceId = binding.InstanceId then
                            { instance with Activations = Map.add plan.Id usage instance.Activations }
                        else instance)
                Some(setStatusGroup owner.Id binding.Definition.Id instances execution)

        match plan.Limit with
        | Unlimited -> Some execution
        | PerBattle capacity ->
            let used =
                match previous with
                | Some(BattleActivationCount count) -> count
                | _ -> 0

            if used >= capacity then None else record (BattleActivationCount(used + 1))
        | PerTurns(scope, turns, capacity) ->
            let allyTurns () =
                state.Units |> Map.values |> Seq.sumBy (fun unit ->
                    if unit.Team = owner.Team then unit.TurnsConsumed else 0L)

            let consumed =
                match scope with
                | OwnerTurns -> owner.TurnsConsumed
                | AllyTurns -> allyTurns ()
                | EnemyTurns -> state.TurnsConsumed - allyTurns ()
                | AllTurns -> state.TurnsConsumed

            let recent =
                match previous with
                | Some(TurnActivationHistory history) ->
                    // Newest first. An activation expires exactly N consumed turns later.
                    history |> List.takeWhile (fun activatedAt -> consumed - activatedAt < int64 turns)
                | _ -> []

            if List.length recent >= capacity then None
            else record (TurnActivationHistory(consumed :: recent))
        | PerAction capacity ->
            signal.Origin |> Option.bind (fun trace ->
                let actionKey = plan.OwnerId, plan.Id, Option.map _.InstanceId plan.Status, trace.Id
                let used = Map.tryFind actionKey execution.ActionActivations |> Option.defaultValue 0
                if used >= capacity then None
                else Some { execution with ActionActivations = Map.add actionKey (used + 1) execution.ActionActivations })

    let private activeStatusPlans execution =
        execution.State.Order
        |> List.collect (fun id ->
            execution.State.Units[id].Statuses
            |> StatusInstance.all
            |> Seq.collect (fun status ->
                match Map.tryFind status.Definition.Id execution.StatusDefinitions with
                | Some definition when definition.Policy = status.Definition ->
                    definition.Triggers
                    |> List.map (fun plan -> { plan with OwnerId = id; Status = Some status })
                | _ -> [])
            |> Seq.toList)

    let private observeEvent rules origin event execution =
        match execution.Failure with
        | Some _ -> execution
        | None ->
            let signal = describeEvent execution.Turn origin event
            let logged = { execution with Events = event :: execution.Events }
            let legacyOrigin =
                match event with
                | ActionCancelled action -> Some action
                | _ -> origin |> Option.map _.Action
            let scheduled =
                rules.OnEvent execution.State legacyOrigin event
                |> List.filter (permitsReaction origin event)
                |> List.fold (fun current action ->
                    { current with Reactions = { Action = action; Trigger = None } :: current.Reactions }) logged

            execution.Triggers @ activeStatusPlans execution
            |> List.fold (fun current plan ->
                let ownerAction = { ActorId = plan.OwnerId; Kind = plan.Kind; Choice = plan.Choice }
                if Option.isSome current.Failure
                   || not (plan.OwnerEligible execution.State.Units[plan.OwnerId])
                   || (plan.Kind = Counter && not (permitsReaction origin event ownerAction)) then
                    current
                else
                    match plan.Observe execution.State (effectRoles execution plan.OwnerId (Some signal) plan.Status) with
                    | Error error -> { current with Failure = Some(EffectFailed(ownerAction, error)) }
                    | Ok(Some action) when permitsReaction origin event action ->
                        match reserve plan signal current with
                        | None -> current
                        | Some reserved ->
                            let reaction = { Action = action; Trigger = Some(plan, signal) }
                            { reserved with Reactions = reaction :: reserved.Reactions }
                    | Ok _ -> current) scheduled

    let rec private emit rules origin event execution =
        let observed = observeEvent rules origin event execution

        let ends (status: StatusInstance) =
            match status.Definition.Duration, event with
            | UntilEvent HolderDied, Died id -> status.HolderId = id
            | UntilEvent SourceDied, Died id -> status.SourceId = id
            | UntilEvent HolderRevived, Revived id -> status.HolderId = id
            | _ -> false

        match event, observed.Failure with
        | (Died _ | Revived _), None ->
            observed.State.Order
            |> List.collect (fun id -> observed.State.Units[id].Statuses |> StatusInstance.all |> Seq.filter ends |> Seq.toList)
            |> List.fold (fun current status ->
                current
                |> deleteStatus status
                |> emit rules origin (StatusRemoved(status.HolderId, status.Definition.Id, status, EndCondition))) observed
        | _ -> observed

    let private applyStatus rules origin holder source (definition: StatusPolicy) value execution =
        match Map.tryFind holder execution.State.Units with
        | None -> execution
        | Some unit ->
            let id = definition.Id
            let existing = Map.tryFind id unit.Statuses |> Option.defaultValue []
            let fresh previous event =
                let next = execution.State.NextStatusId
                let instance = StatusInstance.create next source holder definition value
                let allocated = { execution with State = { execution.State with NextStatusId = next + 1L } }
                allocated
                |> setStatusGroup holder id (previous @ [ instance ])
                |> emit rules origin (event instance)

            match definition.StackPolicy, existing with
            | _, [] -> fresh [] (fun instance -> StatusApplied(holder, id, instance))
            | Independent, _ -> fresh existing (fun instance -> StatusApplied(holder, id, instance))
            | Replace, prior :: _ -> fresh [] (fun instance -> StatusReplaced(holder, id, prior, instance))
            | (RefreshDuration | AddStacks _), prior :: rest ->
                let stacks =
                    match definition.StackPolicy with
                    | AddStacks maximum when prior.Stacks < maximum -> prior.Stacks + 1
                    | _ -> prior.Stacks
                let refreshed =
                    { prior with Stacks = stacks; RemainingTurns = StatusInstance.duration definition.Duration }
                let event =
                    if stacks <> prior.Stacks then StatusStacksChanged(holder, id, prior, refreshed)
                    else StatusRefreshed(holder, id, prior, refreshed)
                execution |> setStatusGroup holder id (refreshed :: rest) |> emit rules origin event

    let private setCooldown skillId turns unit =
        let cooldowns =
            if turns > 0 then Map.add skillId turns unit.Cooldowns else Map.remove skillId unit.Cooldowns

        { unit with Cooldowns = cooldowns }

    let private apply rules origin execution operation =
        match operation with
        | Damage(id, amount) | Strike(id, amount, _) ->
            match Map.tryFind id execution.State.Units with
            | Some unit when alive unit && amount >= 0 ->
                let hpLost = min amount unit.Hp
                let hp = unit.Hp - hpLost
                let pending =
                    if hp = 0 && unit.Hp > 0 then
                        { execution with PendingDeaths = (id, origin) :: execution.PendingDeaths }
                    else execution

                let critical = match operation with Strike(_, _, value) -> value | _ -> false
                let source =
                    match origin with
                    | Some trace -> AttackDamage(trace, critical)
                    | None -> TurnDamage execution.Turn.ActorId
                let info = { Source = source; TargetId = id; Damage = amount; HpLost = hpLost }
                let hit = pending |> updateUnit id (fun target -> { target with Hp = hp })
                let attacked =
                    match origin with
                    | Some _ -> emit rules origin (AttackHit info) hit
                    | None -> hit
                let damaged =
                    if amount > 0 then emit rules origin (DamageApplied info) attacked else attacked
                let changed =
                    if hpLost > 0 then
                        emit rules origin (HpChanged { TargetId = id; Before = unit.Hp; After = hp; MaxHp = unit.MaxHp }) damaged
                    else damaged
                emit rules origin (Hit(id, amount, hpLost)) changed
            | _ -> execution
        | Heal(id, amount) when amount > 0 ->
            match Map.tryFind id execution.State.Units with
            | Some unit when alive unit && unit.Hp > 0 && unit.Hp < unit.MaxHp ->
                let hp = unit.Hp + min amount (unit.MaxHp - unit.Hp)
                let change = { TargetId = id; Before = unit.Hp; After = hp; MaxHp = unit.MaxHp }
                execution
                |> updateUnit id (fun target -> { target with Hp = hp })
                |> emit rules origin (Healed change)
                |> emit rules origin (HpChanged change)
            | _ -> execution
        | Heal _ -> execution
        | Revive(id, hp) ->
            match Map.tryFind id execution.State.Units with
            | Some unit when not (alive unit) && hp > 0 ->
                let restored = min hp unit.MaxHp
                execution
                |> updateUnit id (fun target -> { target with Hp = restored; IsDead = false })
                |> emit rules origin (Revived id)
                |> emit rules origin (HpChanged { TargetId = id; Before = unit.Hp; After = restored; MaxHp = unit.MaxHp })
            | _ -> execution
        | ModifyGauge(id, delta) ->
            let changes =
                execution.GaugeChanges
                |> Map.change id (function
                    | Some(ReplaceGauge value) -> Some(ReplaceGauge(Rational.add value delta))
                    | Some(AddGauge value) -> Some(AddGauge(Rational.add value delta))
                    | None -> Some(AddGauge delta))

            { execution with GaugeChanges = changes }
        | SetGauge(id, value) ->
            { execution with GaugeChanges = Map.add id (ReplaceGauge value) execution.GaugeChanges }
        | GrantExtraTurn id ->
            match execution.State.ExtraTurn, Map.tryFind id execution.State.Units with
            | None, Some unit when alive unit ->
                { execution with State = { execution.State with ExtraTurn = Some id } }
            | _ -> execution
        | ApplyStatus(id, statusId, status) when status.RemainingTurns > 0 && status.TurnStartDamage >= 0 ->
            let source = origin |> Option.map (fun trace -> trace.Action.ActorId) |> Option.defaultValue execution.Turn.ActorId
            let definition = (StatusInstance.legacy 0L source id statusId status).Definition
            applyStatus rules origin id source definition zero execution
        | ApplyStatus _ -> execution
        | ApplyDefinedStatus(id, statusId, source, value) ->
            match Map.tryFind statusId execution.StatusDefinitions with
            | Some definition -> applyStatus rules origin id source definition.Policy value execution
            | None -> { execution with Failure = Some(UnknownStatusDefinition statusId) }
        | RemoveStatus(id, statusId) | ForceRemoveStatus(id, statusId) ->
            let reason = match operation with ForceRemoveStatus _ -> Forced | _ -> Dispelled
            let instances =
                Map.tryFind id execution.State.Units
                |> Option.bind (fun unit -> Map.tryFind statusId unit.Statuses)
                |> Option.defaultValue []
            instances
            |> List.filter (fun status -> reason = Forced || status.Definition.Dispellable)
            |> List.fold (fun current status ->
                current |> deleteStatus status |> emit rules origin (StatusRemoved(id, statusId, status, reason))) execution
        | SetCooldown(id, skill, turns) -> execution |> updateUnit id (setCooldown skill turns)
        | ReduceCooldown(id, skill, turns) when turns > 0 ->
            execution
            |> updateUnit id (fun unit ->
                let remaining = Map.tryFind skill unit.Cooldowns |> Option.defaultValue 0
                setCooldown skill (remaining - turns) unit)
        | ReduceCooldown _ -> execution
        | ResetCooldown(id, skill) -> execution |> updateUnit id (setCooldown skill 0)
        | QueueFollowUp(id, choice) ->
            let action = { ActorId = id; Choice = choice; Kind = FollowUp }
            { execution with FollowUps = action :: execution.FollowUps }
        | RunEffectProgram _ -> invalidOp "Effect programs are executed at the action boundary."

    let private runAction (rules: BattleRules) execution action (trigger: (TriggerPlan * TriggerEvent) option) =
        let ordinal = execution.NextActionOrdinal + 1
        let origin = Some { Id = { TurnNumber = execution.Number; Ordinal = ordinal }; Action = action }
        let roles =
            match trigger with
            | Some(plan, signal) -> effectRoles execution plan.OwnerId (Some signal) plan.Status
            | None -> effectRoles execution action.ActorId None None
        let started = emit rules origin (ActionStarted action) { execution with NextActionOrdinal = ordinal }
        let effects =
            match trigger with
            | Some(plan, _) -> plan.Effects
            | None -> rules.Effects

        let newEvents before after =
            let rec collect events accumulated =
                if LanguagePrimitives.PhysicalEquality events before.Events then accumulated
                else collect (List.tail events) (List.head events :: accumulated)
            collect after.Events []

        let rec runOperations current operations =
            operations
            |> List.fold (fun result operation ->
                result |> Result.bind (fun execution ->
                    match execution.Failure, operation with
                    | Some error, _ -> Error error
                    | None, RunEffectProgram program -> runProgram execution program
                    | None, primitive -> Ok(apply rules origin execution primitive))) (Ok current)

        and runProgram current (EffectProgram evaluate) =
            evaluate roles current.State
            |> Result.mapError (fun error -> EffectFailed(action, error))
            |> Result.bind (fun batch ->
                runOperations current batch.Operations
                |> Result.bind (fun next ->
                    match batch.Continue (newEvents current next) with
                    | Some continuation -> runProgram next continuation
                    | None -> Ok next))

        effects action
        |> List.fold (fun result effect ->
            result |> Result.bind (fun current ->
                runOperations current (effect current.State (newEvents started current)))) (Ok started)
        |> Result.map (emit rules origin (ActionFinished action))

    let private settleDamage rules execution =
        let deaths = List.rev execution.PendingDeaths
        // Every observer of the batch sees all its deaths already confirmed.
        let settled =
            deaths
            |> List.fold (fun current (id, _) ->
                updateUnit id (fun unit -> { unit with IsDead = true }) current)
                { execution with PendingDeaths = [] }

        deaths |> List.fold (fun current (id, origin) -> emit rules origin (Died id) current) settled

    let private preparePending rules execution (pending: PendingReaction) =
        let state = execution.State
        let action = pending.Action
        let ownerEligible, eligibility =
            match pending.Trigger with
            | Some(plan, _) ->
                let active = not plan.RequiresStatus || Option.forall (findStatus state >> Option.isSome) plan.Status
                (active && plan.OwnerEligible state.Units[plan.OwnerId]), plan.Eligibility
            | None -> true, { RequiresAction = true; RequiresCooldown = true }

        let canExecute unit =
            let eligible =
                if action.Kind = DeathReaction then unit.IsDead
                elif eligibility.RequiresAction then canAct unit
                else alive unit
            eligible && (not eligibility.RequiresCooldown || readySkill action.Choice.SkillId unit)

        match Map.tryFind action.ActorId state.Units with
        | Some unit when ownerEligible && canExecute unit ->
            let resolved =
                match pending.Trigger with
                | Some(plan, signal) -> plan.Targets state action (effectRoles execution plan.OwnerId (Some signal) plan.Status)
                | None -> Ok(rules.ResolveTargets state action)
            resolved
            |> Result.mapError (fun error -> EffectFailed(action, error))
            |> Result.map (Option.map (fun targets -> { action with Choice = { action.Choice with Targets = targets } }))
        | _ -> Ok None

    let private nextReaction execution =
        let speed (pending: PendingReaction) =
            Map.tryFind pending.Action.ActorId execution.State.Units
            |> Option.map (fun unit -> EffectiveStats.value execution.State unit SpeedStat)
            |> Option.defaultValue zero

        // Reverse registration order is stored for cheap insertion. Prefer the earlier candidate on a tie.
        execution.Reactions
        |> List.indexed
        |> List.fold (fun selected (index, candidate) ->
            let ready =
                candidate.Trigger
                |> Option.forall (fun (plan, _) -> plan.Boundary = AfterAction || execution.IsSettled)
            if not ready then selected
            else
                match selected with
                | Some(_, current) when Rational.compare (speed current) (speed candidate) > 0 -> selected
                | _ -> Some(index, candidate)) None

    let private drain rules execution =
        let rec run followUps current =
            match current.Failure, followUps, current.FollowUps with
            | Some error, _, _ -> Error error
            | None, action :: rest, _ -> execute rest current { Action = action; Trigger = None }
            | None, [], _ :: _ -> run (List.rev current.FollowUps) { current with FollowUps = [] }
            | None, [], [] ->
                let settled = settleDamage rules current

                match settled.Failure, nextReaction settled with
                | Some error, _ -> Error error
                | None, Some(index, pending) ->
                    execute [] { settled with Reactions = List.removeAt index settled.Reactions } pending
                | None, None -> Ok settled

        and execute followUps current pending =
            if current.PendingActionsProcessed >= pendingActionLimit then
                Error(PendingActionLimitExceeded(current.Turn, pendingActionLimit))
            else
                let counted = { current with PendingActionsProcessed = current.PendingActionsProcessed + 1 }

                let next =
                    match preparePending rules counted pending with
                    | Error error -> Error error
                    | Ok(Some prepared) -> runAction rules counted prepared pending.Trigger
                    | Ok None -> Ok(emit rules None (ActionCancelled pending.Action) counted)

                match next with
                | Ok execution -> run followUps execution
                | Error error -> Error error

        run [] execution


    let private flushGauge execution =
        execution.GaugeChanges
        |> Map.fold (fun current id change ->
            current |> updateUnit id (fun unit ->
                let gauge =
                    match change with
                    | AddGauge delta -> Rational.add unit.Gauge delta
                    | ReplaceGauge value -> value
                { unit with Gauge = if Rational.compare gauge zero < 0 then zero else gauge }))
            { execution with GaugeChanges = Map.empty }

    let private tickDuration atStart rules actorId execution =
        let tick instances =
            (instances, ([], []))
            ||> List.foldBack (fun status (kept, expired) ->
                match atStart, status.Definition.Duration, status.RemainingTurns with
                | (true, OwnerTurnStart _, Some turns) | (false, OwnerTurnEnd _, Some turns) ->
                    if turns <= 1 then kept, status :: expired
                    else { status with RemainingTurns = Some(turns - 1) } :: kept, expired
                | _ -> status :: kept, expired)

        let groups = execution.State.Units[actorId].Statuses |> Map.map (fun _ instances -> tick instances)
        let retained = groups |> Map.map (fun _ (kept, _) -> kept) |> Map.filter (fun _ kept -> not (List.isEmpty kept))
        let updated = updateUnit actorId (fun unit -> { unit with Statuses = retained }) execution

        groups
        |> Map.fold (fun current id (_, expired) ->
            expired |> List.fold (fun acc status -> emit rules None (StatusRemoved(actorId, id, status, Expired)) acc) current) updated

    let private consumeTurn rules execution =
        let tick unit =
            { unit with
                Cooldowns = unit.Cooldowns |> Map.filter (fun _ turns -> turns > 1) |> Map.map (fun _ turns -> turns - 1)

                TurnsConsumed = unit.TurnsConsumed + 1L }

        execution
        |> emit rules None (TurnEnding execution.Turn)
        |> drain rules
        |> Result.bind (fun ending ->
            let actorId = execution.Turn.ActorId
            { ending with State = { ending.State with TurnsConsumed = ending.State.TurnsConsumed + 1L } }
            |> updateUnit actorId (fun unit -> tick { unit with Gauge = zero })
            |> flushGauge
            |> tickDuration false rules actorId
            |> drain rules)
        |> Result.bind (fun expired -> expired |> emit rules None (TurnConsumed execution.Turn) |> drain rules)
        |> Result.bind (fun consumed -> consumed |> emit rules None (TurnEnded execution.Turn) |> drain rules)
        |> Result.bind (fun ended -> drain rules { ended with IsSettled = true })
        |> Result.map (fun ended ->
            let finished = flushGauge ended
            TurnCompleted(finished.State, List.rev finished.Events, outcome finished.State))

    let private acquire state =
        let next = { state with ExtraTurn = None }

        // Insert future interrupt priorities here, before the extra-turn slot.
        match state.ExtraTurn |> Option.bind (fun id -> Map.tryFind id state.Units) with
        | Some unit when alive unit -> Ok({ ActorId = unit.Id; Source = Extra }, next)
        | _ ->
            state.Order
            |> List.map (fun id -> state.Units[id])
            |> List.filter alive
            |> List.map (fun unit -> { Id = unit.Id; Name = unit.Id; Speed = EffectiveStats.value state unit SpeedStat; Gauge = unit.Gauge })
            |> GaugeSchedule.acquire
            |> Option.map (fun (elapsed, scheduled, actor) ->
                let units =
                    scheduled
                    |> List.fold (fun (units: Map<string, BattleUnit>) entry ->
                        Map.add entry.Id { units[entry.Id] with Gauge = entry.Gauge } units) next.Units

                { ActorId = actor.Id; Source = Normal },
                { next with Units = units; Time = Rational.add next.Time elapsed })
            |> function Some acquired -> Ok acquired | None -> Error(ScheduleError NoReadyActor)

    let private advanceCore rules triggers statusDefinitions state =
        match outcome state with
        | Ongoing ->
            acquire state
            |> Result.bind (fun (turn, acquired) ->
                let execution =
                    { State = acquired
                      Turn = turn
                      Events = []
                      GaugeChanges = Map.empty
                      Number = acquired.TurnsConsumed + 1L
                      NextActionOrdinal = 0
                      Triggers = triggers
                      StatusDefinitions = statusDefinitions
                      ActionActivations = Map.empty
                      Failure = None
                      IsSettled = false
                      PendingDeaths = []
                      FollowUps = []
                      Reactions = []
                      PendingActionsProcessed = 0 }
                    |> emit rules None (TurnAcquired turn)

                execution
                |> drain rules
                |> Result.bind (fun acquired -> acquired |> tickDuration true rules turn.ActorId |> drain rules)
                |> Result.bind (fun expired ->
                    let started = emit rules None (TurnStarted turn) expired
                    expired.State.Units[turn.ActorId].Statuses
                    |> StatusInstance.all
                    |> Seq.fold (fun current status ->
                        if status.Definition.TurnStartDamage > 0 then
                            apply rules None current (Damage(turn.ActorId, status.Definition.TurnStartDamage))
                        else current) started
                    |> drain rules)
                |> Result.bind (fun started ->
                    let actor = started.State.Units[turn.ActorId]

                    let choices =
                        if canAct actor then
                            rules.Choices started.State actor.Id
                            |> List.filter (fun choice -> readySkill choice.SkillId actor)
                        else []

                    match choices with
                    | [] ->
                        let reason =
                            if actor.IsDead then DeadActor
                            elif not (canAct actor) then ActionBlocked
                            else NoAvailableSkill
                        started
                        |> emit rules None (ActionSkipped(turn, reason))
                        |> drain rules
                        |> Result.bind (consumeTurn rules)
                    | _ -> Ok(AwaitAction { Execution = started; Rules = rules; Options = choices })))
        | result -> Ok(BattleEnded result)

    let advance rules state = advanceCore rules [] Map.empty state

    let advanceWithTriggers rules (BattleTriggers(triggers, definitions)) state =
        let validTrigger plan =
            let validLimit =
                match plan.Limit with
                | Unlimited -> true
                | PerTurns(_, turns, count) -> turns > 0 && count > 0
                | PerAction count | PerBattle count -> count > 0
            validLimit && not (System.String.IsNullOrWhiteSpace plan.Id) && plan.Kind <> Selected && plan.Kind <> FollowUp

        let rec validate keys plans =
            match plans with
            | [] -> Ok ()
            | plan :: rest ->
                let key = plan.OwnerId, plan.Id
                if not (validTrigger plan) || Set.contains key keys || not (Map.containsKey plan.OwnerId state.Units) then
                    Error(InvalidTrigger key)
                else validate (Set.add key keys) rest

        let rec collect registry pending =
            match pending with
            | [] -> Ok registry
            | definition :: rest ->
                let policy = definition.Policy
                let validDuration =
                    match policy.Duration with
                    | OwnerTurnStart turns | OwnerTurnEnd turns -> turns > 0
                    | Permanent | UntilEvent _ -> true
                let validStack = match policy.StackPolicy with AddStacks maximum -> maximum > 0 | _ -> true
                let triggerIds = definition.Triggers |> List.map _.Id
                if System.String.IsNullOrWhiteSpace policy.Id || Map.containsKey policy.Id registry
                   || policy.TurnStartDamage < 0 || not validDuration || not validStack
                   || not (List.forall validTrigger definition.Triggers)
                   || List.length triggerIds <> Set.count (Set.ofList triggerIds) then
                    Error(InvalidStatusDefinition policy.Id)
                else collect (Map.add policy.Id definition registry) rest

        validate Set.empty triggers
        |> Result.bind (fun () -> collect Map.empty definitions)
        |> Result.bind (fun registry -> advanceCore rules triggers registry state)

    let resume choice decision =
        if List.contains choice decision.Options then
            let action = { ActorId = decision.Turn.ActorId; Kind = Selected; Choice = choice }

            runAction decision.Rules decision.Execution action None
            |> Result.bind (drain decision.Rules)
            |> Result.bind (consumeTurn decision.Rules)
        else
            Error(InvalidChoice choice)
