namespace BattleLab.Engine

open EffectAst

[<RequireQualifiedAccess>]
module EffectEvaluator =
    type private Context =
        { Action: PendingAction
          ApplicationBonus: Value option
          WeaknessBonuses: Value list
          WeaknessModifiers: (string * (WeaknessScope * WeaknessAmount)) list
          PendingAdvantageRewards: BattleOperation list
          IsChainOpener: bool
          IsArea: bool
          IsBasicSkill: bool
          State: BattleState
          Roles: EffectRoles
          CurrentTarget: BattleUnit option
          PreviousTargets: string list
          PreviousEvents: BattleEvent list
          ActionEvents: BattleEvent list }

    let private initial action state events roles =
        { Action = action
          ApplicationBonus = None
          WeaknessBonuses = []
          WeaknessModifiers = []
          PendingAdvantageRewards = []
          IsChainOpener = false
          IsArea = false
          IsBasicSkill = false
          State = state
          Roles = roles
          CurrentTarget = None
          PreviousTargets = []
          PreviousEvents = []
          ActionEvents = events }

    let private stat state key (unit: BattleUnit) =
        match key with
        | Hp -> Rational.ofInt unit.Hp
        | MaxHp -> Rational.ofInt unit.MaxHp
        | HpRatioStat -> Rational.tryCreate (bigint unit.Hp) (bigint unit.MaxHp) |> Option.defaultValue (Rational.ofInt 0)
        | Gauge -> unit.Gauge
        | Speed -> EffectiveStats.value state unit SpeedStat
        | Attack -> EffectiveStats.value state unit AttackStat
        | Defense -> EffectiveStats.value state unit DefenseStat
        | CriticalRate -> EffectiveStats.value state unit CriticalRateStat
        | CriticalDamage -> EffectiveStats.value state unit CriticalDamageStat
        | Penetration -> EffectiveStats.value state unit PenetrationStat
        | DamageIncrease -> EffectiveStats.value state unit DamageIncreaseStat
        | DamageReduction -> EffectiveStats.value state unit DamageReductionStat
        | CriticalDamageReduction -> EffectiveStats.value state unit CriticalDamageReductionStat
        | FinalDamageIncrease -> EffectiveStats.value state unit FinalDamageIncreaseStat
        | FinalDamageReduction -> EffectiveStats.value state unit FinalDamageReductionStat
        | Effectiveness -> EffectiveStats.value state unit EffectivenessStat
        | Resilience -> EffectiveStats.value state unit ResilienceStat

    let private traverse f items =
        let rec loop accumulated remaining =
            match remaining with
            | [] -> Ok(List.rev accumulated)
            | head :: tail ->
                match f head with
                | Error error -> Error error
                | Ok value -> loop (value :: accumulated) tail
        loop [] items

    let private eventsIn context = function
        | PreviousEffect -> context.PreviousEvents
        | CurrentAction -> context.ActionEvents

    let private completedChain (roles: EffectRoles) =
        roles.TriggerEvent |> Option.bind (fun signal ->
            match signal.Event with
            | ChainFinished chain -> Some chain
            | _ -> None)

    let private completedMembers (roles: EffectRoles) predicate =
        completedChain roles |> Option.map (fun chain ->
            chain.Participants |> List.filter predicate |> List.map (fun result -> result.ReservedAction.ActorId))
        |> Option.defaultValue []

    let private hits context scope =
        eventsIn context scope |> List.choose (function AttackHit info -> Some info.TargetId | _ -> None)

    let private damageTotal (read: DamageResult -> int) context scope =
        let events = eventsIn context scope
        if events |> List.exists DamageCoverage.isUnquantified then Error UnquantifiedDamageInScope
        else
            events |> List.sumBy (function DamageResolved result -> bigint (read result) | _ -> 0I)
            |> Rational.ofBigInt |> Ok

    let private hitTargets context scope = hits context scope |> List.distinct

    let private contacts context scope =
        eventsIn context scope
        |> List.choose (function
            | UnquantifiedAttackHit(_, id, _) | CriticalAttackContact(_, id, _, _)
            | PolicyAttackContact(_, id, _, _, _) -> Some id
            | AttackHit info when info.Result.Context.Profile.Kind = AttackDamageKind -> Some info.TargetId
            | _ -> None)
        |> List.distinct

    let private currentStatus context =
        context.Roles.Status
        |> Option.map (fun snapshot ->
            Map.tryFind snapshot.HolderId context.State.Units
            |> Option.bind (fun holder -> StatusInstance.tryFind snapshot holder.Statuses)
            |> Option.orElseWith (fun () ->
                context.ActionEvents
                |> List.rev
                |> List.tryPick (function
                    | StatusRemoved(_, _, status, _) | StatusReplaced(_, _, status, _)
                        when status.InstanceId = snapshot.InstanceId -> Some status
                    | _ -> None))
            |> Option.defaultValue snapshot)


    let private compareValues comparison left right =
        let order = Rational.compare left right
        match comparison with
        | Less -> order < 0
        | LessOrEqual -> order <= 0
        | Equal -> order = 0
        | GreaterOrEqual -> order >= 0
        | Greater -> order > 0
        | NotEqual -> order <> 0

    let rec private selectCandidates context (target: Target) : Result<BattleUnit list, EffectEvaluationError> =
        let state = context.State
        let owner = state.Units[context.Roles.OwnerId]
        let candidates =
            match target.Source with
            | Self -> Ok [ owner.Id ]
            | Allies -> Ok(state.Order |> List.filter (fun id -> state.Units[id].Team = owner.Team))
            | OtherAllies -> Ok(state.Order |> List.filter (fun id -> id <> owner.Id && state.Units[id].Team = owner.Team))
            | Enemies -> Ok(state.Order |> List.filter (fun id -> state.Units[id].Team <> owner.Team))
            | Chosen -> Ok context.Action.Choice.Targets
            | ChosenPlus extra ->
                let chosen = context.Action.Choice.Targets
                selectCandidates context extra
                |> Result.map (fun ranked ->
                    let others = ranked |> List.map _.Id |> List.filter (fun id -> not (List.contains id chosen))
                    chosen @ (match extra.Limit with Some n -> List.truncate n others | None -> others))
            | EventActionTargets ->
                Ok(context.Roles.TriggerEvent |> Option.bind _.ActionTargets |> Option.map _.ResolvedIds |> Option.defaultValue [])
            | EventActionSelected ->
                match context.Roles.TriggerEvent with
                | Some { ActionTargets = Some _; Origin = Some trace } -> Ok trace.Action.Choice.Targets
                | _ -> Ok []
            | PreviousTargets -> Ok context.PreviousTargets
            | PreviousChainMember -> Ok(context.Roles.Chain |> Option.bind _.PreviousActorId |> Option.toList)
            | NextChainMember -> Ok(context.Roles.Chain |> Option.bind _.NextActorId |> Option.toList)
            | PreviousExecutedChainMember -> Ok(context.Roles.Chain |> Option.bind _.PreviousExecutedActorId |> Option.toList)
            | ReservedChainMembers ->
                context.Roles.Chain |> Option.map _.ReservedActorIds
                |> Option.defaultWith (fun () -> completedMembers context.Roles (fun _ -> true)) |> Ok
            | ExecutedChainMembers -> completedMembers context.Roles _.Executed |> Ok
            | CancelledChainMembers -> completedMembers context.Roles (fun result -> not result.Executed) |> Ok
            | HitTargets scope -> Ok(hitTargets context scope)
            | ContactTargets scope -> Ok(contacts context scope)
            | RoleTarget reference -> resolveUnit context reference |> Result.map (fun unit -> [ unit.Id ])

        candidates
        |> Result.bind (fun ids ->
            ids
            |> List.distinct
            |> List.choose (fun id -> Map.tryFind id state.Units)
            |> List.filter (LifeFilter.matches target.Life)
            |> traverse (fun unit ->
                allConditions { context with CurrentTarget = Some unit } target.Filters
                |> Result.map (fun included -> if included then Some unit else None)))
        |> Result.map (fun choices ->
            let units = List.choose id choices
            let ordered =
                match target.RankBy with
                | None -> units
                | Some(key, direction) ->
                    units
                    |> List.mapi (fun index unit -> index, unit, stat state key unit)
                    |> List.sortWith (fun (i, _, left) (j, _, right) ->
                        let order = Rational.compare left right
                        if order = 0 then compare i j
                        elif direction = Highest then -order
                        else order)
                    |> List.map (fun (_, unit, _) -> unit)

            ordered)

    and private select context target =
        if target.RandomOrder then Error RandomTargetOutsideExecution
        else
            selectCandidates context target
            |> Result.map (fun units ->
                match target.Limit with
                | None -> units
                | Some count -> List.truncate (max 0 count) units)

    and private allConditions context conditions =
        match conditions with
        | [] -> Ok true
        | test :: rest ->
            condition context test |> Result.bind (fun passes ->
                if passes then allConditions context rest else Ok false)

    and private resolveUnit context reference : Result<BattleUnit, EffectEvaluationError> =
        let role name id =
            match id |> Option.bind (fun key -> Map.tryFind key context.State.Units) with
            | Some unit -> Ok unit
            | None -> Error(MissingEffectRole name)

        match reference with
        | Actor | ActionActor -> role "ActionActor" (Some context.Action.ActorId)
        | EffectOwner -> role "EffectOwner" (Some context.Roles.OwnerId)
        | StatusSource -> role "StatusSource" (context.Roles.Status |> Option.map _.SourceId)
        | ParentActor -> role "ParentActor" (context.Roles.ParentAction |> Option.map (fun trace -> trace.Action.ActorId))
        | TurnActor -> role "TurnActor" context.Roles.TurnActorId
        | EventSource -> role "EventSource" (context.Roles.TriggerEvent |> Option.bind _.SourceId)
        | EventTarget -> role "EventTarget" (context.Roles.TriggerEvent |> Option.bind _.TargetId)
        | CurrentTarget ->
            match context.CurrentTarget with
            | Some unit -> Ok unit
            | None -> Error MissingEffectTarget
        | Single target ->
            select context target |> Result.bind (function
                | [ unit ] -> Ok unit
                | units -> Error(ExpectedSingleTarget units.Length))

    and private evaluatePair context left right =
        evaluate context left |> Result.bind (fun x ->
            evaluate context right |> Result.map (fun y -> x, y))

    and private evaluate context value =
        let arithmetic left right operation =
            evaluatePair context left right |> Result.map (fun (x, y) -> operation x y)

        let eventHp read =
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(HpChanged change | Healed change) -> Ok(read change)
            | _ -> Error MissingHpChange

        let hpRatio project change =
            Rational.divideByPositive (Rational.ofInt (project change)) (Rational.ofInt change.MaxHp)

        let endedStatus field =
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(StatusRemoved(_, _, status, _) | StatusReplaced(_, _, status, _)) ->
                match field with
                | PreviousValue -> Ok status.Value
                | PreviousStacks -> Ok(Rational.ofInt status.Stacks)
                | PreviousTurns ->
                    match status.RemainingTurns with
                    | Some turns -> Ok(Rational.ofInt turns)
                    | None -> Error(MissingEffectRole "FiniteEndedStatus")
            | _ -> Error(MissingEffectRole "EndedStatus")

        let damageEvent read =
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(AttackHit hit | DamageApplied hit) -> Ok(read hit.Result)
            | Some(DamageResolved row | DamageBlocked row | DamageShared row) -> Ok(read row)
            | _ -> Error MissingDamageEvent

        match value with
        | Number number -> Ok number
        | StatOf(reference, key) -> resolveUnit context reference |> Result.map (stat context.State key)
        | BaseStatOf(reference, key) ->
            resolveUnit context reference |> Result.map (fun unit -> EffectiveStats.baseValue unit key)
        | StatusCount(reference, category) ->
            resolveUnit context reference |> Result.map (fun unit ->
                unit.Statuses |> StatusInstance.all
                |> Seq.filter (fun status -> status.Definition.Category = category)
                |> Seq.length |> Rational.ofInt)
        | DotCount(reference, family, source) ->
            let sourceId = source |> Option.map (resolveUnit context >> Result.map (fun unit -> Some unit.Id))
                                  |> Option.defaultValue (Ok None)
            sourceId |> Result.bind (fun id ->
                resolveUnit context reference |> Result.map (fun unit ->
                    unit.Statuses |> StatusInstance.all
                    |> Seq.filter (fun status ->
                        (id |> Option.forall ((=) status.SourceId))
                        && (status.Definition.PeriodicDamage |> Option.exists (fun dot -> dot.Family = family)))
                    |> Seq.length |> Rational.ofInt))
        | StatusValue | StatusStacks | StatusValueAtEvent | StatusStacksAtEvent ->
            let instance =
                match value with
                | StatusValueAtEvent | StatusStacksAtEvent -> context.Roles.Status
                | _ -> currentStatus context
            match instance with
            | Some status ->
                match value with
                | StatusStacks | StatusStacksAtEvent -> Ok(Rational.ofInt status.Stacks)
                | _ -> Ok status.Value
            | None -> Error(MissingEffectRole "Status")
        | StatusStacksOf(reference, id) ->
            resolveUnit context reference |> Result.map (fun unit ->
                unit.Statuses |> Map.tryFind id |> Option.defaultValue []
                |> List.sumBy (fun instance -> bigint instance.Stacks) |> Rational.ofBigInt)
        | HpRatio reference ->
            resolveUnit context reference
            |> Result.map (fun unit -> Rational.divideByPositive (stat context.State Hp unit) (stat context.State MaxHp unit))
        | TargetCount target -> select context target |> Result.map (List.length >> Rational.ofInt)
        | DeathCount target ->
            select context target |> Result.map (List.sumBy (fun unit -> bigint unit.DeathCount) >> Rational.ofBigInt)
        | BurstLevel -> Ok(Rational.ofInt context.Action.Choice.BurstLevel)
        | ParentBurstLevel ->
            context.Roles.ParentAction |> Option.map (fun trace -> trace.Action.Choice.BurstLevel)
            |> Option.defaultValue 0 |> Rational.ofInt |> Ok
        | EventBurstLevel ->
            context.Roles.TriggerEvent |> Option.bind _.Origin |> Option.map (fun trace -> trace.Action.Choice.BurstLevel)
            |> Option.defaultValue 0 |> Rational.ofInt |> Ok
        | ChainPosition -> Ok(Rational.ofInt (context.Roles.Chain |> Option.map _.Position |> Option.defaultValue 0))
        | ChainCount -> Ok(Rational.ofInt (context.Roles.Chain |> Option.map _.Count |> Option.defaultValue 0))
        | ChainExecutedCount ->
            context.Roles.Chain |> Option.map _.ExecutedCount
            |> Option.defaultWith (fun () -> completedMembers context.Roles _.Executed |> List.length)
            |> Rational.ofInt |> Ok
        | DispelledEnemyBuffCount scope ->
            let actor = context.State.Units[context.Action.ActorId]
            eventsIn context scope
            |> List.sumBy (function
                | StatusRemoved(id, _, instance, Dispelled)
                    when instance.Definition.Category = Buff && context.State.Units[id].Team <> actor.Team -> 1
                | _ -> 0)
            |> Rational.ofInt |> Ok
        | ContactCount scope -> Ok(contacts context scope |> List.length |> Rational.ofInt)
        | DistinctHitCount scope -> hitTargets context scope |> List.length |> Rational.ofInt |> Ok
        | HitCount scope -> hits context scope |> List.length |> Rational.ofInt |> Ok
        | TotalDamage scope -> damageTotal _.HpAttempted context scope
        | TotalHpLost scope -> damageTotal _.HpLost context scope
        | EventHpBefore -> eventHp (_.Before >> Rational.ofInt)
        | EventHpAfter -> eventHp (_.After >> Rational.ofInt)
        | EventHpBeforeRatio -> eventHp (hpRatio _.Before)
        | EventHpAfterRatio -> eventHp (hpRatio _.After)
        | EndedStatus field -> endedStatus field
        | ShieldRemaining role ->
            resolveUnit context role |> Result.map (fun unit ->
                if SurvivalReception.blocked unit then Rational.ofInt 0
                else
                    unit.Statuses |> StatusInstance.all
                    |> Seq.filter (fun status ->
                        status.Value.Numerator > 0I &&
                        (status.Definition.Interceptors |> List.exists (fun rule ->
                            rule.Scope = Incoming && rule.Intervention = AbsorbWithStatusValue)))
                    |> Seq.fold (fun total status -> Rational.add total status.Value) (Rational.ofInt 0))
        | EventAbsorbedDamage ->
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(ShieldAbsorbed(_, shield)) -> Ok(Rational.ofInt shield.Amount)
            | _ -> damageEvent (_.Absorbed >> Rational.ofInt)
        | EventHpLost ->
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(HpChanged change) -> Ok(Rational.ofInt (max 0 (change.Before - change.After)))
            | _ -> damageEvent (_.HpLost >> Rational.ofInt)
        | EventClipHits ->
            let landed =
                context.Roles.TriggerEvent |> Option.bind (fun signal ->
                    match signal.Event with
                    | AttackHit hit -> hit.ClipLandedHits
                    | _ -> None)
            match landed with
            | Some count -> Ok(Rational.ofBigInt (bigint count))
            | None -> Error(MissingEffectRole "ClipHits")
        | Add(left, right) -> arithmetic left right Rational.add
        | Subtract(left, right) -> arithmetic left right Rational.subtract
        | Multiply(left, right) -> arithmetic left right Rational.multiply
        | Divide(left, right) ->
            evaluatePair context left right |> Result.bind (fun (x, y) ->
                match Rational.tryDivide x y with Some value -> Ok value | None -> Error DivisionByZero)
        | IfValue(test, yes, no) ->
            condition context test |> Result.bind (fun passes -> evaluate context (if passes then yes else no))

    and private condition context test =
        let eventAction = context.Roles.TriggerEvent |> Option.bind _.Origin |> Option.map _.Action
        match test with
        | HasElementAdvantage(attacker, target) ->
            resolveUnit context attacker |> Result.bind (fun a ->
                resolveUnit context target |> Result.map (fun b ->
                    EffectiveStats.attackElementMultiplier a b = DamageFormula.advantageMultiplier))
        | SameElement(left, right) ->
            resolveUnit context left |> Result.bind (fun a ->
                resolveUnit context right |> Result.map (fun b -> EffectiveStats.element a = EffectiveStats.element b))
        | OpposingTeams(left, right) ->
            resolveUnit context left |> Result.bind (fun a ->
                resolveUnit context right |> Result.map (fun b -> a.Team <> b.Team))
        | IsAlive reference -> resolveUnit context reference |> Result.map (fun unit -> not unit.IsDead)
        | IsRageActive reference -> resolveUnit context reference |> Result.map _.IsRageActive
        | IsBreakActive reference ->
            resolveUnit context reference |> Result.map (fun unit -> unit.IsBreakActive && not unit.IsDead && unit.Hp > 0)
        | BattleTypeIs(reference, kind) -> resolveUnit context reference |> Result.map (fun unit -> unit.BattleType = Some kind)
        | HasCombatTag(reference, tag) -> resolveUnit context reference |> Result.map (fun unit -> Set.contains tag unit.CombatTags)
        | ElementIs(reference, element) -> resolveUnit context reference |> Result.map (fun unit -> EffectiveStats.element unit = element)
        | HasStatus(reference, statusId) ->
            resolveUnit context reference |> Result.map (fun unit -> Map.containsKey statusId unit.Statuses)
        | HasStatusGroup(reference, group) ->
            resolveUnit context reference
            |> Result.map (fun unit ->
                unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.SemanticGroup = Some group))
        | FormIs(reference, form) ->
            resolveUnit context reference |> Result.map (fun unit -> unit.Form = Some form)
        | SkillIs skillId -> Ok(PendingAction.usesSkillId skillId context.Action)
        | OwnerIsTurnActor -> Ok(context.Roles.TurnActorId = Some context.Roles.OwnerId)
        | EventWasLandedAttackHit ->
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(AttackHit hit) -> Ok(hit.ClipLandedHits |> Option.forall (fun count -> count > 0L))
            | _ -> Ok false
        | EventWasCritical ->
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(AttackHit info) | Some(DamageApplied info) -> Ok info.Result.Context.Profile.IsCritical
            | Some(CriticalAttackContact(_, _, _, critical)) -> Ok critical
            | Some(PolicyAttackContact(_, _, _, critical, _)) -> Ok(defaultArg critical false)
            | _ -> Ok false
        | EventResolvedAdvantage ->
            context.Roles.TriggerEvent |> Option.bind _.Damage |> Option.bind _.ResolvedElementMultiplier
            |> Option.exists ((=) DamageFormula.advantageMultiplier) |> Ok
        | EventStatusIs id ->
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(StatusApplied(_, actual, _))
            | Some(StatusRemoved(_, actual, _, _))
            | Some(StatusReplaced(_, actual, _, _))
            | Some(StatusRefreshed(_, actual, _, _))
            | Some(StatusDurationExtended(_, actual, _, _))
            | Some(StatusStacksChanged(_, actual, _, _)) -> Ok(actual = id)
            | _ -> Ok false
        | EventWasAttackDefeat ->
            context.Roles.TriggerEvent |> Option.exists (fun signal ->
                match signal.Event, signal.Damage with
                | Died _, Some damage -> damage.Profile.IsAttackHit
                | _ -> false) |> Ok
        | EventWasArea ->
            context.Roles.TriggerEvent |> Option.exists (fun signal ->
                match signal.Damage with
                | Some damage -> damage.Profile.Policy.IsArea
                | None ->
                    match signal.Event with
                    | PolicyAttackContact(_, _, _, _, policy) -> policy.IsArea
                    | ActionFinished _ when signal.ActionTargets |> Option.exists _.IsAttack ->
                        signal.ActionTargets |> Option.exists _.IsArea
                    | _ -> signal.Origin |> Option.exists _.IsArea) |> Ok
        | ActionIsArea -> Ok context.IsArea
        | BattleModeIs mode -> Ok(context.State.Mode = mode)
        | ActionIsBasicSkill -> Ok context.IsBasicSkill
        | EventActionHasSingleTarget ->
            context.Roles.TriggerEvent |> Option.bind _.ActionTargets
            |> Option.exists (fun targets -> not targets.IsArea && targets.ResolvedIds.Length = 1) |> Ok
        | EventActionIsAttack ->
            context.Roles.TriggerEvent |> Option.bind _.ActionTargets |> Option.exists _.IsAttack |> Ok
        | EventActionDispelled(category, target) ->
            match context.Roles.TriggerEvent with
            | Some { Event = ActionFinished action; Origin = Some trace; ActionDispels = dispels }
                when PendingAction.usesSkill action && not dispels.IsEmpty ->
                select context target
                |> Result.map (fun units ->
                    dispels |> List.exists (fun dispel ->
                        dispel.ActionId = trace.Id && dispel.SourceId = context.Roles.OwnerId &&
                        dispel.Category = category && List.exists (fun (unit: BattleUnit) -> unit.Id = dispel.TargetId) units))
            | _ -> Ok false
        | EventActionIsArea ->
            context.Roles.TriggerEvent |> Option.bind _.ActionTargets |> Option.exists _.IsArea |> Ok
        | EventHasSingleTarget ->
            context.Roles.TriggerEvent |> Option.bind _.Origin |> Option.exists (fun trace ->
                not trace.IsArea && List.length trace.Action.Choice.Targets = 1) |> Ok
        | EventSkillClassifiedAs classification ->
            context.Roles.TriggerEvent |> Option.bind _.Origin |> Option.bind _.SkillClassification
            |> (=) (Some classification) |> Ok
        | EventStatusExpired id ->
            match context.Roles.TriggerEvent |> Option.map _.Event with
            | Some(StatusRemoved(_, actual, _, Expired)) -> Ok(actual = id)
            | _ -> Ok false
        | EventChainOpener -> context.Roles.TriggerEvent |> Option.bind _.Origin |> Option.exists _.IsChainOpener |> Ok
        | EventActionKindIs kind -> eventAction |> Option.exists (fun action -> action.Kind = kind) |> Ok
        | ActionKindIs kind -> Ok(context.Action.Kind = kind)
        | EventTurnSourceIs source -> context.Roles.TriggerEvent |> Option.exists (fun signal -> signal.TurnSource = Some source) |> Ok
        | EventStatusEndedAs expected ->
            let ending =
                match context.Roles.TriggerEvent |> Option.map _.Event with
                | Some(StatusRemoved(_, _, _, reason)) -> Some(RemovedAs reason)
                | Some(StatusReplaced _) -> Some ReplacedEnding
                | _ -> None
            Ok(ending = Some expected)
        | EventSkillIs skillId -> eventAction |> Option.exists (PendingAction.usesSkillId skillId) |> Ok
        | EventIsBasicSkill -> context.Roles.TriggerEvent |> Option.bind _.Origin |> Option.exists _.IsBasicSkill |> Ok
        | ParentSkillIs id -> context.Roles.ParentAction |> Option.exists (fun trace -> PendingAction.usesSkillId id trace.Action) |> Ok
        | ParentActionKindIs kind -> context.Roles.ParentAction |> Option.exists (fun trace -> trace.Action.Kind = kind) |> Ok
        | HasParentAction -> Ok context.Roles.ParentAction.IsSome
        | Compare(left, comparison, right) ->
            evaluatePair context left right |> Result.map (fun (x, y) -> compareValues comparison x y)
        | IsEmpty target -> select context target |> Result.map List.isEmpty
        | And(left, right) ->
            condition context left |> Result.bind (fun passes -> if passes then condition context right else Ok false)
        | Or(left, right) ->
            condition context left |> Result.bind (fun passes -> if passes then Ok true else condition context right)
        | Not inner -> condition context inner |> Result.map not

    let private actionId context =
        context.Roles.ActionId
        |> Option.orElseWith (fun () -> context.Roles.TriggerEvent |> Option.bind _.Origin |> Option.map _.Id)

    let private site context target kind =
        { Kind = kind; SourceId = context.Roles.OwnerId; TargetId = target
          Action = actionId context |> Option.map (fun action -> action.TurnNumber, action.Ordinal)
          TriggerId = context.Roles.TriggerId; StatusInstanceId = context.Roles.Status |> Option.map _.InstanceId }

    let private trace context target before after outcome : RandomTrace =
        { SourceId = context.Roles.OwnerId
          TargetId = target
          ActionId = actionId context
          TriggerId = context.Roles.TriggerId
          StatusInstanceId = context.Roles.Status |> Option.map _.InstanceId
          DrawsBefore = before
          DrawsAfter = after
          Outcome = outcome }

    let private selectForExecution context target =
        let initial = context.State.Random

        let rec pick remaining (ids: string list) current chosen traces =
            if remaining = 0 then
                Ok { TargetIds = List.rev chosen; Random = current; Traces = List.rev traces }
            else
                BattleRandom.chooseAt (site context None "target") ids current
                |> Result.mapError RandomEvaluationFailed
                |> Result.bind (fun (index, updated) ->
                    let selected = ids[index]
                    let decision = trace context (Some selected) current.DrawCount updated.DrawCount (TargetSelected(ids.Length, index))
                    pick (remaining - 1) (List.removeAt index ids) updated (selected :: chosen) (decision :: traces))

        selectCandidates context target
        |> Result.bind (fun units ->
            let ids = List.map (fun (unit: BattleUnit) -> unit.Id) units
            let count = target.Limit |> Option.map (max 0 >> min ids.Length) |> Option.defaultValue ids.Length
            if target.RandomOrder && count > 0 && count < ids.Length then pick count ids initial [] []
            else Ok { TargetIds = List.truncate count ids; Random = initial; Traces = [] })

    let private integer context parameter minimum value =
        evaluate context value
        |> Result.bind (fun exact ->
            let truncated = exact.Numerator / exact.Denominator
            if exact.Numerator < 0I || truncated < bigint (minimum: int) || truncated > bigint System.Int32.MaxValue then
                Error(InvalidEffectValue(parameter, exact))
            else Ok(int truncated))

    let private truncate (value: Rational) = value.Numerator / value.Denominator
    let private toPermille value = truncate (Rational.multiply value (Rational.ofInt 1000))
    let private readInteger context expression = evaluate context expression |> Result.map truncate

    let private conditionalDamageRate context = function
        | AddDamageRate expression -> readInteger context expression
        | AddStatDamageRate(stat, factor) ->
            readInteger context stat |> Result.bind (fun value ->
                readInteger context factor |> Result.map (QuantifiedDamage.statDamageRate value))
        | AddMissingTargetsDamageRate(count, factor) ->
            evaluate context count |> Result.bind (fun targets ->
                readInteger context factor |> Result.bind (fun coefficient ->
                    match QuantifiedDamage.missingTargetDamageRate (truncate targets) coefficient with
                    | Some rate when targets.Denominator = 1I -> Ok rate
                    | _ -> Error(InvalidEffectValue("targets hit", targets))))

    let compileDamageRates ownerId modifiers : DamageRateEvaluator =
        fun roles action isBasicSkill isArea state target ->
            let owner = state.Units[defaultArg ownerId action.ActorId]
            let actor = state.Units[action.ActorId]
            let eligible (scope, _) =
                match scope with
                | OwnDamageRate | OwnNonCriticalDamageRate -> owner.Id = actor.Id
                | OtherAlliesDamageRate -> owner.Id <> actor.Id && owner.Team = actor.Team && LifeFilter.matches LivingOnly owner
                | ReceivedDamageReduction -> owner.Id = target.Id
            let context =
                { initial action state [] { roles with OwnerId = owner.Id } with
                    CurrentTarget = Some target; IsBasicSkill = isBasicSkill; IsArea = isArea }
            modifiers |> List.filter eligible |> traverse (fun (scope, (modifier: DamageRateModifier)) ->
                let contribution =
                    match scope with
                    | ReceivedDamageReduction -> ReduceDamageRate
                    | OwnNonCriticalDamageRate -> IncreaseNonCriticalDamageRate
                    | _ -> IncreaseDamageRate
                condition context modifier.Condition |> Result.bind (fun applies ->
                    if applies then readInteger context modifier.Amount |> Result.map contribution else Ok (contribution 0I)))

    let private scaledDamage (runtime: EffectRuntime) context (target: BattleUnit) (skill: SkillDamage) =
        let state = context.State
        let actor = state.Units[context.Action.ActorId]
        let attackStat = EffectiveStats.value state actor
        let defendStat = EffectiveStats.value state target
        let read = readInteger context
        let stats =
            { actor.DamageStats with
                Penetration = attackStat PenetrationStat; CriticalRate = attackStat CriticalRateStat
                CriticalDamage = attackStat CriticalDamageStat; DamageIncrease = attackStat DamageIncreaseStat
                FinalDamageIncrease = attackStat FinalDamageIncreaseStat }
        let addBonus (current: DamageStats) bonus =
            let value, update =
                match bonus with
                | BonusPenetration amount -> amount, fun value -> { current with Penetration = Rational.add current.Penetration value }
                | BonusCriticalRate amount -> amount, fun value -> { current with CriticalRate = Rational.add current.CriticalRate value }
                | BonusCriticalDamage amount -> amount, fun value -> { current with CriticalDamage = Rational.add current.CriticalDamage value }
                | BonusDamageIncrease amount -> amount, fun value -> { current with DamageIncrease = Rational.add current.DamageIncrease value }
                | BonusFinalDamageIncrease amount -> amount, fun value -> { current with FinalDamageIncrease = Rational.add current.FinalDamageIncrease value }
            evaluate context value |> Result.map update
        let attackStats =
            List.fold (fun result bonus -> result |> Result.bind (fun current -> addBonus current bonus)) (Ok stats) skill.Bonuses
        let rateBonuses () =
            traverse (conditionalDamageRate context) skill.RateBonuses
            |> Result.bind (fun local ->
                runtime.DamageRatesFor actor
                |> traverse (fun evaluate -> evaluate context.Roles context.Action runtime.IsBasicSkill context.IsArea state target)
                |> Result.map (fun contributions ->
                    List.concat contributions |> List.fold (fun (increases, nonCritical, reductions) -> function
                        | IncreaseDamageRate amount -> amount :: increases, nonCritical, reductions
                        | IncreaseNonCriticalDamageRate amount -> increases, amount :: nonCritical, reductions
                        | ReduceDamageRate amount -> increases, nonCritical, amount :: reductions) (local, [], [])))
        let basis =
            match skill.AttackBasis with
            | UseAttack -> Ok(truncate (attackStat AttackStat))
            | ReplaceAttack (stat, proportional, adjustment) ->
                read stat |> Result.bind (fun resolved ->
                    read adjustment |> Result.map (QuantifiedDamage.replaceAttackStat proportional resolved))
            | ScaleValue (scaling, multiplier, bonus) ->
                evaluatePair context scaling multiplier |> Result.bind (fun (stat, factor) ->
                    evaluate context (defaultArg bonus (number 0)) |> Result.bind (fun extra ->
                        let raw = Rational.add (Rational.multiply stat factor) extra
                        match ["scaling stat", stat; "skill multiplier", factor; "base damage", raw]
                              |> List.tryFind (fun (_, value) -> value.Numerator < 0I) with
                        | Some (name, value) -> Error(InvalidEffectValue(name, value))
                        | None -> Ok(toPermille raw)))
        basis |> Result.bind (fun attack ->
            read skill.Factor |> Result.bind (fun factor ->
                evaluatePair context skill.FlatPierce skill.PierceRateBonus |> Result.bind (fun (flat, pierceRate) ->
                    evaluate context skill.EvadeChance |> Result.bind (fun evadeChance ->
                        attackStats |> Result.bind (fun stats ->
                          rateBonuses () |> Result.map (fun (bonuses, nonCritical, reductions) ->
                            let rate outcome =
                                let bonuses = if outcome = CriticalHit then bonuses else bonuses @ nonCritical
                                QuantifiedDamage.damageRate false outcome
                                    (toPermille stats.CriticalDamage) (toPermille (defendStat CriticalDamageReductionStat))
                                    (toPermille stats.DamageIncrease :: bigint context.Action.AssistDamageRate :: bonuses)
                                    (toPermille (defendStat DamageReductionStat) :: reductions)
                            let input =
                                { AttackStat = attack; SkillFactor = factor; HitFactor = 1000I
                                  Defense = if skill.DefenseBypass = IgnoreDefense then 0I else truncate (defendStat DefenseStat)
                                  PiercePowerRate = toPermille stats.Penetration + truncate pierceRate
                                  FlatPiercePower = if skill.DefenseBypass = IgnoreDefense then 0I else truncate flat
                                  DamageRate = rate NormalHit
                                  ElementRate = toPermille (EffectiveStats.attackElementMultiplier actor target)
                                  FinalReductions = EffectiveStats.finalReductionCandidates state target
                                      (PendingAction.usesSkill context.Action && not runtime.IsBasicSkill)
                                      |> List.map toPermille
                                  Marked = skill.Marked; Outcome = NormalHit }
                            let plan =
                                { Input = input; CriticalDamageRate = rate CriticalHit
                                  FinalDamageIncrease = toPermille stats.FinalDamageIncrease
                                  EvadeChance = evadeChance; CriticalChance = stats.CriticalRate
                                  OpeningDecision = skill.Decision; Hits = skill.Hits }
                            ApplyScaledDamage(target.Id, plan, DamagePolicy.standard)))))))

    let private dotDamage context (target: BattleUnit) scaling rate flatPierce =
        let state = context.State
        let actor = state.Units[context.Action.ActorId]
        let read = readInteger context
        read scaling |> Result.bind (fun stat ->
            read rate |> Result.bind (fun coefficient ->
                read flatPierce |> Result.map (fun flat ->
                    let input =
                        { StatValue = stat; AttackRate = coefficient; FlatPiercePower = flat
                          Defense = truncate (EffectiveStats.value state target DefenseStat)
                          PiercePowerRate = toPermille (EffectiveStats.value state actor PenetrationStat)
                          DamageReduction = toPermille (EffectiveStats.value state target DamageReductionStat) }
                    ApplyDotDamage(target.Id, input))))

    let private weaknessAdjustment context = function
        | FlatWeakness value -> evaluate context value |> Result.map AddWeakness
        | RelativeWeakness(rounding, value) -> evaluate context value |> Result.map (fun rate -> ScaleWeakness(rounding, rate))

    let private adjustedWeakness context amount =
        let baseAmount = Rational.ofInt amount
        let actor = context.State.Units[context.Action.ActorId]
        let contribution basis = function
            | AddWeakness value -> value
            | ScaleWeakness(rounding, rate) ->
                let scaled = Rational.multiply basis rate
                let whole = scaled.Numerator / scaled.Denominator
                let remainder = scaled.Numerator % scaled.Denominator
                let increment =
                    match rounding with
                    | RoundDown when remainder < 0I -> -1I
                    | RoundUp when remainder > 0I -> 1I
                    | _ -> 0I
                Rational.ofBigInt (whole + increment)
        let evaluateModifier basis (id, (scope, modifier)) =
            let owner = context.State.Units[id]
            let applies =
                match scope with
                | OwnWeakness -> id = actor.Id
                | OtherAlliesWeakness -> owner.Team = actor.Team && id <> actor.Id && owner.Hp > 0 && not owner.IsDead
                | ReceivedOrdinaryWeakness ->
                    context.CurrentTarget |> Option.exists (fun target -> target.Id = id && target.Team <> actor.Team)
                    && context.Action.Choice.BurstLevel = 0
                    && context.Action.Kind <> Assist && context.Action.Kind <> ChainMember && not context.IsChainOpener
            if applies then
                weaknessAdjustment { context with Roles = { context.Roles with OwnerId = id } } modifier
                |> Result.map (contribution basis >> Some)
            else Ok None
        let incoming, supplied =
            context.WeaknessModifiers |> List.partition (fun (_, (scope, _)) -> scope = ReceivedOrdinaryWeakness)
        let legacy = List.fold (fun total bonus -> Add(total, bonus)) (number amount) context.WeaknessBonuses
        evaluate context legacy
        |> Result.bind (fun initial ->
            supplied |> traverse (evaluateModifier baseAmount)
            |> Result.bind (fun live ->
                let extras = List.choose id live @ List.map (contribution baseAmount) context.Roles.QueuedWeakness
                let subtotal = List.fold Rational.add initial extras
                incoming |> traverse (evaluateModifier subtotal)
                |> Result.map (fun adjustments -> List.fold Rational.add subtotal (List.choose id adjustments))))

    let rec private operation runtime context (target: BattleUnit) effect =
        let current = { context with CurrentTarget = Some target }
        let integerValue parameter minimum value build =
            integer current parameter minimum value |> Result.map build

        let invoke skillId targets eligibility contract =
            let targetOverride =
                targets |> Option.map (fun selector ->
                    fun state ->
                        let refreshed = Map.tryFind target.Id state.Units
                        selectForExecution { current with State = state; CurrentTarget = refreshed } selector)
            Ok(QueueSkill { PerformerId = target.Id; SkillId = skillId; Eligibility = eligibility; TargetOverride = targetOverride; TargetContract = contract })

        match effect with
        | MarkResponseProtectedHit -> Ok(RecordUnquantifiedHit(target.Id, true, true, None))
        | MarkAttackVariant variant -> Ok(DeclareAttackVariant variant)
        | MarkUnquantifiedHit preventsCounter -> Ok(RecordUnquantifiedHit(target.Id, preventsCounter, false, None))
        | MarkCriticalContact(preventsCounter, preventsOtherResponses, bonuses) ->
            let actor = context.State.Units[context.Action.ActorId]
            let effectiveRate = EffectiveStats.value context.State actor CriticalRateStat
            let rate = bonuses |> List.fold (fun sum bonus ->
                sum |> Result.bind (fun currentRate ->
                    evaluate current bonus |> Result.map (Rational.add currentRate))) (Ok effectiveRate)
            rate |> Result.map (fun value -> RecordCriticalContact(target.Id, preventsCounter, preventsOtherResponses, value, None))
        | WithDamagePolicy _ -> invalidOp "Damage policy wrappers are resolved before evaluating operations."
        | WithQueuedWeaknessModifier(modifier, request) ->
            weaknessAdjustment current modifier |> Result.bind (fun adjustment ->
                operation runtime context target request |> Result.map (fun queued -> WithQueuedWeakness(adjustment, queued)))
        | ChangeActionPoints value ->
            evaluate current value |> Result.bind (fun amount ->
                if amount.Denominator <> 1I || amount.Numerator < bigint System.Int32.MinValue
                   || amount.Numerator > bigint System.Int32.MaxValue then
                    Error(InvalidEffectValue("AP change", amount))
                else Ok(ModifyActionPoints(target.Id, int amount.Numerator)))
        | DealWeaknessDamage value ->
            integer current "WG damage" 0 value |> Result.bind (fun amount ->
                if amount = 0 then Ok(ReduceWeaknessGauge(target.Id, 0))
                else
                    adjustedWeakness current amount |> Result.bind (fun total ->
                        if total.Denominator <> 1I || total.Numerator < 0I || total.Numerator > bigint System.Int32.MaxValue then
                            Error(InvalidEffectValue("adjusted WG damage", total))
                        else Ok(ReduceWeaknessGauge(target.Id, int total.Numerator))))
        | RestoreWeakness -> Ok(RestoreWeaknessGauge target.Id)
        | RecoverWeakness value ->
            integer current "WG recovery" 0 value |> Result.map (fun amount -> RecoverWeaknessGauge(target.Id, amount))
        | ChangeChainPoints value ->
            evaluate current value |> Result.bind (fun amount ->
                if amount.Denominator <> 1I || amount.Numerator < bigint System.Int32.MinValue
                   || amount.Numerator > bigint System.Int32.MaxValue then Error(InvalidEffectValue("CP change", amount))
                else Ok(ModifyChainPoints(target.Id, int amount.Numerator)))
        | ExtendBuffs value -> integerValue "buff extension" 0 value (fun turns -> ExtendFiniteBuffs(target.Id, turns))
        | ExtendDebuffs value -> integerValue "debuff extension" 0 value (fun turns -> ExtendFiniteDebuffs(target.Id, turns))
        | ShortenBuffs value -> integerValue "buff duration reduction" 0 value (fun turns -> ReduceBuffDurations(target.Id, turns))
        | DealDamage value -> integerValue "damage" 0 value (fun amount -> Strike(target.Id, amount, false))
        | DealCriticalDamage value -> integerValue "damage" 0 value (fun amount -> Strike(target.Id, amount, true))
        | DealDamageWith(profile, value) -> integerValue "damage" 0 value (fun amount -> InflictDamage(target.Id, amount, profile))
        | DealScaledDamage skill -> scaledDamage runtime current target skill
        | DealDotDamage(scaling, rate, flatPierce) -> dotDamage current target scaling rate flatPierce
        | ExplodeDots(selector, source, factor, consume, shorten) ->
            let sourceId = source |> Option.map (resolveUnit current >> Result.map (fun unit -> Some unit.Id))
                                  |> Option.defaultValue (Ok None)
            sourceId |> Result.bind (fun id ->
                integer current "detonation multiplier" 0 factor |> Result.bind (fun multiplier ->
                    integer current "detonation duration reduction" 0 shorten |> Result.map (fun reduction ->
                        DetonateDots(target.Id, selector, id, multiplier, consume, reduction))))
        | RestoreHp value -> integerValue "healing" 0 value (fun amount -> Heal(target.Id, amount))
        | PayHpCost value -> integerValue "HP cost" 0 value (fun amount -> SpendHp(context.Action.ActorId, amount))
        | Resurrect value -> integerValue "revival HP" 1 value (fun hp -> Revive(target.Id, hp))
        | DefeatTarget cause -> Ok(Defeat(target.Id, cause))
        | ChangeGauge value -> evaluate current value |> Result.map (fun delta -> ModifyGauge(target.Id, delta))
        | AssignGauge value -> evaluate current value |> Result.map (fun gauge -> SetGauge(target.Id, gauge))
        | ExtraTurn -> Ok(GrantExtraTurn target.Id)
        | AddStatus(id, turns, blocksAction, damage) ->
            integer current "status duration" 1 turns
            |> Result.bind (fun duration ->
                integerValue "turn start damage" 0 damage (fun amount ->
                    ApplyStatus(target.Id, id,
                        { RemainingTurns = duration; BlocksAction = blocksAction; TurnStartDamage = amount })))
        | ApplyDefined(id, value) ->
            evaluate current value |> Result.map (fun amount -> ApplyDefinedStatus(target.Id, id, context.Roles.OwnerId, amount))
        | InvertBuff(buff, debuff, value) ->
            evaluate current value
            |> Result.map (fun amount -> InvertBuffInstance(target.Id, buff, debuff, context.Roles.OwnerId, amount))
        | ApplyDefinedFor(id, value, duration) ->
            integer current "status duration" 1 duration |> Result.bind (fun turns ->
                evaluate current value |> Result.map (fun amount ->
                    ApplyDefinedStatusFor(target.Id, id, context.Roles.OwnerId, amount, turns)))
        | StealBuff id -> Ok(TransferBuff(target.Id, context.Action.ActorId, id))
        | StealAllBuffs -> Ok(TransferAllBuffs(target.Id, context.Action.ActorId))
        | StealRandomBuffs count ->
            integerValue "random buff count" 0 count (fun amount -> TransferRandomBuffs(target.Id, context.Action.ActorId, amount))
        | TransferBuffsToAllies None -> Ok(TransferBuffsToRandomAllies(target.Id, context.Action.ActorId, None))
        | TransferBuffsToAllies(Some count) ->
            integerValue "buff transfer count" 0 count (fun amount -> TransferBuffsToRandomAllies(target.Id, context.Action.ActorId, Some amount))
        | CopyBuffs None -> Ok(CopyBuffInstances(context.Action.ActorId, target.Id, None))
        | CopyBuffs(Some turns) ->
            integerValue "copy duration" 1 turns (fun duration -> CopyBuffInstances(context.Action.ActorId, target.Id, Some duration))
        | ExtendDefinedStatus(id, turns) ->
            integerValue "status extension" 0 turns (fun duration -> ExtendStatusDuration(target.Id, id, duration))
        | ShortenDebuffs turns ->
            integerValue "debuff duration reduction" 0 turns (fun duration -> ReduceDebuffDurations(target.Id, duration))
        | ClearStatus id -> Ok(RemoveStatus(target.Id, id))
        | ClearDebuffs count -> Ok(RemoveDebuffs(target.Id, count))
        | ClearBuffs count -> Ok(RemoveBuffs(target.Id, count))
        | ForceClearStatus id -> Ok(ForceRemoveStatus(target.Id, id))
        | AssignCooldown(id, turns) ->
            integerValue "cooldown" 0 turns (fun duration -> SetCooldown(target.Id, id, duration))
        | LowerCooldown(id, turns) ->
            integerValue "cooldown reduction" 0 turns (fun duration -> ReduceCooldown(target.Id, id, duration))
        | LowerAllCooldowns turns ->
            integerValue "cooldown reduction" 0 turns (fun duration -> ReduceAllCooldowns(target.Id, duration))
        | RaiseCooldown(id, turns) ->
            integerValue "cooldown increase" 0 turns (fun duration -> IncreaseCooldown(target.Id, id, duration))
        | RaiseAllCooldowns(turns, includeReady) ->
            integerValue "cooldown increase" 0 turns (fun duration -> IncreaseAllCooldowns(target.Id, duration, includeReady))
        | RaiseUltimateCooldown turns ->
            integerValue "ultimate cooldown increase" 0 turns (fun duration -> IncreaseUltimateCooldown(target.Id, duration))
        | ClearCooldown id -> Ok(ResetCooldown(target.Id, id))
        | ClearAllCooldowns -> Ok(ResetAllCooldowns target.Id)
        | ChangeSlotCooldown _ -> invalidOp "Skill slots are resolved before evaluating operations."
        | FollowUpSkill(skillId, targets) ->
            select current targets
            |> Result.map (fun units ->
                QueueFollowUp(target.Id, { SkillId = skillId; BurstLevel = 0; Targets = List.map (fun (unit: BattleUnit) -> unit.Id) units }))
        | FollowUpUsingSkill skillId ->
            Ok(QueueFollowUp(target.Id, { SkillId = skillId; BurstLevel = 0; Targets = [] }))
        | InvokeSkill(id, targets, eligibility) -> invoke id targets eligibility PreserveInputContract
        | InvokeSkillWithContract(id, selector, eligibility, contract) -> invoke id (Some selector) eligibility contract
        | AssistAttack damageRate ->
            match context.Action.Choice.Targets with
            | [id] -> integerValue "assist damage rate" 0 damageRate (fun rate -> QueueAssist(target.Id, id, rate))
            | ids -> Error(ExpectedSingleTarget ids.Length)
        | UseChainMember(skill, targets) ->
            let choice = { SkillId = skill; BurstLevel = 0; Targets = context.Action.Choice.Targets }
            let targetOverride =
                targets |> Option.map (fun selector -> fun state ->
                    let action = PendingAction.create target.Id ChainMember choice (UseSkill KeepCooldown)
                    let roles = { context.Roles with OwnerId = target.Id }
                    selectForExecution (initial action state [] roles) selector)
            Ok(QueueChainMember(target.Id, skill, choice.Targets, targetOverride))

    /// Evaluate targets in isolation, for example inside BattleRules.ResolveTargets.
    let internal resolveTargetsWithRoles state action roles target =
        if Map.containsKey action.ActorId state.Units then
            select (initial action state [] roles) target
            |> Result.map (List.map (fun (unit: BattleUnit) -> unit.Id))
        else Error(UnknownEffectActor action.ActorId)

    let resolveTargets state action target =
        resolveTargetsWithRoles state action
            { TurnActorId = None; OwnerId = action.ActorId; TriggerEvent = None; Status = None; Chain = None; ActionDamagePolicy = None; ParentAction = None; QueuedWeakness = []
              ActionId = None; TriggerId = None } target

    let internal resolveTargetsForExecution state action roles target =
        if Map.containsKey action.ActorId state.Units then
            selectForExecution (initial action state [] roles) target
        else Error(UnknownEffectActor action.ActorId)

    let internal evaluateValue state action roles value =
        evaluate (initial action state [] roles) value

    let matchesInput state action test =
        let roles =
            { TurnActorId = None; OwnerId = action.ActorId; TriggerEvent = None; Chain = None; ActionDamagePolicy = None; ParentAction = None; QueuedWeakness = []
              Status = None; ActionId = None; TriggerId = None }
        condition (initial action state [] roles) test

    let internal matches state action roles test =
        condition (initial action state [] roles) test

    let internal resolvePerformer state action roles reference =
        resolveUnit (initial action state [] roles) reference |> Result.map (fun unit -> unit.Id)

    let private applicationImmune (runtime: EffectRuntime) (policy: ApplicationPolicy) (target: BattleUnit) =
        let definition =
            match policy.Kind with
            | StatusEffect id -> runtime.StatusPolicyOf id
            | _ -> None
        let affectedByDebuffImmunity =
            policy.DebuffImmunityApplies
            |> Option.defaultWith (fun () -> definition |> Option.exists (fun status -> status.Category = Debuff))

        let matches rules =
            Set.contains (ImmuneToEffect policy.Kind) rules
            || (affectedByDebuffImmunity && Set.contains DebuffImmunity rules)
            || (definition |> Option.bind _.SemanticGroup |> Option.exists (fun group -> Set.contains (ImmuneToStatusGroup group) rules))

        matches target.Application.InnateImmunities
        || (target.Statuses |> StatusInstance.all |> Seq.exists (fun status -> matches status.Definition.Immunities))

    let private checkApplication (runtime: EffectRuntime) context (target: BattleUnit) (policy: ApplicationPolicy) =
        let initial = context.State.Random
        let id = { CauseAction = context.Roles.ActionId; AttemptOrdinal = runtime.NextApplicationOrdinal }
        let report =
            { Id = id
              Kind = policy.Kind
              SourceId = context.Roles.OwnerId
              TargetId = target.Id
              TriggerId = context.Roles.TriggerId
              ChecksActivation = policy.Activation.IsSome
              ChecksResistance = policy.ResistanceBonus.IsSome
              IgnoresImmunity = policy.IgnoreImmunity
              ActivationRate = None
              Effectiveness = None
              Resilience = None
              ResistancePassRate = None
              Result = PassedApplication }

        let stop result = Ok({ report with Result = result }, initial, [])
        let roll (random: RandomState) kind rate =
            let source = kind id
            BattleRandom.rollAt (site context (Some target.Id) (string source)) rate random
            |> Result.mapError RandomEvaluationFailed
            |> Result.map (fun (decision, updated) ->
                let item = trace context (Some target.Id) random.DrawCount updated.DrawCount (ChanceDecided(source, decision))
                decision.Succeeded, updated, item)

        let resist previous random traces =
            match policy.ResistanceBonus with
            | None -> Ok(previous, random, traces)
            | Some bonus ->
                let combined = context.ApplicationBonus |> Option.map (fun extra -> Add(bonus, extra)) |> Option.defaultValue bonus
                evaluate context combined
                |> Result.bind (fun extra ->
                    let source = context.State.Units[context.Roles.OwnerId]
                    let effectiveness = Rational.add (stat context.State Effectiveness source) extra
                    let resilience = stat context.State Resilience target
                    let rate = EffectResistance.passRate effectiveness resilience
                    roll random ApplicationResistanceChance rate
                    |> Result.map (fun (passes, updated, item) ->
                        { previous with
                            Effectiveness = Some effectiveness
                            Resilience = Some resilience
                            ResistancePassRate = Some rate
                            Result = if passes then PassedApplication else ResistedApplication },
                        updated, traces @ [ item ]))

        let activate () =
            match policy.Activation with
            | None -> resist report initial []
            | Some probability ->
                evaluate context probability
                |> Result.bind (fun rate ->
                    roll initial ApplicationActivationChance rate
                    |> Result.bind (fun (passes, updated, item) ->
                        let activated = { report with ActivationRate = Some rate }
                        if passes then resist activated updated [ item ]
                        else Ok({ activated with Result = ActivationFailed }, updated, [ item ])))

        let statusRestriction =
            match policy.Kind with
            | StatusEffect id -> runtime.StatusPolicyOf id |> Option.bind (StatusApplication.restriction target)
            | _ -> None

        if not (LifeFilter.matches policy.TargetLife target) then stop (RestrictedApplication InvalidApplicationTarget)
        elif Set.contains policy.Kind target.Application.Restrictions then stop (RestrictedApplication TargetRestriction)
        else
            let eligible =
                match policy.Requirement with
                | None -> Ok true
                | Some requirement -> condition context requirement
            eligible
            |> Result.bind (fun allowed ->
                if not allowed then stop (RestrictedApplication FailedRequirement)
                elif not policy.IgnoreImmunity && applicationImmune runtime policy target then stop ImmuneApplication
                else
                    match statusRestriction with
                    | Some restriction -> stop (RestrictedApplication restriction)
                    | None -> activate ())

    /// Inspect possible effects against the current decision without consuming random draws.
    let possibleOperations state action effect =
        let roles =
            { TurnActorId = Some action.ActorId; OwnerId = action.ActorId; TriggerEvent = None; Status = None; Chain = None; ActionDamagePolicy = None; ParentAction = None; QueuedWeakness = []
              ActionId = None; TriggerId = None }
        let context = initial action state [] roles
        let passes ctx test = condition ctx test |> Result.defaultValue false
        let possible ctx rate yes no =
            match evaluate ctx rate with
            | Ok value ->
                [ if Rational.compare value (Rational.ofInt 0) > 0 then yield! yes ()
                  if Rational.compare value (Rational.ofInt 1) < 0 then yield! no () ]
            | Error _ -> []
        let targets ctx target =
            match selectCandidates ctx target with
            | Error _ -> []
            | Ok candidates ->
                let count = defaultArg target.Limit candidates.Length
                let possible = if target.RandomOrder && count > 0 then candidates else List.truncate count candidates
                List.map (fun (unit: BattleUnit) -> unit.Id) possible
        let rec targetEffect ctx = function
            | Execute op -> [op]
            | TargetSequence children -> List.collect (targetEffect ctx) children
            | TargetWhen(test, child) -> if passes ctx test then targetEffect ctx child else []
            | TargetChance(rate, yes, no) -> possible ctx rate (fun () -> targetEffect ctx yes) (fun () -> targetEffect ctx no)
            | Attempt(policy, child) ->
                let target = ctx.CurrentTarget.Value
                if not (LifeFilter.matches policy.TargetLife target)
                   || Set.contains policy.Kind target.Application.Restrictions
                   || not (Option.forall (passes ctx) policy.Requirement) then []
                else
                    match policy.Activation with
                    | None -> targetEffect ctx child
                    | Some rate -> possible ctx rate (fun () -> targetEffect ctx child) (fun () -> [])
        let rec whole = function
            | ForTargets(target, op) -> if List.isEmpty (targets context target) then [] else [op]
            | ForEachTarget(target, child) ->
                targets context target
                |> List.collect (fun id -> targetEffect { context with CurrentTarget = Some state.Units[id] } child)
            | Sequence children -> List.collect whole children
            | Choose(test, yes, no) -> whole (if passes context test then yes else no)
            | When(test, child) -> if passes context test then whole child else []
            | Chance(rate, yes, no) -> possible context rate (fun () -> whole yes) (fun () -> whole no)
        whole effect

    let rec private unwrappedOperation = function
        | WithDamagePolicy(_, operation) -> unwrappedOperation operation
        | operation -> operation

    let rec private allTargetOperations = function
        | Execute op -> [unwrappedOperation op]
        | TargetSequence children -> List.collect allTargetOperations children
        | TargetWhen(_, child) | Attempt(_, child) -> allTargetOperations child
        | TargetChance(_, yes, no) -> allTargetOperations yes @ allTargetOperations no

    let rec allOperations = function
        | ForTargets(_, op) -> [unwrappedOperation op]
        | ForEachTarget(_, child) -> allTargetOperations child
        | Sequence children -> List.collect allOperations children
        | When(_, child) -> allOperations child
        | Choose(_, yes, no) | Chance(_, yes, no) -> allOperations yes @ allOperations no

    type private Work =
        | Whole of Effect
        | OnTarget of targetId: string * TargetEffect
        | OnResolvedTargets of string list * Operation

    let private isAttack = function
        | DealScaledDamage _
        | DealDamage _ | DealCriticalDamage _
        | MarkUnquantifiedHit _ | MarkResponseProtectedHit | MarkCriticalContact _ -> true
        | DealDamageWith(profile, _) -> profile.Kind = AttackDamageKind
        | _ -> false

    // Resolve the deterministic attack selectors against the start state without
    // evaluating damage, consuming randomness, or reading future contacts.
    let resolveSkillTargets state action roles classification effects =
        let context = initial action state [] roles
        let hasAttack = classification = Some AttackSkill || List.exists isAttack (allOperations effects)
        let targetsMatter operation = not hasAttack || isAttack (unwrappedOperation operation)
        let rec deterministic target =
            not target.RandomOrder
            && (match target.Source with
                | ChosenPlus extra -> deterministic extra
                | Self | Allies | OtherAllies | Enemies | Chosen | RoleTarget _ -> true
                | _ -> false)
        let resolve target =
            if deterministic target then
                let wholeTeam =
                    target.Limit.IsNone && target.Filters.IsEmpty &&
                    (target.Source = Enemies || (not hasAttack && (target.Source = Allies || target.Source = OtherAllies)))
                select context target |> Result.toOption
                |> Option.map (fun units -> List.map (fun (unit: BattleUnit) -> unit.Id) units, wholeTeam)
            else None
        let combine parts =
            if List.exists Option.isNone parts then None
            else
                let resolved = List.choose id parts
                Some(resolved |> List.collect fst |> List.distinct, List.exists snd resolved)
        let empty = Some([], false)
        let branch test yes no =
            match condition context test with
            | Ok true -> yes ()
            | Ok false -> no ()
            | Error _ -> None
        let rec targets = function
            | ForTargets(target, op) when targetsMatter op -> resolve target
            | ForEachTarget(target, child) when List.exists targetsMatter (allTargetOperations child) -> resolve target
            | Sequence effects -> effects |> List.map targets |> combine
            | When(test, effect) -> branch test (fun () -> targets effect) (fun () -> empty)
            | Choose(test, yes, no) -> branch test (fun () -> targets yes) (fun () -> targets no)
            | Chance(_, yes, no) ->
                let positive, negative = targets yes, targets no
                if positive = negative then positive else None
            | _ -> empty
        let ids, area = targets effects |> Option.defaultValue ([], false)
        if hasAttack then
            let team = state.Units[action.ActorId].Team
            { ResolvedIds = ids |> List.filter (fun id -> state.Units[id].Team <> team); IsAttack = true; IsArea = area }
        else
            { ResolvedIds = if ids.IsEmpty then action.Choice.Targets else ids
              IsAttack = false; IsArea = area }

    let stepsWithAttackStartRewards isChainOpener advantageRewards weaknessBonuses weaknessModifiers applicationBonus (damagePolicy: DamagePolicy) action effect : EffectStep list =
        let withDamagePolicy explicit policy operation =
            if not explicit && policy = DamagePolicy.standard then operation
            else
                match operation with
                | Strike(id, amount, critical) -> InflictDamage(id, amount, { DamageProfile.attack critical with Policy = policy })
                | InflictDamage(id, amount, profile) -> InflictDamage(id, amount, { profile with Policy = policy })
                | ApplyScaledDamage(id, plan, _) -> ApplyScaledDamage(id, plan, policy)
                | RecordUnquantifiedHit(id, counter, others, _) when explicit -> RecordUnquantifiedHit(id, counter, others, Some policy)
                | RecordCriticalContact(id, counter, others, rate, _) when explicit ->
                    RecordCriticalContact(id, counter, others, rate, Some policy)
                | _ -> operation
        let rec program (context: Context) work =
            EffectProgram(fun runtime state ->
                let policy = defaultArg runtime.Roles.ActionDamagePolicy damagePolicy
                evaluateNext runtime { context with State = state; Roles = runtime.Roles; IsArea = policy.IsArea } work)

        and evaluateNext runtime context work =
            let batch random traces operations continuation =
                { Operations = operations; Random = random; Traces = traces; ApplicationCheck = None; Continue = continuation }

            let continueWith current remaining =
                match remaining with [] -> None | _ -> Some(program current remaining)

            let branch current target probability success failure rest =
                evaluate current probability
                |> Result.bind (fun rate ->
                    BattleRandom.rollAt (site current target "effect") rate current.State.Random |> Result.mapError RandomEvaluationFailed)
                |> Result.map (fun (decision, updated) ->
                    let entry = trace current target current.State.Random.DrawCount updated.DrawCount (ChanceDecided(EffectChance, decision))
                    let next = if decision.Succeeded then success else failure
                    batch updated [ entry ] [] (fun _ -> continueWith current (next :: rest)))

            let execute current ids command random traces rest =
                let startPolicy = current.Roles.ActionDamagePolicy
                let rec resolveBypass = function
                    | WithDamagePolicy(_, child) -> resolveBypass child
                    | DealScaledDamage { DefenseBypass = IgnoreDefenseFor selector } when not (List.isEmpty ids) ->
                        select current selector |> Result.map (List.tryHead >> Option.map _.Id)
                    | _ -> Ok None
                let rec build bypass (target: BattleUnit) policy explicit = function
                    | WithDamagePolicy(patches, child) -> build bypass target (DamagePolicy.apply policy patches) true child
                    | DealScaledDamage ({ DefenseBypass = IgnoreDefenseFor _ } as skill) ->
                        let defense = if bypass = Some target.Id then IgnoreDefense else KeepDefense
                        build bypass target policy explicit (DealScaledDamage { skill with DefenseBypass = defense })
                    | ChangeSlotCooldown(slot, change) ->
                        match runtime.ResolveSkillSlot target slot with
                        | None -> Ok None
                        | Some skill ->
                            let command =
                                match change with
                                | SetSlotCooldown turns -> AssignCooldown(skill, turns)
                                | RaiseSlotCooldown turns -> RaiseCooldown(skill, turns)
                                | LowerSlotCooldown turns -> LowerCooldown(skill, turns)
                                | ClearSlotCooldown -> ClearCooldown skill
                            build bypass target policy explicit command
                    | command -> operation runtime current target command |> Result.map (withDamagePolicy explicit policy >> Some)
                resolveBypass command
                |> Result.bind (fun bypass ->
                    ids |> traverse (fun id -> build bypass current.State.Units[id] (defaultArg startPolicy damagePolicy) startPolicy.IsSome command))
                |> Result.map (fun operations ->
                    batch random traces (List.choose id operations) (fun events ->
                        let next =
                            { current with
                                PreviousTargets = ids
                                PreviousEvents = events
                                ActionEvents = current.ActionEvents @ events }
                        continueWith next rest))

            let startAttack current ids command random traces rest =
                match current.PendingAdvantageRewards with
                | rewards when not (List.isEmpty rewards) && not (List.isEmpty ids) && isAttack (unwrappedOperation command) ->
                    let started = { current with PendingAdvantageRewards = [] }
                    let attacker = current.State.Units[action.ActorId]
                    match ids with
                    | [id] ->
                        let defender = current.State.Units[id]
                        if attacker.Team <> defender.Team &&
                           EffectiveStats.attackElementMultiplier attacker defender = DamageFormula.advantageMultiplier then
                            // Keep the selected target and resume with the updated resources before building damage.
                            Ok(batch random traces rewards (fun _ ->
                                continueWith started (OnResolvedTargets(ids, command) :: rest)))
                        else execute started ids command random traces rest
                    | _ -> execute started ids command random traces rest
                | _ -> execute current ids command random traces rest

            let runWhen current test next rest =
                condition current test |> Result.bind (fun passes ->
                    evaluateNext runtime current (if passes then next :: rest else rest))

            match work with
            | [] -> Ok(batch context.State.Random [] [] (fun _ -> None))
            | Whole effect :: rest ->
                let current = { context with CurrentTarget = None }
                match effect with
                | Sequence children -> evaluateNext runtime current (List.map Whole children @ rest)
                | Choose(test, yes, no) ->
                    condition current test |> Result.bind (fun passes -> evaluateNext runtime current (Whole(if passes then yes else no) :: rest))
                | When(test, effect) -> runWhen current test (Whole effect) rest
                | Chance(probability, success, failure) ->
                    let target = current.Roles.TriggerEvent |> Option.bind _.TargetId
                    branch current target probability (Whole success) (Whole failure) rest
                | ForEachTarget(target, effect) ->
                    selectForExecution current target
                    |> Result.map (fun selection ->
                        let branches = selection.TargetIds |> List.map (fun id -> OnTarget(id, effect))
                        let next =
                            // A multi-target attack has no resource eligibility rule in this contract.
                            if not (List.isEmpty current.PendingAdvantageRewards) && selection.TargetIds.Length > 1
                               && List.exists isAttack (allTargetOperations effect) then
                                { current with PendingAdvantageRewards = [] }
                            else current
                        batch selection.Random selection.Traces [] (fun _ -> continueWith next (branches @ rest)))
                | ForTargets(target, command) ->
                    selectForExecution current target
                    |> Result.bind (fun selection ->
                        startAttack current selection.TargetIds command selection.Random selection.Traces rest)
            | OnResolvedTargets(ids, command) :: rest ->
                execute context ids command context.State.Random [] rest
            | OnTarget(id, effect) :: rest ->
                let target = context.State.Units[id]
                let current = { context with CurrentTarget = Some target }
                let onTarget next = OnTarget(id, next)
                match effect with
                | Execute command -> startAttack current [ id ] command current.State.Random [] rest
                | TargetSequence children -> evaluateNext runtime current (List.map onTarget children @ rest)
                | TargetWhen(test, effect) -> runWhen current test (onTarget effect) rest
                | TargetChance(probability, success, failure) ->
                    branch current (Some id) probability (onTarget success) (onTarget failure) rest
                | Attempt(policy, effect) ->
                    checkApplication runtime current target policy
                    |> Result.map (fun (report, random, traces) ->
                        let remaining = if report.Result = PassedApplication then onTarget effect :: rest else rest
                        { batch random traces [] (fun _ -> continueWith current remaining) with ApplicationCheck = Some report })

        [ fun state events ->
            let roles =
                { TurnActorId = None; OwnerId = action.ActorId; TriggerEvent = None; Status = None; Chain = None; ActionDamagePolicy = None; ParentAction = None; QueuedWeakness = []
                  ActionId = None; TriggerId = None }
            let context =
                { initial action state events roles with
                    ApplicationBonus = applicationBonus; WeaknessBonuses = weaknessBonuses
                    WeaknessModifiers = weaknessModifiers; IsArea = damagePolicy.IsArea
                    PendingAdvantageRewards = advantageRewards; IsChainOpener = isChainOpener }
            [ RunEffectProgram(program context [ Whole effect ]) ] ]

    /// Adapt a data-only skill to the engine's existing action callback.
    let stepsWithWeakness weaknessBonuses weaknessModifiers applicationBonus damagePolicy action effect =
        stepsWithAttackStartRewards false [] weaknessBonuses weaknessModifiers applicationBonus damagePolicy action effect

    let stepsWithBonuses weaknessBonuses = stepsWithWeakness weaknessBonuses []

    let stepsWithPolicies applicationBonus damagePolicy action effect = stepsWithBonuses [] applicationBonus damagePolicy action effect

    let steps action effect = stepsWithPolicies None DamagePolicy.standard action effect
