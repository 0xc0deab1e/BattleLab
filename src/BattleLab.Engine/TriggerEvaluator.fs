namespace BattleLab.Engine

open EffectAst

[<RequireQualifiedAccess>]
module TriggerEvaluator =
    let private eventKind = function
        | EnteredBattle _ -> Some OnEnteredBattle
        | InitialGaugeRolled _ -> None
        | RageEntered _ -> Some OnRageEntered
        | RageEnded _ -> Some OnRageEnded
        | BreakEntered _ -> Some OnBreakEntered
        | BreakRecovered _ -> Some OnBreakRecovered
        | UnquantifiedAttackHit _ | CriticalAttackContact _ | PolicyAttackContact _ -> Some OnAttackContact
        | TurnAcquired _ -> Some OnTurnAcquired
        | TurnStarted _ -> Some OnTurnStarted
        | TurnEnding _ -> Some BeforeTurnConsumed
        | TurnConsumed _ -> Some OnTurnConsumed
        | TurnEnded _ -> Some OnTurnEnded
        | ActionSkipped _ -> Some OnActionSkipped
        | ActionStarted _ -> Some OnActionStarted
        | SkillUsed _ -> Some OnSkillUsed
        | EffectActivated _ -> Some OnEffectActivated
        | ActionFinished _ -> Some OnActionFinished
        | ChainFinished _ -> Some OnChainFinished
        | ActionCancelled _ -> Some OnActionCancelled
        | AttackHit _ -> Some OnAttackHit
        | DamageApplied _ -> Some OnDamageApplied
        | DamageBlocked _ -> Some OnDamageBlocked
        | DamageShared _ -> Some OnDamageShared
        | ShieldAbsorbed _ -> Some OnShieldAbsorbed
        | DamageResolved _ | DamageConsequence _ | RandomDecision _ | ProbabilityDecision _ | DamageCalculated _ | EffectApplicationChecked _ -> None
        | Healed _ -> Some OnHealed
        | HpCostPaid _ | FormChanged _ -> None
        | HpChanged _ -> Some OnHpChanged
        | StatusApplied _ -> Some OnStatusApplied
        | StatusReplaced _ -> Some OnStatusReplaced
        | StatusRefreshed _ -> Some OnStatusRefreshed
        | StatusDurationExtended _ -> Some OnStatusDurationExtended
        | StatusDurationReduced _ -> Some OnStatusDurationReduced
        | StatusStacksChanged _ -> Some OnStatusStacksChanged
        | StatusRemoved _ -> Some OnStatusRemoved
        | Died _ -> Some OnDeath
        | Revived _ -> Some OnRevival
        | EffectResisted _ -> Some OnEffectResisted
        | Hit _ | ActionPointsChanged _ | ChainPointsChanged _ | WeaknessGaugeChanged _ | Defeated _ | AttackVariantDeclared _ | RevivalProhibited _ | RevivalAttemptBlocked _ -> None

    let private subject (state: BattleState) owner rule id =
        let actor = id |> Option.bind (fun key -> Map.tryFind key state.Units)
        let sameTeam = actor |> Option.exists (fun unit -> unit.Team = state.Units[owner].Team)
        match rule with
        | AnySubject -> true
        | Owner -> id = Some owner
        | Ally -> sameTeam
        | OtherAlly -> sameTeam && id <> Some owner
        | Enemy -> Option.isSome actor && not sameTeam

    let private debuffApplied = function
        | StatusApplied(_, _, status) | StatusReplaced(_, _, _, status) | StatusRefreshed(_, _, _, status)
        | StatusStacksChanged(_, _, _, status) -> status.Definition.Category = Debuff
        | _ -> false

    let private counterSkillFinished = function
        | ActionFinished action -> action.Kind = Counter && PendingAction.usesSkill action
        | _ -> false

    let private plan (owner, trigger: Trigger) =
        let id, payload, effects =
            match trigger.Payload with
            | IndependentEffect effect -> trigger.Id, ExecuteEffect, Some(fun action -> EffectEvaluator.steps action effect)
            | ReferencedSkill(skillId, cooldown) -> skillId, UseSkill cooldown, None
            | BasicCounter | EquipmentCounter -> trigger.Id, UseSkill KeepCooldown, None
        let usesBasic = match trigger.Payload with BasicCounter | EquipmentCounter -> true | _ -> false
        let action =
            { PendingAction.create owner (if usesBasic then Counter else trigger.Kind) { SkillId = id; BurstLevel = 0; Targets = [] } payload with
                Eligibility = trigger.Eligibility }
        let defaultOwnerLife = if trigger.Kind = DeathReaction then DeadOnly else LivingOnly
        let ownerLife = defaultArg trigger.OwnerLife defaultOwnerLife

        { OwnerId = owner
          Id = trigger.Id
          Action = action
          Limit = trigger.Limit
          UsesBasicCounter = usesBasic
          IsEquipmentCounter = (match trigger.Payload with EquipmentCounter -> true | _ -> false)
          Boundary = trigger.Boundary
          Status = None
          RequiresStatus = trigger.RequiresStatus
          TargetContract = trigger.TargetContract
          OwnerEligible = LifeFilter.matches ownerLife
          Observe = fun state roles ->
              let owner = roles.OwnerId
              let action = { action with ActorId = owner }
              match roles.TriggerEvent with
              | Some signal when (eventKind signal.Event = Some trigger.Event ||
                                  (trigger.Event = OnBeforeSkillEffects &&
                                   effects.IsSome && trigger.Source = Owner && trigger.Performer = EffectOwner &&
                                   (match signal.Event with ActionStarted source -> PendingAction.usesSkill source | _ -> false)) ||
                                  (trigger.Event = OnDebuffApplied && debuffApplied signal.Event) ||
                                  (trigger.Event = OnCounterSkillFinished && counterSkillFinished signal.Event) ||
                                  (trigger.Event = OnAttackContact && (match signal.Event with AttackHit hit -> hit.Result.Context.Profile.Kind = AttackDamageKind | _ -> false)))
                                 && subject state owner trigger.Source signal.SourceId
                                 && subject state owner trigger.Target signal.TargetId ->
                  EffectEvaluator.resolvePerformer state action roles trigger.Performer
                  |> Result.bind (fun performer ->
                      let planned = { action with ActorId = performer }
                      let condition =
                          match trigger.Condition with
                          | Some test -> EffectEvaluator.matches state planned roles test
                          | None -> Ok true
                      condition |> Result.map (fun matches -> if matches then Some planned else None))
              | _ -> Ok None
          Probability =
              trigger.Probability |> Option.map (fun value state action roles ->
                  EffectEvaluator.evaluateValue state action roles value)
          Targets =
              trigger.Targets |> Option.map (fun target state action roles ->
                  EffectEvaluator.resolveTargetsForExecution state action roles target)
          BeforeSkillEffects = trigger.Event = OnBeforeSkillEffects
          Effects = effects }

    let compileWithStatuses (statuses: StatusDefinition list) (triggers: (string * Trigger) list) =
        let definitions =
            statuses |> List.map (fun (status: StatusDefinition) ->
                let damageRates =
                    match status.DamageRateModifiers with
                    | [] -> None
                    | rules -> rules |> List.map (fun rule -> OwnDamageRate, rule) |> EffectEvaluator.compileDamageRates None |> Some
                { Policy = status.Policy; DamageRates = damageRates
                  Triggers = status.Triggers |> List.map (fun trigger -> plan ("", trigger)) } : CompiledStatus)
        BattleTriggers(List.map plan triggers, definitions)

    let compile triggers = compileWithStatuses [] triggers
