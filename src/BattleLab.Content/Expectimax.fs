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

[<RequireQualifiedAccess>]
type DecisionRole =
    | Max
    | Min
    | Fixed

[<RequireQualifiedAccess>]
type RolePolicy =
    | Max
    | Min
    | Fixed of (PolicyContext -> ActionChoice option)

type RoleAssignment =
    { Scope: PolicyScope
      Role: RolePolicy }

type ExpectiminimaxRequest =
    { Settings: SearchSettings
      Roles: RoleAssignment list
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
      Role: DecisionRole
      Candidates: (ActionChoice * ExpectimaxNode) list
      Selected: ActionChoice
      Tied: ActionChoice list
      IsChoiceProven: bool }
    member point.Optimized = point.Role <> DecisionRole.Fixed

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
    member evaluation.UnquantifiedDamageMass =
        evaluation.Leaves |> List.fold (fun total leaf ->
            match leaf.Disposition, leaf.History with
            | (ExactDisposition.Succeeded _ | ExactDisposition.Failed _), Some history
                when history.Path.DamageCoverage.UnquantifiedContacts > 0 -> Rational.add total leaf.Weight
            | _ -> total) (Rational.ofInt 0)

type PolicySearchReport<'Request> =
    { Root: ExpectimaxNode
      FirstDecisions: ExpectimaxDecision list
      FirstOptimizedDecisions: ExpectimaxDecision list
      Selected: PolicyEvaluation
      Statistics: ExactReport
      Request: 'Request }
    member report.IsProvenOptimal = report.Root.IsProven
    member report.ExplorationComplete = report.Root.IsFullyEvaluated
    member report.OptimalValue = if report.IsProvenOptimal then report.Root.SelectedValue else None

type ExpectimaxReport = PolicySearchReport<ExpectimaxRequest>
type ExpectiminimaxReport = PolicySearchReport<ExpectiminimaxRequest>

type PolicySearchSweep<'Report> =
    { Candidates: (InputVariable * decimal list) list
      TotalCombinations: bigint
      Combinations: (decimal list * Result<'Report, string>) list
      Untested: seq<decimal list> }

type ExpectimaxSweep = PolicySearchSweep<ExpectimaxReport>
type ExpectiminimaxSweep = PolicySearchSweep<ExpectiminimaxReport>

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
        | ExactDisposition.Indeterminate | ExactDisposition.Unexplored _ | ExactDisposition.ExecutionError _ -> None

    let private exactRequest (request: ExpectiminimaxRequest) mode =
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
            | ExactDisposition.Indeterminate | ExactDisposition.Unexplored _ -> unexplored <- add unexplored weight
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

    let internal solveFrom eligibility assess (request: ExpectiminimaxRequest) start =
        let _, _, rejected, excluded, range = purpose request.Purpose
        let allowed value = range |> Option.forall (fun (low, high) -> low <= value && value <= high)
        let participants =
            match start with
            | ExactStart.Scenario scenario ->
                scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit.Input.Participant.Team)
            | ExactStart.Decision decision ->
                decision.Action.State.Units |> Map.toList |> List.map (fun (id, unit) -> id, unit.Team)
        let validScope = function
            | PolicyScope.Battle -> true
            | PolicyScope.Actor id -> participants |> List.exists (fst >> (=) id)
            | PolicyScope.Team team -> participants |> List.exists (snd >> (=) team)
        let priority = function PolicyScope.Actor _ -> 0 | PolicyScope.Team _ -> 1 | PolicyScope.Battle -> 2
        let assignments = request.Roles |> List.sortBy (fun assignment -> priority assignment.Scope)
        let policy (context: PolicyContext) =
            assignments |> List.tryPick (fun assignment ->
                if ActionPolicy.inScope assignment.Scope context.State context.Turn.ActorId then Some assignment.Role
                else None)
            |> Option.defaultValue (RolePolicy.Fixed request.Other)
        let role = function
            | RolePolicy.Max -> DecisionRole.Max
            | RolePolicy.Min -> DecisionRole.Min
            | RolePolicy.Fixed _ -> DecisionRole.Fixed
        if assignments |> List.exists (fun assignment -> not (validScope assignment.Scope)) then
            Error "Unknown optimization actor or team."
        elif assignments |> List.countBy _.Scope |> List.exists (fun (_, count) -> count > 1) then
            Error "Multiple roles assigned to the same scope."
        elif not (allowed rejected && allowed excluded) then Error "Invalid objective range or penalty outside the range."
        else
            let records = ResizeArray<ExactStep list * Recorded>()
            let observe: ExactObserver =
                { SelectFor = fun context -> match policy context with RolePolicy.Fixed select -> Some select | _ -> None
                  Decision = fun route context choices -> records.Add(route, Decision(context, choices))
                  Chance = fun route point -> records.Add(route, Chance point)
                  Leaf = fun leaf -> records.Add(leaf.Route, Terminal leaf) }
            ExactAnalysis.observe observe eligibility assess (exactRequest request ExactMode.AllChoices) start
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
                            let decisionRole = role (policy context)
                            let greater = decisionRole <> DecisionRole.Min
                            let better order = if greater then order > 0 else order < 0
                            let maxOrMin = extrema better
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
                                  History = context.SinceStart; Route = route; Role = decisionRole
                                  Candidates = candidates; Selected = chosen; Tied = tied; IsChoiceProven = firstProven } }
                    built.Add(route, node)

                match invalidValue with
                | Some value -> Error $"Terminal score {value} is outside the declared objective range."
                | None ->
                    let root = lookup []
                    Ok { Root = root; FirstDecisions = firstDecisions false root; FirstOptimizedDecisions = firstDecisions true root
                         Selected = evaluate request.Purpose (selectedLeaves root); Statistics = statistics; Request = request })

    let internal solve (request: ExpectiminimaxRequest) scenario =
        solveFrom (fun _ -> Verdict.Yes) (Analysis.assessConstraint request.Goal) request (ExactStart.Scenario scenario)

    let selectedDecisions (report: ExpectimaxReport) =
        seq {
            let pending = Stack<ExpectimaxNode>()
            pending.Push report.Root
            while pending.Count > 0 do
                match pending.Pop().Step with
                | ExpectimaxStep.Terminal _ -> ()
                | ExpectimaxStep.Chance(_, outcomes) ->
                    for _, _, child in List.rev outcomes do pending.Push child
                | ExpectimaxStep.Decision decision ->
                    pending.Push(selectedChild decision)
                    yield decision
        }

    let internal selectorFor requestedRole (report: PolicySearchReport<'Request>) =
        if requestedRole = None && (report.Selected.Unexplored <> zero || report.Selected.Error <> zero) then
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
                    if requestedRole |> Option.forall ((=) decision.Role) then
                        let key = decision.State, decision.Turn, decision.Prior, decision.History
                        match choices.TryGetValue key with
                        | true, action when action <> decision.Selected -> conflict <- true
                        | true, _ -> ()
                        | _ -> choices.Add(key, decision.Selected)
                    match requestedRole with
                    | None -> pending.Push(selectedChild decision)
                    | Some _ ->
                        for _, child in decision.Candidates do pending.Push child
            if conflict then Error "Different selected actions share the same observed decision."
            else
                Ok(fun (context: PolicyContext) ->
                    match choices.TryGetValue((context.State, context.Turn, context.Prior, context.SinceStart)) with
                    | true, choice -> Some choice
                    | _ -> None)

    let internal fixedEvaluation request selector scenario =
        ExactAnalysis.run (exactRequest request (ExactMode.Single selector)) scenario
        |> Result.map (fun exact -> evaluate request.Purpose exact.Leaves)

    let private asGame (request: ExpectimaxRequest) : ExpectiminimaxRequest =
        let _, direction, _, _, _ = purpose request.Purpose
        let role = if direction = OptimizationDirection.Maximize then RolePolicy.Max else RolePolicy.Min
        { Settings = request.Settings; Roles = [{ Scope = request.Optimize; Role = role }]; Other = request.Other
          Limits = request.Limits; Budget = request.Budget; Goal = request.Goal; Constraints = request.Constraints
          Purpose = request.Purpose }

    let runFrom eligibility assess request start : Result<ExpectimaxReport, string> =
        solveFrom eligibility assess (asGame request) start
        |> Result.map (fun report ->
            { Root = report.Root; FirstDecisions = report.FirstDecisions
              FirstOptimizedDecisions = report.FirstOptimizedDecisions; Selected = report.Selected
              Statistics = report.Statistics; Request = request })

    let run (request: ExpectimaxRequest) scenario =
        runFrom (fun _ -> Verdict.Yes) (Analysis.assessConstraint request.Goal) request (ExactStart.Scenario scenario)

    let trySelector (report: ExpectimaxReport) = selectorFor None report

    let replay (report: ExpectimaxReport) scenario =
        trySelector report
        |> Result.bind (fun selector -> fixedEvaluation (asGame report.Request) selector scenario)

    let internal sweepWith evaluateInput variables maxInputs scenario =
        Sweep.inputSpace variables maxInputs scenario
        |> Result.map (fun (candidates, total, all, selected) ->
            let rows =
                selected |> Seq.map (fun values ->
                    values, (Sweep.configureScenario variables values scenario |> Result.bind evaluateInput)) |> Seq.toList
            { Candidates = candidates; TotalCombinations = total; Combinations = rows
              Untested = Seq.skip rows.Length all })

    let sweep variables maxInputs request scenario : Result<ExpectimaxSweep, string> =
        sweepWith (run request) variables maxInputs scenario

[<RequireQualifiedAccess>]
module Expectiminimax =
    let run request scenario : Result<ExpectiminimaxReport, string> = Expectimax.solve request scenario

    let trySelector (report: ExpectiminimaxReport) = Expectimax.selectorFor None report

    /// Includes observed decisions reached by alternative opposing actions in the explored tree.
    let tryRoleSelector direction (report: ExpectiminimaxReport) =
        let role = if direction = OptimizationDirection.Maximize then DecisionRole.Max else DecisionRole.Min
        Expectimax.selectorFor (Some role) report

    let evaluateFixed request selector scenario = Expectimax.fixedEvaluation request selector scenario

    let replay (report: ExpectiminimaxReport) scenario =
        trySelector report |> Result.bind (fun selector -> evaluateFixed report.Request selector scenario)

    let sweep variables maxInputs request scenario : Result<ExpectiminimaxSweep, string> =
        Expectimax.sweepWith (run request) variables maxInputs scenario

    let sweepFixed variables maxInputs request selector scenario =
        Expectimax.sweepWith (evaluateFixed request selector) variables maxInputs scenario

    /// Classifies a threshold using the game value bounds, including interrupted analyses.
    let meetsGoalThreshold threshold (report: ExpectiminimaxReport) =
        match report.Request.Purpose with
        | ExpectimaxPurpose.Metric _ -> invalidArg (nameof report) "Requires a goal probability objective."
        | ExpectimaxPurpose.GoalProbability ->
            if Rational.compare threshold (Rational.ofInt 0) < 0 || Rational.compare threshold (Rational.ofInt 1) > 0 then
                invalidArg (nameof threshold) "Probability threshold must be between zero and one."
            let bounds = report.Root.Bounds
            match bounds.Lower, bounds.Upper with
            | Some lower, _ when Rational.compare lower threshold >= 0 -> Some true
            | _, Some upper when Rational.compare upper threshold < 0 -> Some false
            | _ -> None
