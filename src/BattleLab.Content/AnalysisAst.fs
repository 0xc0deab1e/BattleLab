namespace BattleLab.Content

open BattleLab.Engine

type StatusStackChangePattern =
    { ActorId: string
      StatusId: string
      SourceId: string option
      InstanceId: int64 option
      Before: int option
      After: int option }

[<RequireQualifiedAccess>]
type EventPattern =
    | SkillUsed of actorId: string * skillId: string option * kind: ActionKind option
    | StatusApplied of targetId: string * statusId: string
    | StatusRemoved of targetId: string * statusId: string
    | StatusStacksChanged of StatusStackChangePattern
    | HpChanged of targetId: string
    | BreakEntered of targetId: string
    | BreakRecovered of targetId: string
    | ResolvedDamage
    | UnquantifiedContact

type EventOccurrence = { Pattern: EventPattern; Number: int }

[<RequireQualifiedAccess>]
type EventRange =
    | ThroughCheckpoint
    | BeforeFirst of EventPattern
    | Before of EventOccurrence
    | BeforeOrBattleEnd of EventOccurrence
    | After of EventOccurrence
    | Between of first: EventOccurrence * last: EventOccurrence
    | BetweenOrBattleEnd of first: EventOccurrence * last: EventOccurrence

[<RequireQualifiedAccess>]
type StatusValueSelection =
    | Only
    | Source of actorId: string
    | Instance of instanceId: int64

[<RequireQualifiedAccess>]
type StateValue =
    | Hp of actorId: string
    | Ap of actorId: string
    | Cp of team: TeamId
    | Gauge of actorId: string
    | Cooldown of actorId: string * skillId: string
    | StatusCount of actorId: string * statusId: string
    | StatusCountFrom of actorId: string * statusId: string * sourceId: string
    | StatusStackSum of actorId: string * statusId: string * sourceId: string option
    | StatusValue of actorId: string * statusId: string * selection: StatusValueSelection
    | Stat of actorId: string * ModifierStat

[<RequireQualifiedAccess>]
type DamageParticipant =
    | Actor of string
    | Team of TeamId

[<RequireQualifiedAccess>]
type MetricExpr =
    | Count of EventPattern * EventRange
    | State of StateValue
    | Damage of source: DamageParticipant option * target: DamageParticipant option * range: EventRange

[<RequireQualifiedAccess>]
type CountComparison =
    | Exactly of int
    | AtLeast of int
    | AtMost of int

[<RequireQualifiedAccess>]
type NumericComparison = Equal | Less | LessOrEqual | Greater | GreaterOrEqual

[<RequireQualifiedAccess>]
type ConditionExpr =
    | Occurs of EventPattern
    | Victory of team: TeamId
    | Compare of MetricExpr * CountComparison
    | CompareValues of MetricExpr * NumericComparison * threshold: Rational
    | ActionPrefix of (string * string) list
    | Precedes of first: EventOccurrence * last: EventOccurrence
    | And of ConditionExpr list
    | Or of ConditionExpr list
    | Not of ConditionExpr

[<RequireQualifiedAccess>]
type ObjectiveExpr =
    | Optimize of OptimizationDirection * MetricExpr

[<RequireQualifiedAccess>]
module AnalysisAst =
    let matchesEvent pattern event =
        match pattern, event with
        | EventPattern.SkillUsed(actor, skill, kind), SkillUsed trace ->
            let action = trace.Action
            action.ActorId = actor && Option.forall ((=) action.Choice.SkillId) skill
            && Option.forall ((=) action.Kind) kind
        | EventPattern.StatusApplied(target, status), StatusApplied(id, statusId, _)
        | EventPattern.StatusRemoved(target, status), StatusRemoved(id, statusId, _, _) ->
            target = id && status = statusId
        | EventPattern.StatusStacksChanged expected, StatusStacksChanged(id, status, before, after) ->
            expected.ActorId = id && expected.StatusId = status
            && Option.forall ((=) after.SourceId) expected.SourceId
            && Option.forall ((=) after.InstanceId) expected.InstanceId
            && Option.forall ((=) before.Stacks) expected.Before
            && Option.forall ((=) after.Stacks) expected.After
        | EventPattern.HpChanged target, HpChanged change -> target = change.TargetId
        | EventPattern.BreakEntered target, BreakEntered id
        | EventPattern.BreakRecovered target, BreakRecovered id -> target = id
        | EventPattern.ResolvedDamage, DamageResolved _ -> true
        | EventPattern.UnquantifiedContact, event -> DamageCoverage.isUnquantified event
        | _ -> false

    let private occurrenceIndex occurrence events =
        if occurrence.Number < 1 then invalidArg "occurrence" "Event occurrences start at one"
        events |> Seq.indexed |> Seq.choose (fun (index, event) ->
            if matchesEvent occurrence.Pattern event then Some index else None)
        |> Seq.tryItem (occurrence.Number - 1)

    let private rangeEvents range (context: EvaluationContext) =
        let events = context.Events
        let interval low high =
            events |> Seq.indexed |> Seq.choose (fun (index, event) ->
                if index > low && index < high then Some event else None)
        let at occurrence = occurrenceIndex occurrence events
        let atOrBattleEnd occurrence =
            match at occurrence, context.End with
            | None, Some(PathEnd.BattleFinished (Victory _ | Draw)) -> Some events.Length
            | observed, _ -> observed
        match range with
        | EventRange.ThroughCheckpoint -> Some(List.toSeq events)
        | EventRange.BeforeFirst anchor -> Some(events |> Seq.takeWhile (matchesEvent anchor >> not))
        | EventRange.Before anchor -> at anchor |> Option.map (interval -1)
        | EventRange.BeforeOrBattleEnd anchor -> atOrBattleEnd anchor |> Option.map (interval -1)
        | EventRange.After anchor -> at anchor |> Option.map (fun index -> interval index events.Length)
        | EventRange.Between(first, last) -> Option.map2 interval (at first) (at last)
        | EventRange.BetweenOrBattleEnd(first, last) -> Option.map2 interval (at first) (atOrBattleEnd last)

    let private stateValue (context: EvaluationContext) field =
        let unit actor read = Map.tryFind actor context.State.Units |> Option.map read
        let scalar actor read = unit actor (read >> Rational.ofInt)
        let instances actor status =
            unit actor (fun unit -> Map.tryFind status unit.Statuses |> Option.defaultValue [])
        let fromSource source =
            List.filter (fun (instance: StatusInstance) -> Option.forall ((=) instance.SourceId) source)
        match field with
        // An event boundary retains the last settled state and an event prefix.
        | _ when context.End = Some PathEnd.EventBoundary -> None
        | StateValue.Hp _ when List.exists DamageCoverage.isUnquantified context.Events
                               || List.exists DamageCoverage.isUnquantified context.PriorHistory.Events -> None
        | StateValue.Hp actor -> scalar actor _.Hp
        | StateValue.Ap actor -> scalar actor _.ActionPoints
        | StateValue.Cp team ->
            if context.State.Units |> Map.exists (fun _ unit -> unit.Team = team) then
                Some(defaultArg (Map.tryFind team context.State.TeamChainPoints) 0 |> Rational.ofInt)
            else None
        | StateValue.Gauge actor -> unit actor _.Gauge
        | StateValue.Cooldown(actor, skill) -> scalar actor (fun unit -> defaultArg (Map.tryFind skill unit.Cooldowns) 0)
        | StateValue.StatusCount(actor, status) ->
            instances actor status |> Option.map (List.length >> Rational.ofInt)
        | StateValue.StatusCountFrom(actor, status, source) ->
            instances actor status |> Option.map (fromSource (Some source) >> List.length >> Rational.ofInt)
        | StateValue.StatusStackSum(actor, status, source) ->
            instances actor status
            |> Option.map (fromSource source >> List.sumBy (fun instance -> bigint instance.Stacks))
            |> Option.bind (fun total -> Rational.tryCreate total 1I)
        | StateValue.StatusValue(actor, status, selection) ->
            instances actor status |> Option.bind (fun current ->
                let selected =
                    match selection with
                    | StatusValueSelection.Only -> current
                    | StatusValueSelection.Source source -> fromSource (Some source) current
                    | StatusValueSelection.Instance id -> current |> List.filter (fun instance -> instance.InstanceId = id)
                match selected with [instance] -> Some instance.Value | _ -> None)
        | StateValue.Stat(actor, stat) -> unit actor (fun unit -> EffectiveStats.value context.State unit stat)

    let private damage source target range (context: EvaluationContext) =
        let participants selector =
            match selector with
            | None -> Some(fun _ -> true)
            | Some(DamageParticipant.Actor id) when context.State.Units.ContainsKey id -> Some((=) id)
            | Some(DamageParticipant.Team team) ->
                let ids = context.State.Units |> Map.filter (fun _ unit -> unit.Team = team)
                if ids.IsEmpty then None else Some ids.ContainsKey
            | _ -> None
        let range =
            match range with
            | EventRange.BeforeFirst pattern -> EventRange.Before { Pattern = pattern; Number = 1 }
            | other -> other
        match participants source, participants target, rangeEvents range context with
        | Some from, Some toward, Some events ->
            let mutable hp = 0I
            let mutable known = true
            for event in events do
                match event with
                | DamageResolved result when from result.Context.SourceId && toward result.Context.TargetId ->
                    hp <- hp + bigint result.HpLost
                | UnquantifiedAttackHit(trace, target, _)
                | CriticalAttackContact(trace, target, _, _)
                | PolicyAttackContact(trace, target, _, _, _) when from trace.Action.ActorId && toward target ->
                    known <- false
                | _ -> ()
            if known then Rational.tryCreate hp 1I else None
        | _ -> None

    let tryValue expression (context: EvaluationContext) =
        match expression with
        | MetricExpr.Count(pattern, range) ->
            rangeEvents range context |> Option.map (Seq.filter (matchesEvent pattern) >> Seq.length >> Rational.ofInt)
        | MetricExpr.State field -> stateValue context field
        | MetricExpr.Damage(source, target, range) -> damage source target range context

    let private verdict passed = if passed then Verdict.Yes else Verdict.No

    let private assessVictory team (context: EvaluationContext) =
        if context.End = Some PathEnd.EventBoundary then Verdict.Unknown
        else
            let mutable contacted = Set.empty
            let mutable uncertainSettlement = false
            for event in Seq.append context.PriorHistory.Events context.Events do
                match event with
                | SkillUsed trace when Set.contains trace.Action.ActorId contacted -> uncertainSettlement <- true
                | Died _ | Revived _ when not contacted.IsEmpty -> uncertainSettlement <- true
                | _ ->
                    DamageCoverage.unquantifiedTarget event
                    |> Option.iter (fun target -> contacted <- Set.add target contacted)
            if uncertainSettlement then Verdict.Unknown
            elif contacted.IsEmpty then verdict (context.Outcome = Victory team)
            else
                // Missing HP loss may remove a contacted survivor from the settled roster.
                let living = context.State.Units |> Map.values |> Seq.filter (fun unit -> not unit.IsDead)
                let secure (unit: BattleUnit) = not (Set.contains unit.Id contacted)
                let allies, opponents = living |> Seq.toList |> List.partition (fun unit -> unit.Team = team)
                if allies.IsEmpty || List.exists secure opponents then Verdict.No
                elif opponents.IsEmpty && List.exists secure allies then Verdict.Yes
                else Verdict.Unknown

    let rec private proveActionPrefix expected actions =
        match expected, actions with
        | [], _ -> Some Verdict.Yes
        | _, [] -> None
        | (actor, skill) :: rest, (choice: SearchAction) :: remaining ->
            if actor = choice.ActorId && skill = choice.Choice.SkillId then proveActionPrefix rest remaining
            else Some Verdict.No

    let rec assess expression (context: EvaluationContext) =
        let compareValue metric comparison (threshold: Rational) =
            match tryValue metric context with
            | None -> Verdict.Unknown
            | Some value ->
                let order = compare (value.Numerator * threshold.Denominator) (threshold.Numerator * value.Denominator)
                verdict (
                    match comparison with
                    | NumericComparison.Equal -> order = 0
                    | NumericComparison.Less -> order < 0
                    | NumericComparison.LessOrEqual -> order <= 0
                    | NumericComparison.Greater -> order > 0
                    | NumericComparison.GreaterOrEqual -> order >= 0)
        match expression with
        | ConditionExpr.Victory team -> assessVictory team context
        | ConditionExpr.ActionPrefix expected -> defaultArg (proveActionPrefix expected context.Actions) Verdict.No
        | ConditionExpr.Occurs pattern -> context.Events |> List.exists (matchesEvent pattern) |> verdict
        | ConditionExpr.Precedes(first, last) ->
            match occurrenceIndex first context.Events, occurrenceIndex last context.Events with
            | Some earliest, Some latest -> verdict (earliest < latest)
            | _ -> Verdict.No
        | ConditionExpr.Compare(metric, comparison) ->
            let operator, threshold =
                match comparison with
                | CountComparison.Exactly threshold -> NumericComparison.Equal, threshold
                | CountComparison.AtLeast threshold -> NumericComparison.GreaterOrEqual, threshold
                | CountComparison.AtMost threshold -> NumericComparison.LessOrEqual, threshold
            compareValue metric operator (Rational.ofInt threshold)
        | ConditionExpr.CompareValues(metric, comparison, threshold) -> compareValue metric comparison threshold
        | ConditionExpr.And conditions ->
            conditions |> List.fold (fun answer condition ->
                if answer = Verdict.No then Verdict.No
                else
                    match answer, assess condition context with
                    | _, Verdict.No -> Verdict.No
                    | Verdict.Unknown, _ | _, Verdict.Unknown -> Verdict.Unknown
                    | _ -> Verdict.Yes) Verdict.Yes
        | ConditionExpr.Or conditions ->
            conditions |> List.fold (fun answer condition ->
                if answer = Verdict.Yes then Verdict.Yes
                else
                    match answer, assess condition context with
                    | _, Verdict.Yes -> Verdict.Yes
                    | Verdict.Unknown, _ | _, Verdict.Unknown -> Verdict.Unknown
                    | _ -> Verdict.No) Verdict.No
        | ConditionExpr.Not condition ->
            match assess condition context with
            | Verdict.Yes -> Verdict.No
            | Verdict.No -> Verdict.Yes
            | Verdict.Unknown -> Verdict.Unknown

    /// A proof holds for every extension of this settled checkpoint's event list.
    let rec proveFinal expression (context: EvaluationContext) =
        let proveCount metric range operator threshold =
            let closed =
                match range with
                | EventRange.BeforeFirst pattern -> List.exists (matchesEvent pattern) context.Events
                | EventRange.Before anchor -> (occurrenceIndex anchor context.Events).IsSome
                | EventRange.Between(first, last) ->
                    (occurrenceIndex first context.Events).IsSome && (occurrenceIndex last context.Events).IsSome
                | EventRange.BeforeOrBattleEnd _ | EventRange.BetweenOrBattleEnd _ ->
                    (rangeEvents range context).IsSome
                | _ -> false
            if closed then Some(assess expression context)
            else
                match tryValue metric context with
                | None -> None
                | Some count ->
                    let order = Rational.compare count threshold
                    match operator with
                    | NumericComparison.Equal when order > 0 -> Some Verdict.No
                    | NumericComparison.Less when order >= 0 -> Some Verdict.No
                    | NumericComparison.LessOrEqual when order > 0 -> Some Verdict.No
                    | NumericComparison.Greater when order > 0 -> Some Verdict.Yes
                    | NumericComparison.GreaterOrEqual when order >= 0 -> Some Verdict.Yes
                    | _ -> None
        let combine decisive neutral conditions =
            let rec loop allKnown = function
                | [] -> if allKnown then Some neutral else None
                | condition :: rest ->
                    match proveFinal condition context with
                    | Some value when value = decisive -> Some decisive
                    | Some value when value = neutral -> loop allKnown rest
                    | _ -> loop false rest
            loop true conditions
        match expression with
        | ConditionExpr.ActionPrefix expected -> proveActionPrefix expected context.Actions
        | ConditionExpr.Occurs pattern when List.exists (matchesEvent pattern) context.Events -> Some Verdict.Yes
        | ConditionExpr.Precedes(first, last) ->
            occurrenceIndex last context.Events |> Option.map (fun latest ->
                occurrenceIndex first context.Events |> Option.exists (fun earliest -> earliest < latest) |> verdict)
        | ConditionExpr.Compare((MetricExpr.Count(_, range) as metric), comparison) ->
            let operator, threshold =
                match comparison with
                | CountComparison.Exactly limit -> NumericComparison.Equal, limit
                | CountComparison.AtLeast limit -> NumericComparison.GreaterOrEqual, limit
                | CountComparison.AtMost limit -> NumericComparison.LessOrEqual, limit
            proveCount metric range operator (Rational.ofInt threshold)
        | ConditionExpr.CompareValues((MetricExpr.Count(_, range) as metric), operator, threshold) ->
            proveCount metric range operator threshold
        | ConditionExpr.And conditions -> combine Verdict.No Verdict.Yes conditions
        | ConditionExpr.Or conditions -> combine Verdict.Yes Verdict.No conditions
        | ConditionExpr.Not condition ->
            proveFinal condition context |> Option.map (function
                | Verdict.Yes -> Verdict.No | Verdict.No -> Verdict.Yes | Verdict.Unknown -> Verdict.Unknown)
        | _ -> None

    let canProveFinal expression =
        let rec possible = function
            | ConditionExpr.Occurs _ -> true, false
            | ConditionExpr.Precedes _ | ConditionExpr.ActionPrefix _
            | ConditionExpr.Compare(MetricExpr.Count _, _)
            | ConditionExpr.CompareValues(MetricExpr.Count _, _, _) -> true, true
            | ConditionExpr.And operands ->
                let children = List.map possible operands
                List.forall fst children, List.exists snd children
            | ConditionExpr.Or operands ->
                let children = List.map possible operands
                List.exists fst children, List.forall snd children
            | ConditionExpr.Not operand -> let yes, no = possible operand in no, yes
            | _ -> false, false
        let yes, no = possible expression
        yes || no

    let toPredicate expression : Predicate = fun context -> assess expression context = Verdict.Yes

    let toMetric expression : Metric =
        let scale = pown 10I 27
        fun context ->
            match tryValue expression context with
            | None -> invalidOp "Metric is unavailable at this checkpoint; use metricAvailable as an eligibility constraint"
            | Some value ->
                let whole = value.Numerator / value.Denominator
                let remainder = value.Numerator % value.Denominator
                decimal whole + decimal (remainder * scale / value.Denominator) / decimal scale

    let toConstraint scope inWindow expression : Constraint =
        { Scope = scope; InWindow = inWindow; Predicate = toPredicate expression }

    let toObjective (ObjectiveExpr.Optimize(direction, metric)) : Objective =
        { Metric = toMetric metric; Direction = direction }

    let metricAvailable expression : Constraint =
        { Scope = EvaluationScope.Final; InWindow = fun _ -> true
          Predicate = fun context -> (tryValue expression context).IsSome }

    let assessHistory scope inWindow expression (history: SearchHistory) =
        let evaluate point = assess expression point, Some { Path = history.Path; At = point }
        match scope with
        | EvaluationScope.Final ->
            let point = Analysis.finalContext history
            if inWindow point then evaluate point else Verdict.No, None
        | EvaluationScope.Ever | EvaluationScope.Always ->
            let decisive = if scope = EvaluationScope.Always then Verdict.No else Verdict.Yes
            let points = Analysis.checkpoints history |> Seq.filter inWindow
            use candidates = points.GetEnumerator()
            let mutable result = Verdict.No, None
            let mutable found = false
            while not found && candidates.MoveNext() do
                let answer, point = evaluate candidates.Current
                found <- answer = decisive
                if found || fst result <> Verdict.Unknown then result <- answer, point
            result

    let findUsing settings retainMatches scope inWindow expression limits start =
        Analysis.findAssessed settings retainMatches (assessHistory scope inWindow expression) limits start

    let checkpointAfterIn occurrence (checkpoints: seq<EvaluationContext>) =
        checkpoints |> Seq.tryFind (fun context -> (occurrenceIndex occurrence context.Events).IsSome)

    let checkpointAfter occurrence history = checkpointAfterIn occurrence (Analysis.checkpoints history)
