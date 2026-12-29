namespace BattleLab.Engine

type internal DamageResolution =
    { Result: DamageResult
      Shields: ShieldAbsorption list
      BudgetSpend: (DamageBudgetPolicy * int) list }

[<RequireQualifiedAccess>]
module internal Damage =
    let private zero = Rational.ofInt 0

    let private integer amount =
        int (max 0I (min (bigint System.Int32.MaxValue) amount))

    let private scale (amount: int) (factor: Rational) =
        integer (bigint amount * factor.Numerator / factor.Denominator)

    let valid (rule: DamageInterceptor) =
        match rule.Intervention with
        | ScaleDamage factor -> Rational.compare factor zero >= 0
        | ShareDamage factor | ShareDamageByMaxHp factor ->
            Rational.compare factor zero >= 0 && Rational.compare factor (Rational.ofInt 1) <= 0
            && rule.Scope = OtherAllyIncoming
        | RetainHp floor -> floor >= 0
        | CapIncomingRequest maximum -> maximum >= 0 && rule.Scope = Incoming
        | AbsorbWithStatusValue -> rule.Scope = Incoming
        | SharedTurnBudget policy ->
            rule.Scope = Incoming && policy.MaxHpFraction.Numerator >= 0I
            && policy.MaxHpFraction.Numerator <= policy.MaxHpFraction.Denominator
            && not policy.CappedKinds.IsEmpty
        | _ -> true

    let private condition (state: BattleState) (target: BattleUnit) (context: DamageContext) (instance: StatusInstance) amount =
        let rec matches = function
            | AnyDamage -> true
            | DamageKindIs kind -> context.Profile.Kind = kind
            | DamageSourceElementIs element ->
                state.Units |> Map.tryFind context.SourceId |> Option.exists (fun source -> source.EffectiveElement = element)
            | DamageTargetElementIs element -> target.EffectiveElement = element
            | DamageDotFamilyIs family -> context.Profile.DotFamily = Some family
            | DamageFromStatusSource -> context.SourceId = instance.SourceId
            | HolderIsOnlyLivingBattleType kind ->
                let holder = state.Units[instance.HolderId]
                holder.BattleType = Some kind
                && not (state.Units |> Map.exists (fun id ally ->
                    id <> holder.Id && ally.Team = holder.Team && not ally.IsDead && ally.BattleType = Some kind))
            | DamageFromHolderAlly ->
                state.Units |> Map.tryFind context.SourceId
                |> Option.exists (fun source -> source.Team = state.Units[instance.HolderId].Team)
            | DamageBasisIs basis -> context.Basis = basis
            | DamageFromChain expected ->
                let chain = context.Origin |> Option.exists (fun trace -> trace.IsChainOpener || trace.Action.Kind = ChainMember)
                chain = expected
            | DamageHasAction expected -> context.Origin.IsSome = expected
            | DamageIsAttackHit expected -> context.Profile.IsAttackHit = expected
            | DamageIsCritical expected -> context.Profile.IsCritical = expected
            | DamageIsArea expected -> context.Profile.Policy.IsArea = expected
            | DamageAtLeast threshold -> amount >= threshold
            | AllDamageConditions conditions -> List.forall matches conditions
        matches

    let private rulesFor (state: BattleState) (target: BattleUnit) =
        let survivalBlocked = SurvivalReception.blocked target
        state.Order
        |> List.mapi (fun order id ->
            let owner = state.Units[id]
            if owner.IsDead then []
            else
                owner.Statuses
                |> StatusInstance.all
                |> Seq.collect (fun instance ->
                    instance.Definition.Interceptors
                    |> List.mapi (fun index rule -> index, rule)
                    |> List.choose (fun (index, rule) ->
                        let inScope =
                            match rule.Scope with
                            | Incoming -> id = target.Id
                            | OtherAllyIncoming -> id <> target.Id && owner.Team = target.Team
                            | EnemyIncoming -> owner.Team <> target.Team
                        if inScope && not (survivalBlocked && SurvivalReception.protectsHp rule.Intervention) then
                            Some(order, instance, index, rule)
                        else None))
                |> Seq.toList)
        |> List.concat
        |> List.sortBy (fun (order, instance, index, rule) -> -(int64 rule.Priority), order, instance.InstanceId, index)
        |> List.map (fun (_, instance, _, rule) -> instance, rule)

    let isInvulnerable state target =
        rulesFor state target
        |> List.exists (fun (_, rule) ->
            rule.Scope = Incoming && rule.Condition = AnyDamage && rule.Intervention = BlockDamage)

    let normalizeStatusValue (definition: StatusPolicy) (value: Rational) =
        if definition.UsesAttackContactCharges then
            if value.Denominator = 1I && value.Numerator > 0I && value.Numerator <= bigint System.Int32.MaxValue then Some value
            else None
        elif definition.Interceptors |> List.exists (fun rule -> rule.Intervention = AbsorbWithStatusValue) then
            let capacity = value.Numerator / value.Denominator
            if capacity > 0I then Some(Rational.ofBigInt capacity) else None
        else Some value

    let private changeShield (unit: BattleUnit) (instance: StatusInstance) remaining =
        let key = instance.Definition.Id
        let instances =
            unit.Statuses[key]
            |> List.choose (fun active ->
                if active.InstanceId <> instance.InstanceId then Some active
                elif remaining = zero then None
                else Some { active with Value = remaining })
        let statuses = if List.isEmpty instances then Map.remove key unit.Statuses else Map.add key instances unit.Statuses
        { unit with Statuses = statuses }

    let applyChanges (resolved: DamageResolution) (latest: BattleUnit) =
        let shielded =
            resolved.Shields |> List.fold (fun unit shield ->
                match StatusInstance.tryFind shield.Instance unit.Statuses with
                | Some active -> changeShield unit active shield.Remaining
                | None -> unit) latest
        { shielded with Hp = resolved.Result.HpAfter }

    let private resolveOne used (state: BattleState) (target: BattleUnit) (context: DamageContext) =
        let rules = rulesFor state target
        let modified, stopped =
            rules
            |> List.fold (fun (amount, blocked) (instance, rule) ->
                if blocked || not (condition state target context instance amount rule.Condition) then amount, blocked
                else
                    match rule.Intervention with
                    | AddDamage delta -> integer (bigint amount + bigint delta), false
                    | ScaleDamage factor -> scale amount factor, false
                    | BlockDamage -> amount, true
                    | _ -> amount, false) (context.CurrentAmount, false)
        let blocked = if stopped then modified else 0
        let available = modified - blocked
        let share =
            if stopped || context.Transfer.IsSome || context.Profile.Kind = SharedDamage then None
            else
                let candidates =
                    rules |> List.choose (fun (instance, rule) ->
                        let offer ranked factor =
                            let owner = state.Units[instance.HolderId]
                            let amount = scale available factor
                            if owner.Hp > 0 && amount > 0 then Some(owner, amount, ranked) else None
                        if not (condition state target context instance available rule.Condition) then None
                        else
                            match rule.Intervention with
                            | ShareDamage factor -> offer false factor
                            | ShareDamageByMaxHp factor -> offer true factor
                            | _ -> None)
                let ranked =
                    if candidates |> List.exists (fun (_, _, ranked) -> ranked) then
                        candidates |> List.sortBy (fun (owner, _, _) -> -owner.MaxHp, List.findIndex ((=) owner.Id) state.Order)
                    else candidates
                ranked |> List.tryHead |> Option.map (fun (owner, amount, _) -> owner.Id, amount)
        let shared = share |> Option.map snd |> Option.defaultValue 0
        let receiving = available - shared
        let budgets =
            rules |> List.choose (fun (instance, rule) ->
                match rule.Intervention with
                | SharedTurnBudget policy when condition state target context instance receiving rule.Condition -> Some policy
                | _ -> None) |> List.distinct
        let spentByPolicy = Map.tryFind target.Id used |> Option.defaultValue []
        let cap basis amount =
            budgets |> List.fold (fun current policy ->
                if policy.Basis = basis && policy.CappedKinds.Contains context.Profile.Kind then
                    let spent = spentByPolicy |> List.tryPick (fun (existing, total) -> if existing = policy then Some total else None)
                                |> Option.defaultValue 0
                    min current (max 0 (scale target.MaxHp policy.MaxHpFraction - spent))
                else current) amount
        let requestCapped =
            rules |> List.fold (fun current (instance, rule) ->
                match rule.Intervention with
                | CapIncomingRequest maximum when current > maximum && condition state target context instance current rule.Condition ->
                    maximum
                | _ -> current) receiving
        let shieldInput = cap HpLossAndShield requestCapped
        let afterShield, _, absorptions =
            rules
            |> List.fold (fun (amount, unit, absorptions) (binding, rule) ->
                match rule.Intervention with
                | AbsorbWithStatusValue when amount > 0 && condition state target context binding amount rule.Condition ->
                    match StatusInstance.tryFind binding unit.Statuses with
                    | Some instance ->
                        let capacity = integer (instance.Value.Numerator / instance.Value.Denominator)
                        let used = min amount capacity
                        if used = 0 then amount, unit, absorptions
                        else
                            let remaining = Rational.subtract instance.Value (Rational.ofInt used)
                            let absorption = { Instance = instance; Amount = used; Remaining = remaining }
                            amount - used, changeShield unit instance remaining, absorption :: absorptions
                    | None -> amount, unit, absorptions
                | _ -> amount, unit, absorptions) (shieldInput, target, [])
        let absorbed = shieldInput - afterShield
        let hpAttempted = cap HpLoss afterShield
        let budgetBlocked = (receiving - shieldInput) + (afterShield - hpAttempted)
        let floor =
            rules |> List.fold (fun floor (instance, rule) ->
                match rule.Intervention with
                | RetainHp minimum when condition state target context instance hpAttempted rule.Condition -> max floor minimum
                | _ -> floor) (if context.Profile.CanKill then 0 else 1)
        let capacity = max 0 (target.Hp - floor)
        let lost = min hpAttempted capacity
        let excess = hpAttempted - lost
        let hp = target.Hp - lost
        let result =
            { Context = { context with CurrentAmount = hpAttempted }
              Modified = modified
              Blocked = blocked + budgetBlocked
              Shared = shared
              SharedWith = share |> Option.map fst
              Absorbed = absorbed
              HpAttempted = hpAttempted
              HpFloor = floor
              Limited = if floor > 0 then excess else 0
              HpLost = lost
              Overkill = if floor = 0 then excess else 0
              HpBefore = target.Hp
              HpAfter = hp }
        let spend =
            budgets |> List.choose (fun policy ->
                let amount = if policy.Basis = HpLossAndShield then lost + absorbed else lost
                if amount > 0 && policy.ConsumingKinds.Contains context.Profile.Kind then Some(policy, amount)
                else None)
        { Result = result; Shields = List.rev absorptions; BudgetSpend = spend }

    /// One root and at most one transfer. A transferred hit can be blocked or absorbed, but cannot transfer again.
    let resolve used (state: BattleState) (context: DamageContext) =
        match Map.tryFind context.TargetId state.Units with
        | Some target when not target.IsDead && context.Requested >= 0 && context.CurrentAmount >= 0 ->
            let main = resolveOne used state target context
            match main.Result.SharedWith with
            | Some receiver ->
                let amount = main.Result.Shared
                let child =
                    { context with
                        Id = { context.Id with Index = context.Id.Index + 1L }
                        TargetId = receiver
                        Profile = { DamageProfile.additional with Kind = SharedDamage; CanKill = false }
                        Basis = SharedAllocation
                        ResolvedElementMultiplier = None
                        Requested = amount
                        CurrentAmount = amount
                        Transfer = Some { ParentId = context.Id; FromTargetId = target.Id } }
                let changed = { state with Units = Map.add target.Id (applyChanges main target) state.Units }
                [ main; resolveOne used changed changed.Units[receiver] child ]
            | None -> [ main ]
        | _ -> []
