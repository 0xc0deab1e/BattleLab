namespace BattleLab.Engine

type TeamId = string

type BattleStatus =
    { RemainingTurns: int
      BlocksAction: bool
      TurnStartDamage: int }

type BattleParticipant =
    { Combatant: Combatant
      Team: TeamId
      MaxHp: int }

type BattleUnit =
    { Id: string
      Team: TeamId
      Hp: int
      MaxHp: int
      Speed: Rational
      Gauge: Rational
      Cooldowns: Map<string, int>
      Statuses: Map<string, BattleStatus>
      TurnsConsumed: int64 }

type BattleState =
    { Units: Map<string, BattleUnit>
      Order: string list
      Time: Rational
      TurnsConsumed: int64
      ExtraTurn: string option }

type BattleOutcome =
    | Ongoing
    | Victory of TeamId
    | Draw

type TurnSource =
    | Normal
    | Extra

type BattleTurn =
    { ActorId: string
      Source: TurnSource }

type ActionChoice =
    { SkillId: string
      Targets: string list }

type ActionKind =
    | Selected
    | FollowUp
    | Counter
    | Reaction

type PendingAction =
    { ActorId: string
      Kind: ActionKind
      Choice: ActionChoice }

type BattleEvent =
    | TurnStarted of BattleTurn
    | ActionStarted of PendingAction
    | ActionCancelled of PendingAction
    | ActionFinished of PendingAction
    | Hit of targetId: string * damage: int
    | Died of targetId: string
    | Revived of targetId: string
    | TurnEnding of BattleTurn
    | TurnConsumed of BattleTurn

type BattleOperation =
    | Damage of targetId: string * amount: int
    | Revive of targetId: string * hp: int
    | ModifyGauge of targetId: string * delta: Rational
    | GrantExtraTurn of targetId: string
    | ApplyStatus of targetId: string * statusId: string * BattleStatus
    | SetCooldown of targetId: string * skillId: string * turns: int
    | ReduceCooldown of targetId: string * skillId: string * turns: int
    | ResetCooldown of targetId: string * skillId: string
    | QueueFollowUp of actorId: string * ActionChoice

// Each step receives the state and events produced by preceding steps of the same action.
type EffectStep = BattleState -> BattleEvent list -> BattleOperation list

type BattleRules =
    { Choices: BattleState -> string -> ActionChoice list
      Effects: PendingAction -> EffectStep list
      OnEvent: BattleState -> PendingAction option -> BattleEvent -> PendingAction list }

type BattleError =
    | ScheduleError of SimulationError
    | InvalidTeam of actorId: string
    | InvalidMaxHp of actorId: string
    | InvalidChoice of ActionChoice

type private TurnExecution =
    { State: BattleState
      Turn: BattleTurn
      Events: BattleEvent list
      GaugeChanges: Map<string, Rational>
      FollowUps: PendingAction list
      Reactions: PendingAction list }

type ActionDecision =
    private
        { Execution: TurnExecution
          Rules: BattleRules
          Options: ActionChoice list }

    member decision.State = decision.Execution.State
    member decision.Turn = decision.Execution.Turn
    member decision.Events = List.rev decision.Execution.Events
    member decision.Choices = decision.Options

type BattleProgress =
    | AwaitAction of ActionDecision
    | TurnCompleted of BattleState * BattleEvent list * BattleOutcome
    | BattleEnded of BattleOutcome

[<RequireQualifiedAccess>]
module Battle =
    let private zero = Rational.ofInt 0

    let initialize (participants: BattleParticipant list) =
        participants
        |> List.map (fun participant -> participant.Combatant)
        |> TurnSimulator.initialize
        |> Result.mapError ScheduleError
        |> Result.bind (fun _ ->
            match participants |> List.tryFind (fun p -> System.String.IsNullOrWhiteSpace p.Team || p.MaxHp <= 0) with
            | Some p when System.String.IsNullOrWhiteSpace p.Team -> Error(InvalidTeam p.Combatant.Id)
            | Some p -> Error(InvalidMaxHp p.Combatant.Id)
            | None ->
                let units =
                    participants
                    |> List.map (fun p ->
                        let c = p.Combatant
                        c.Id,
                        { Id = c.Id
                          Team = p.Team
                          Hp = p.MaxHp
                          MaxHp = p.MaxHp
                          Speed = Rational.ofDecimal c.Speed
                          Gauge = Rational.ofDecimal c.InitialGauge
                          Cooldowns = Map.empty
                          Statuses = Map.empty
                          TurnsConsumed = 0L })

                Ok
                    { Units = Map.ofList units
                      Order = List.map fst units
                      Time = zero
                      TurnsConsumed = 0L
                      ExtraTurn = None })

    let private alive (unit: BattleUnit) = unit.Hp > 0

    let private canAct unit =
        alive unit && not (unit.Statuses |> Map.exists (fun _ status -> status.BlocksAction))

    let private readySkill skillId unit =
        (Map.tryFind skillId unit.Cooldowns |> Option.defaultValue 0) = 0

    let private outcome state =
        match state.Units |> Map.values |> Seq.filter alive |> Seq.map _.Team |> Seq.distinct |> Seq.toList with
        | [] -> Draw
        | [ team ] -> Victory team
        | _ -> Ongoing

    let private updateUnit id update execution =
        let units = execution.State.Units |> Map.change id (Option.map update)
        { execution with State = { execution.State with Units = units } }

    let private emit rules origin event execution =
        let candidates =
            rules.OnEvent execution.State origin event
            |> List.filter (fun action ->
                match action.Kind with
                | Reaction -> true
                | Counter -> origin |> Option.forall (fun parent -> parent.Kind <> Counter)
                | _ -> false)

        { execution with
            Events = event :: execution.Events
            Reactions = List.fold (fun queue action -> action :: queue) execution.Reactions candidates }

    let private setCooldown skillId turns unit =
        let cooldowns =
            if turns > 0 then Map.add skillId turns unit.Cooldowns else Map.remove skillId unit.Cooldowns

        { unit with Cooldowns = cooldowns }

    let private apply rules origin execution operation =
        match operation with
        | Damage(id, amount) ->
            match Map.tryFind id execution.State.Units with
            | Some unit when alive unit && amount >= 0 ->
                let damage = min amount unit.Hp
                let hp = unit.Hp - damage
                let hit =
                    execution
                    |> updateUnit id (fun target -> { target with Hp = hp })
                    |> emit rules origin (Hit(id, damage))

                if hp = 0 then emit rules origin (Died id) hit else hit
            | _ -> execution
        | Revive(id, hp) ->
            match Map.tryFind id execution.State.Units with
            | Some unit when not (alive unit) && hp > 0 ->
                execution
                |> updateUnit id (fun target -> { target with Hp = min hp target.MaxHp })
                |> emit rules origin (Revived id)
            | _ -> execution
        | ModifyGauge(id, delta) ->
            let changes =
                execution.GaugeChanges
                |> Map.change id (fun previous -> Some(Rational.add (Option.defaultValue zero previous) delta))

            { execution with GaugeChanges = changes }
        | GrantExtraTurn id ->
            match execution.State.ExtraTurn, Map.tryFind id execution.State.Units with
            | None, Some unit when alive unit ->
                { execution with State = { execution.State with ExtraTurn = Some id } }
            | _ -> execution
        | ApplyStatus(id, statusId, status) when status.RemainingTurns > 0 && status.TurnStartDamage >= 0 ->
            execution |> updateUnit id (fun unit -> { unit with Statuses = Map.add statusId status unit.Statuses })
        | ApplyStatus _ -> execution
        | SetCooldown(id, skill, turns) -> execution |> updateUnit id (setCooldown skill turns)
        | ReduceCooldown(id, skill, turns) when turns > 0 ->
            execution
            |> updateUnit id (fun unit ->
                let remaining = Map.tryFind skill unit.Cooldowns |> Option.defaultValue 0
                setCooldown skill (remaining - turns) unit)
        | ReduceCooldown _ -> execution
        | ResetCooldown(id, skill) -> execution |> updateUnit id (setCooldown skill 0)
        | QueueFollowUp(id, choice) ->
            let action = { ActorId = id; Choice = choice; Kind = FollowUp }
            { execution with FollowUps = action :: execution.FollowUps }

    let private runAction rules execution action =
        let origin = Some action
        let started = emit rules origin (ActionStarted action) execution

        let resolved =
            rules.Effects action
            |> List.fold (fun current effect ->
                let previous =
                    current.Events
                    |> List.take (current.Events.Length - started.Events.Length)
                    |> List.rev

                effect current.State previous |> List.fold (apply rules origin) current) started

        emit rules origin (ActionFinished action) resolved

    // The front lists are FIFO. Work emitted while draining goes to the corresponding back list.
    let private drain rules execution =
        let rec run followUps reactions current =
            match followUps, current.FollowUps, reactions, current.Reactions with
            | action :: rest, _, _, _ -> execute rest reactions current action
            | [], _ :: _, _, _ -> run (List.rev current.FollowUps) reactions { current with FollowUps = [] }
            | [], [], action :: rest, _ -> execute [] rest current action
            | [], [], [], _ :: _ -> run [] (List.rev current.Reactions) { current with Reactions = [] }
            | [], [], [], [] -> current

        and execute followUps reactions current action =
            let next =
                match Map.tryFind action.ActorId current.State.Units with
                | Some unit when canAct unit && readySkill action.Choice.SkillId unit ->
                    runAction rules current action
                | _ -> emit rules (Some action) (ActionCancelled action) current

            run followUps reactions next

        run [] [] execution

    let private consumeTurn rules execution =
        let tick unit =
            { unit with
                Cooldowns = unit.Cooldowns |> Map.filter (fun _ turns -> turns > 1) |> Map.map (fun _ turns -> turns - 1)
                Statuses =
                    unit.Statuses
                    |> Map.filter (fun _ status -> status.RemainingTurns > 1)
                    |> Map.map (fun _ status -> { status with RemainingTurns = status.RemainingTurns - 1 })
                TurnsConsumed = unit.TurnsConsumed + 1L }

        let ending = execution |> emit rules None (TurnEnding execution.Turn) |> drain rules

        let ended =
            { ending with State = { ending.State with TurnsConsumed = ending.State.TurnsConsumed + 1L } }
            |> updateUnit execution.Turn.ActorId tick
            |> emit rules None (TurnConsumed execution.Turn)
            |> drain rules
            |> updateUnit execution.Turn.ActorId (fun unit -> { unit with Gauge = zero })

        let settled =
            ended.GaugeChanges
            |> Map.fold (fun current id delta ->
                current |> updateUnit id (fun unit ->
                    let gauge = Rational.add unit.Gauge delta
                    { unit with Gauge = if Rational.compare gauge zero < 0 then zero else gauge })) ended

        TurnCompleted(settled.State, List.rev settled.Events, outcome settled.State)

    let private acquire state =
        let next = { state with ExtraTurn = None }

        // Insert future interrupt priorities here, before the extra-turn slot.
        match state.ExtraTurn |> Option.bind (fun id -> Map.tryFind id state.Units) with
        | Some unit when alive unit -> Ok({ ActorId = unit.Id; Source = Extra }, next)
        | _ ->
            state.Order
            |> List.map (fun id -> state.Units[id])
            |> List.filter alive
            |> List.map (fun unit -> { Id = unit.Id; Name = unit.Id; Speed = unit.Speed; Gauge = unit.Gauge })
            |> GaugeSchedule.acquire
            |> Option.map (fun (elapsed, scheduled, actor) ->
                let units =
                    scheduled
                    |> List.fold (fun (units: Map<string, BattleUnit>) entry ->
                        Map.add entry.Id { units[entry.Id] with Gauge = entry.Gauge } units) next.Units

                { ActorId = actor.Id; Source = Normal },
                { next with Units = units; Time = Rational.add next.Time elapsed })
            |> function Some acquired -> Ok acquired | None -> Error(ScheduleError NoReadyActor)

    let advance rules state =
        match outcome state with
        | Ongoing ->
            acquire state
            |> Result.map (fun (turn, acquired) ->
                let execution =
                    { State = acquired
                      Turn = turn
                      Events = []
                      GaugeChanges = Map.empty
                      FollowUps = []
                      Reactions = [] }
                    |> emit rules None (TurnStarted turn)

                let started =
                    acquired.Units[turn.ActorId].Statuses
                    |> Map.fold (fun current _ status ->
                        if status.TurnStartDamage > 0 then
                            apply rules None current (Damage(turn.ActorId, status.TurnStartDamage))
                        else current) execution
                    |> drain rules

                let actor = started.State.Units[turn.ActorId]

                let choices =
                    if canAct actor then
                        rules.Choices started.State actor.Id
                        |> List.filter (fun choice -> readySkill choice.SkillId actor)
                    else []

                match choices with
                | [] -> consumeTurn rules started
                | _ -> AwaitAction { Execution = started; Rules = rules; Options = choices })
        | result -> Ok(BattleEnded result)

    let resume choice decision =
        if List.contains choice decision.Options then
            let action = { ActorId = decision.Turn.ActorId; Kind = Selected; Choice = choice }

            runAction decision.Rules decision.Execution action
            |> drain decision.Rules
            |> consumeTurn decision.Rules
            |> Ok
        else
            Error(InvalidChoice choice)
