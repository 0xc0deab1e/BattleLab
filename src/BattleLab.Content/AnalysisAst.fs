namespace BattleLab.Content

open BattleLab.Engine

[<RequireQualifiedAccess>]
type EventPattern =
    | SkillUsed of actorId: string * skillId: string option * kind: ActionKind option
    | StatusApplied of targetId: string * statusId: string
    | StatusRemoved of targetId: string * statusId: string
    | UnquantifiedContact

[<RequireQualifiedAccess>]
type EventRange =
    | ThroughCheckpoint
    | BeforeFirst of EventPattern

[<RequireQualifiedAccess>]
type MetricExpr =
    | Count of EventPattern * EventRange

[<RequireQualifiedAccess>]
type CountComparison =
    | Exactly of int
    | AtLeast of int
    | AtMost of int

[<RequireQualifiedAccess>]
type ConditionExpr =
    | Occurs of EventPattern
    | Compare of MetricExpr * CountComparison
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
        | EventPattern.UnquantifiedContact, event -> DamageCoverage.isUnquantified event
        | _ -> false

    let private count (MetricExpr.Count(pattern, range)) events =
        let included =
            match range with
            | EventRange.ThroughCheckpoint -> List.toSeq events
            | EventRange.BeforeFirst anchor -> events |> Seq.takeWhile (matchesEvent anchor >> not)
        included |> Seq.filter (matchesEvent pattern) |> Seq.length

    let rec private test events = function
        | ConditionExpr.Occurs pattern -> List.exists (matchesEvent pattern) events
        | ConditionExpr.Compare(metric, comparison) ->
            let observed = count metric events
            match comparison with
            | CountComparison.Exactly threshold -> observed = threshold
            | CountComparison.AtLeast threshold -> observed >= threshold
            | CountComparison.AtMost threshold -> observed <= threshold
        | ConditionExpr.And conditions -> List.forall (test events) conditions
        | ConditionExpr.Or conditions -> List.exists (test events) conditions
        | ConditionExpr.Not condition -> not (test events condition)

    let toPredicate expression : Predicate = fun context -> test context.Events expression

    let toMetric expression : Metric = fun context -> decimal (count expression context.Events)

    let toConstraint scope inWindow expression : Constraint =
        { Scope = scope; InWindow = inWindow; Predicate = toPredicate expression }

    let toObjective (ObjectiveExpr.Optimize(direction, metric)) : Objective =
        { Metric = toMetric metric; Direction = direction }
