namespace BattleLab.Engine

type private GaugeChange =
    | AddGauge of Rational
    | ReplaceGauge of Rational

type private PendingReaction =
    { Action: PendingAction
      ParentAction: ActionTrace option
      QueuedWeakness: WeaknessAdjustment list
      Trigger: (TriggerPlan * TriggerEvent) option
      Invocation: SkillInvocation option }

type private LethalOutcome =
    | ConfirmedDeath
    | RecoveredHp of StatusInstance * HpChange
    | ChangedForm of LethalForm * removed: StatusInstance list * beforeAp: int

type private TurnExecution =
    { State: BattleState
      Turn: BattleTurn
      Events: BattleEvent list
      Observe: (BattleEvent -> BattleState -> unit) option
      GaugeChanges: Map<string, GaugeChange>
      DamageBudgetUsed: Map<string, (DamageBudgetPolicy * int) list>
      Number: int64
      NextActionOrdinal: int
      NextDamageOrdinal: int64
      NextContactOrdinal: int64
      NextApplicationOrdinal: int64
      Triggers: TriggerPlan list
      StatusDefinitions: Map<string, CompiledStatus>
      ActionContract: ActionContract option
      ActionActivations: Map<string * string * int64 option * ActionId * string option, int>
      ActionDispels: ActionDispel list
      Failure: BattleError option
      IsSettled: bool
      PendingBreaks: (string * ActionTrace option) list
      PendingDeaths: DamageContext list
      RageTurnChecked: bool
      FormEntries: (PendingAction * ActionTrace option) list
      ChainOpener: ActionTrace option
      FollowUps: PendingReaction list
      Reactions: PendingReaction list
      PendingActionsProcessed: int }

type ActionDecision =
    private
        { Execution: TurnExecution
          Rules: BattleRules
          Options: ActionChoice list
          Candidates: Map<string * int, int option * string list> }

    member decision.State = decision.Execution.State
    member decision.Turn = decision.Execution.Turn
    member decision.Events = List.rev decision.Execution.Events
    member decision.Choices = decision.Options
    member decision.SkillIds = decision.Options |> List.map _.SkillId |> List.distinct
    member decision.TargetCandidates(skillId, burstLevel) = Map.tryFind (skillId, burstLevel) decision.Candidates
    member decision.TargetCandidates skillId = decision.TargetCandidates(skillId, 0)

type BattleProgress =
    | AwaitAction of ActionDecision
    | TurnCompleted of BattleState * BattleEvent list * BattleOutcome
    | BattleEnded of BattleOutcome

#if C05
type private C05Work =
    | EffectSteps of EffectStep list
    | Operations of BattleOperation list
    | Program of EffectProgram
    | AfterBatch of BattleEvent list * (BattleEvent list -> EffectProgram option)

type private C05Frame = { Execution: TurnExecution; Work: C05Work list }

exception private C05ActionPaused of ProbabilityRequest * ProbabilityAnswer list * (ReplayCursor -> obj)
exception internal C05TurnPaused of ProbabilityRequest * ProbabilityAnswer list * (ReplayCursor -> Result<BattleProgress, BattleError>)
#endif

[<RequireQualifiedAccess>]
module EffectiveStats =
    let baseValue (unit: BattleUnit) = function
        | AttackStat -> Rational.ofInt unit.Attack
        | DefenseStat -> Rational.ofInt unit.Defense
        | SpeedStat -> unit.Speed
        | CriticalRateStat -> unit.DamageStats.CriticalRate
        | CriticalDamageStat -> unit.DamageStats.CriticalDamage
        | PenetrationStat -> unit.DamageStats.Penetration
        | DamageIncreaseStat -> unit.DamageStats.DamageIncrease
        | DamageReductionStat -> unit.DamageStats.DamageReduction
        | CriticalDamageReductionStat -> unit.DamageStats.CriticalDamageReduction
        | FinalDamageIncreaseStat -> unit.DamageStats.FinalDamageIncrease
        | FinalDamageReductionStat -> unit.DamageStats.FinalDamageReduction
        | EffectivenessStat -> unit.Application.Effectiveness
        | ResilienceStat -> unit.Application.Resilience
        | GaugeGainRateStat -> Rational.ofInt 1

    let rec private condition (state: BattleState) (unit: BattleUnit) = function
        | Always -> true
        | NonBasicSkillAttack -> false
        | HasLivingOtherAlly ->
            state.Units |> Map.exists (fun id ally -> id <> unit.Id && ally.Team = unit.Team && not ally.IsDead)
        | OnApplication predicate -> condition state unit predicate

    let internal captureApplicationModifiers state unit (definition: StatusPolicy) =
        definition.Modifiers
        |> List.indexed
        |> List.choose (fun (index, modifier) ->
            match modifier.Condition with
            | OnApplication predicate when condition state unit predicate -> Some index
            | _ -> None)
        |> Set.ofList

    let private modifierApplies state unit (instance: StatusInstance) index = function
        | OnApplication _ -> Set.contains index instance.ActiveApplicationModifiers
        | predicate -> condition state unit predicate

    let internal finalReductionCandidates state (unit: BattleUnit) nonBasicSkill =
        let stat = FinalDamageReductionStat
        let baseReduction = baseValue unit stat
        [ yield baseReduction
          for instance in StatusInstance.all unit.Statuses do
              for index, modifier in List.indexed instance.Definition.Modifiers do
                  if modifier.Stat = stat &&
                     (if modifier.Condition = NonBasicSkillAttack then nonBasicSkill
                      else modifierApplies state unit instance index modifier.Condition) then
                      match modifier.Amount with
                      | Flat amount -> yield amount
                      | Rate rate -> yield Rational.multiply baseReduction (Rational.add (Rational.ofInt 1) rate)
                      | LostHpRate _ -> () ]

    let private teamStatPermille (state: BattleState) team effect =
        state.TeamStatRates |> Map.tryFind team |> Option.bind (Map.tryFind effect) |> Option.defaultValue 0

    let reconcileTeamStats (state: BattleState) =
        let rates =
            state.Units |> Map.fold (fun teams _ provider ->
                if provider.IsDead || provider.TeamStatOptions.IsEmpty then teams
                else
                    let current = Map.tryFind provider.Team teams |> Option.defaultValue Map.empty
                    let team = provider.TeamStatOptions |> List.fold (fun stats option ->
                        let highest = Map.tryFind option.Effect stats |> Option.defaultValue 0
                        Map.add option.Effect (max highest option.Permille) stats) current
                    Map.add provider.Team team teams) Map.empty
        if rates = state.TeamStatRates then state
        else
            let updated = { state with TeamStatRates = rates }
            let units = state.Units |> Map.map (fun _ unit ->
                let rate = int64 (1000 + teamStatPermille updated unit.Team TeamMaxHpRate)
                let maximum = int (min (int64 System.Int32.MaxValue) (int64 unit.BaseMaxHp * rate / 1000L))
                if maximum = unit.MaxHp then unit
                else
                    let hp = if unit.IsDead || unit.Hp = 0 then 0
                             else max 1 (int (int64 unit.Hp * int64 maximum / int64 unit.MaxHp))
                    { unit with Hp = hp; MaxHp = maximum })
            { updated with Units = units }

    let value (state: BattleState) (unit: BattleUnit) stat =
        let zero = Rational.ofInt 0
        let one = Rational.ofInt 1
        let baseStat = baseValue unit stat
        let flat, rate, finalFlat =
            unit.Statuses
            |> StatusInstance.all
            |> Seq.fold (fun sums instance ->
                instance.Definition.Modifiers
                |> List.indexed
                |> List.fold (fun (flat, rate, finalFlat) (index, modifier) ->
                    if modifier.Stat <> stat || not (modifierApplies state unit instance index modifier.Condition) then flat, rate, finalFlat
                    else
                        let scaled amount = Rational.multiply (Rational.ofInt instance.Stacks) amount
                        match modifier.Amount with
                        | Flat amount -> Rational.add flat (scaled amount), rate, finalFlat
                        | Rate amount -> flat, Rational.add rate (scaled amount), finalFlat
                        | LostHpRate(amount, fullEfficiencyLoss, basis) ->
                            let lostHpRatio = Rational.divideByPositive (Rational.ofInt (unit.MaxHp - unit.Hp)) (Rational.ofInt unit.MaxHp)
                            let efficiency = Rational.divideByPositive lostHpRatio fullEfficiencyLoss
                            let capped = if Rational.compare efficiency one > 0 then one else efficiency
                            let basis = match basis with BaseStat -> baseStat | CharacterSpeed -> unit.CharacterBaseSpeed | PercentagePointBasis -> one
                            let bonus = Rational.multiply basis (Rational.multiply capped (scaled amount))
                            flat, rate, Rational.add finalFlat bonus) sums) (zero, zero, zero)

        let flat, rate =
            match stat with
            | _ when state.TeamStatRates.IsEmpty -> flat, rate
            | AttackStat | DefenseStat | EffectivenessStat | ResilienceStat ->
                let bonus = Rational.ofDecimal (decimal (teamStatPermille state unit.Team (TeamStatRate stat)) / 1000m)
                flat, Rational.add rate bonus
            | CriticalRateStat | CriticalDamageStat | DamageIncreaseStat | DamageReductionStat ->
                let bonus = Rational.ofDecimal (decimal (teamStatPermille state unit.Team (TeamStatAdd stat)) / 1000m)
                Rational.add flat bonus, rate
            | _ -> flat, rate
        let rate =
            match stat with
            | AttackStat ->
                let reduction = state.Units |> Map.fold (fun total _ provider ->
                    if provider.IsDead || provider.Team = unit.Team then total
                    else total + provider.EnemyAttackReductionPermille) 0
                Rational.subtract rate (Rational.ofDecimal (decimal reduction / 1000m))
            | _ -> rate
        let total = Rational.add (Rational.multiply (Rational.add baseStat flat) (Rational.add one rate)) finalFlat
        match stat with
        | SpeedStat when Rational.compare total zero <= 0 ->
            if Rational.compare baseStat one < 0 then baseStat else one
        | AttackStat | DefenseStat | GaugeGainRateStat when Rational.compare total zero < 0 -> zero
        | _ -> total

    let element (unit: BattleUnit) = unit.EffectiveElement

    let internal attackElementMultiplier (attacker: BattleUnit) (target: BattleUnit) =
        let targetElement = element target
        let forcedAdvantage =
            attacker.Statuses |> StatusInstance.all
            |> Seq.exists (fun status -> Set.contains targetElement status.Definition.AttackAdvantageAgainst)
        if forcedAdvantage then DamageFormula.advantageMultiplier
        else DamageFormula.elementMultiplier (element attacker) targetElement

[<RequireQualifiedAccess>]
module Battle =
    let private zero = Rational.ofInt 0
    let private pendingActionLimit = 1024

    /// Low-level states may represent one side. Authored battles require both sides.
    let validateTeams requireBoth (teams: TeamId seq) =
        let count = teams |> Seq.distinct |> Seq.length
        if count > 2 || (requireBoth && count <> 2) then Error(InvalidTeamCount count) else Ok()

    let initializeWithApplicationStats seed (attackByUnit: Map<string, int>) (defenseByUnit: Map<string, int>)
        (damageByUnit: Map<string, DamageStats>) (applicationByUnit: Map<string, ApplicationProfile>) (participants: BattleParticipant list) =
        participants
        |> List.map (fun participant -> participant.Combatant)
        |> TurnSimulator.initialize
        |> Result.mapError ScheduleError
        |> Result.bind (fun _ -> validateTeams false (participants |> Seq.map _.Team))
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
                          DamageStats = Map.tryFind c.Id damageByUnit |> Option.defaultValue DamageStats.defaults
                          CombatTags = Set.empty
                          Application = Map.tryFind c.Id applicationByUnit |> Option.defaultValue ApplicationProfile.defaults
                          BattleType = p.BattleType
                          ActionPoints = 0
                          MaxActionPoints = None
                          WeaknessGauge = None
                          IsBreakActive = false
                          Rage = None
                          IsDead = false
                          RevivalProhibited = false
                          Speed = Rational.ofDecimal c.Speed
                          CharacterBaseSpeed = Rational.ofDecimal c.Speed
                          Gauge = Rational.ofDecimal c.InitialGauge
                          Cooldowns = Map.empty
                          UltimateSkill = None
                          Statuses = Map.empty
                          DeathCount = 0L
                          Form = None
                          LethalForm = None
                          EntryActionPoints = 0
                          BaseMaxHp = p.MaxHp
                          TeamReceivedHealing = 0
                          EnemyAttackReductionPermille = 0
                          TeamStatOptions = []
                          TurnsConsumed = 0L })

                Ok
                    { Units = Map.ofList units
                      TeamStatRates = Map.empty
                      TeamChainPoints = Map.empty
                      TeamChainPointLimits = Map.empty
                      Mode = PvE
                      Order = List.map fst units
                      Time = zero
                      TurnsConsumed = 0L
                      Activations = Map.empty
                      NextStatusId = 0L
                      Random = BattleRandom.initialize seed
                      ExtraTurn = None })

    let initializeWithDamageStats seed attackByUnit defenseByUnit damageByUnit participants =
        initializeWithApplicationStats seed attackByUnit defenseByUnit damageByUnit Map.empty participants

    let initializeWithStatsAndSeed seed attackByUnit defenseByUnit participants =
        initializeWithDamageStats seed attackByUnit defenseByUnit Map.empty participants

    let initializeWithStats attackByUnit defenseByUnit participants =
        initializeWithStatsAndSeed 0UL attackByUnit defenseByUnit participants

    let initializeWithSeed seed participants = initializeWithStatsAndSeed seed Map.empty Map.empty participants
    let initializeWithAttack attackByUnit participants = initializeWithStats attackByUnit Map.empty participants
    let initialize participants = initializeWithAttack Map.empty participants

    let private alive (unit: BattleUnit) = not unit.IsDead

    let private isActionBlocked unit =
        unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksAction)

    let canAct unit =
        alive unit && not (isActionBlocked unit)
        && not unit.IsBreakActive

    let private provokingSources (state: BattleState) (turn: BattleTurn) =
        if turn.Source <> Normal then []
        else
            state.Units[turn.ActorId].Statuses |> StatusInstance.all
            |> Seq.choose (fun status ->
                if status.Definition.ProvokeToSource &&
                   (Map.tryFind status.SourceId state.Units |> Option.exists alive) then Some status.SourceId
                else None)
            |> Seq.distinct |> Seq.toList

    let selectionAllowed (contract: ActionContract) (state: BattleState) (turn: BattleTurn) (choice: ActionChoice) =
        let actor = turn.ActorId
        let basicOnly = state.Units[actor].Statuses |> StatusInstance.all |> Seq.exists (_.Definition.SelectBasicSkillOnly)
        if (basicOnly || not (provokingSources state turn).IsEmpty) && contract.BasicSkill actor <> Some choice.SkillId then Ok false
        else contract.SelectionAllowed state turn choice

    let private readySkill skillId unit =
        (Map.tryFind skillId unit.Cooldowns |> Option.defaultValue 0) = 0

    let outcome state =
        match state.Units |> Map.values |> Seq.filter alive |> Seq.map _.Team |> Seq.distinct |> Seq.toList with
        | [] -> Draw
        | [ team ] -> Victory team
        | _ -> Ongoing

    let private updateUnit id update execution =
        let units = execution.State.Units |> Map.change id (Option.map update)
        { execution with State = { execution.State with Units = units } }

    let private findStatus (state: BattleState) (status: StatusInstance) =
        Map.tryFind status.HolderId state.Units
        |> Option.bind (fun unit -> StatusInstance.tryFind status unit.Statuses)

    let private setStatusGroup holder id instances execution =
        updateUnit holder (fun unit ->
            let statuses = if List.isEmpty instances then Map.remove id unit.Statuses else Map.add id instances unit.Statuses
            { unit with Statuses = statuses }) execution

    let private deleteStatus (status: StatusInstance) execution =
        let remaining =
            execution.State.Units[status.HolderId].Statuses[status.Definition.Id]
            |> List.filter (fun instance -> instance.InstanceId <> status.InstanceId)
        setStatusGroup status.HolderId status.Definition.Id remaining execution

    let private sealedSkill (state: BattleState) action =
        PendingAction.isAutomaticSkill action &&
        (Map.tryFind action.ActorId state.Units
         |> Option.exists (fun unit -> unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksReactionSkills)))

    let private permitsReaction preventsOtherResponses (state: BattleState) (origin: ActionTrace option) (damage: DamageContext option) event (action: PendingAction) =
        let enemies source =
            match Map.tryFind action.ActorId state.Units, Map.tryFind source state.Units with
            | Some responder, Some attacker -> responder.Team <> attacker.Team
            | _ -> false
        let protectedContact =
            match event with
            | UnquantifiedAttackHit(trace, target, true)
            | CriticalAttackContact(trace, target, true, _)
            | PolicyAttackContact(trace, target, true, _, _) ->
                action.ActorId = target || enemies trace.Action.ActorId
            | _ -> false
        let protectedAction =
            origin |> Option.exists (fun trace -> trace.PreventsEnemyResponses && enemies trace.Action.ActorId)
        let suppressedDamage =
            let response =
                match action.Kind with
                | Counter -> Some SuppressCounter | Revenge -> Some SuppressRevenge
                | SwiftResponse -> Some SuppressSwiftResponse | _ -> None
            let suppresses source policy = enemies source && (response |> Option.exists policy.SuppressedResponses.Contains)
            match event with
            | PolicyAttackContact(trace, _, _, _, policy) -> suppresses trace.Action.ActorId policy
            | _ -> damage |> Option.exists (fun hit -> hit.Profile.IsAttackHit && suppresses hit.SourceId hit.Profile.Policy)
        if sealedSkill state action || suppressedDamage then false
        else
            match action.Kind with
            | Reaction | Assist -> true
            | Revenge | SwiftResponse -> not (protectedAction || (preventsOtherResponses && protectedContact))
            | Counter when protectedAction || (preventsOtherResponses && protectedContact) -> false
            | Counter ->
                match event with
                | UnquantifiedAttackHit(_, target, true)
                | CriticalAttackContact(_, target, true, _)
                | PolicyAttackContact(_, target, true, _, _) when action.ActorId = target -> false
                | _ -> true
            | DeathReaction ->
                match event with
                | Died id -> id = action.ActorId
                | _ -> false
            | _ -> false

    let private describeEvent execution (origin: ActionTrace option) (damage: DamageContext option) actionTargets event =
        let source =
            match event with
            | ActionStarted action | ActionFinished action | ActionCancelled action -> action.ActorId
            | SkillUsed trace | EffectActivated trace | AttackVariantDeclared(trace, _) -> trace.Action.ActorId
            | EnteredBattle id -> id
            | EffectResisted check -> check.SourceId
            | UnquantifiedAttackHit(trace, _, _) | CriticalAttackContact(trace, _, _, _)
            | PolicyAttackContact(trace, _, _, _, _) -> trace.Action.ActorId
            | AttackHit info | DamageApplied info -> info.Result.Context.SourceId
            | DamageResolved result | DamageBlocked result | DamageShared result -> result.Context.SourceId
            | ShieldAbsorbed(context, _) -> context.SourceId
            | RageEntered id | RageEnded(id, _) -> id
            | _ -> origin |> Option.map (fun trace -> trace.Action.ActorId) |> Option.defaultValue execution.Turn.ActorId

        let target =
            match event with
            | Hit(id, _, _) | Died id | Revived id | Defeated(id, _, _) | RevivalAttemptBlocked(id, _)
            | EffectResisted { TargetId = id } -> Some id
            | StatusApplied(id, _, _) | StatusRemoved(id, _, _, _)
            | StatusReplaced(id, _, _, _) | StatusRefreshed(id, _, _, _) | StatusDurationExtended(id, _, _, _)
            | StatusDurationReduced(id, _, _, _) | StatusStacksChanged(id, _, _, _) -> Some id
            | UnquantifiedAttackHit(_, id, _) | CriticalAttackContact(_, id, _, _)
            | PolicyAttackContact(_, id, _, _, _) -> Some id
            | AttackHit info | DamageApplied info -> Some info.TargetId
            | DamageResolved result | DamageBlocked result | DamageShared result -> Some result.Context.TargetId
            | ShieldAbsorbed(_, shield) -> Some shield.Instance.HolderId
            | HpChanged change | Healed change | HpCostPaid change -> Some change.TargetId
            | FormChanged(id, _) | RageEntered id | RageEnded(id, _) -> Some id
            | WeaknessGaugeChanged(id, _, _, _) | BreakEntered id | BreakRecovered id -> Some id
            | _ -> None

        let sourceId = damage |> Option.map _.SourceId |> Option.defaultValue source
        { Event = event; TurnSource = if execution.Number = 0L then None else Some execution.Turn.Source
          SourceId = Some sourceId; TargetId = target; Origin = origin; ActionTargets = actionTargets
          ActionDispels = match event with ActionFinished _ -> execution.ActionDispels | _ -> []
          Damage = damage }

    let private effectRoles execution owner triggerEvent status =
        { TurnActorId = if execution.Number = 0L then None else Some execution.Turn.ActorId
          OwnerId = owner
          TriggerEvent = triggerEvent
          Chain = triggerEvent |> Option.bind _.Origin |> Option.bind _.Chain
          ActionDamagePolicy = None
          ParentAction = triggerEvent |> Option.bind _.Origin
          QueuedWeakness = []
          Status = status
          ActionId = None
          TriggerId = None }

    let private tryReserve (plan: TriggerPlan) (signal: TriggerEvent) execution =
        let state = execution.State
        let owner = state.Units[plan.OwnerId]
        let key = plan.OwnerId, plan.Id

        let previous =
            match plan.Status with
            | None -> Map.tryFind key state.Activations
            | Some binding ->
                findStatus state binding |> Option.bind (fun instance -> Map.tryFind plan.Id instance.Activations)

        // Return an update to apply only after a successful roll.
        let record usage current =
            match plan.Status with
            | None ->
                { current with State = { current.State with Activations = Map.add key usage current.State.Activations } }
            | Some binding ->
                let instances =
                    current.State.Units[owner.Id].Statuses[binding.Definition.Id]
                    |> List.map (fun instance ->
                        if instance.InstanceId = binding.InstanceId then
                            { instance with Activations = Map.add plan.Id usage instance.Activations }
                        else instance)
                setStatusGroup owner.Id binding.Definition.Id instances current

        let reserveAction capacity target =
            signal.Origin |> Option.bind (fun trace ->
                let actionKey = plan.OwnerId, plan.Id, Option.map _.InstanceId plan.Status, trace.Id, target
                let used = Map.tryFind actionKey execution.ActionActivations |> Option.defaultValue 0
                if used >= capacity then None
                else Some(fun current ->
                    { current with ActionActivations = Map.add actionKey (used + 1) current.ActionActivations }))

        match plan.Limit with
        | Unlimited -> Some id
        | PerBattle capacity ->
            let used =
                match previous with
                | Some(BattleActivationCount count) -> count
                | _ -> 0

            if used >= capacity then None else Some(record (BattleActivationCount(used + 1)))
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
            else Some(record (TurnActivationHistory(consumed :: recent)))
        | PerAction capacity -> reserveAction capacity None
        | PerActionTarget capacity -> signal.TargetId |> Option.bind (fun id -> reserveAction capacity (Some id))

    let private activeStatusPlans execution =
        [ for id in execution.State.Order do
            for KeyValue(_, instances) in execution.State.Units[id].Statuses do
                for status in instances do
                    match Map.tryFind status.Definition.Id execution.StatusDefinitions with
                    | Some { Triggers = (_ :: _ as plans); Policy = policy }
                        when obj.ReferenceEquals(policy, status.Definition) || policy = status.Definition ->
                        for plan in plans do
                            yield { plan with OwnerId = id; Status = Some status }
                    | _ -> () ]

    let private logEvent event execution =
        let events = event :: execution.Events
        if BattleRandom.isReplaying execution.State.Random && BattleRandom.stopsAt (box event) execution.State.Random then
            raise (ProbabilityEventBoundary(execution.State.Time, List.rev events))
        execution.Observe |> Option.iter (fun observe -> observe event execution.State)
        { execution with Events = events }

    let private useRandom random traces execution =
        let toEvent (trace: RandomTrace) =
            if BattleRandom.isReplaying random then
                ProbabilityDecision
                    { SourceId = trace.SourceId; TargetId = trace.TargetId; ActionId = trace.ActionId
                      TriggerId = trace.TriggerId; StatusInstanceId = trace.StatusInstanceId; Outcome = trace.Outcome }
            else RandomDecision trace
        traces
        |> List.fold (fun current trace -> logEvent (toEvent trace) current)
            { execution with State = { execution.State with Random = random } }

    let private triggerChance (plan: TriggerPlan) signal action roles execution =
        match plan.Probability with
        | None -> Ok(true, execution)
        | Some evaluate ->
            let site =
                { Kind = "trigger"; SourceId = plan.OwnerId; TargetId = signal.TargetId
                  Action = signal.Origin |> Option.map (fun trace -> trace.Id.TurnNumber, trace.Id.Ordinal)
                  TriggerId = Some plan.Id; StatusInstanceId = plan.Status |> Option.map _.InstanceId }
            evaluate execution.State action roles
            |> Result.bind (fun probability ->
                BattleRandom.rollAt site probability execution.State.Random |> Result.mapError RandomEvaluationFailed)
            |> Result.map (fun (decision, updated) ->
                let trace =
                    { SourceId = plan.OwnerId
                      TargetId = signal.TargetId
                      ActionId = signal.Origin |> Option.map _.Id
                      TriggerId = Some plan.Id
                      StatusInstanceId = plan.Status |> Option.map _.InstanceId
                      DrawsBefore = execution.State.Random.DrawCount
                      DrawsAfter = updated.DrawCount
                      Outcome = ChanceDecided(TriggerChance, decision) }
                decision.Succeeded, useRandom updated [ trace ] execution)

    let private observeWithTargets rules origin damage preventsOtherResponses actionTargets event execution =
        match execution.Failure with
        | Some _ -> execution
        | None ->
            let signal = describeEvent execution origin damage actionTargets event
            let consequence =
                match event with
                | HpChanged change -> Some(DamageHpChanged change)
                | Died _ -> Some DamageDeath
                | StatusRemoved(holder, id, status, _) -> Some(DamageStatusRemoved(holder, id, status.InstanceId))
                | _ -> None

            let withConsequence =
                match damage, consequence with
                | Some context, Some detail -> logEvent (DamageConsequence(context, detail)) execution
                | _ -> execution

            let logged = logEvent event withConsequence
            let legacyOrigin =
                match event with
                | ActionCancelled action -> Some action
                | _ -> origin |> Option.map _.Action
            let scheduled =
                rules.OnEvent execution.State legacyOrigin event
                |> List.filter (permitsReaction preventsOtherResponses execution.State origin damage event)
                |> List.fold (fun current action ->
                    { current with Reactions = { Action = action; ParentAction = origin
                                                 QueuedWeakness = []; Trigger = None; Invocation = None } :: current.Reactions }) logged

            execution.Triggers @ activeStatusPlans execution
            |> List.fold (fun current plan ->
                let ownerAction = { plan.Action with ActorId = plan.OwnerId }
                if Option.isSome current.Failure
                   || not (plan.OwnerEligible execution.State.Units[plan.OwnerId]) then
                    current
                else
                    let roles =
                        { effectRoles execution plan.OwnerId (Some signal) plan.Status with TriggerId = Some plan.Id }
                    let resolveBasic (action: PendingAction) =
                        if not plan.UsesBasicCounter then Some action
                        else
                            match signal.Origin, signal.SourceId, signal.TargetId with
                            | Some attack, Some attacker, Some target when
                                attack.Action.Kind <> Counter &&
                                (target = plan.OwnerId || plan.IsEquipmentCounter) &&
                                action.ActorId = plan.OwnerId && attacker <> plan.OwnerId &&
                                (match signal.Event with
                                 | UnquantifiedAttackHit(_, _, true)
                                 | CriticalAttackContact(_, _, true, _)
                                 | PolicyAttackContact(_, _, true, _, _) when target <> plan.OwnerId -> false
                                 | UnquantifiedAttackHit _ | CriticalAttackContact _ | PolicyAttackContact _ -> true
                                 | AttackHit hit | DamageApplied hit ->
                                     hit.Result.Context.Profile.IsAttackHit &&
                                     (target = plan.OwnerId || hit.Result.Context.Transfer.IsNone)
                                 | _ -> false) ->
                                execution.ActionContract
                                |> Option.bind (fun contract -> contract.BasicSkill plan.OwnerId)
                                |> Option.map (fun skill -> { action with Choice = { action.Choice with SkillId = skill; Targets = [attacker] } })
                            | _ -> None
                    match plan.Observe execution.State roles |> Result.map (Option.bind resolveBasic) with
                    | Error error -> { current with Failure = Some(EffectFailed(ownerAction, error)) }
                    | Ok(Some action) when permitsReaction preventsOtherResponses execution.State origin damage event action ->
                        match tryReserve plan signal current with
                        | None -> current
                        | Some consume ->
                            match triggerChance plan signal action roles current with
                            | Error error -> { current with Failure = Some(EffectFailed(action, error)) }
                            | Ok(false, rolled) when plan.IsEquipmentCounter -> consume rolled
                            | Ok(false, rolled) -> rolled
                            | Ok(true, rolled) ->
                                let reserved = consume rolled
                                let reaction = { Action = action; ParentAction = origin
                                                 QueuedWeakness = []; Trigger = Some(plan, signal); Invocation = None }
                                { reserved with Reactions = reaction :: reserved.Reactions }
                    | Ok _ -> current) scheduled

    let private observeEvent rules origin damage preventsOtherResponses event execution =
        observeWithTargets rules origin damage preventsOtherResponses None event execution

    let rec private emitWithDamage rules origin damage event execution =
        let observed = observeEvent rules origin damage false event execution

        let removal (status: StatusInstance) =
            match status.Definition.Duration, event with
            | _, Died id when status.Definition.EndsOnSourceDeath && status.SourceId = id -> Some SourceDeath
            | _, Died id when status.Definition.EndsOnHolderDeath && status.HolderId = id -> Some EndCondition
            | UntilEvent HolderDied, Died id when status.HolderId = id -> Some EndCondition
            | UntilEvent SourceDied, Died id when status.SourceId = id -> Some EndCondition
            | UntilEvent HolderRevived, Revived id when status.HolderId = id -> Some EndCondition
            | _ -> None

        match event, observed.Failure with
        | (Died _ | Revived _), None ->
            observed.State.Order
            |> List.collect (fun id ->
                observed.State.Units[id].Statuses
                |> StatusInstance.all
                |> Seq.choose (fun status -> removal status |> Option.map (fun reason -> status, reason))
                |> Seq.toList)
            |> List.fold (fun current (status, reason) ->
                current
                |> deleteStatus status
                |> emitWithDamage rules origin damage (StatusRemoved(status.HolderId, status.Definition.Id, status, reason))) observed
        | _ -> observed

    let private emit rules origin = emitWithDamage rules origin None

    let private queueRageSkill id skill execution =
        match skill with
        | None -> execution
        | Some skillId ->
            let action = PendingAction.create id FollowUp { SkillId = skillId; Targets = []; BurstLevel = 0 } (UseSkill KeepCooldown)
            let action = { action with Eligibility = { action.Eligibility with RequiresCooldown = false } }
            let pending = { Action = action; ParentAction = None; QueuedWeakness = []; Trigger = None; Invocation = None }
            { execution with FollowUps = pending :: execution.FollowUps }

    let private endRage rules id reason rage execution =
        let updated =
            execution |> updateUnit id (fun unit -> { unit with Rage = Some { rage with ExpiresAtOwnTurn = None } })
                      |> emit rules None (RageEnded(id, reason))
        match reason with
        | RageDied -> updated
        | _ -> queueRageSkill id rage.Rule.ExitSkill updated

    let private cancelRageOnBreak rules id execution =
        match execution.State.Units[id].Rage with
        | Some rage when rage.Rule.CancelOnBreak && rage.ExpiresAtOwnTurn.IsSome ->
            endRage rules id RageBroken rage execution
        | _ -> execution

    let private emitDispel rules (origin: ActionTrace option) skillSource (status: StatusInstance) (execution: TurnExecution) =
        let event = StatusRemoved(status.HolderId, status.Definition.Id, status, Dispelled)
        let attributed =
            match origin, skillSource with
            | Some trace, Some source ->
                let dispel =
                    { ActionId = trace.Id; SourceId = source; TargetId = status.HolderId
                      Category = status.Definition.Category }
                { execution with ActionDispels = dispel :: execution.ActionDispels }
            | _ -> execution
        emit rules origin event attributed

    let private reconcileTeamStats execution =
        { execution with State = EffectiveStats.reconcileTeamStats execution.State }

    let private confirmDeath prohibitsRevival unit =
        { unit with Hp = 0; IsDead = true; RevivalProhibited = prohibitsRevival; DeathCount = unit.DeathCount + 1L }

    let private dotStats (state: BattleState) (holder: BattleUnit) source (policy: StatusDotPolicy) =
        let toInteger (value: Rational) = value.Numerator / value.Denominator
        let unitsOfPermille value = toInteger (Rational.multiply value (Rational.ofInt 1000))
        let sourceUnit = Map.tryFind source state.Units
        let sourceValue read = sourceUnit |> Option.map read |> Option.defaultValue 0I
        let basis =
            match policy.Basis with
            | DotConstant value -> bigint value
            | DotSourceAttack -> sourceValue (fun unit -> EffectiveStats.value state unit AttackStat |> toInteger)
            | DotSourceMaxHp -> sourceValue (fun unit -> bigint unit.MaxHp)
            | DotHolderMaxHp -> bigint holder.MaxHp
            | DotValue | DotRemainingTurns -> 0I
        { Basis = basis
          Defense = if policy.UseDefense then EffectiveStats.value state holder DefenseStat |> toInteger else 0I
          Penetration = if policy.UsePierce then sourceValue (fun unit -> EffectiveStats.value state unit PenetrationStat |> unitsOfPermille) else 0I
          Reduction = if policy.UseReduction then EffectiveStats.value state holder DamageReductionStat |> unitsOfPermille else 0I }

    let private logStatusRestriction (origin: ActionTrace option) holder source id restriction execution =
        let trace =
            { Id = { CauseAction = origin |> Option.map _.Id; AttemptOrdinal = execution.NextApplicationOrdinal }
              Kind = StatusEffect id; SourceId = source; TargetId = holder
              TriggerId = origin |> Option.bind _.TriggerId
              ChecksActivation = false; ChecksResistance = false; IgnoresImmunity = false
              ActivationRate = None; Effectiveness = None; Resilience = None; ResistancePassRate = None
              Result = RestrictedApplication restriction }
        { execution with NextApplicationOrdinal = execution.NextApplicationOrdinal + 1L }
        |> logEvent (EffectApplicationChecked trace)

    let private prepareStatus holder source (definition: StatusPolicy) value durationOverride execution =
        let target = Map.tryFind holder execution.State.Units |> Option.map (fun unit -> unit, StatusApplication.restriction unit definition)
        let validLifetime = definition.Duration <> UntilEvent ChainEnded || execution.ChainOpener.IsSome
        match target, Damage.normalizeStatusValue definition value with
        | Some (unit, None), Some value when validLifetime ->
            let id = definition.Id
            let grantTurn = if holder = execution.Turn.ActorId then Some execution.Number else None
            let existing = Map.tryFind id unit.Statuses |> Option.defaultValue []
            let captured () = EffectiveStats.captureApplicationModifiers execution.State unit definition
            let duration = durationOverride |> Option.orElseWith (fun () -> StatusInstance.duration definition.Duration)
            let fresh previous event =
                let next = execution.State.NextStatusId
                let instance =
                    { StatusInstance.create next source holder definition value with
                        RemainingTurns = duration
                        Stacks = if definition.UsesAttackContactCharges then int value.Numerator else 1
                        LastGrantedOnHolderTurn = grantTurn
                        DotSnapshot =
                            definition.PeriodicDamage
                            |> Option.filter _.Snapshot
                            |> Option.map (dotStats execution.State unit source)
                        ActiveApplicationModifiers = captured () }
                let allocated = { execution with State = { execution.State with NextStatusId = next + 1L } }
                Some(setStatusGroup holder id (previous @ [ instance ]) allocated, event instance)

            match definition.StackPolicy, existing with
            | _, [] -> fresh [] (fun instance -> StatusApplied(holder, id, instance))
            | Independent, _ -> fresh existing (fun instance -> StatusApplied(holder, id, instance))
            | Replace, prior :: _ -> fresh [] (fun instance -> StatusReplaced(holder, id, prior, instance))
            | ReplacePerSource, _ ->
                let sameSource, others = List.partition (fun (status: StatusInstance) -> status.SourceId = source) existing
                match sameSource with
                | prior :: _ -> fresh others (fun instance -> StatusReplaced(holder, id, prior, instance))
                | [] -> fresh others (fun instance -> StatusApplied(holder, id, instance))
            | (RefreshDuration | AddStacks _), prior :: rest ->
                let stacks =
                    match definition.StackPolicy with
                    | AddStacks maximum when prior.Stacks < maximum -> prior.Stacks + 1
                    | _ -> prior.Stacks
                let activeModifiers =
                    match definition.StackPolicy, definition.ModifierRefresh with
                    | RefreshDuration, RecheckApplicationConditions ->
                        EffectiveStats.captureApplicationModifiers execution.State unit prior.Definition
                    | _ -> prior.ActiveApplicationModifiers
                let refreshed =
                    { prior with
                        ActiveApplicationModifiers = activeModifiers
                        Stacks = stacks
                        RemainingTurns = duration
                        LastGrantedOnHolderTurn = grantTurn }
                let event =
                    if stacks <> prior.Stacks then StatusStacksChanged(holder, id, prior, refreshed)
                    else StatusRefreshed(holder, id, prior, refreshed)
                Some(setStatusGroup holder id (refreshed :: rest) execution, event)
        | _ -> None

    let private applyStatus rules origin holder source (definition: StatusPolicy) value durationOverride execution =
        match Map.tryFind holder execution.State.Units, Damage.normalizeStatusValue definition value with
        | Some unit, Some _ ->
            match StatusApplication.restriction unit definition with
            | Some change -> logStatusRestriction origin holder source definition.Id change execution
            | None ->
                match prepareStatus holder source definition value durationOverride execution with
                | Some (updated, event) -> emit rules origin event updated
                | None -> execution
        | _ -> execution

    let private invertBuff rules origin holder buff debuff source value execution =
        match Map.tryFind holder execution.State.Units, Map.tryFind debuff execution.StatusDefinitions with
        | Some unit, Some definition when alive unit && definition.Policy.Category = Debuff ->
            let selected =
                Map.tryFind buff unit.Statuses |> Option.defaultValue []
                |> List.filter (fun instance -> instance.Definition.Category = Buff && instance.Definition.Dispellable)
                |> List.sortBy _.InstanceId |> List.tryHead
            match selected with
            | Some instance ->
                let removed = deleteStatus instance execution
                match prepareStatus holder source definition.Policy value None removed with
                | Some (updated, event) ->
                    updated
                    |> emit rules origin (StatusRemoved(holder, buff, instance, Inverted))
                    |> emit rules origin event
                | None -> execution
            | None -> execution
        | _ -> execution

    let private transferBuff rules origin holder recipient id execution =
        match Map.tryFind holder execution.State.Units, Map.tryFind recipient execution.State.Units with
        | Some source, Some target when holder <> recipient && alive source && alive target &&
                                         not (Map.containsKey id target.Statuses) ->
            let selected =
                Map.tryFind id source.Statuses |> Option.defaultValue []
                |> List.filter (fun status -> status.Definition.Category = Buff && status.Definition.Dispellable)
                |> List.sortBy _.InstanceId |> List.tryHead
            match selected with
            | None -> execution
            | Some status ->
                match StatusApplication.restriction target status.Definition with
                | Some blocked -> logStatusRestriction origin recipient recipient id blocked execution
                | None ->
                    let moved = { status with HolderId = recipient }
                    execution
                    |> deleteStatus status
                    |> setStatusGroup recipient id [moved]
                    |> emit rules origin (StatusRemoved(holder, id, status, Transferred))
                    |> emit rules origin (StatusApplied(recipient, id, moved))
        | _ -> execution

    let private transferableBuffs (source: BattleUnit) (target: BattleUnit) (attempted: Set<string>) =
        source.Statuses |> StatusInstance.all |> Seq.filter (fun status ->
            let definition = status.Definition
            definition.Category = Buff && definition.Dispellable
            && not (attempted.Contains definition.Id || Map.containsKey definition.Id target.Statuses))
        |> Seq.sortBy _.InstanceId |> Seq.distinctBy _.Definition.Id |> Seq.toList

    let private transferAllBuffs rules origin holder recipient execution =
        match Map.tryFind holder execution.State.Units, Map.tryFind recipient execution.State.Units with
        | Some source, Some target when holder <> recipient && alive source && alive target ->
            transferableBuffs source target Set.empty
            |> List.fold (fun current status ->
                if current.Failure.IsSome then current
                else transferBuff rules origin holder recipient status.Definition.Id current) execution
        | _ -> execution

    let private transferRandomBuffs rules (trace: ActionTrace) holder recipient count execution =
        let rec pick remaining (attempted: Set<string>) (current: TurnExecution) =
            let source, target = current.State.Units[holder], current.State.Units[recipient]
            if remaining <= 0 || holder = recipient || not (alive source && alive target) || current.Failure.IsSome then current
            else
                let choices = transferableBuffs source target attempted
                if choices.IsEmpty then current
                else
                    let random = current.State.Random
                    let site =
                        { Kind = "buff_transfer"; SourceId = recipient; TargetId = Some holder
                          Action = Some(trace.Id.TurnNumber, trace.Id.Ordinal); TriggerId = None; StatusInstanceId = None }
                    match BattleRandom.chooseAt site (choices |> List.map (_.InstanceId >> string)) random with
                    | Error error -> { current with Failure = Some(EffectFailed(trace.Action, RandomEvaluationFailed error)) }
                    | Ok(index, updated) ->
                        let status = choices[index]
                        let roll =
                            { SourceId = recipient; TargetId = Some holder; ActionId = Some trace.Id; TriggerId = None
                              StatusInstanceId = Some status.InstanceId; DrawsBefore = random.DrawCount; DrawsAfter = updated.DrawCount
                              Outcome = BuffSelected(choices.Length,index,status.InstanceId) }
                        current |> useRandom updated [roll]
                        |> transferBuff rules (Some trace) holder recipient status.Definition.Id
                        |> pick (remaining - 1) (attempted.Add status.Definition.Id)
        pick count Set.empty execution

    let private deliverTransferredBuff rules origin (status: StatusInstance) recipient execution =
        let id = status.Definition.Id
        let removed = StatusRemoved(status.HolderId, id, status, Transferred)
        let withoutSource = deleteStatus status execution
        match recipient with
        | None -> emit rules origin removed withoutSource
        | Some target ->
            match StatusApplication.restriction target status.Definition with
            | Some blocked ->
                withoutSource
                |> emit rules origin removed
                |> logStatusRestriction origin target.Id status.SourceId id blocked
            | None ->
                let duration (instance: StatusInstance) =
                    match instance.RemainingTurns with
                    | None -> true, 0
                    | Some turns -> false, turns
                let existing = Map.tryFind id target.Statuses |> Option.defaultValue []
                let strongest =
                    existing |> List.sortByDescending (fun instance -> duration instance, -instance.InstanceId) |> List.tryHead
                let moved =
                    { status with
                        HolderId = target.Id
                        LastGrantedOnHolderTurn = if target.Id = execution.Turn.ActorId then Some execution.Number else None }
                match strongest with
                | Some prior when duration prior >= duration status -> emit rules origin removed withoutSource
                | Some prior ->
                    let updated = existing |> List.map (fun instance -> if instance.InstanceId = prior.InstanceId then moved else instance)
                    withoutSource
                    |> setStatusGroup target.Id id updated
                    |> emit rules origin removed
                    |> emit rules origin (StatusReplaced(target.Id, id, prior, moved))
                | None ->
                    withoutSource
                    |> setStatusGroup target.Id id [moved]
                    |> emit rules origin removed
                    |> emit rules origin (StatusApplied(target.Id, id, moved))

    let private transferBuffsToAllies rules (trace: ActionTrace) holder actor count execution =
        let choose kind targetId ids outcome next (current: TurnExecution) =
            let random = current.State.Random
            let site =
                { Kind = kind; SourceId = actor; TargetId = Some holder
                  Action = Some(trace.Id.TurnNumber, trace.Id.Ordinal); TriggerId = trace.TriggerId
                  StatusInstanceId = None }
            match BattleRandom.chooseAt site ids random with
            | Error error -> { current with Failure = Some(EffectFailed(trace.Action, RandomEvaluationFailed error)) }
            | Ok(index, updated) ->
                let result, instance = outcome index
                let roll =
                    { SourceId = actor; TargetId = Some(targetId index); ActionId = Some trace.Id; TriggerId = trace.TriggerId
                      StatusInstanceId = instance; DrawsBefore = random.DrawCount; DrawsAfter = updated.DrawCount; Outcome = result }
                current |> useRandom updated [roll] |> next index

        let team = execution.State.Units[actor].Team
        let rec transfer remaining (candidates: StatusInstance list) (current: TurnExecution) =
            match remaining, candidates with
            | Some 0, _ | _, [] -> current
            | _ when current.Failure.IsSome -> current
            | _ ->
                let move index (picked: TurnExecution) =
                    let status = candidates[index]
                    let recipients =
                        picked.State.Order
                        |> List.filter (fun id ->
                            let unit = picked.State.Units[id]
                            alive unit && unit.Team = team)
                    let deliver recipient = deliverTransferredBuff rules (Some trace) status recipient
                    let moved =
                        match recipients with
                        | [] -> deliver None picked
                        | _ ->
                            choose "buff_transfer_recipient" (fun i -> recipients[i]) recipients
                                (fun i -> TargetSelected(recipients.Length, i), Some status.InstanceId)
                                (fun i -> deliver (Some picked.State.Units[recipients[i]])) picked
                    let next =
                        candidates |> List.removeAt index |> List.choose (findStatus moved.State)
                    transfer (Option.map (fun n -> n - 1) remaining) next moved

                match remaining with
                | None -> move 0 current
                | Some _ ->
                    let ids = candidates |> List.map (_.InstanceId >> string)
                    choose "buff_transfer_instance" (fun _ -> holder) ids
                        (fun i ->
                            let instance = candidates[i].InstanceId
                            BuffSelected(candidates.Length, i, instance), Some instance)
                        move current

        let source = execution.State.Units[holder]
        if not (alive source) || source.Team = team then execution
        else
            let candidates =
                source.Statuses |> StatusInstance.all
                |> Seq.filter (fun status -> status.Definition.Category = Buff && status.Definition.Dispellable)
                |> Seq.sortBy _.InstanceId |> Seq.toList
            transfer count candidates execution

    let private copyBuffs rules origin holder recipient duration execution =
        let copy current (status: StatusInstance) =
            let target = current.State.Units[recipient]
            let id = status.Definition.Id
            let existing = Map.tryFind id target.Statuses |> Option.defaultValue []
            let compatibleDuration = duration |> Option.forall (fun turns -> turns > 0 && status.RemainingTurns.IsSome)
            if not compatibleDuration || (not existing.IsEmpty && status.Definition.StackPolicy <> Independent) then current
            else
                match StatusApplication.restriction target status.Definition with
                | Some change -> logStatusRestriction origin recipient holder id change current
                | None ->
                    let next = current.State.NextStatusId
                    let cloned =
                        { status with
                            InstanceId = next
                            HolderId = recipient
                            RemainingTurns = duration |> Option.orElse status.RemainingTurns
                            LastGrantedOnHolderTurn = if recipient = current.Turn.ActorId then Some current.Number else None
                            Activations = Map.empty }
                    { current with State = { current.State with NextStatusId = next + 1L } }
                    |> setStatusGroup recipient id (existing @ [cloned])
                    |> emit rules origin (StatusApplied(recipient, id, cloned))
        match Map.tryFind holder execution.State.Units, Map.tryFind recipient execution.State.Units with
        | Some source, Some target when holder <> recipient && alive source && alive target ->
            source.Statuses |> StatusInstance.all
            |> Seq.filter (fun status -> status.Definition.Category = Buff)
            |> Seq.sortBy _.InstanceId
            |> Seq.fold copy execution
        | _ -> execution

    let private reduceDurations rules origin holder category turns execution =
        if turns <= 0 then execution
        else
            execution.State.Units[holder].Statuses
            |> StatusInstance.all
            |> Seq.filter (fun status -> status.Definition.Category = category && status.RemainingTurns.IsSome)
            |> Seq.toList
            |> List.fold (fun current status ->
                let id = status.Definition.Id
                let statuses = current.State.Units[holder].Statuses
                match StatusInstance.tryFind status statuses with
                | Some prior ->
                    match prior.RemainingTurns with
                    | Some remaining when remaining <= turns ->
                        current |> deleteStatus prior |> emit rules origin (StatusRemoved(holder, id, prior, Expired))
                    | Some remaining ->
                        let shortened = { prior with RemainingTurns = Some(remaining - turns) }
                        let group = statuses[id] |> List.map (fun instance ->
                            if instance.InstanceId = prior.InstanceId then shortened else instance)
                        current |> setStatusGroup holder id group |> emit rules origin (StatusDurationReduced(holder, id, prior, shortened))
                    | None -> current
                | None -> current) execution

    let private extendStatusDuration rules (origin: ActionTrace option) holder id turns execution =
        match execution.State.Units |> Map.tryFind holder |> Option.bind (fun unit -> Map.tryFind id unit.Statuses) with
        | Some instances when turns > 0 ->
            let apply current binding =
                let statuses = current.State.Units[holder].Statuses
                match StatusInstance.tryFind binding statuses with
                | Some prior ->
                    match prior.RemainingTurns with
                    | Some remaining when remaining < System.Int32.MaxValue ->
                        let duration = remaining + min turns (System.Int32.MaxValue - remaining)
                        let extended = { prior with RemainingTurns = Some duration }
                        let group =
                            statuses[id] |> List.map (fun instance ->
                                if instance.InstanceId = prior.InstanceId then extended else instance)
                        match BuffApplication.blocked current.State.Units[holder] prior.Definition.Category (Set.singleton ExtendBuffDuration) with
                        | Some change ->
                            let source = origin |> Option.map (fun trace -> trace.Action.ActorId) |> Option.defaultValue current.Turn.ActorId
                            logStatusRestriction origin holder source id (BuffApplicationBlocked change) current
                        | None ->
                            current
                            |> setStatusGroup holder id group
                            |> emit rules origin (StatusDurationExtended(holder, id, prior, extended))
                    | _ -> current
                | None -> current
            List.fold apply execution instances
        | _ -> execution

    let private setCooldown skillId turns unit =
        let cooldowns =
            if turns > 0 then Map.add skillId turns unit.Cooldowns else Map.remove skillId unit.Cooldowns

        { unit with Cooldowns = cooldowns }

    let private increaseCooldown turns skill unit =
        let remaining = Map.tryFind skill unit.Cooldowns |> Option.defaultValue 0
        setCooldown skill (remaining + min turns (System.Int32.MaxValue - remaining)) unit

    let private nextDamageId execution: DamageId =
        { TurnNumber = execution.Number; Index = execution.NextDamageOrdinal + 1L }

    let private applyDamageRequest rules (origin: ActionTrace option) sourceId execution id amount profile basis resolvedElement clipLandedHits =
        let context =
            { Id = nextDamageId execution
              SourceId = sourceId; TargetId = id; Origin = origin; Profile = profile; Basis = basis
              ResolvedElementMultiplier = resolvedElement
              Requested = amount; CurrentAmount = amount; Transfer = None }

        let publish current (resolved: DamageResolution) =
            let result = resolved.Result
            let target = result.Context.TargetId
            let latest = current.State.Units[target]
            let shields =
                resolved.Shields |> List.map (fun shield ->
                    match StatusInstance.tryFind shield.Instance latest.Statuses with
                    | Some instance -> { shield with Instance = { instance with Value = shield.Instance.Value } }
                    | None -> shield)
            let units = Map.add target (Damage.applyChanges resolved latest) current.State.Units
            let deaths =
                if result.HpBefore > 0 && result.HpAfter = 0 then result.Context :: current.PendingDeaths
                else current.PendingDeaths
            let budgetUsed =
                if resolved.BudgetSpend.IsEmpty then current.DamageBudgetUsed
                else
                    let previous = Map.tryFind target current.DamageBudgetUsed |> Option.defaultValue []
                    let spends =
                        (previous, resolved.BudgetSpend) ||> List.fold (fun used (policy, amount) ->
                            let matched, other = List.partition (fst >> (=) policy) used
                            let spent = matched |> List.tryHead |> Option.map snd |> Option.defaultValue 0
                            (policy, spent + min amount (System.Int32.MaxValue - spent)) :: other)
                    Map.add target spends current.DamageBudgetUsed
            let committed =
                { current with
                    State = { current.State with Units = units }
                    NextDamageOrdinal = result.Context.Id.Index
                    DamageBudgetUsed = budgetUsed
                    PendingDeaths = deaths }

            let damageSource =
                match result.Context.Origin, result.Context.Profile with
                | Some trace, flags when flags.IsAttackHit -> AttackDamage(trace, flags.IsCritical)
                | _, flags when flags.Kind = PeriodicDamage -> TurnDamage sourceId
                | trace, flags -> EffectDamage(trace, flags.Kind)
            let info =
                { Source = damageSource; TargetId = target; Damage = result.HpAttempted; HpLost = result.HpLost
                  ClipLandedHits = if result.Context.Transfer.IsNone then clipLandedHits else None
                  Result = result }
            let emitDamage = emitWithDamage rules origin (Some result.Context)
            let logged = emitDamage (DamageResolved result) committed
            let hit = if result.Context.Profile.IsAttackHit then emitDamage (AttackHit info) logged else logged
            let blocked = if result.Blocked > 0 then emitDamage (DamageBlocked result) hit else hit
            let shared = if result.Shared > 0 then emitDamage (DamageShared result) blocked else blocked
            let shielded =
                shields |> List.fold (fun next shield ->
                    let observed = emitDamage (ShieldAbsorbed(result.Context, shield)) next
                    if shield.Remaining = zero then
                        let exhausted = { shield.Instance with Value = zero }
                        emitDamage (StatusRemoved(target, exhausted.Definition.Id, exhausted, Depleted)) observed
                    else observed) shared
            let damaged = if result.HpAttempted > 0 then emitDamage (DamageApplied info) shielded else shielded
            let changed =
                if result.HpLost > 0 then
                    emitDamage (HpChanged { TargetId = target; Before = result.HpBefore; After = result.HpAfter; MaxHp = latest.MaxHp }) damaged
                else damaged
            if result.Context.Transfer.IsNone then emitDamage (Hit(target, result.Context.Requested, result.HpLost)) changed
            else changed

        Damage.resolve execution.DamageBudgetUsed execution.State context |> List.fold publish execution

    let private applyDamageWithBasis rules origin source execution id amount profile basis =
        applyDamageRequest rules origin source execution id amount profile basis None None

    let private applyDamage rules origin source execution id amount profile =
        applyDamageWithBasis rules origin source execution id amount profile FixedAmount

    let private applyStatusDot rules origin (status: StatusInstance) (policy: StatusDotPolicy) (factor: int) execution =
        let holder = execution.State.Units[status.HolderId]
        let stats = status.DotSnapshot |> Option.defaultWith (fun () -> dotStats execution.State holder status.SourceId policy)
        let basis =
            match policy.Basis with
            | DotValue -> status.Value.Numerator / status.Value.Denominator
            | DotRemainingTurns -> bigint (defaultArg status.RemainingTurns 0)
            | _ -> stats.Basis
        let stacks = if policy.PerStack then bigint status.Stacks else 1I
        let input =
            { StatValue = basis * stacks; AttackRate = bigint policy.Factor
              Defense = stats.Defense; PiercePowerRate = stats.Penetration; FlatPiercePower = 0I
              DamageReduction = stats.Reduction }
        let amount = QuantifiedDamage.calculateDot input * bigint factor / 1000I
        match QuantifiedDamage.toRequest amount with
        | Error error -> { execution with Failure = Some(DamageCalculationFailed(holder.Id, error)) }
        | Ok amount ->
            let profile = { DamageProfile.periodic with DotFamily = Some policy.Family }
            applyDamageWithBasis rules origin status.SourceId execution holder.Id amount profile StatFormula

    let private tickStatusDots timing rules holder execution =
        execution.State.Units[holder].Statuses
        |> StatusInstance.all
        |> Seq.toList
        |> List.fold (fun current binding ->
            let unit = current.State.Units[holder]
            match current.Failure, unit.IsDead || unit.Hp <= 0, StatusInstance.tryFind binding unit.Statuses with
            | None, false, Some status ->
                match status.Definition.PeriodicDamage with
                | Some policy when policy.Timing = timing -> applyStatusDot rules None status policy 1000 current
                | _ -> current
            | _ -> current) execution

    let private detonateDots rules origin id selector source factor consume shorten execution =
        let matches (status: StatusInstance) (policy: StatusDotPolicy) =
            let selected =
                match selector with DotStatus name -> status.Definition.Id = name | DotFamily name -> policy.Family = name
            selected && (source |> Option.forall ((=) status.SourceId))
        let shortenInstance current (status: StatusInstance) =
            let key = status.Definition.Id
            match status.RemainingTurns with
            | Some remaining when shorten >= remaining ->
                None, (current |> deleteStatus status |> emit rules origin (StatusRemoved(id, key, status, Expired)))
            | Some remaining when shorten > 0 ->
                let changed = { status with RemainingTurns = Some(remaining - shorten) }
                let group = current.State.Units[id].Statuses[key] |> List.map (fun active ->
                    if active.InstanceId = status.InstanceId then changed else active)
                Some changed,
                    (current |> setStatusGroup id key group |> emit rules origin (StatusDurationReduced(id, key, status, changed)))
            | _ -> Some status, current
        execution.State.Units[id].Statuses
        |> StatusInstance.all
        |> Seq.choose (fun status ->
            status.Definition.PeriodicDamage
            |> Option.filter (matches status)
            |> Option.map (fun policy -> status, policy))
        |> Seq.toList
        |> List.fold (fun current (binding, policy) ->
            let unit = current.State.Units[id]
            match current.Failure, StatusInstance.tryFind binding unit.Statuses with
            | None, Some status when unit.Hp > 0 && not unit.IsDead ->
                let adjusted, prepared = shortenInstance current status
                match adjusted, prepared.Failure with
                | Some active, None ->
                    let damaged = applyStatusDot rules origin active policy factor prepared
                    if consume && damaged.Failure.IsNone then
                        match StatusInstance.tryFind active damaged.State.Units[id].Statuses with
                        | Some remaining ->
                            damaged |> deleteStatus remaining
                            |> emit rules origin (StatusRemoved(id, remaining.Definition.Id, remaining, Detonated))
                        | None -> damaged
                    else damaged
                | _ -> prepared
            | _ -> current) execution

    let private applyScaledDamage rules (origin: ActionTrace option) source (execution: TurnExecution) id (plan: ScaledDamagePlan) policy =
        let damageId = nextDamageId execution
        let action = origin |> Option.map _.Id
        let request next critical (calculation: (IntegerDamageInput * int * ClipDamage) option) =
            let amount, element, landed =
                match calculation with
                | Some (baseline, _, clip) -> clip.RequestedDamage, Rational.tryCreate baseline.ElementRate 1000I, clip.LandedHits
                | None -> 0I, None, 0L
            match QuantifiedDamage.toRequest amount with
            | Error error -> { next with Failure = Some(DamageCalculationFailed(id, error)) }
            | Ok amount ->
                let traced =
                    match calculation with
                    | Some (baseline, receivedMultiplier, clip) ->
                        logEvent (DamageCalculated
                            { DamageId = damageId; SourceId = source; TargetId = id; ActionId = action
                              ReferenceInput = baseline; ReceivedAttackMultiplier = receivedMultiplier
                              FinalDamageIncrease = plan.FinalDamageIncrease; Clip = clip }) next
                    | None -> next
                let profile = { DamageProfile.attack critical with Policy = policy }
                applyDamageRequest rules origin source traced id amount profile StatFormula element (Some landed)
        match Map.tryFind id execution.State.Units with
        | Some target when alive target ->
            if Damage.isInvulnerable execution.State target then request execution false None
            else
                let bonus = Rational.multiply policy.PenetrationBonus (Rational.ofInt 1000)
                let penetration = plan.Input.PiercePowerRate + bonus.Numerator / bonus.Denominator
                let inputFor outcome factor =
                    { plan.Input with
                        PiercePowerRate = penetration; HitFactor = factor; Outcome = outcome
                        DamageRate = if outcome = CriticalHit then plan.CriticalDamageRate else plan.Input.DamageRate }
                let roll group kind chanceKind chance (current: TurnExecution) =
                    let random = current.State.Random
                    let site =
                        { Kind = $"clip/{damageId.Index}/{group}/{kind}"; SourceId = source; TargetId = Some id
                          Action = action |> Option.map (fun key -> key.TurnNumber, key.Ordinal)
                          TriggerId = None; StatusInstanceId = None }
                    BattleRandom.rollAt site (DamageFormula.clampRate chance) random
                    |> Result.map (fun (decision, updated) ->
                        let trace =
                            { SourceId = source; TargetId = Some id; ActionId = action; TriggerId = None; StatusInstanceId = None
                              DrawsBefore = random.DrawCount; DrawsAfter = updated.DrawCount
                              Outcome = ChanceDecided(chanceKind, decision) }
                        decision.Succeeded, useRandom updated [trace] current)
                let decide group current = function
                    | ResolveHitAs outcome -> Ok(outcome, current)
                    | RollHit ->
                        roll group "evade" (ClipEvadeChance(damageId, group)) plan.EvadeChance current
                        |> Result.bind (fun (evaded, next) ->
                            if evaded then Ok(MissedHit, next)
                            else
                                roll group "critical" (ClipCriticalChance(damageId, group)) plan.CriticalChance next
                                |> Result.map (fun (critical, updated) -> (if critical then CriticalHit else NormalHit), updated))
                let groups =
                    if List.isEmpty plan.Hits then [1000, 1, None] else plan.Hits
                let rec calculateGroups index previous current resolved = function
                    | [] -> Ok(List.rev resolved, current)
                    | (factor, count, choice) :: remaining ->
                        let choice = choice |> Option.orElse (previous |> Option.map ResolveHitAs)
                        decide index current (defaultArg choice plan.OpeningDecision)
                        |> Result.bind (fun (outcome, next) ->
                            let hit = inputFor outcome (bigint (factor: int)), count
                            calculateGroups (index + 1) (Some outcome) next (hit :: resolved) remaining)
                match calculateGroups 0 None execution [] groups with
                | Error error -> { execution with Failure = Some(ClipRollFailed error) }
                | Ok ((baseline, _) :: _ as hits, next) ->
                    let receivedMultiplier =
                        target.Statuses |> Map.fold (fun highest _ instances ->
                            instances |> List.fold (fun rate status -> max rate status.Definition.ReceivedAttackMultiplier) highest) 1000
                    let clip = QuantifiedDamage.calculateScaledClip plan.FinalDamageIncrease receivedMultiplier baseline hits
                    let critical = hits |> List.exists (fun (row, _) -> row.HitFactor > 0I && row.Outcome = CriticalHit)
                    request next critical (Some (baseline, receivedMultiplier, clip))
                | Ok ([], _) -> execution
        | _ -> execution

    let private changeResource maximum (before: int) (delta: int) =
        int (max 0L (min (int64 (defaultArg maximum System.Int32.MaxValue)) (int64 before + int64 delta)))

    let rec private applyWithWeakness rules (origin: ActionTrace option) skillSource execution queuedWeakness operation =
        let source = origin |> Option.map (fun trace -> trace.Action.ActorId) |> Option.defaultValue execution.Turn.ActorId
        match operation with
        | WithQueuedWeakness(adjustment, request) -> applyWithWeakness rules origin skillSource execution (adjustment :: queuedWeakness) request
        | RecordUnquantifiedHit(id, preventsCounter, preventsOtherResponses, policy) ->
            match origin, Map.tryFind id execution.State.Units with
            | Some trace, Some target when alive target ->
                let contact =
                    match policy with
                    | Some value -> PolicyAttackContact(trace, id, preventsCounter, None, value)
                    | None -> UnquantifiedAttackHit(trace, id, preventsCounter)
                observeEvent rules origin None preventsOtherResponses contact execution
            | _ -> execution
        | RecordCriticalContact(id, preventsCounter, preventsOtherResponses, criticalRate, policy) ->
            match origin, Map.tryFind id execution.State.Units with
            | Some trace, Some target when alive target ->
                let random = execution.State.Random
                let ordinal = execution.NextContactOrdinal + 1L
                let site =
                    { Kind = $"contact-critical/{ordinal}"; SourceId = source; TargetId = Some id
                      Action = Some(trace.Id.TurnNumber, trace.Id.Ordinal); TriggerId = None; StatusInstanceId = None }
                match BattleRandom.rollAt site (DamageFormula.clampRate criticalRate) random with
                | Error error -> { execution with Failure = Some(CriticalRollFailed error) }
                | Ok(decision, updated) ->
                    let roll =
                        { SourceId = source; TargetId = Some id; ActionId = Some trace.Id
                          TriggerId = None; StatusInstanceId = None
                          DrawsBefore = random.DrawCount; DrawsAfter = updated.DrawCount
                          Outcome = ChanceDecided(CriticalContactChance ordinal, decision) }
                    let contact =
                        match policy with
                        | Some value -> PolicyAttackContact(trace, id, preventsCounter, Some decision.Succeeded, value)
                        | None -> CriticalAttackContact(trace, id, preventsCounter, decision.Succeeded)
                    { execution with NextContactOrdinal = ordinal }
                    |> useRandom updated [roll]
                    |> observeEvent rules origin None preventsOtherResponses contact
            | _ -> execution
        | DeclareAttackVariant variant ->
            match origin with
            | Some trace -> emit rules origin (AttackVariantDeclared(trace, variant)) execution
            | None -> execution
        | Damage(id, amount) -> applyDamage rules origin source execution id amount DamageProfile.additional
        | Strike(id, amount, critical) -> applyDamage rules origin source execution id amount (DamageProfile.attack critical)
        | InflictDamage(id, amount, profile) -> applyDamage rules origin source execution id amount profile
        | ApplyScaledDamage(id, plan, policy) -> applyScaledDamage rules origin source execution id plan policy
        | DetonateDots(id, selector, source, factor, consume, shorten) ->
            detonateDots rules origin id selector source factor consume shorten execution
        | ApplyDotDamage(id, input) ->
            match Map.tryFind id execution.State.Units with
            | Some target when alive target ->
                match QuantifiedDamage.calculateDot input |> QuantifiedDamage.toRequest with
                | Error error -> { execution with Failure = Some(DamageCalculationFailed(id, error)) }
                | Ok amount ->
                    applyDamageWithBasis rules origin source execution id amount DamageProfile.periodic StatFormula
            | _ -> execution
        | Heal(id, amount) when amount > 0 ->
            match Map.tryFind id execution.State.Units with
            | Some unit when alive unit && unit.Hp > 0 && unit.Hp < unit.MaxHp
                             && not (SurvivalReception.healingBlocked unit) ->
                let bonus =
                    execution.State.Units
                    |> Map.fold (fun total _ source ->
                        if source.Team = unit.Team && alive source && source.Hp > 0 then
                            total + int64 source.TeamReceivedHealing
                        else total) 0L
                let received = int64 amount * (1000L + bonus) / 1000L
                let hp = unit.Hp + int (min received (int64 (unit.MaxHp - unit.Hp)))
                let change = { TargetId = id; Before = unit.Hp; After = hp; MaxHp = unit.MaxHp }
                execution
                |> updateUnit id (fun target -> { target with Hp = hp })
                |> emit rules origin (Healed change)
                |> emit rules origin (HpChanged change)
            | _ -> execution
        | Heal _ -> execution
        | SpendHp(id, amount) when amount > 0 ->
            match Map.tryFind id execution.State.Units with
            | Some unit when alive unit && unit.Hp > amount ->
                let remaining = unit.Hp - amount
                let change = { TargetId = id; Before = unit.Hp; After = remaining; MaxHp = unit.MaxHp }
                execution
                |> updateUnit id (fun target -> { target with Hp = remaining })
                |> emit rules origin (HpCostPaid change)
                |> emit rules origin (HpChanged change)
            | Some unit -> { execution with Failure = Some(InsufficientHpForCost(id, unit.Hp, amount)) }
            | None -> execution
        | SpendHp _ -> execution
        | Revive(id, hp) ->
            match Map.tryFind id execution.State.Units with
            | Some unit when unit.IsDead && hp > 0 && (unit.RevivalProhibited || SurvivalReception.blocked unit) ->
                emit rules origin (RevivalAttemptBlocked(id, origin |> Option.map _.Action)) execution
            | Some unit when not (alive unit) && hp > 0 ->
                let restored = min hp unit.MaxHp
                let revived =
                    execution
                    |> updateUnit id (fun target -> { target with Hp = restored; IsDead = false })
                    |> reconcileTeamStats
                let target = revived.State.Units[id]
                revived
                |> emit rules origin (Revived id)
                |> emit rules origin (HpChanged { TargetId = id; Before = unit.Hp; After = target.Hp; MaxHp = target.MaxHp })
            | _ -> execution
        | Defeat(id, cause) ->
            match Map.tryFind id execution.State.Units with
            | Some unit when alive unit && unit.Hp > 0 ->
                execution
                |> updateUnit id (confirmDeath false)
                |> reconcileTeamStats
                |> emit rules origin (Defeated(id, cause, origin))
                |> emit rules origin (HpChanged { TargetId = id; Before = unit.Hp; After = 0; MaxHp = unit.MaxHp })
                |> emit rules origin (Died id)
            | _ -> execution
        | ModifyActionPoints(id, delta) ->
            let unit = execution.State.Units[id]
            let before = unit.ActionPoints
            let after = changeResource unit.MaxActionPoints before delta
            if after = before then execution
            else execution |> updateUnit id (fun unit -> { unit with ActionPoints = after })
                           |> emit rules origin (ActionPointsChanged(id, before, after))
        | ReduceWeaknessGauge(id, amount) ->
            let actionId = origin |> Option.map _.Id
            let alreadyReduced =
                actionId |> Option.exists (fun key ->
                    execution.Events |> List.exists (function
                        | WeaknessGaugeChanged(target, before, after, Some action) ->
                            target = id && action = key && before > after
                        | _ -> false))
            match execution.State.Units[id] with
            | unit when amount > 0 && alive unit && unit.Hp > 0 && not alreadyReduced ->
                match unit.WeaknessGauge with
                | Some gauge when gauge.Current > 0 ->
                    let remaining = max 0 (gauge.Current - amount)
                    let entryBreak = remaining = 0 && execution.Number = 0L
                    let waiting =
                        if remaining = 0 && not entryBreak then
                            { execution with PendingBreaks = (id, origin) :: execution.PendingBreaks }
                        else execution
                    let updated =
                        waiting |> updateUnit id (fun target ->
                            { target with WeaknessGauge = Some { gauge with Current = remaining }; IsBreakActive = entryBreak })
                                  |> emit rules origin (WeaknessGaugeChanged(id, gauge.Current, remaining, actionId))
                    if entryBreak then updated |> emit rules origin (BreakEntered id) |> cancelRageOnBreak rules id
                    else updated
                | _ -> execution
            | _ -> execution
        | RecoverWeaknessGauge(id, amount) ->
            let unit = execution.State.Units[id]
            match unit.WeaknessGauge with
            | Some gauge when amount > 0 && alive unit && unit.Hp > 0 && gauge.Current > 0 && gauge.Current < gauge.Maximum ->
                let after = changeResource (Some gauge.Maximum) gauge.Current amount
                execution |> updateUnit id (fun target -> { target with WeaknessGauge = Some { gauge with Current = after } })
                          |> emit rules origin (WeaknessGaugeChanged(id, gauge.Current, after, origin |> Option.map _.Id))
            | _ -> execution
        | RestoreWeaknessGauge id ->
            let unit = execution.State.Units[id]
            match unit.WeaknessGauge with
            | Some gauge when alive unit && unit.Hp > 0 && gauge.Current < gauge.Maximum ->
                let updated =
                    { execution with PendingBreaks = List.filter (fst >> (<>) id) execution.PendingBreaks }
                              |> updateUnit id (fun target ->
                        { target with WeaknessGauge = Some { gauge with Current = gauge.Maximum }; IsBreakActive = false })
                              |> emit rules origin (WeaknessGaugeChanged(id, gauge.Current, gauge.Maximum, origin |> Option.map _.Id))
                if unit.IsBreakActive then emit rules origin (BreakRecovered id) updated else updated
            | _ -> execution
        | ModifyChainPoints(id, delta) ->
            let team = execution.State.Units[id].Team
            let before = Map.tryFind team execution.State.TeamChainPoints |> Option.defaultValue 0
            let after = changeResource (Map.tryFind team execution.State.TeamChainPointLimits) before delta
            if after = before then execution
            else
                let pools = if after = 0 then Map.remove team execution.State.TeamChainPoints
                            else Map.add team after execution.State.TeamChainPoints
                { execution with State = { execution.State with TeamChainPoints = pools } }
                |> emit rules origin (ChainPointsChanged(team, before, after))
        | ModifyGauge(id, delta) ->
            let delta =
                match Map.tryFind id execution.State.Units with
                | Some unit when Rational.compare delta zero > 0 ->
                    Rational.multiply delta (EffectiveStats.value execution.State unit GaugeGainRateStat)
                | _ -> delta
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
            let definition = (StatusInstance.legacy 0L source id statusId status).Definition
            applyStatus rules origin id source definition zero None execution
        | ApplyStatus _ -> execution
        | ApplyDefinedStatus(id, statusId, source, value) ->
            match Map.tryFind statusId execution.StatusDefinitions with
            | Some definition -> applyStatus rules origin id source definition.Policy value None execution
            | None -> { execution with Failure = Some(UnknownStatusDefinition statusId) }
        | InvertBuffInstance(holder, buff, debuff, source, value) ->
            invertBuff rules origin holder buff debuff source value execution
        | TransferBuff(holder, recipient, id) -> transferBuff rules origin holder recipient id execution
        | TransferAllBuffs(holder, recipient) -> transferAllBuffs rules origin holder recipient execution
        | TransferRandomBuffs(holder, recipient, count) ->
            origin |> Option.fold (fun current trace -> transferRandomBuffs rules trace holder recipient count current) execution
        | TransferBuffsToRandomAllies(holder, actor, count) ->
            origin |> Option.fold (fun current trace -> transferBuffsToAllies rules trace holder actor count current) execution
        | CopyBuffInstances(holder, recipient, duration) -> copyBuffs rules origin holder recipient duration execution
        | ApplyDefinedStatusFor(id, statusId, source, value, turns) ->
            match Map.tryFind statusId execution.StatusDefinitions with
            | Some definition ->
                match StatusInstance.duration definition.Policy.Duration with
                | Some _ when turns > 0 -> applyStatus rules origin id source definition.Policy value (Some turns) execution
                | _ -> { execution with Failure = Some(InvalidStatusDurationOverride statusId) }
            | None -> { execution with Failure = Some(UnknownStatusDefinition statusId) }
        | ExtendFiniteBuffs(id, turns) | ExtendFiniteDebuffs(id, turns) ->
            let category = match operation with ExtendFiniteBuffs _ -> Buff | _ -> Debuff
            execution.State.Units[id].Statuses
            |> Map.toList
            |> List.fold (fun current (statusId, instances) ->
                if instances |> List.exists (fun status -> status.Definition.Category = category && status.RemainingTurns.IsSome) then
                    extendStatusDuration rules origin id statusId turns current
                else current) execution
        | ExtendStatusDuration(id, statusId, turns) -> extendStatusDuration rules origin id statusId turns execution
        | ReduceDebuffDurations(id, turns) -> reduceDurations rules origin id Debuff turns execution
        | ReduceBuffDurations(id, turns) -> reduceDurations rules origin id Buff turns execution
        | RemoveDebuffs(id, count) | RemoveBuffs(id, count) ->
            let category = match operation with RemoveBuffs _ -> Buff | _ -> Debuff
            execution.State.Units[id].Statuses
            |> StatusInstance.all
            |> Seq.filter (fun status -> status.Definition.Category = category && status.Definition.Dispellable)
            |> Seq.sortBy _.InstanceId
            |> Seq.truncate (count |> Option.defaultValue System.Int32.MaxValue)
            |> Seq.fold (fun current status ->
                current
                |> deleteStatus status
                |> emitDispel rules origin skillSource status) execution
        | RemoveStatus(id, statusId) | ForceRemoveStatus(id, statusId) ->
            let reason = match operation with ForceRemoveStatus _ -> Forced | _ -> Dispelled
            let instances =
                Map.tryFind id execution.State.Units
                |> Option.bind (fun unit -> Map.tryFind statusId unit.Statuses)
                |> Option.defaultValue []
            instances
            |> List.filter (fun status -> reason = Forced || status.Definition.Dispellable)
            |> List.fold (fun current status ->
                let removed = deleteStatus status current
                if reason = Dispelled then emitDispel rules origin skillSource status removed
                else emit rules origin (StatusRemoved(id, statusId, status, reason)) removed) execution
        | SetCooldown(id, skill, turns) -> execution |> updateUnit id (setCooldown skill turns)
        | ReduceCooldown(id, skill, turns) when turns > 0 ->
            execution
            |> updateUnit id (fun unit ->
                let remaining = Map.tryFind skill unit.Cooldowns |> Option.defaultValue 0
                setCooldown skill (remaining - turns) unit)
        | ReduceCooldown _ -> execution
        | ReduceAllCooldowns(id, turns) when turns > 0 ->
            execution |> updateUnit id (fun unit ->
                unit.Cooldowns |> Map.fold (fun updated skill remaining -> setCooldown skill (remaining - turns) updated) unit)
        | ReduceAllCooldowns _ -> execution
        | IncreaseCooldown(id, _, turns) | IncreaseUltimateCooldown(id, turns) when turns > 0 ->
            execution
            |> updateUnit id (fun unit ->
                let skill = match operation with IncreaseCooldown(_, skill, _) -> Some skill | _ -> unit.UltimateSkill
                match skill with
                | None -> unit
                | Some skill -> increaseCooldown turns skill unit)
        | IncreaseCooldown _ | IncreaseUltimateCooldown _ -> execution
        | IncreaseAllCooldowns(id, turns, includeReady) when turns > 0 ->
            execution |> updateUnit id (fun unit ->
                let skills =
                    match execution.ActionContract with
                    | Some contract -> contract.CooldownSkills id
                    | None when not includeReady -> unit.Cooldowns |> Map.toList |> List.map fst
                    | None -> []
                skills |> List.fold (fun current skill ->
                    if includeReady || Map.containsKey skill unit.Cooldowns then increaseCooldown turns skill current
                    else current) unit)
        | IncreaseAllCooldowns _ -> execution
        | ResetCooldown(id, skill) -> execution |> updateUnit id (setCooldown skill 0)
        | ResetAllCooldowns id -> execution |> updateUnit id (fun unit -> { unit with Cooldowns = Map.empty })
        | QueueFollowUp(id, choice) ->
            let action = PendingAction.create id FollowUp choice (UseSkill FromSkillEffect)
            let pending = { Action = action; ParentAction = origin; QueuedWeakness = queuedWeakness; Trigger = None; Invocation = None }
            if sealedSkill execution.State action then execution
            else { execution with FollowUps = pending :: execution.FollowUps }
        | QueueSkill invocation ->
            let action =
                { PendingAction.create invocation.PerformerId Invoked { SkillId = invocation.SkillId; BurstLevel = 0; Targets = [] }
                    (UseSkill FromSkillEffect) with Eligibility = invocation.Eligibility }
            let pending = { Action = action; ParentAction = origin; QueuedWeakness = queuedWeakness; Trigger = None; Invocation = Some invocation }
            if sealedSkill execution.State action then execution
            else { execution with Reactions = pending :: execution.Reactions }
        | QueueAssist(actor, target, damageRate) ->
            match execution.ActionContract |> Option.bind (fun contract -> contract.AssistSkill actor |> Option.orElseWith (fun () -> contract.BasicSkill actor)) with
            | None -> execution
            | Some skill ->
                let action =
                    { PendingAction.create actor Assist { SkillId = skill; BurstLevel = 0; Targets = [target] } (UseSkill KeepCooldown) with
                        AssistDamageRate = damageRate }
                let pending = { Action = action; ParentAction = origin; QueuedWeakness = queuedWeakness; Trigger = None; Invocation = None }
                if sealedSkill execution.State action then execution
                else { execution with Reactions = pending :: execution.Reactions }
        | QueueChainMember(actor, skill, targets, targetOverride) ->
            match origin with
            | Some trace when trace.Action.Kind = Selected
                           && (Map.tryFind actor execution.State.Units |> Option.exists (fun participant -> participant.Team = execution.State.Units[source].Team))
                           && not (execution.FollowUps |> List.exists (fun pending ->
                               (pending.ParentAction |> Option.exists (fun parent -> parent.Id = trace.Id)) && pending.Action.Kind = ChainMember && pending.Action.ActorId = actor)) ->
                let action = PendingAction.create actor ChainMember { SkillId = skill; BurstLevel = 0; Targets = targets } (UseSkill KeepCooldown)
                let invocation =
                    targetOverride |> Option.map (fun resolve ->
                        { PerformerId = actor; SkillId = skill; Eligibility = action.Eligibility
                          TargetOverride = Some resolve; TargetContract = PreserveInputContract })
                let pending = { Action = action; ParentAction = Some trace; QueuedWeakness = []; Trigger = None; Invocation = invocation }
                { execution with ChainOpener = Some trace; FollowUps = pending :: execution.FollowUps }
            | _ -> execution
        | RunEffectProgram _ -> invalidOp "Effect programs are executed at the action boundary."

    let private executeAction (rules: BattleRules) execution action (parent: ActionTrace option) queuedWeakness chain (trigger: (TriggerPlan * TriggerEvent) option) (area, classification, policy) =
        let ordinal = execution.NextActionOrdinal + 1
        let trace: ActionTrace =
            { Id = { TurnNumber = execution.Number; Ordinal = ordinal }; Action = action; ParentAction = parent |> Option.map _.Id; Chain = chain
              IsChainOpener = action.Kind = Selected && (execution.ActionContract |> Option.exists (fun c -> c.IsChainOpener action.ActorId action.Choice))
              IsBasicSkill =
                execution.ActionContract |> Option.exists (fun contract ->
                    contract.BasicSkill action.ActorId |> Option.exists (fun skill -> PendingAction.usesSkillId skill action))
              TriggerId = trigger |> Option.map (fst >> _.Id)
              IsArea = area; DamagePolicy = policy; SkillClassification = classification
              PreventsEnemyResponses =
                PendingAction.usesSkill action &&
                (execution.ActionContract |> Option.exists (fun contract -> contract.PreventsEnemyResponses action.ActorId action.Choice)) }
        let origin = Some trace
        let roles =
            match trigger with
            | Some(plan, signal) ->
                let owner = if PendingAction.usesSkill action then action.ActorId else plan.OwnerId
                { effectRoles execution owner (Some signal) plan.Status with
                    ActionId = Some trace.Id; TriggerId = Some plan.Id; ActionDamagePolicy = policy
                    ParentAction = parent; QueuedWeakness = queuedWeakness }
            | None ->
                { effectRoles execution action.ActorId None None with
                    ActionId = Some trace.Id; Chain = chain; ActionDamagePolicy = policy
                    ParentAction = parent; QueuedWeakness = queuedWeakness }
        let skillTargets =
            execution.ActionContract
            |> Option.filter (fun _ -> PendingAction.usesSkill action)
            |> Option.map (fun contract ->
                let targets = contract.SkillTargets execution.State action roles
                { targets with IsArea = area || targets.IsArea })
        let started =
            observeWithTargets rules origin None false skillTargets (ActionStarted action)
                { execution with NextActionOrdinal = ordinal; ActionDispels = []
                                 ChainOpener = if trace.IsChainOpener then origin else execution.ChainOpener }
        let activation = if PendingAction.usesSkill action then SkillUsed trace else EffectActivated trace
        let effects =
            match trigger |> Option.bind (fun (plan, _) -> plan.Effects) with
            | Some independent -> independent
            | None ->
                execution.ActionContract |> Option.bind _.SkillEffects
                |> Option.map (fun resolve -> resolve execution.State)
                |> Option.defaultValue rules.Effects

        let managesCooldown =
            match action.Payload with
            | UseSkill(KeepCooldown | SetCooldownOnUse _) -> true
            | _ -> false

        let newEvents events (after: TurnExecution) =
            let rec collect remaining accumulated =
                if LanguagePrimitives.PhysicalEquality remaining events then accumulated
                else collect (List.tail remaining) (List.head remaining :: accumulated)
            collect after.Events []

        let countProgram (current: TurnExecution) =
#if C05
            BattleRandom.c05Cursor current.State.Random |> Option.iter (fun (_, counter) ->
                counter.ProgramEvaluations <- counter.ProgramEvaluations + 1L)
#else
            ()
#endif

        let primitive (effectAction: PendingAction) (current: TurnExecution) operation =
#if C05
            BattleRandom.c05Cursor current.State.Random |> Option.iter (fun (_, counter) ->
                counter.Operations <- counter.Operations + 1L)
#endif
            match operation with
            | SetCooldown(actor, skill, _) when managesCooldown && actor = action.ActorId && skill = action.Choice.SkillId -> current
            | _ ->
                // Inline before-skill triggers share the trace, but have their own effect action.
                let skillSource =
                    if PendingAction.usesSkill effectAction then Some effectAction.ActorId else None
                applyWithWeakness rules origin skillSource current [] operation

        let runtime roles current =
            { Roles = roles
              IsBasicSkill = trace.IsBasicSkill
              StatusPolicyOf = fun id -> Map.tryFind id current.StatusDefinitions |> Option.map _.Policy
              ResolveSkillSlot = fun unit slot ->
                  current.ActionContract |> Option.bind (fun contract ->
                      let candidate =
                          match slot with
                          | UltimateSlot -> unit.UltimateSkill
                          | NumberedSlot number -> contract.SkillInSlot unit.Id number
                      candidate |> Option.filter (contract.HasSkill FollowUp unit.Id))
              DamageRatesFor = fun actor ->
                  let fromStatuses =
                      actor.Statuses |> Map.toList |> List.choose (fun (id, instances) ->
                          if List.isEmpty instances then None
                          else Map.tryFind id current.StatusDefinitions |> Option.bind _.DamageRates)
                  fromStatuses @ (current.ActionContract |> Option.map _.EquipmentDamageRates |> Option.defaultValue [])
              NextApplicationOrdinal = current.NextApplicationOrdinal }
        let evaluateProgram effectAction roles current (EffectProgram evaluate) =
            countProgram current
            evaluate (runtime roles current) current.State |> Result.mapError (fun error -> EffectFailed(effectAction, error))

        let observeBatch current batch =
            let randomized = useRandom batch.Random batch.Traces current
            match batch.ApplicationCheck with
            | None -> randomized
            | Some check ->
                let applicationChecked =
                    logEvent (EffectApplicationChecked check)
                        { randomized with NextApplicationOrdinal = randomized.NextApplicationOrdinal + 1L }
                if check.Result = ResistedApplication then emit rules origin (EffectResisted check) applicationChecked
                else applicationChecked

        let finish current =
            let settled =
                match action.Payload, current.Failure with
                | UseSkill(SetCooldownOnUse turns), None ->
                    updateUnit action.ActorId (setCooldown action.Choice.SkillId turns) current
                | _ -> current
            let isSkill = PendingAction.usesSkill action
            let contactRows =
                if not isSkill then []
                else
                    let team = settled.State.Units[action.ActorId].Team
                    newEvents execution.Events settled
                    |> List.choose (function
                        | UnquantifiedAttackHit(contact, id, _) | CriticalAttackContact(contact, id, _, _)
                            when contact.Id = trace.Id -> Some(id, contact.IsArea)
                        | PolicyAttackContact(contact, id, _, _, policy) when contact.Id = trace.Id -> Some(id, policy.IsArea)
                        | AttackHit info when info.Result.Context.Profile.Kind = AttackDamageKind
                                              && info.Result.Context.Transfer.IsNone
                                              && (info.Result.Context.Origin |> Option.exists (fun contact -> contact.Id = trace.Id)) ->
                            Some(info.TargetId, info.Result.Context.Profile.Policy.IsArea)
                        | _ -> None)
                    |> List.filter (fun (id, _) -> settled.State.Units[id].Team <> team)
            let contacts = contactRows |> List.map fst |> List.distinct
            let afterCharges =
                contacts
                |> List.fold (fun current id ->
                            let target = current.State.Units[id]
                            StatusInstance.all target.Statuses
                            |> Seq.filter (fun status -> status.Definition.UsesAttackContactCharges
                                                         && status.InstanceId < execution.State.NextStatusId)
                            |> Seq.fold (fun latest status ->
                                let key = status.Definition.Id
                                if status.Stacks = 1 then
                                    deleteStatus status latest |> emit rules origin (StatusRemoved(id, key, status, Depleted))
                                else
                                    let remaining = { status with Stacks = status.Stacks - 1 }
                                    let group = latest.State.Units[id].Statuses[key]
                                    let updated = group |> List.map (fun instance ->
                                        if instance.InstanceId = status.InstanceId then remaining else instance)
                                    setStatusGroup id key updated latest
                                    |> emit rules origin (StatusStacksChanged(id, key, status, remaining))) current) settled
            let finishedTargets =
                if not isSkill then None
                elif not contacts.IsEmpty || (skillTargets |> Option.exists _.IsAttack) then
                    Some { ResolvedIds = contacts; IsAttack = true
                           IsArea = List.exists snd contactRows || area || (skillTargets |> Option.exists _.IsArea) }
                else skillTargets
            let finished = observeWithTargets rules origin None false finishedTargets (ActionFinished action) afterCharges
            { finished with ActionDispels = [] }

        let rec runOperations effectAction roles current operations =
            operations
            |> List.fold (fun result operation ->
                result |> Result.bind (fun execution ->
                    match execution.Failure, operation with
                    | Some error, _ -> Error error
                    | None, RunEffectProgram program -> runProgram effectAction roles execution program
                    | None, operation -> Ok(primitive effectAction execution operation))) (Ok current)

        and runProgram effectAction roles current program =
            evaluateProgram effectAction roles current program
            |> Result.bind (fun batch ->
                runOperations effectAction roles (observeBatch current batch) batch.Operations
                |> Result.bind (fun next ->
                    match batch.Continue (newEvents current.Events next) with
                    | Some continuation -> runProgram effectAction roles next continuation
                    | None -> Ok next))

        let runSteps effectAction roles baseline steps initial =
            steps
            |> List.fold (fun result effect ->
                result |> Result.bind (fun current ->
                    runOperations effectAction roles current (effect current.State (newEvents baseline current)))) initial

        let preEffects, reactions =
            started.Reactions |> List.partition (fun pending ->
                pending.Trigger |> Option.exists (fun (plan, _) -> plan.BeforeSkillEffects))
        let beforeBody =
            preEffects |> List.rev |> List.fold (fun result pending ->
                result |> Result.bind (fun current ->
                    let plan, signal = pending.Trigger.Value
                    let effectRoles =
                        { roles with OwnerId = plan.OwnerId; TriggerEvent = Some signal
                                     ActionDamagePolicy = None; Status = plan.Status; TriggerId = Some plan.Id }
                    let steps = plan.Effects.Value pending.Action
                    runSteps pending.Action effectRoles current.Events steps (Ok current)))
                (Ok { started with Reactions = reactions })
        let effectSteps = effects action
        let runProduct baseline initial =
            runSteps action roles baseline.Events effectSteps (Ok initial) |> Result.map finish
        beforeBody |> Result.bind (fun baseline ->
            let initial = emit rules origin activation baseline

#if C05
            match BattleRandom.c05Cursor execution.State.Random with
            | Some(_, counter) when counter.Mode <> Replay && action.Kind = Selected ->
                let transition current work pending =
                    let next current work = Ok(current, work)
                    match work with
                    | EffectSteps [] | Operations [] -> next current pending
                    | EffectSteps(effect :: rest) ->
                        let operations = effect current.State (newEvents baseline.Events current)
                        next current (Operations operations :: EffectSteps rest :: pending)
                    | Operations(operation :: rest) ->
                        match current.Failure, operation with
                        | Some error, _ -> Error error
                        | None, RunEffectProgram program -> next current (Program program :: Operations rest :: pending)
                        | None, primitiveOperation -> next (primitive action current primitiveOperation) (Operations rest :: pending)
                    | Program program ->
                        evaluateProgram action roles current program
                        |> Result.map (fun batch ->
                            observeBatch current batch,
                            Operations batch.Operations :: AfterBatch(current.Events, batch.Continue) :: pending)
                    | AfterBatch(events, proceed) ->
                        match proceed (newEvents events current) with
                        | Some program -> next current (Program program :: pending)
                        | None -> next current pending

                let rec drive current work =
                    match work with
                    | [] -> Ok(finish current)
                    | head :: tail ->
                        let cursor, _ = (BattleRandom.c05Cursor current.State.Random).Value
                        let available = cursor.Remaining
                        let result =
                            try transition current head tail
                            with ProbabilityRequired point ->
                                counter.Captures <- counter.Captures + 1L
                                counter.MaximumPending <- max counter.MaximumPending work.Length
                                // A partially executed primitive or batch is retried from its entry.
                                // Only its already consumed answers are prepended to the new answer.
                                let attach cursor execution =
                                    { execution with State = { execution.State with Random = BattleRandom.attach cursor execution.State.Random } }
                                let resume =
                                    match counter.Mode with
                                    | Frame ->
                                        let frame = { Execution = current; Work = work }
                                        fun cursor -> drive (attach cursor frame.Execution) frame.Work
                                    | Continuation ->
                                        let continuation cursor = drive (attach cursor current) work
                                        continuation
                                    | Replay -> invalidOp "Unexpected research mode."
                                raise (C05ActionPaused(point, available, resume >> box))
                        match result with
                        | Ok(next, rest) -> drive next rest
                        | Error error -> Error error
                drive initial [EffectSteps effectSteps]
            | _ -> runProduct baseline initial
#else
            runProduct baseline initial
#endif
        )

    let private runAction rules execution action parent queuedWeakness chain trigger =
        let metadata =
            match execution.ActionContract with
            | Some contract when PendingAction.usesSkill action -> contract.SkillMetadata execution.State action
            | _ -> Ok(false, None, None)
        metadata |> Result.mapError (fun error -> EffectFailed(action, error))
        |> Result.bind (executeAction rules execution action parent queuedWeakness chain trigger)

    let private pendingForm (unit: BattleUnit) =
        if unit.Form.IsNone && unit.Hp = 0 && not unit.IsDead then unit.LethalForm else None

    let private settleDamage rules execution =
        let deaths = List.rev execution.PendingDeaths
        // Commit every life outcome before publishing settlement events for the batch.
        let outcomes, settled =
            deaths
            |> List.mapFold (fun current (context: DamageContext) ->
                let target = current.State.Units[context.TargetId]
                let prohibited = context.Profile.Policy.PreventsRevival
                let recovery =
                    if prohibited || SurvivalReception.blocked target then None
                    else
                        target.Statuses
                        |> StatusInstance.all
                        |> Seq.choose (fun status ->
                            status.Definition.LethalRecovery
                            |> Option.filter (fun fraction -> fraction.Numerator > 0I)
                            |> Option.map (fun fraction -> status, fraction))
                        |> Seq.sortBy (fun (status, _) -> status.InstanceId)
                        |> Seq.tryHead
                match pendingForm target, recovery with
                | Some form, _ ->
                    let removed =
                        target.Statuses |> StatusInstance.all
                        |> Seq.filter (fun status ->
                            status.Definition.Category <> Unique || Set.contains status.Definition.Id form.RemovedStatuses)
                        |> Seq.sortBy _.InstanceId |> Seq.toList
                    let entry =
                        PendingAction.create target.Id FollowUp
                            { SkillId = form.EntrySkill; Targets = []; BurstLevel = 0 } (UseSkill KeepCooldown)
                    let updated =
                        (current, removed) ||> List.fold (fun state status -> deleteStatus status state)
                        |> updateUnit target.Id (fun unit ->
                            { unit with Form = Some form.Id; Hp = unit.MaxHp; ActionPoints = unit.EntryActionPoints })
                    (context, ChangedForm(form, removed, target.ActionPoints)),
                        { updated with FormEntries = (entry, context.Origin) :: updated.FormEntries }
                | None, Some(status, fraction) ->
                    let hp = bigint target.MaxHp * fraction.Numerator / fraction.Denominator
                    let restored = int (max 1I (min (bigint target.MaxHp) hp))
                    let change = { TargetId = target.Id; Before = 0; After = restored; MaxHp = target.MaxHp }
                    let updated = current |> deleteStatus status |> updateUnit target.Id (fun unit -> { unit with Hp = restored })
                    (context, RecoveredHp(status, change)), updated
                | None, None ->
                    (context, ConfirmedDeath), updateUnit target.Id (confirmDeath prohibited) current)
                { execution with PendingDeaths = [] }

        let settled = reconcileTeamStats settled
        outcomes |> List.fold (fun current (context, recovery) ->
            let emitSettlement = emitWithDamage rules context.Origin (Some context)
            match recovery with
            | RecoveredHp(status, change) ->
                current
                |> emitSettlement (StatusRemoved(status.HolderId, status.Definition.Id, status, Depleted))
                |> emitSettlement (HpChanged change)
            | ChangedForm(form, removed, beforeAp) ->
                let unit = current.State.Units[context.TargetId]
                let changed = current |> emit rules (context.Origin) (FormChanged(unit.Id, form.Id))
                let restored = changed |> emit rules context.Origin (HpChanged { TargetId = unit.Id; Before = 0; After = unit.Hp; MaxHp = unit.MaxHp })
                let refreshed =
                    if beforeAp = unit.ActionPoints then restored
                    else restored |> emit rules context.Origin (ActionPointsChanged(unit.Id, beforeAp, unit.ActionPoints))
                removed |> List.fold (fun result status ->
                    emit rules context.Origin (StatusRemoved(unit.Id, status.Definition.Id, status, Forced)) result) refreshed
            | ConfirmedDeath ->
                let withPolicy =
                    if context.Profile.Policy.PreventsRevival then emitSettlement (RevivalProhibited context) current
                    else current
                let died = emitSettlement (Died context.TargetId) withPolicy
                match died.State.Units[context.TargetId].Rage with
                | Some rage when rage.ExpiresAtOwnTurn.IsSome -> endRage rules context.TargetId RageDied rage died
                | _ -> died) settled

    let private targetsMatch (count, candidates) ids =
        List.distinct ids = ids
        && Option.forall ((=) (List.length ids)) count
        && List.forall (fun id -> List.contains id candidates) ids

    let private affordableBurst contract state (actor: BattleUnit) (choice: ActionChoice) =
        contract.BurstCost state actor.Id choice.SkillId choice.BurstLevel
        |> Option.filter (fun cost -> cost >= 0 && cost <= actor.ActionPoints)

    let private inputTargets contract state actor (choice: ActionChoice) =
        contract.InputTargets state actor choice
        |> Result.mapError (fun error -> InputTargetEvaluationFailed(actor, choice.SkillId, error))

    let private preparePending rules execution (pending: PendingReaction) =
        let state = execution.State
        let action = pending.Action
        let ownerEligible =
            match pending.Trigger with
            | Some(plan, _) ->
                let active = not plan.RequiresStatus || Option.forall (findStatus state >> Option.isSome) plan.Status
                active && plan.OwnerEligible state.Units[plan.OwnerId]
            | None -> true

        let canExecute unit =
            let eligibility = action.Eligibility
            LifeFilter.matches eligibility.Life unit
            && (not eligibility.RequiresAction || not (isActionBlocked unit))
            && not (sealedSkill state action)
            && (not (PendingAction.usesSkill action && eligibility.RequiresCooldown) || readySkill action.Choice.SkillId unit)

        match Map.tryFind action.ActorId state.Units with
        | Some unit when ownerEligible && canExecute unit && action.Eligibility.RequiresRevivalAllowed &&
                         (unit.RevivalProhibited || SurvivalReception.blocked unit) ->
            let cause = pending.Trigger |> Option.bind (fun (_, signal) -> signal.Origin)
            Ok(None, emit rules cause (RevivalAttemptBlocked(unit.Id, Some action)) execution)
        | Some unit when action.Choice.BurstLevel = 0 && ownerEligible && canExecute unit ->
            let skill = PendingAction.usesSkill action
            let contract = execution.ActionContract
            let exists = contract |> Option.forall (fun c -> c.HasSkill action.Kind action.ActorId action.Choice.SkillId)
            let mode =
                match pending.Trigger, pending.Invocation with
                | Some(plan,_), _ when plan.Targets.IsSome -> plan.TargetContract
                | _, Some invocation when invocation.TargetOverride.IsSome -> invocation.TargetContract
                | _ -> PreserveInputContract
            let inheritsChainTargets = action.Kind = ChainMember && pending.Invocation.IsNone
            let liveChainTargets ids =
                not inheritsChainTargets || List.forall (fun id -> Map.tryFind id state.Units |> Option.exists alive) ids
            let validateTargets ids =
                let basic = List.distinct ids = ids && List.forall (fun id -> Map.containsKey id state.Units) ids
                match contract with
                | None -> Ok(if liveChainTargets ids then Some ids else None)
                | Some c when basic && skill && mode = PreserveInputContract ->
                    inputTargets c state action.ActorId action.Choice |> Result.map (fun ((count, _) as policy) ->
                        let targets =
                            if inheritsChainTargets && count = Some 0 then []
                            else ids
                        if liveChainTargets targets && targetsMatch policy targets then Some targets else None)
                | Some _ -> Ok(if basic then Some ids else None)
            if skill && not exists then
                if action.Kind = ChainMember then Ok(None, execution)
                else Error(UnknownSkill(action.ActorId, action.Choice.SkillId))
            else
                let applySelection result =
                    result |> Result.map (fun (selection: TargetResolution) ->
                        let ids = if List.isEmpty selection.TargetIds then None else Some selection.TargetIds
                        ids, useRandom selection.Random selection.Traces execution)
                let defaultTargets () = Ok(rules.ResolveTargets state action, execution)
                let resolved =
                    match pending.Trigger with
                    | Some(plan, _) when plan.UsesBasicCounter ->
                        let targets =
                            action.Choice.Targets |> List.filter (fun id -> Map.tryFind id state.Units |> Option.exists alive)
                        Ok((if List.isEmpty targets then None else Some targets), execution)
                    | Some(plan, signal) ->
                        match plan.Targets with
                        | Some select ->
                            let roles =
                                { effectRoles execution plan.OwnerId (Some signal) plan.Status with TriggerId = Some plan.Id }
                            applySelection (select state action roles)
                        | None when PendingAction.usesSkill action -> defaultTargets ()
                        | None -> Ok(Some [], execution)
                    | None ->
                        match pending.Invocation |> Option.bind _.TargetOverride with
                        | Some select -> applySelection (select state)
                        | None -> defaultTargets ()
                resolved
                |> Result.mapError (fun error -> EffectFailed(action, error))
                |> Result.bind (fun (targets, updated) ->
                    match targets with
                    | None -> Ok(None, updated)
                    | Some ids ->
                        validateTargets ids |> Result.map (fun accepted ->
                            let prepared = accepted |> Option.map (fun targets -> { action with Choice = { action.Choice with Targets = targets } })
                            prepared, updated))
        | _ -> Ok(None, execution)

    let private isEquipmentCounter (reaction: PendingReaction) =
        reaction.Trigger |> Option.exists (fun (plan, _) -> plan.IsEquipmentCounter)

    let private competesWithEquipmentCounter (counter: PendingReaction) (equipment: PendingReaction) =
        counter.Action.Kind = Counter
        && counter.Action.ActorId = equipment.Action.ActorId
        && (counter.ParentAction |> Option.exists (fun origin ->
            equipment.ParentAction |> Option.exists (fun source -> source.Id = origin.Id)))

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
            let waitsForCounter =
                isEquipmentCounter candidate &&
                List.exists (fun other -> not (isEquipmentCounter other) && competesWithEquipmentCounter other candidate) execution.Reactions
            if not ready || waitsForCounter then selected
            else
                match selected with
                | Some(_, current) when Rational.compare (speed current) (speed candidate) > 0 -> selected
                | _ -> Some(index, candidate)) None

    let private finishChain rules (opener: ActionTrace) participants execution =
        let settled = settleDamage rules execution
        let expired =
            settled.State.Order
            |> List.collect (fun id ->
                settled.State.Units[id].Statuses |> StatusInstance.all
                |> Seq.filter (fun status -> status.Definition.Duration = UntilEvent ChainEnded)
                |> Seq.toList)
        let cleared = List.fold (fun current status -> deleteStatus status current) { settled with ChainOpener = None } expired
        let observed =
            expired |> List.fold (fun current status ->
                emit rules (Some opener) (StatusRemoved(status.HolderId, status.Definition.Id, status, EndCondition)) current) cleared
        emit rules (Some opener) (ChainFinished { Opener = opener; Participants = List.rev participants }) observed

    let private settleRage rules execution =
        let checkTurn = execution.IsSettled && not execution.RageTurnChecked
        let settle current id =
            let unit = current.State.Units[id]
            match unit.Rage with
            | None -> current, false
            | Some rage ->
                let ownEnd = checkTurn && id = current.Turn.ActorId
                let broken = rage.Rule.CancelOnBreak && unit.IsBreakActive
                let pendingBreak = rage.Rule.CancelOnBreak && List.exists (fst >> (=) id) current.PendingBreaks
                let below, triggered =
                    match rage.Rule.Trigger with
                    | HpThreshold threshold ->
                        let below = int64 unit.Hp * 1000L <= int64 unit.MaxHp * int64 threshold
                        below, below && not rage.WasBelowThreshold
                    | OwnTurns count -> false, ownEnd && unit.TurnsConsumed % int64 count = 0L
                let rage = { rage with WasBelowThreshold = below }
                let current =
                    if unit.Rage = Some rage then current
                    else updateUnit id (fun unit -> { unit with Rage = Some rage }) current
                let living = alive unit && unit.Hp > 0
                match rage.ExpiresAtOwnTurn with
                | Some _ when not living -> endRage rules id RageDied rage current, true
                | Some _ when broken -> endRage rules id RageBroken rage current, true
                | Some deadline when ownEnd && rage.Rule.Expiry = AfterOwnTurn && unit.TurnsConsumed >= deadline ->
                    endRage rules id RageExpired rage current, true
                | None when living && triggered && not broken && not pendingBreak && (not rage.HasEntered || rage.Rule.Repeat) ->
                    let currentTurn = id = current.Turn.ActorId && current.Number > current.State.TurnsConsumed
                    let deadline = unit.TurnsConsumed + int64 rage.Rule.OwnTurnDuration + (if currentTurn then 1L else 0L)
                    let entered = { rage with ExpiresAtOwnTurn = Some deadline; HasEntered = true }
                    let updated =
                        current |> updateUnit id (fun unit -> { unit with Rage = Some entered })
                                |> emit rules None (RageEntered id)
                                |> queueRageSkill id rage.Rule.EntrySkill
                    updated, true
                | _ -> current, false
        let initial = { execution with RageTurnChecked = execution.RageTurnChecked || checkTurn }
        ((initial, false), execution.State.Order)
        ||> List.fold (fun (current, changed) id ->
            let next, transition = settle current id
            next, changed || transition)

    let private expireRageBeforeTurn rules id execution =
        let unit = execution.State.Units[id]
        match unit.Rage with
        | Some rage when rage.Rule.Expiry = BeforeOwnTurn &&
                         (rage.ExpiresAtOwnTurn |> Option.exists (fun deadline -> unit.TurnsConsumed + 1L >= deadline)) ->
            endRage rules id RageExpired rage execution
        | _ -> execution

    let private drain rules execution =
        let planFollowUps pending =
            let members =
                pending |> List.choose (fun item ->
                    if item.Action.Kind = ChainMember then Some item.Action.ActorId else None)
            let order = List.toArray members

            // Freeze the plan before executing any follow-up.
            pending |> List.mapFold (fun index item ->
                match item.Action.Kind, item.ParentAction with
                | ChainMember, Some parent ->
                    let chain =
                        { ChainId = parent.Id; Position = index + 1; Count = order.Length
                          PreviousActorId = Array.tryItem (index - 1) order; NextActorId = Array.tryItem (index + 1) order
                          ReservedActorIds = members; ExecutedCount = 0; PreviousExecutedActorId = None }
                    (item, Some chain), index + 1
                | _ -> (item, None), index) 0
            |> fst

        let execute current pending chain =
            if current.PendingActionsProcessed >= pendingActionLimit then
                Error(PendingActionLimitExceeded(current.Turn, pendingActionLimit))
            else
                let counted = { current with PendingActionsProcessed = current.PendingActionsProcessed + 1 }
                match preparePending rules counted pending with
                | Error error -> Error error
                | Ok(Some prepared, updated) ->
                    runAction rules updated prepared pending.ParentAction pending.QueuedWeakness chain pending.Trigger
                    |> Result.map (fun next -> next, true)
                | Ok(None, updated) ->
                    let cancelled =
                        if Option.isSome chain then { updated with NextActionOrdinal = updated.NextActionOrdinal + 1 }
                        else updated
                    Ok(emit rules None (ActionCancelled pending.Action) cancelled, false)

        let rec run (followUps: (PendingReaction * ChainParticipation option) list) participants current =
            let current =
                // Commit life outcomes between form-entry attacks. A previous
                // entry can kill a second, already transformed queued actor.
                if (not current.FormEntries.IsEmpty && not current.PendingDeaths.IsEmpty)
                   || (current.PendingDeaths |> List.exists (fun context -> pendingForm current.State.Units[context.TargetId] |> Option.isSome)) then
                    settleDamage rules current
                else current
            match current.Failure, current.FormEntries, followUps, current.FollowUps with
            | Some error, _, _, _ -> Error error
            | None, _ :: _, _, _ when current.PendingActionsProcessed >= pendingActionLimit ->
                Error(PendingActionLimitExceeded(current.Turn, pendingActionLimit))
            | None, entries, _, _ when not entries.IsEmpty ->
                let action, parent = List.last entries
                let ready = { current with FormEntries = List.take (entries.Length - 1) entries
                                           PendingActionsProcessed = current.PendingActionsProcessed + 1 }
                let unit = ready.State.Units[action.ActorId]
                if alive unit && unit.Hp > 0 then
                    runAction rules ready action parent [] None None |> Result.bind (run followUps participants)
                else
                    // An entry is a special transition action, not a normal skill
                    // reservation, but it still cannot be executed by a dead actor.
                    run followUps participants (emit rules parent (ActionCancelled action) ready)
            | None, _, (pending, planned) :: rest, _ ->
                let current = if planned.IsSome then settleDamage rules current else current
                let chain = planned |> Option.map (fun plan ->
                    let executed = participants |> List.filter _.Executed
                    { plan with ExecutedCount = executed.Length
                                PreviousExecutedActorId = executed |> List.tryHead |> Option.map (fun memberResult -> memberResult.ReservedAction.ActorId) })
                match current.Failure with
                | Some error -> Error error
                | None ->
                    match execute current pending chain with
                    | Error error -> Error error
                    | Ok(next, executed) ->
                        match chain with
                        | None -> run rest participants next
                        | Some participation ->
                            let result =
                                { ReservedAction = pending.Action; Executed = executed
                                  ActionId = { TurnNumber = current.Number; Ordinal = next.NextActionOrdinal } }
                            let results = result :: participants
                            match next.ChainOpener with
                            | Some opener when participation.Position = participation.Count && next.Failure.IsNone ->
                                run rest [] (finishChain rules opener results next)
                            | _ -> run rest results next
            | None, _, [], _ ->
                let plan = List.rev current.FollowUps |> planFollowUps
                let available = { current with FollowUps = [] }
                match plan, current.ChainOpener with
                | _, Some opener when plan |> List.forall (snd >> Option.isNone) ->
                    run plan [] (finishChain rules opener [] available)
                | _ :: _, _ -> run plan [] available
                | [], _ ->
                    let settled = settleDamage rules available
                    match settled.Failure, nextReaction settled with
                    | Some error, _ -> Error error
                    | None, Some(index, pending) ->
                        let ready = { settled with Reactions = List.removeAt index settled.Reactions }
                        match execute ready pending None with
                        | Ok(next, true) when pending.Action.Kind = Counter ->
                            let reactions =
                                next.Reactions |> List.filter (fun candidate ->
                                    not (isEquipmentCounter candidate && competesWithEquipmentCounter pending candidate))
                            run [] [] { next with Reactions = reactions }
                        | Ok(next, _) -> run [] [] next
                        | Error error -> Error error
                    | None, None when settled.IsSettled && not settled.PendingBreaks.IsEmpty ->
                        let entered =
                            ( { settled with PendingBreaks = [] }, List.rev settled.PendingBreaks )
                            ||> List.fold (fun current (id, origin) ->
                                let unit = current.State.Units[id]
                                if alive unit && unit.Hp > 0 && not unit.IsBreakActive
                                   && (unit.WeaknessGauge |> Option.exists (fun gauge -> gauge.Current = 0)) then
                                    current |> updateUnit id (fun target -> { target with IsBreakActive = true })
                                            |> emit rules origin (BreakEntered id)
                                            |> cancelRageOnBreak rules id
                                else current)
                        run [] [] entered
                    | None, None ->
                        let next, transitioned = settleRage rules settled
                        if transitioned then run [] [] next else Ok next

        run [] [] execution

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
                | _ when status.Definition.DurationTick = SkipHolderGrantTurn
                         && status.LastGrantedOnHolderTurn = Some execution.Number -> status :: kept, expired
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
        |> Result.bind (fun ending -> ending |> tickStatusDots DotTurnEnd rules execution.Turn.ActorId |> drain rules)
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

    let private executionFor observe contract triggers statusDefinitions number turn state =
        { State = state
          Turn = turn
          Events = []
          Observe = observe
          GaugeChanges = Map.empty
          DamageBudgetUsed = Map.empty
          Number = number
          NextActionOrdinal = 0
          ActionDispels = []
          NextDamageOrdinal = 0L
          NextContactOrdinal = 0L
          NextApplicationOrdinal = 1L
          Triggers = triggers
          StatusDefinitions = statusDefinitions
          ActionContract = contract
          ActionActivations = Map.empty
          Failure = None
          IsSettled = false
          PendingBreaks = []
          PendingDeaths = []
          RageTurnChecked = false
          FormEntries = []
          ChainOpener = None
          FollowUps = []
          Reactions = []
          PendingActionsProcessed = 0 }

    let private advanceCore observe acceptTime contract rules triggers statusDefinitions state =
        match outcome state with
        | Ongoing ->
            acquire state
            |> Result.bind (fun (turn, acquired) ->
                if not (acceptTime acquired.Time) then Ok None
                else
                    let execute () =
                        let execution =
                            executionFor observe contract triggers statusDefinitions (acquired.TurnsConsumed + 1L) turn acquired

                        execution
                        |> expireRageBeforeTurn rules turn.ActorId
                        |> emit rules None (TurnAcquired turn)
                        |> drain rules
                        |> Result.bind (fun acquired -> acquired |> tickDuration true rules turn.ActorId |> drain rules)
                        |> Result.bind (fun expired ->
                            let started = emit rules None (TurnStarted turn) expired
                            expired.State.Units[turn.ActorId].Statuses
                            |> StatusInstance.all
                            |> Seq.fold (fun current status ->
                                if status.Definition.TurnStartDamage > 0 then
                                    applyDamage rules None status.SourceId current turn.ActorId status.Definition.TurnStartDamage DamageProfile.periodic
                                else current) started
                            |> tickStatusDots DotTurnStart rules turn.ActorId
                            |> drain rules)
                        |> Result.bind (fun started ->
                            let actor = started.State.Units[turn.ActorId]

                            let choices =
                                if canAct actor then
                                    rules.Choices started.State actor.Id
                                    |> List.filter (fun choice -> readySkill choice.SkillId actor)
                                else []

                            let evaluated =
                                match contract with
                                | None -> Ok(choices |> List.filter (fun choice -> choice.BurstLevel = 0), Map.empty)
                                | Some c ->
                                    let provokers = provokingSources started.State turn
                                    let restrict (count: int option, ids) =
                                        match provokers with
                                        | [] -> Ok(count, ids)
                                        | [source] when (count.IsNone || count = Some 1) && List.contains source ids -> Ok(Some 1, [source])
                                        | _ -> Error(UnsupportedProvocation(actor.Id, provokers))
                                    if provokers.Length > 1 && canAct actor then Error(UnsupportedProvocation(actor.Id, provokers))
                                    else
                                        choices |> List.fold (fun result (choice: ActionChoice) ->
                                            result |> Result.bind (fun (available, candidates) ->
                                                if not (c.HasSkill Selected actor.Id choice.SkillId) || (affordableBurst c started.State actor choice).IsNone then Ok(available, candidates)
                                                else
                                                    selectionAllowed c started.State turn choice
                                                    |> Result.mapError (fun error -> SkillAvailabilityEvaluationFailed(actor.Id, choice.SkillId, error))
                                                    |> Result.bind (function
                                                        | false -> Ok(available, candidates)
                                                        | true ->
                                                            inputTargets c started.State actor.Id choice
                                                            |> Result.bind restrict
                                                            |> Result.map (fun (count, ids) ->
                                                                if Option.exists (fun n -> n > List.length ids) count then available, candidates
                                                                else choice :: available, Map.add (choice.SkillId, choice.BurstLevel) (count, ids) candidates)))) (Ok([], Map.empty))
                                        |> Result.map (fun (options,candidates) -> List.rev options,candidates)
                            evaluated |> Result.bind (fun (options, candidates) ->
                                match options with
                                | [] ->
                                    let reason =
                                        if actor.IsDead then DeadActor
                                        elif not (canAct actor) then ActionBlocked
                                        else NoAvailableSkill
                                    started
                                    |> emit rules None (ActionSkipped(turn, reason))
                                    |> drain rules
                                    |> Result.bind (consumeTurn rules)
                                | _ -> Ok(AwaitAction { Execution = { started with Observe = None }; Rules = rules; Options = options; Candidates = candidates })))
                    execute () |> Result.map Some)
        | result -> Ok(Some(BattleEnded result))

    let advance rules state = advanceCore None (fun _ -> true) None rules [] Map.empty state |> Result.map Option.get

    let private registeredDefinitions (BattleTriggers(triggers, definitions)) state =
        let validTrigger plan =
            let validLimit =
                match plan.Limit with
                | Unlimited -> true
                | PerTurns(_, turns, count) -> turns > 0 && count > 0
                | PerAction count | PerActionTarget count | PerBattle count -> count > 0
            let validPayload =
                match plan.Action.Payload with
                | UseSkill(SetCooldownOnUse turns) -> turns >= 0
                | _ -> true
            let validKind =
                match plan.Action.Kind with Reaction | Counter | Revenge | SwiftResponse | DeathReaction -> true | _ -> false
            validLimit && validPayload && validKind
            && not (System.String.IsNullOrWhiteSpace plan.Id)
            && not (System.String.IsNullOrWhiteSpace plan.Action.Choice.SkillId)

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
                   || not (List.forall Damage.valid policy.Interceptors)
                   || not (List.forall validTrigger definition.Triggers)
                   || List.length triggerIds <> Set.count (Set.ofList triggerIds) then
                    Error(InvalidStatusDefinition policy.Id)
                else collect (Map.add policy.Id definition registry) rest

        validate Set.empty triggers
        |> Result.bind (fun () -> collect Map.empty definitions)

    let validateTriggers triggers state =
        registeredDefinitions triggers state |> Result.map ignore

    let internal prepareEntryWithGaugeSelection selectGauge randomizeGauge observe contract rules (BattleTriggers(triggers, _) as definitions) state =
        registeredDefinitions definitions state
        |> Result.bind (fun registry ->
            match state.Order with
            | [] -> Ok(state, [])
            | first :: _ ->
                let turn = { ActorId = first; Source = Normal }
                let state, rolls =
                    if not randomizeGauge then state, []
                    else
                        state.Units |> Map.fold (fun (current, rolls) id unit ->
                            let site =
                                { Kind = "initial_gauge"; SourceId = id; TargetId = Some id
                                  Action = None; TriggerId = None; StatusInstanceId = None }
                            let rolled, random = BattleRandom.rollInitialGauge site current.Random
                            let points = selectGauge id rolled
                            let gauge = Rational.add unit.Gauge (Rational.ofInt points)
                            { current with Random = random; Units = Map.add id { unit with Gauge = gauge } current.Units },
                            InitialGaugeRolled(id, points, gauge) :: rolls) (state, [])
                let initial = executionFor observe (Some contract) triggers registry 0L turn state
                let initial = List.foldBack (fun event current -> emit rules None event current) rolls initial
                let emitted = state.Order |> List.fold (fun current id -> emit rules None (EnteredBattle id) current) initial
                drain rules emitted |> Result.map (fun settled ->
                    let finished = flushGauge settled
                    let units =
                        finished.State.Units |> Map.map (fun _ unit ->
                            if unit.LethalForm.IsSome && unit.Form.IsNone then { unit with EntryActionPoints = unit.ActionPoints } else unit)
                    { finished.State with Units = units }, List.rev finished.Events))

    let internal prepareEntryWithGaugeObserved randomizeGauge observe contract rules triggers state =
        prepareEntryWithGaugeSelection (fun _ rolled -> rolled) randomizeGauge observe contract rules triggers state

    let prepareEntryObserved observe contract rules triggers state =
        prepareEntryWithGaugeObserved false observe contract rules triggers state

    let prepareEntry contract rules triggers state = prepareEntryObserved None contract rules triggers state

    let private advanceRegistered observe acceptTime contract rules (BattleTriggers(triggers, _) as definitions) state =
        registeredDefinitions definitions state
        |> Result.bind (fun registry -> advanceCore observe acceptTime contract rules triggers registry state)

    let advanceWithTriggers rules triggers state =
        advanceRegistered None (fun _ -> true) None rules triggers state |> Result.map Option.get

    let advanceObserved observe contract rules triggers state =
        advanceRegistered observe (fun _ -> true) (Some contract) rules triggers state |> Result.map Option.get

    let advanceWithContract contract rules triggers state = advanceObserved None contract rules triggers state

    let internal tryAdvanceWithContractThroughObserved observe latestTime contract rules triggers state =
        advanceRegistered observe (fun time -> Rational.compare time latestTime <= 0) (Some contract) rules triggers state

    let tryAdvanceWithContractThrough latestTime contract rules triggers state =
        tryAdvanceWithContractThroughObserved None latestTime contract rules triggers state

    let enumerateChoices (decision: ActionDecision) =
        // Chosen targets retain input order, including for per-target effects and rolls.
        let rec selections remaining available reversed = seq {
            if remaining = 0 then
                yield List.rev reversed
            else
                for id in available do
                    yield! selections (remaining - 1) (List.filter ((<>) id) available) (id :: reversed)
        }
        match decision.Execution.ActionContract with
        | None -> decision.Options |> Seq.filter (fun choice -> choice.BurstLevel = 0)
        | Some _ ->
            decision.Options
            |> Seq.collect (fun choice ->
                let count, candidates = decision.Candidates[choice.SkillId, choice.BurstLevel]
                let lengths = match count with Some n -> seq { yield n } | None -> seq { 0 .. candidates.Length }
                lengths
                |> Seq.collect (fun length -> selections length candidates [])
                |> Seq.map (fun targets -> { choice with Targets = targets }))

    let internal mapDecisionRandom map (decision: ActionDecision) =
        let execution = decision.Execution
        { decision with Execution = { execution with State = { execution.State with Random = map execution.State.Random } } }

    let resumeObserved observe (choice: ActionChoice) (decision: ActionDecision) =
        let actor = decision.Turn.ActorId
        let checkedChoice =
            match decision.Execution.ActionContract with
            | Some contract ->
                if not (contract.HasSkill Selected actor choice.SkillId) then Error(UnknownSkill(actor, choice.SkillId))
                else
                    let key = choice.SkillId, choice.BurstLevel
                    match Map.tryFind key decision.Candidates, affordableBurst contract decision.State decision.State.Units[actor] choice with
                    | Some targets, Some cost ->
                        if targetsMatch targets choice.Targets then Ok cost else Error(InvalidActionTargets(actor, choice))
                    | _ when choice.BurstLevel <> 0 -> Error(UnavailableBurst(actor, choice))
                    | _ -> Error(UnavailableSkill(actor, choice.SkillId))
            | None when choice.BurstLevel = 0 && List.contains choice decision.Options -> Ok 0
            | None -> Error(InvalidChoice choice)
        checkedChoice |> Result.bind (fun cost ->
            let action = PendingAction.create actor Selected choice (UseSkill FromSkillEffect)
            let execution = { decision.Execution with Observe = observe }
            let execution = if cost = 0 then execution
                            else applyWithWeakness decision.Rules None None execution [] (ModifyActionPoints(actor, -cost))
            let settle result = result |> Result.bind (drain decision.Rules) |> Result.bind (consumeTurn decision.Rules)
#if C05
            let rec complete run =
                let result =
                    try run ()
                    with C05ActionPaused(point, prefix, resume) ->
                        raise (C05TurnPaused(point, prefix, fun cursor -> complete (fun () -> unbox<Result<TurnExecution, BattleError>> (resume cursor))))
                settle result
            complete (fun () -> runAction decision.Rules execution action None [] None None))
#else
            runAction decision.Rules execution action None [] None None |> settle)
#endif

    let resume choice decision = resumeObserved None choice decision
