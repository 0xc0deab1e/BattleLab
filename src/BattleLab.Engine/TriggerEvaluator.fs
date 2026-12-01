namespace BattleLab.Engine

open EffectAst

[<RequireQualifiedAccess>]
module TriggerEvaluator =
    let private eventKind = function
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
        | ActionCancelled _ -> Some OnActionCancelled
        | AttackHit _ -> Some OnAttackHit
        | DamageApplied _ -> Some OnDamageApplied
        | DamageBlocked _ -> Some OnDamageBlocked
        | DamageShared _ -> Some OnDamageShared
        | ShieldAbsorbed _ -> Some OnShieldAbsorbed
        | DamageResolved _ | DamageConsequence _ -> None
        | Healed _ -> Some OnHealed
        | HpChanged _ -> Some OnHpChanged
        | StatusApplied _ -> Some OnStatusApplied
        | StatusReplaced _ -> Some OnStatusReplaced
        | StatusRefreshed _ -> Some OnStatusRefreshed
        | StatusStacksChanged _ -> Some OnStatusStacksChanged
        | StatusRemoved _ -> Some OnStatusRemoved
        | Died _ -> Some OnDeath
        | Revived _ -> Some OnRevival
        | Hit _ -> None

    let private subject (state: BattleState) owner rule id =
        let actor = id |> Option.bind (fun key -> Map.tryFind key state.Units)
        let sameTeam = actor |> Option.exists (fun unit -> unit.Team = state.Units[owner].Team)
        match rule with
        | AnySubject -> true
        | Owner -> id = Some owner
        | Ally -> sameTeam
        | OtherAlly -> sameTeam && id <> Some owner
        | Enemy -> Option.isSome actor && not sameTeam

    let private plan (owner, trigger: Trigger) =
        let choice = { SkillId = trigger.SkillId; Targets = [] }
        let defaultOwnerLife = if trigger.Kind = DeathReaction then DeadOnly else LivingOnly
        let ownerLife = defaultArg trigger.OwnerLife defaultOwnerLife

        { OwnerId = owner
          Id = trigger.Id
          Choice = choice
          Kind = trigger.Kind
          Limit = trigger.Limit
          Boundary = trigger.Boundary
          Status = None
          RequiresStatus = trigger.RequiresStatus
          OwnerEligible = EffectEvaluator.matchesLife ownerLife
          Eligibility = trigger.Eligibility
          Observe = fun state roles ->
              let owner = roles.OwnerId
              let action = { ActorId = owner; Kind = trigger.Kind; Choice = choice }
              match roles.TriggerEvent with
              | Some signal when eventKind signal.Event = Some trigger.Event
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
          Targets = fun state action roles ->
              match trigger.Targets with
              | None -> Ok(Some [])
              | Some target ->
                  EffectEvaluator.resolveTargetsWithRoles state action roles target
                  |> Result.map (function [] -> None | ids -> Some ids)
          Effects = fun prepared -> EffectEvaluator.steps prepared trigger.Effect }

    let compileWithStatuses (statuses: StatusDefinition list) (triggers: (string * Trigger) list) =
        let definitions =
            statuses |> List.map (fun (status: StatusDefinition) ->
                { Policy = status.Policy; Triggers = status.Triggers |> List.map (fun trigger -> plan ("", trigger)) } : CompiledStatus)
        BattleTriggers(List.map plan triggers, definitions)

    let compile triggers = compileWithStatuses [] triggers
