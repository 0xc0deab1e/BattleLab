namespace BattleLab.Content

open BattleLab.Engine

type EvaluationContext =
    { State: BattleState
      Time: Rational
      Actions: SearchAction list
      Events: BattleEvent list
      PriorHistory: SearchPriorHistory
      Depth: int
      TurnsConsumed: int64
      Outcome: BattleOutcome
      End: PathEnd option }
    member context.DamageCoverage = DamageCoverage.ofEvents context.Events

type Predicate = EvaluationContext -> bool
type Metric = EvaluationContext -> decimal

[<RequireQualifiedAccess>]
type EvaluationScope = Final | Ever | Always

type Constraint =
    { Scope: EvaluationScope
      InWindow: Predicate
      Predicate: Predicate }

[<RequireQualifiedAccess>]
type OptimizationDirection = Maximize | Minimize

type Objective =
    { Metric: Metric
      Direction: OptimizationDirection }

type ConditionMatch =
    { Path: SearchPath
      At: EvaluationContext }

type Measurement =
    { Path: SearchPath
      Value: decimal }

[<RequireQualifiedAccess>]
type Verdict = Yes | No | Unknown

type ConditionReport =
    { Matches: ConditionMatch list
      MatchCount: int
      IndeterminatePaths: int
      FirstFound: ConditionMatch option
      MinimumDepth: ConditionMatch option
      Statistics: SearchStatistics }
    member report.Satisfied = report.MatchCount > 0
    member report.Exists =
        if report.Satisfied then Verdict.Yes
        elif report.Statistics.IsComplete && report.IndeterminatePaths = 0 then Verdict.No
        else Verdict.Unknown

type MetricReport =
    { Measurements: Measurement list
      EligiblePaths: int
      Minimum: Measurement option
      Maximum: Measurement option
      Statistics: SearchStatistics }

type OptimizationReport =
    { Best: Measurement option
      EligiblePaths: int
      Statistics: SearchStatistics }
    member report.IsProvenOptimal = report.Best.IsSome && report.Statistics.IsComplete

[<RequireQualifiedAccess>]
module Predicate =
    let both (first: Predicate) (second: Predicate) : Predicate = fun context -> first context && second context
    let either (first: Predicate) (second: Predicate) : Predicate = fun context -> first context || second context
    let negate (predicate: Predicate) : Predicate = predicate >> not

[<RequireQualifiedAccess>]
module Analysis =
    let private contexts prior terminal checkpoints = seq {
        let rec collect actions events = function
            | [] -> Seq.empty
            | (checkpoint: SearchCheckpoint) :: rest -> seq {
                let actions = checkpoint.Choice |> Option.fold (fun prior action -> action :: prior) actions
                let events = List.fold (fun prior event -> event :: prior) events checkpoint.Events
                yield
                    { State = checkpoint.State; Time = checkpoint.Time; Actions = List.rev actions; Events = List.rev events
                      PriorHistory = prior
                      Depth = checkpoint.Depth; TurnsConsumed = checkpoint.TurnsConsumed
                      Outcome = Battle.outcome checkpoint.State
                      End = if rest.IsEmpty then terminal else None }
                yield! collect actions events rest
              }
        yield! collect [] [] checkpoints
    }

    let checkpoints (history: SearchHistory) =
        contexts history.Prior (Some history.Path.End) history.Checkpoints

    let prefixCheckpoints prior checkpoints = contexts prior None checkpoints

    let prefixContext prior (checkpoints: SearchCheckpoint list) =
        let last = List.last checkpoints
        { State = last.State; Time = last.Time; Depth = last.Depth; TurnsConsumed = last.TurnsConsumed
          Actions = List.choose (fun (point: SearchCheckpoint) -> point.Choice) checkpoints
          Events = List.collect (fun (point: SearchCheckpoint) -> point.Events) checkpoints
          Outcome = Battle.outcome last.State; PriorHistory = prior; End = None }

    let internal finalContext (history: SearchHistory) =
        let last = List.tryLast history.Checkpoints
        { State = history.Path.FinalState
          Time = last |> Option.map _.Time |> Option.defaultValue history.Path.FinalState.Time
          Actions = history.Path.Actions
          Events = history.Checkpoints |> List.collect _.Events
          PriorHistory = history.Prior
          Depth = history.Path.ChoicesConsumed
          TurnsConsumed = last |> Option.map _.TurnsConsumed |> Option.defaultValue history.Path.FinalState.TurnsConsumed
          Outcome = Battle.outcome history.Path.FinalState; End = Some history.Path.End }

    let private findAt (constraint': Constraint) (history: SearchHistory) =
        match constraint'.Scope with
        | EvaluationScope.Final ->
            let final = finalContext history
            if constraint'.InWindow final && constraint'.Predicate final then Some final else None
        | EvaluationScope.Ever ->
            checkpoints history |> Seq.tryFind (Predicate.both constraint'.InWindow constraint'.Predicate)
        | EvaluationScope.Always ->
            use points = (checkpoints history |> Seq.filter constraint'.InWindow).GetEnumerator()
            let mutable last = None
            let mutable passed = true
            while passed && points.MoveNext() do
                passed <- constraint'.Predicate points.Current
                last <- Some points.Current
            if passed then last else None

    let evaluate condition (history: SearchHistory) =
        findAt condition history |> Option.map (fun found -> { Path = history.Path; At = found })

    let measurePath (metric: Metric) (history: SearchHistory) =
        { Path = history.Path; Value = metric (finalContext history) }

    let private prefer improves candidate = function
        | Some best when not (improves candidate best) -> Some best
        | _ -> Some candidate

    let private findWith visit retainMatches assess limits initial =
        let retained = ResizeArray<ConditionMatch>()
        let mutable count = 0
        let mutable first = None
        let mutable minimum = None
        let mutable indeterminate = 0
        let inspect history =
            match assess history with
            | Verdict.Unknown, _ -> indeterminate <- indeterminate + 1
            | Verdict.Yes, Some candidate ->
                count <- count + 1
                if retainMatches then retained.Add candidate
                if first.IsNone then first <- Some candidate
                minimum <- prefer (fun left right -> left.At.Depth < right.At.Depth) candidate minimum
            | _ -> ()
        visit inspect limits initial
        |> Result.map (fun stats ->
            { Matches = List.ofSeq retained; MatchCount = count; IndeterminatePaths = indeterminate; FirstFound = first
              MinimumDepth = minimum; Statistics = stats })

    let internal assessConstraint condition history =
        let evidence = evaluate condition history
        (if evidence.IsSome then Verdict.Yes else Verdict.No), evidence

    let find retainMatches condition limits initial =
        findWith Search.visitHistories retainMatches (assessConstraint condition) limits initial

    let findWindow window retainMatches condition limits initial =
        findWith (Search.visitWindow window) retainMatches (assessConstraint condition) limits initial

    let findUsing settings retainMatches condition limits start =
        findWith (Search.visitWith settings) retainMatches (assessConstraint condition) limits start

    let internal findAssessed settings retainMatches assess limits start =
        findWith (Search.visitWith settings) retainMatches assess limits start

    let internal qualifies constraints history = constraints |> List.forall (fun condition -> (findAt condition history).IsSome)

    let private measureWith visit retainMeasurements constraints metric limits initial =
        let retained = ResizeArray<Measurement>()
        let mutable eligible = 0
        let mutable minimum = None
        let mutable maximum = None
        let inspect history =
            if qualifies constraints history then
                let candidate = measurePath metric history
                eligible <- eligible + 1
                if retainMeasurements then retained.Add candidate
                minimum <- prefer (fun left right -> left.Value < right.Value) candidate minimum
                maximum <- prefer (fun left right -> left.Value > right.Value) candidate maximum
        visit inspect limits initial
        |> Result.map (fun stats ->
            { Measurements = List.ofSeq retained; EligiblePaths = eligible; Minimum = minimum
              Maximum = maximum; Statistics = stats })

    let measure retainMeasurements constraints metric limits initial =
        measureWith Search.visitHistories retainMeasurements constraints metric limits initial

    let measureWindow window retainMeasurements constraints metric limits initial =
        measureWith (Search.visitWindow window) retainMeasurements constraints metric limits initial

    let measureUsing settings retainMeasurements constraints metric limits start =
        measureWith (Search.visitWith settings) retainMeasurements constraints metric limits start

    let private optimizeWith measure constraints objective limits initial =
        measure false constraints objective.Metric limits initial
        |> Result.map (fun report ->
            let best =
                match objective.Direction with
                | OptimizationDirection.Maximize -> report.Maximum
                | OptimizationDirection.Minimize -> report.Minimum
            { Best = best; EligiblePaths = report.EligiblePaths; Statistics = report.Statistics })

    let optimize constraints objective limits initial = optimizeWith measure constraints objective limits initial

    let optimizeWindow window constraints objective limits initial =
        optimizeWith (measureWindow window) constraints objective limits initial

    let optimizeUsing settings constraints objective limits start =
        optimizeWith (measureUsing settings) constraints objective limits start
