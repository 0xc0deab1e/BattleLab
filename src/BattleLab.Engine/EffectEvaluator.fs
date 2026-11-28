namespace BattleLab.Engine

open EffectAst

[<RequireQualifiedAccess>]
module EffectEvaluator =
    type private Context =
        { Action: PendingAction
          State: BattleState
          CurrentTarget: BattleUnit option
          PreviousTargets: string list
          PreviousEvents: BattleEvent list
          ActionEvents: BattleEvent list }

    let private initial action state events =
        { Action = action
          State = state
          CurrentTarget = None
          PreviousTargets = []
          PreviousEvents = []
          ActionEvents = events }

    let private stat key (unit: BattleUnit) =
        match key with
        | Hp -> Rational.ofInt unit.Hp
        | MaxHp -> Rational.ofInt unit.MaxHp
        | Gauge -> unit.Gauge
        | Speed -> unit.Speed
        | Attack -> Rational.ofInt unit.Attack

    let private traverse f items =
        let rec loop accumulated remaining =
            match remaining with
            | [] -> Ok(List.rev accumulated)
            | head :: tail ->
                match f head with
                | Error error -> Error error
                | Ok value -> loop (value :: accumulated) tail
        loop [] items

    let private hits context scope =
        let events =
            match scope with
            | PreviousEffect -> context.PreviousEvents
            | CurrentAction -> context.ActionEvents

        events |> List.choose (function Hit(id, damage, hpLost) -> Some(id, damage, hpLost) | _ -> None)

    let private hitTargets context scope =
        hits context scope |> List.map (fun (id, _, _) -> id) |> List.distinct

    let private matchesLife life (unit: BattleUnit) =
        match life with
        | LivingOnly -> not unit.IsDead
        | DeadOnly -> unit.IsDead
        | AnyLifeState -> true

    let private compareValues comparison left right =
        let order = Rational.compare left right
        match comparison with
        | Less -> order < 0
        | LessOrEqual -> order <= 0
        | Equal -> order = 0
        | GreaterOrEqual -> order >= 0
        | Greater -> order > 0
        | NotEqual -> order <> 0

    let rec private select context target =
        let state = context.State
        let actor = state.Units[context.Action.ActorId]
        let candidates =
            match target.Source with
            | Self -> [ actor.Id ]
            | Allies -> state.Order |> List.filter (fun id -> state.Units[id].Team = actor.Team)
            | OtherAllies -> state.Order |> List.filter (fun id -> id <> actor.Id && state.Units[id].Team = actor.Team)
            | Enemies -> state.Order |> List.filter (fun id -> state.Units[id].Team <> actor.Team)
            | Chosen -> context.Action.Choice.Targets
            | PreviousTargets -> context.PreviousTargets
            | HitTargets scope -> hitTargets context scope

        candidates
        |> List.distinct
        |> List.choose (fun id -> Map.tryFind id state.Units)
        |> List.filter (matchesLife target.Life)
        |> traverse (fun unit ->
            allConditions { context with CurrentTarget = Some unit } target.Filters
            |> Result.map (fun included -> if included then Some unit else None))
        |> Result.map (fun choices ->
            let units = List.choose id choices
            let ordered =
                match target.RankBy with
                | None -> units
                | Some(key, direction) ->
                    units
                    |> List.mapi (fun index unit -> index, unit, stat key unit)
                    |> List.sortWith (fun (i, _, left) (j, _, right) ->
                        let order = Rational.compare left right
                        if order = 0 then compare i j
                        elif direction = Highest then -order
                        else order)
                    |> List.map (fun (_, unit, _) -> unit)

            match target.Limit with
            | None -> ordered
            | Some count -> List.truncate (max 0 count) ordered)

    and private allConditions context conditions =
        match conditions with
        | [] -> Ok true
        | test :: rest ->
            condition context test |> Result.bind (fun passes ->
                if passes then allConditions context rest else Ok false)

    and private resolveUnit context reference =
        match reference with
        | Actor -> Ok context.State.Units[context.Action.ActorId]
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

        match value with
        | Number number -> Ok number
        | StatOf(reference, key) -> resolveUnit context reference |> Result.map (stat key)
        | HpRatio reference ->
            resolveUnit context reference
            |> Result.map (fun unit -> Rational.divideByPositive (stat Hp unit) (stat MaxHp unit))
        | TargetCount target -> select context target |> Result.map (List.length >> Rational.ofInt)
        | DistinctHitCount scope -> hitTargets context scope |> List.length |> Rational.ofInt |> Ok
        | HitCount scope -> hits context scope |> List.length |> Rational.ofInt |> Ok
        | TotalDamage scope ->
            hits context scope |> List.sumBy (fun (_, damage, _) -> bigint damage) |> Rational.ofBigInt |> Ok
        | TotalHpLost scope ->
            hits context scope |> List.sumBy (fun (_, _, hpLost) -> bigint hpLost) |> Rational.ofBigInt |> Ok
        | Add(left, right) -> arithmetic left right Rational.add
        | Subtract(left, right) -> arithmetic left right Rational.subtract
        | Multiply(left, right) -> arithmetic left right Rational.multiply
        | Divide(left, right) ->
            evaluatePair context left right |> Result.bind (fun (x, y) ->
                match Rational.tryDivide x y with Some value -> Ok value | None -> Error DivisionByZero)
        | IfValue(test, yes, no) ->
            condition context test |> Result.bind (fun passes -> evaluate context (if passes then yes else no))

    and private condition context test =
        match test with
        | IsAlive reference -> resolveUnit context reference |> Result.map (fun unit -> not unit.IsDead)
        | HasStatus(reference, statusId) ->
            resolveUnit context reference |> Result.map (fun unit -> Map.containsKey statusId unit.Statuses)
        | SkillIs skillId -> Ok(context.Action.Choice.SkillId = skillId)
        | Compare(left, comparison, right) ->
            evaluatePair context left right |> Result.map (fun (x, y) -> compareValues comparison x y)
        | IsEmpty target -> select context target |> Result.map List.isEmpty
        | And(left, right) ->
            condition context left |> Result.bind (fun passes -> if passes then condition context right else Ok false)
        | Or(left, right) ->
            condition context left |> Result.bind (fun passes -> if passes then Ok true else condition context right)
        | Not inner -> condition context inner |> Result.map not

    let private integer context parameter minimum value =
        evaluate context value
        |> Result.bind (fun exact ->
            let truncated = exact.Numerator / exact.Denominator
            if exact.Numerator < 0I || truncated < bigint (minimum: int) || truncated > bigint System.Int32.MaxValue then
                Error(InvalidEffectValue(parameter, exact))
            else Ok(int truncated))

    let private operation context (target: BattleUnit) effect =
        let current = { context with CurrentTarget = Some target }
        let integerValue parameter minimum value build =
            integer current parameter minimum value |> Result.map build

        match effect with
        | DealDamage value -> integerValue "damage" 0 value (fun amount -> Damage(target.Id, amount))
        | RestoreHp value -> integerValue "healing" 0 value (fun amount -> Heal(target.Id, amount))
        | Resurrect value -> integerValue "revival HP" 1 value (fun hp -> Revive(target.Id, hp))
        | ChangeGauge value -> evaluate current value |> Result.map (fun delta -> ModifyGauge(target.Id, delta))
        | AssignGauge value -> evaluate current value |> Result.map (fun gauge -> SetGauge(target.Id, gauge))
        | ExtraTurn -> Ok(GrantExtraTurn target.Id)
        | AddStatus(id, turns, blocksAction, damage) ->
            integer current "status duration" 1 turns
            |> Result.bind (fun duration ->
                integerValue "turn start damage" 0 damage (fun amount ->
                    ApplyStatus(target.Id, id,
                        { RemainingTurns = duration; BlocksAction = blocksAction; TurnStartDamage = amount })))
        | ClearStatus id -> Ok(RemoveStatus(target.Id, id))
        | AssignCooldown(id, turns) ->
            integerValue "cooldown" 0 turns (fun duration -> SetCooldown(target.Id, id, duration))
        | LowerCooldown(id, turns) ->
            integerValue "cooldown reduction" 0 turns (fun duration -> ReduceCooldown(target.Id, id, duration))
        | ClearCooldown id -> Ok(ResetCooldown(target.Id, id))
        | FollowUpSkill(skillId, targets) ->
            select current targets
            |> Result.map (fun units ->
                QueueFollowUp(target.Id, { SkillId = skillId; Targets = List.map (fun unit -> unit.Id) units }))

    /// Evaluate targets in isolation, for example inside BattleRules.ResolveTargets.
    let resolveTargets state action target =
        if Map.containsKey action.ActorId state.Units then
            select (initial action state []) target
            |> Result.map (List.map (fun unit -> unit.Id))
        else Error(UnknownEffectActor action.ActorId)

    /// Adapt a data-only skill to the engine's existing action callback.
    let steps action effect : EffectStep list =
        let rec program (context: Context) effects =
            EffectProgram(fun state -> evaluateNext { context with State = state } effects)

        and evaluateNext context effects =
            match effects with
            | [] -> Ok { Operations = []; Continue = fun _ -> None }
            | Sequence children :: rest -> evaluateNext context (children @ rest)
            | When(test, effect) :: rest ->
                condition context test |> Result.bind (fun passes ->
                    evaluateNext context (if passes then effect :: rest else rest))
            | ForTargets(target, command) :: rest ->
                select context target
                |> Result.bind (fun units ->
                    traverse (fun unit -> operation context unit command) units
                    |> Result.map (fun operations ->
                        { Operations = operations
                          Continue = fun events ->
                              match rest with
                              | [] -> None
                              | _ ->
                                  let next =
                                      { context with
                                          PreviousTargets = List.map (fun unit -> unit.Id) units
                                          PreviousEvents = events
                                          ActionEvents = context.ActionEvents @ events }
                                  Some(program next rest) }))

        [ fun state events -> [ RunEffectProgram(program (initial action state events) [ effect ]) ] ]
