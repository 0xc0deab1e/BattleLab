namespace BattleLab.Engine

open System

type Combatant =
    { Id: string
      Name: string
      Speed: decimal
      InitialGauge: decimal }

type GaugeSnapshot =
    { CombatantId: string
      Gauge: Rational }

type Turn =
    { Number: int64
      ActorId: string
      ActorName: string
      Time: Rational
      Elapsed: Rational
      Before: GaugeSnapshot list
      After: GaugeSnapshot list }

type SimulationError =
    | InvalidCombatantCount of int
    | MissingCombatantId of position: int
    | MissingCombatantName of id: string
    | DuplicateCombatantId of id: string
    | InvalidSpeed of id: string * speed: decimal
    | InvalidInitialGauge of id: string * gauge: decimal
    | InvalidTurnCount of int
    | NoReadyActor

type internal CombatantState =
    { Id: string
      Name: string
      Speed: Rational
      Gauge: Rational }

type SimulationState =
    private
        { Time: Rational
          Combatants: CombatantState list
          TurnsProcessed: int64 }

[<RequireQualifiedAccess>]
module internal GaugeSchedule =
    let private zero = Rational.ofInt 0
    let private threshold = Rational.ofInt 100

    let timeUntilReady speed gauge =
        if Rational.compare gauge threshold >= 0 then
            zero
        else
            Rational.divideByPositive (Rational.subtract threshold gauge) speed

    let private advanceTime elapsed (combatant: CombatantState) =
        { combatant with
            Gauge = Rational.add combatant.Gauge (Rational.multiply combatant.Speed elapsed) }

    let private selectNextActor combatants =
        combatants
        |> List.fold (fun selected candidate ->
            if Rational.compare candidate.Gauge threshold < 0 then
                selected
            else
                match selected with
                | Some current ->
                    let gauge = Rational.compare current.Gauge candidate.Gauge
                    if gauge > 0 || (gauge = 0 && Rational.compare current.Speed candidate.Speed >= 0) then selected
                    else Some candidate
                | None -> Some candidate) None

    let acquire combatants =
        match combatants with
        | [] -> None
        | first :: rest ->
            let elapsed =
                rest
                |> List.fold (fun earliest combatant ->
                    let ready = timeUntilReady combatant.Speed combatant.Gauge
                    if Rational.compare ready earliest < 0 then ready else earliest) (timeUntilReady first.Speed first.Gauge)

            let before = combatants |> List.map (advanceTime elapsed)
            selectNextActor before |> Option.map (fun actor -> elapsed, before, actor)

[<RequireQualifiedAccess>]
module TurnSimulator =
    let private zero = Rational.ofInt 0

    let initialize (combatants: Combatant list) =
        let count = List.length combatants

        let rec validate position ids (remaining: Combatant list) =
            match remaining with
            | [] -> Ok ()
            | combatant :: rest ->
                match combatant with
                | c when String.IsNullOrWhiteSpace(c.Id) -> Error(MissingCombatantId position)
                | c when String.IsNullOrWhiteSpace(c.Name) -> Error(MissingCombatantName c.Id)
                | c when Set.contains c.Id ids -> Error(DuplicateCombatantId c.Id)
                | c when c.Speed <= 0m -> Error(InvalidSpeed(c.Id, c.Speed))
                | c when c.InitialGauge < 0m -> Error(InvalidInitialGauge(c.Id, c.InitialGauge))
                | c -> validate (position + 1) (Set.add c.Id ids) rest

        if count < 1 || count > 8 then
            Error(InvalidCombatantCount count)
        else
            validate 1 Set.empty combatants
            |> Result.map (fun () ->
                { Time = zero
                  Combatants =
                    combatants
                    |> List.map (fun c ->
                        { Id = c.Id
                          Name = c.Name
                          Speed = Rational.ofDecimal c.Speed
                          Gauge = Rational.ofDecimal c.InitialGauge })
                  TurnsProcessed = 0L })

    let private snapshots combatants =
        combatants |> List.map (fun c -> { CombatantId = c.Id; Gauge = c.Gauge })

    let step state =
        match GaugeSchedule.acquire state.Combatants with
        | None -> Error NoReadyActor
        | Some(elapsed, before, actor) ->
            let after =
                before
                |> List.map (fun c -> if c.Id = actor.Id then { c with Gauge = zero } else c)

            let nextState =
                { Time = Rational.add state.Time elapsed
                  Combatants = after
                  TurnsProcessed = state.TurnsProcessed + 1L }

            let turn =
                { Number = nextState.TurnsProcessed
                  ActorId = actor.Id
                  ActorName = actor.Name
                  Time = nextState.Time
                  Elapsed = elapsed
                  Before = snapshots before
                  After = snapshots after }

            Ok(turn, nextState)

    let nextReadyIn speed gauge =
        if speed <= 0m then None else Some(GaugeSchedule.timeUntilReady (Rational.ofDecimal speed) gauge)

    let simulate count combatants =
        let rec run remaining state turns =
            if remaining = 0 then
                Ok(List.rev turns)
            else
                match step state with
                | Error error -> Error error
                | Ok(turn, nextState) -> run (remaining - 1) nextState (turn :: turns)

        if count < 0 then
            Error(InvalidTurnCount count)
        else
            initialize combatants |> Result.bind (fun state -> run count state [])
