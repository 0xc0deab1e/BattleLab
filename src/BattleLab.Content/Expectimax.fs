namespace BattleLab.Content

open System
open System.Collections.Generic
open BattleLab.Engine

[<RequireQualifiedAccess>]
type ExpectimaxPurpose =
    | GoalProbability
    | Metric of objective: Objective * policyRejected: decimal * constraintExcluded: decimal * range: (decimal * decimal) option

type ExpectimaxRequest =
    { Settings: SearchSettings
      Optimize: PolicyScope
      Other: PolicyContext -> ActionChoice option
      Limits: SearchLimits
      Budget: ExactLimits
      Goal: Constraint
      Constraints: Constraint list
      Purpose: ExpectimaxPurpose }

type ValueBounds =
    { Lower: Rational option
      Upper: Rational option }

type ExpectimaxNode =
    { Bounds: ValueBounds
      SelectedValue: Rational option
      IsFullyEvaluated: bool
      IsProven: bool
      Step: ExpectimaxStep }

and [<RequireQualifiedAccess>] ExpectimaxStep =
    | Terminal of ExactLeaf
    | Chance of ProbabilityRequest * (ProbabilityOutcome * Rational * ExpectimaxNode) list
    | Decision of ExpectimaxDecision

and ExpectimaxDecision =
    { State: BattleState
      Turn: BattleTurn
      Prior: SearchPriorHistory
      History: SearchPriorHistory
      Route: ExactStep list
      Optimized: bool
      Candidates: (ActionChoice * ExpectimaxNode) list
      Selected: ActionChoice
      Tied: ActionChoice list
      IsChoiceProven: bool }

type PolicyEvaluation =
    { Expectation: Rational option
      Scores: (decimal * Rational) list
      Success: Rational
      Failure: Rational
      Rejected: Rational
      Excluded: Rational
      Unexplored: Rational
      Error: Rational
      Leaves: ExactLeaf list }

type ExpectimaxReport =
    { Root: ExpectimaxNode
      FirstDecisions: ExpectimaxDecision list
      FirstOptimizedDecisions: ExpectimaxDecision list
      Selected: PolicyEvaluation
      Statistics: ExactReport
      Request: ExpectimaxRequest }
    member report.IsProvenOptimal = report.Root.IsProven
    member report.ExplorationComplete = report.Root.IsFullyEvaluated

type ExpectimaxSweep =
    { Candidates: (InputVariable * decimal list) list
      TotalCombinations: bigint
      Combinations: (decimal list * Result<ExpectimaxReport, string>) list
      Untested: seq<decimal list> }

[<RequireQualifiedAccess>]
module Expectimax =
    type private Recorded =
        | Terminal of ExactLeaf
        | Chance of ProbabilityRequest
        | Decision of PolicyContext * ActionChoice list

    let private zero = Rational.ofInt 0
    let private one = Rational.ofInt 1
    let private add = Rational.add
    let private mul = Rational.multiply

    let private purpose = function
        | ExpectimaxPurpose.GoalProbability ->
            (fun (_: EvaluationContext) -> 0m), OptimizationDirection.Maximize, 0m, 0m, Some(0m, 1m)
        | ExpectimaxPurpose.Metric(objective, rejected, excluded, range) ->
            objective.Metric, objective.Direction, rejected, excluded, range

    let private score kind disposition =
        let _, _, rejected, excluded, _ = purpose kind
        match disposition with
        | ExactDisposition.Succeeded value -> Some(match kind with ExpectimaxPurpose.GoalProbability -> 1m | _ -> value)
        | ExactDisposition.Failed value -> Some(match kind with ExpectimaxPurpose.GoalProbability -> 0m | _ -> value)
        | ExactDisposition.PolicyRejected -> Some rejected
        | ExactDisposition.ConstraintExcluded -> Some excluded
        | ExactDisposition.Unexplored _ | ExactDisposition.ExecutionError _ -> None

    let private exactRequest request mode =
        let metric, _, _, _, _ = purpose request.Purpose
        { Settings = request.Settings; Mode = mode; Limits = request.Limits; Budget = request.Budget
          Goal = request.Goal; Constraints = request.Constraints; Metric = metric; RetainLeaves = true }

    let private evaluate kind leaves =
        let mutable success, failure, rejected, excluded, unexplored, error = zero, zero, zero, zero, zero, zero
        let mutable scores = Map.empty<decimal, Rational>
        let mutable weighted = zero
        for (leaf: ExactLeaf) in leaves do
            let weight = leaf.Weight
            match leaf.Disposition with
            | ExactDisposition.Succeeded _ -> success <- add success weight
            | ExactDisposition.Failed _ -> failure <- add failure weight
            | ExactDisposition.PolicyRejected -> rejected <- add rejected weight
            | ExactDisposition.ConstraintExcluded -> excluded <- add excluded weight
            | ExactDisposition.Unexplored _ -> unexplored <- add unexplored weight
            | ExactDisposition.ExecutionError _ -> error <- add error weight

            score kind leaf.Disposition |> Option.iter (fun value ->
                scores <- scores |> Map.change value (fun mass -> Some(add (defaultArg mass zero) weight))
                weighted <- add weighted (mul weight (Rational.ofDecimal value)))
        { Expectation = if unexplored = zero && error = zero then Some weighted else None
          Scores = Map.toList scores; Success = success; Failure = failure; Rejected = rejected; Excluded = excluded
          Unexplored = unexplored; Error = error; Leaves = leaves }

    let private selectedChild (decision: ExpectimaxDecision) =
        decision.Candidates |> List.find (fst >> (=) decision.Selected) |> snd

    let private selectedLeaves root =
        let pending = Stack<Rational * ExpectimaxNode>()
        let leaves = ResizeArray<ExactLeaf>()
        pending.Push(one, root)
        while pending.Count > 0 do
            let weight, node = pending.Pop()
            match node.Step with
            | ExpectimaxStep.Terminal leaf -> leaves.Add { leaf with Weight = weight }
            | ExpectimaxStep.Chance(_, outcomes) ->
                for _, rate, child in List.rev outcomes do pending.Push(mul weight rate, child)
            | ExpectimaxStep.Decision decision -> pending.Push(weight, selectedChild decision)
        List.ofSeq leaves

    let private firstDecisions optimized root =
        let pending = Stack<ExpectimaxNode>()
        let decisions = ResizeArray<ExpectimaxDecision>()
        pending.Push root
        while pending.Count > 0 do
            match pending.Pop().Step with
            | ExpectimaxStep.Terminal _ -> ()
            | ExpectimaxStep.Chance(_, outcomes) ->
                for _, _, child in List.rev outcomes do pending.Push child
            | ExpectimaxStep.Decision point when not optimized || point.Optimized -> decisions.Add point
            | ExpectimaxStep.Decision point -> pending.Push(selectedChild point)
        List.ofSeq decisions

    let private extrema choose = function
        | [] -> None
        | first :: rest ->
            Some(List.fold (fun best value -> if choose (Rational.compare value best) then value else best) first rest)

    let private combine options aggregate =
        if List.forall Option.isSome options then List.choose id options |> aggregate
        else None

    let run (request: ExpectimaxRequest) (scenario: Scenario) =
        let _, direction, rejected, excluded, range = purpose request.Purpose
        let greater = direction = OptimizationDirection.Maximize
        let allowed value = range |> Option.forall (fun (low, high) -> low <= value && value <= high)
        let participants = scenario.Units |> List.map (fun unit -> unit.Input.Participant)
        let validTarget =
            match request.Optimize with
            | PolicyScope.Battle -> true
            | PolicyScope.Actor id -> participants |> List.exists (fun participant -> participant.Combatant.Id = id)
            | PolicyScope.Team team -> participants |> List.exists (fun participant -> participant.Team = team)
        if not validTarget then Error "Unknown optimization actor or team."
        elif not (allowed rejected && allowed excluded) then Error "Invalid objective range or penalty outside the range."
        else
            let records = ResizeArray<ExactStep list * Recorded>()
            let targeted (context: PolicyContext) = ActionPolicy.inScope request.Optimize context.State context.Turn.ActorId
            let observe: ExactObserver =
                { SelectFor = fun context -> if targeted context then None else Some request.Other
                  Decision = fun route context choices -> records.Add(route, Decision(context, choices))
                  Chance = fun route point -> records.Add(route, Chance point)
                  Leaf = fun leaf -> records.Add(leaf.Route, Terminal leaf) }
            ExactAnalysis.observe observe (exactRequest request ExactMode.AllChoices) scenario
            |> Result.bind (fun statistics ->
                let budget =
                    if statistics.NodeLimitReached then ExactCutoff.Nodes
                    else ExactCutoff.Attempts
                let unknown =
                    { Lower = range |> Option.map (fst >> Rational.ofDecimal)
                      Upper = range |> Option.map (snd >> Rational.ofDecimal) }
                let built = Dictionary<ExactStep list, ExpectimaxNode>()
                let mutable invalidValue = None

                let terminal (leaf: ExactLeaf) =
                    let value = score request.Purpose leaf.Disposition
                    value |> Option.iter (fun measured -> if not (allowed measured) then invalidValue <- Some measured)
                    let value = Option.map Rational.ofDecimal value
                    { Bounds = if value.IsSome then { Lower = value; Upper = value } else unknown
                      SelectedValue = value; IsFullyEvaluated = value.IsSome
                      IsProven = value.IsSome; Step = ExpectimaxStep.Terminal leaf }

                let lookup key =
                    match built.TryGetValue key with
                    | true, node -> node
                    | _ -> terminal { Route = key; Weight = zero; History = None; Disposition = ExactDisposition.Unexplored budget }

                let better order = if greater then order > 0 else order < 0
                let maxOrMin = extrema better
                let find range get = range |> List.map (fun (_, (node: ExpectimaxNode)) -> get node.Bounds)
                let weighted outcomes get =
                    let terms = outcomes |> List.map (fun (_, weight, child) -> get child |> Option.map (mul weight))
                    combine terms (List.fold add zero >> Some)

                for index = records.Count - 1 downto 0 do
                    let route, item = records[index]
                    let node =
                        match item with
                        | Terminal leaf -> terminal leaf
                        | Chance point ->
                            let outcomes =
                                ProbabilityRequest.outcomes point |> List.map (fun (outcome, weight) ->
                                    let answer = { Request = point; Outcome = outcome }
                                    outcome, weight, lookup (route @ [ExactStep.Random(answer, weight)]))
                            { Bounds = { Lower = weighted outcomes (fun node -> node.Bounds.Lower)
                                         Upper = weighted outcomes (fun node -> node.Bounds.Upper) }
                              SelectedValue = weighted outcomes _.SelectedValue
                              IsFullyEvaluated = outcomes |> List.forall (fun (_, _, child) -> child.IsFullyEvaluated)
                              IsProven = outcomes |> List.forall (fun (_, _, child) -> child.IsProven)
                              Step = ExpectimaxStep.Chance(point, outcomes) }
                        | Decision(context, choices) ->
                            let candidates =
                                choices |> List.map (fun choice ->
                                    choice, lookup (route @ [ExactStep.Action { ActorId = context.Turn.ActorId; Choice = choice }]))
                            let conservative (node: ExpectimaxNode) = if greater then node.Bounds.Lower else node.Bounds.Upper
                            let prefer ((_, best) as incumbent: ActionChoice * ExpectimaxNode) ((_, next) as candidate) =
                                match conservative best, conservative next with
                                | None, Some _ -> candidate
                                | Some bestValue, Some nextValue ->
                                    let order = Rational.compare nextValue bestValue
                                    if better order || (order = 0 && next.IsProven && not best.IsProven) then candidate
                                    else incumbent
                                | _ -> incumbent
                            let chosen, selected = List.fold prefer candidates.Head candidates.Tail
                            let bounds =
                                let lower = find candidates _.Lower
                                let upper = find candidates _.Upper
                                if greater then { Lower = List.choose id lower |> maxOrMin; Upper = combine upper maxOrMin }
                                else { Lower = combine lower maxOrMin; Upper = List.choose id upper |> maxOrMin }
                            let firstProven =
                                candidates |> List.forall (fun (choice, child) ->
                                    if choice = chosen then true
                                    else
                                        let rival = if greater then child.Bounds.Upper else child.Bounds.Lower
                                        match conservative selected, rival with
                                        | Some mine, Some theirs -> not (better (Rational.compare theirs mine))
                                        | _ -> false)
                            let tied =
                                match selected.Bounds with
                                | { Lower = Some lower; Upper = Some upper } when firstProven && lower = upper ->
                                    candidates |> List.choose (fun (choice, child) ->
                                        if child.Bounds.Lower = Some lower && child.Bounds.Upper = Some upper then Some choice else None)
                                | _ -> []
                            { Bounds = bounds; SelectedValue = selected.SelectedValue
                              IsFullyEvaluated = candidates |> List.forall (snd >> _.IsFullyEvaluated)
                              IsProven = firstProven && selected.IsProven
                              Step = ExpectimaxStep.Decision
                                { State = context.State; Turn = context.Turn; Prior = context.Prior
                                  History = context.SinceStart; Route = route; Optimized = targeted context
                                  Candidates = candidates; Selected = chosen; Tied = tied; IsChoiceProven = firstProven } }
                    built.Add(route, node)

                match invalidValue with
                | Some value -> Error $"Terminal score {value} is outside the declared objective range."
                | None ->
                    let root = lookup []
                    Ok { Root = root; FirstDecisions = firstDecisions false root; FirstOptimizedDecisions = firstDecisions true root
                         Selected = evaluate request.Purpose (selectedLeaves root); Statistics = statistics; Request = request })

    let trySelector (report: ExpectimaxReport) =
        if report.Selected.Unexplored <> zero || report.Selected.Error <> zero then
            Error "The selected policy has unexplored or erroneous branches."
        else
            let choices = Dictionary<BattleState * BattleTurn * SearchPriorHistory * SearchPriorHistory, ActionChoice>()
            let pending = Stack<ExpectimaxNode>()
            let mutable conflict = false
            pending.Push report.Root
            while pending.Count > 0 do
                match pending.Pop().Step with
                | ExpectimaxStep.Terminal _ -> ()
                | ExpectimaxStep.Chance(_, outcomes) ->
                    for _, _, child in outcomes do pending.Push child
                | ExpectimaxStep.Decision decision ->
                    let key = decision.State, decision.Turn, decision.Prior, decision.History
                    match choices.TryGetValue key with
                    | true, action when action <> decision.Selected -> conflict <- true
                    | true, _ -> ()
                    | _ -> choices.Add(key, decision.Selected)
                    pending.Push(selectedChild decision)
            if conflict then Error "Different selected actions share the same observed decision."
            else
                Ok(fun (context: PolicyContext) ->
                    match choices.TryGetValue((context.State, context.Turn, context.Prior, context.SinceStart)) with
                    | true, choice -> Some choice
                    | _ -> None)

    let replay (report: ExpectimaxReport) scenario =
        trySelector report
        |> Result.bind (fun selector ->
            ExactAnalysis.run (exactRequest report.Request (ExactMode.Single selector)) scenario
            |> Result.map (fun exact -> evaluate report.Request.Purpose exact.Leaves))

    let sweep variables maxInputs request scenario =
        Sweep.inputSpace variables maxInputs scenario
        |> Result.map (fun (candidates, total, all, selected) ->
            let rows =
                selected |> Seq.map (fun values ->
                    values, (Sweep.configureScenario variables values scenario |> Result.bind (run request))) |> Seq.toList
            { Candidates = candidates; TotalCombinations = total; Combinations = rows
              Untested = Seq.skip rows.Length all })
