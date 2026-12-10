namespace BattleLab.Engine

type internal DamageResolution =
    { Result: DamageResult
      Shields: ShieldAbsorption list }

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
        | AbsorbWithStatusValue -> rule.Scope = Incoming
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
            | DamageFromHolderAlly ->
                state.Units |> Map.tryFind context.SourceId
                |> Option.exists (fun source -> source.Team = state.Units[instance.HolderId].Team)
            | DamageBasisIs basis -> context.Basis = basis
            | DamageIsAttackHit expected -> context.Profile.IsAttackHit = expected
            | DamageIsCritical expected -> context.Profile.IsCritical = expected
            | DamageIsArea expected -> context.Profile.Policy.IsArea = expected
            | DamageAtLeast threshold -> amount >= threshold
            | AllDamageConditions conditions -> List.forall matches conditions
        matches

    let private rulesFor (state: BattleState) (target: BattleUnit) =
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
                        if inScope then Some(order, instance, index, rule) else None))
                |> Seq.toList)
        |> List.concat
        |> List.sortBy (fun (order, instance, index, rule) -> -(int64 rule.Priority), order, instance.InstanceId, index)
        |> List.map (fun (_, instance, _, rule) -> instance, rule)

    let isInvulnerable state target =
        rulesFor state target
        |> List.exists (fun (_, rule) ->
            rule.Scope = Incoming && rule.Condition = AnyDamage && rule.Intervention = BlockDamage)

    let normalizeStatusValue (definition: StatusPolicy) (value: Rational) =
        if definition.Interceptors |> List.exists (fun rule -> rule.Intervention = AbsorbWithStatusValue) then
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

    let private resolveOne (state: BattleState) (target: BattleUnit) (context: DamageContext) =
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
        let hpAttempted, _, absorbed =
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
                | _ -> amount, unit, absorptions) (available - shared, target, [])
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
              Blocked = blocked
              Shared = shared
              SharedWith = share |> Option.map fst
              Absorbed = available - shared - hpAttempted
              HpAttempted = hpAttempted
              HpFloor = floor
              Limited = if floor > 0 then excess else 0
              HpLost = lost
              Overkill = if floor = 0 then excess else 0
              HpBefore = target.Hp
              HpAfter = hp }
        { Result = result; Shields = List.rev absorbed }

    /// One root and at most one transfer. A transferred hit can be blocked or absorbed, but cannot transfer again.
    let resolve (state: BattleState) (context: DamageContext) =
        match Map.tryFind context.TargetId state.Units with
        | Some target when not target.IsDead && context.Requested >= 0 && context.CurrentAmount >= 0 ->
            let main = resolveOne state target context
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
                [ main; resolveOne changed changed.Units[receiver] child ]
            | None -> [ main ]
        | _ -> []
