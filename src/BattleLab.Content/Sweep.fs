namespace BattleLab.Content

open System
open System.Diagnostics
open BattleLab.Engine

[<RequireQualifiedAccess>]
type InputField =
    | Stat of ModifierStat
    | MaxHp
    | InitialHp
    | InitialGauge
    | InitialAp
    | Growth
    | SkillLevel of string
    | Equipment of string

[<RequireQualifiedAccess>]
type InputValues =
    | Discrete of decimal list
    | Range of start: decimal * finish: decimal * step: decimal

type InputVariable =
    { ActorId: string
      Field: InputField
      Values: InputValues }

type SweepRequest =
    { Variables: InputVariable list
      MaxCombinations: int option
      Limits: SearchLimits
      Window: SearchWindow option
      Constraints: Constraint list
      Goal: Constraint option
      Objective: Objective }

type CombinationEvaluation =
    { Exists: Verdict
      All: Verdict
      EligiblePaths: int
      MatchingPaths: int
      IndeterminatePaths: int
      Witness: ConditionMatch option
      Minimum: Measurement option
      Maximum: Measurement option
      Statistics: SearchStatistics }

type CombinationResult =
    { Values: decimal list
      Evaluation: Result<CombinationEvaluation, string> }

type SweepReport =
    { Candidates: (InputVariable * decimal list) list
      Combinations: CombinationResult list
      TotalCombinations: bigint
      Untested: seq<decimal list>
      VisitedNodes: bigint
      Elapsed: TimeSpan
      Best: (decimal list * Measurement) option }
    member report.UntestedCount = report.TotalCombinations - bigint report.Combinations.Length
    member report.InputsComplete = report.UntestedCount = 0I
    member report.PathsComplete =
        report.Combinations |> List.forall (fun row ->
            match row.Evaluation with Ok evaluation -> evaluation.Statistics.IsComplete | Error _ -> false)
    member report.IsProvenOptimal = report.Best.IsSome && report.InputsComplete && report.PathsComplete

[<RequireQualifiedAccess>]
module Sweep =
    let private candidates = function
        | InputValues.Discrete values when not values.IsEmpty -> Ok(List.distinct values)
        | InputValues.Range(first, last, step) when step > 0m && first <= last ->
            List.unfold (function
                | Some value when value <= last ->
                    let next =
                        try
                            let candidate = value + step
                            if candidate > value then Some candidate else None
                        with :? OverflowException -> None
                    Some(value, next)
                | _ -> None) (Some first) |> Ok
        | _ -> Error "Expected nonempty values or an ascending range with a positive step."

    let private setInput (unit: ConfiguredUnit) field value (input: UnitConfig) =
        let definition = unit.Definition
        let participant = input.Participant
        let rational = Rational.ofDecimal value
        let whole update =
            if value < 0m || value > decimal Int32.MaxValue || Decimal.Truncate value <> value then
                Error "Expected a nonnegative integer."
            else Ok(update (int value))
        let damage update = Ok { input with Damage = update input.Damage }
        match field with
        | InputField.MaxHp -> whole (fun hp -> { input with Participant = { participant with MaxHp = hp } })
        | InputField.InitialHp -> whole (fun hp -> { input with InitialHp = hp })
        | InputField.InitialAp -> whole (fun ap -> { input with InitialAp = ap })
        | InputField.Growth -> whole (fun growth -> { input with Growth = growth })
        | InputField.SkillLevel id -> whole (fun level -> { input with Levels = Map.add id level input.Levels })
        | InputField.InitialGauge when value >= 0m ->
            Ok { input with Participant = { participant with Combatant = { participant.Combatant with InitialGauge = value } } }
        | InputField.InitialGauge -> Error "Initial gauge must be nonnegative."
        | InputField.Equipment id ->
            let usesEquipment = function
                | Equipment key | EquipmentByStatSource(key, _) | EquipmentAtLeast(key, _, _) -> key = id
                | _ -> false
            if not (Map.containsKey id unit.EquipmentDefinitions ||
                    Map.containsKey id definition.EquipmentMaxHp ||
                    Map.containsKey id definition.EquipmentDefense ||
                    (definition.Unlocks |> List.exists (fun (gate, _, _) -> usesEquipment gate)) ||
                    (definition.Passive |> List.exists (fst >> Option.exists usesEquipment)) ||
                    (definition.WeaknessBonuses |> List.exists (fst >> usesEquipment)) ||
                    (definition.WeaknessModifiers |> List.exists (fst >> Option.exists usesEquipment))) then
                Error $"Unknown equipment effect {id}."
            elif value = 0m then Ok { input with Equipment = Set.remove id input.Equipment }
            elif value = 1m then Ok { input with Equipment = Set.add id input.Equipment }
            else Error "Equipment values must be 0 or 1."
        | InputField.Stat stat ->
            match stat with
            | SpeedStat when value > 0m ->
                Ok { input with Participant = { participant with Combatant = { participant.Combatant with Speed = value } } }
            | SpeedStat -> Error "Speed must be positive."
            | AttackStat -> whole (fun attack -> { input with Attack = attack })
            | DefenseStat -> whole (fun defense -> { input with Defense = defense })
            | EffectivenessStat when value >= 0m -> Ok { input with Application = { input.Application with Effectiveness = rational } }
            | ResilienceStat when value >= 0m -> Ok { input with Application = { input.Application with Resilience = rational } }
            | CriticalRateStat when value >= 0m && value <= 1m -> damage (fun stats -> { stats with CriticalRate = rational })
            | CriticalDamageStat when value >= 0m -> damage (fun stats -> { stats with CriticalDamage = rational })
            | PenetrationStat when value >= 0m && value <= 1m -> damage (fun stats -> { stats with Penetration = rational })
            | DamageIncreaseStat -> damage (fun stats -> { stats with DamageIncrease = rational })
            | DamageReductionStat -> damage (fun stats -> { stats with DamageReduction = rational })
            | CriticalDamageReductionStat -> damage (fun stats -> { stats with CriticalDamageReduction = rational })
            | FinalDamageIncreaseStat -> damage (fun stats -> { stats with FinalDamageIncrease = rational })
            | FinalDamageReductionStat -> damage (fun stats -> { stats with FinalDamageReduction = rational })
            | _ -> Error "Unsupported base stat or invalid stat value."

    let private gather map values =
        List.foldBack (fun value acc -> map value |> Result.bind (fun item -> acc |> Result.map (fun rest -> item :: rest))) values (Ok [])

    let internal configureScenario variables values (scenario: Scenario) =
        let assignments = List.zip variables values
        let configure (unit: ConfiguredUnit) =
            let id = unit.Input.Participant.Combatant.Id
            let changes = assignments |> List.filter (fun (variable, _) -> variable.ActorId = id)
            if List.isEmpty changes then Ok unit
            else
                changes |> List.fold (fun state (variable, value) ->
                    state |> Result.bind (fun input ->
                        setInput unit variable.Field value input
                        |> Result.mapError (fun message -> $"{id}/{variable.Field}: {message}"))) (Ok unit.Input)
                |> Result.map (fun input ->
                    if unit.Input.InitialHp = unit.Input.Participant.MaxHp
                       && not (changes |> List.exists (fun (variable, _) -> variable.Field = InputField.InitialHp)) then
                        { input with InitialHp = input.Participant.MaxHp }
                    else input)
                |> Result.bind (Content.reconfigure unit)
        gather configure scenario.Units
        |> Result.map (fun units -> { scenario with Units = units })

    let private evaluate policies assess request initial =
        let mutable eligible = 0
        let mutable matching = 0
        let mutable indeterminate = 0
        let mutable witness = None
        let mutable minimum: Measurement option = None
        let mutable maximum: Measurement option = None
        let inspect history =
            if Analysis.qualifies request.Constraints history then
                eligible <- eligible + 1
                let answer, evidence = assess history
                if answer = Verdict.Yes then matching <- matching + 1
                if answer = Verdict.Unknown then indeterminate <- indeterminate + 1
                if answer = Verdict.Yes && witness.IsNone then witness <- evidence
                let measurement = Analysis.measurePath request.Objective.Metric history
                if minimum |> Option.forall (fun item -> measurement.Value < item.Value) then minimum <- Some measurement
                if maximum |> Option.forall (fun item -> measurement.Value > item.Value) then maximum <- Some measurement
        let settings = { SearchSettings.Default with Window = request.Window; Policies = policies }
        Search.visitWith settings inspect request.Limits (SearchStart.Simulation initial)
        |> Result.mapError (sprintf "%A")
        |> Result.map (fun stats ->
            let complete = stats.IsComplete && indeterminate = 0
            let exists = if matching > 0 then Verdict.Yes elif complete then Verdict.No else Verdict.Unknown
            let all =
                if matching + indeterminate < eligible then Verdict.No
                elif not complete then Verdict.Unknown
                elif eligible > 0 then Verdict.Yes
                else Verdict.No
            { Exists = exists; All = all; EligiblePaths = eligible; MatchingPaths = matching; IndeterminatePaths = indeterminate
              Witness = witness; Minimum = minimum; Maximum = maximum; Statistics = stats })

    let internal inputSpace variables maxCombinations (scenario: Scenario) =
        let keys = variables |> List.map (fun variable -> variable.ActorId, variable.Field)
        let actorIds = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id) |> Set.ofList
        if variables.IsEmpty || List.distinct keys <> keys || keys |> List.exists (fst >> actorIds.Contains >> not) then
            Error "Specify distinct fields belonging to scenario participants."
        elif Option.exists (fun cap -> cap < 1) maxCombinations then Error "Combination limit must be positive."
        else
            gather (fun (variable: InputVariable) -> candidates variable.Values |> Result.map (fun values -> variable, values)) variables
            |> Result.map (fun resolved ->
                let rec product = function
                    | [] -> Seq.singleton []
                    | (_, values) :: rest -> seq {
                        for value in values do
                            for tail in product rest do yield value :: tail
                      }
                let total = resolved |> List.fold (fun count (_, values) -> count * bigint values.Length) 1I
                let space = product resolved
                let selected = maxCombinations |> Option.map (fun cap -> Seq.truncate cap space) |> Option.defaultValue space
                resolved, total, space, selected)

    let runAssessing policies assess (request: SweepRequest) (scenario: Scenario) =
        let timer = Stopwatch.StartNew()
        inputSpace request.Variables request.MaxCombinations scenario
        |> Result.map (fun (resolved, total, space, selected) ->
                let results =
                    selected |> Seq.map (fun values ->
                        { Values = values; Evaluation = configureScenario request.Variables values scenario |> Result.bind Scenario.prepare |> Result.bind (evaluate policies assess request) })
                    |> Seq.toList
                let maximize = request.Objective.Direction = OptimizationDirection.Maximize
                let best, nodes =
                    results |> List.fold (fun ((best: (decimal list * Measurement) option), nodes) row ->
                        match row.Evaluation with
                        | Error _ -> best, nodes
                        | Ok evaluation ->
                            let candidate = if maximize then evaluation.Maximum else evaluation.Minimum
                            let best =
                                match candidate, best with
                                | Some next, Some (_, current) when (if maximize then next.Value <= current.Value else next.Value >= current.Value) -> best
                                | Some next, _ -> Some(row.Values, next)
                                | None, _ -> best
                            best, nodes + bigint evaluation.Statistics.VisitedNodes) (None, 0I)
                timer.Stop()
                { Candidates = resolved; Combinations = results; TotalCombinations = total
                  Untested = Seq.skip results.Length space; VisitedNodes = nodes; Elapsed = timer.Elapsed; Best = best })

    let runWith policies request scenario =
        let assess = request.Goal |> Option.map Analysis.assessConstraint |> Option.defaultValue (fun _ -> Verdict.Yes, None)
        runAssessing policies assess request scenario

    let run request scenario = runWith [] request scenario

    let matching requireAll (report: SweepReport) =
        report.Combinations |> List.filter (fun row ->
            match row.Evaluation with
            | Ok evaluation -> (if requireAll then evaluation.All else evaluation.Exists) = Verdict.Yes
            | Error _ -> false)

    let extrema requireAll (report: SweepReport) =
        match matching requireAll report with
        | [] -> []
        | rows ->
            report.Candidates |> List.mapi (fun index (variable, _) ->
                let values = rows |> List.map (fun row -> row.Values[index])
                variable, List.min values, List.max values)

    let internal candidateIntervals (candidates: (InputVariable * decimal list) list) (accepted: Set<decimal>) =
        match candidates with
        | [({ Values = InputValues.Range _ }, values)] ->
            let rec collect current intervals = function
                | [] -> List.rev (match current with Some range -> range :: intervals | None -> intervals)
                | value :: rest when accepted.Contains value ->
                    let first = current |> Option.map fst |> Option.defaultValue value
                    collect (Some(first, value)) intervals rest
                | _ :: rest ->
                    collect None (match current with Some range -> range :: intervals | None -> intervals) rest
            Some(collect None [] values)
        | _ -> None

    let intervals requireAll (report: SweepReport) =
        matching requireAll report |> List.map (fun row -> row.Values.Head) |> Set.ofList
        |> candidateIntervals report.Candidates
