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
      Attack: int
      IsDead: bool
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
    | DeathReaction

type PendingAction =
    { ActorId: string
      Kind: ActionKind
      Choice: ActionChoice }

type BattleEvent =
    | TurnStarted of BattleTurn
    | ActionStarted of PendingAction
    | ActionCancelled of PendingAction
    | ActionFinished of PendingAction
    | Hit of targetId: string * damage: int * hpLost: int
    | Died of targetId: string
    | Revived of targetId: string
    | TurnEnding of BattleTurn
    | TurnConsumed of BattleTurn

type EffectEvaluationError =
    | DivisionByZero
    | ExpectedSingleTarget of count: int
    | MissingEffectTarget
    | UnknownEffectActor of actorId: string
    | InvalidEffectValue of parameter: string * Rational

type BattleOperation =
    | Damage of targetId: string * amount: int
    | Heal of targetId: string * amount: int
    | Revive of targetId: string * hp: int
    | ModifyGauge of targetId: string * delta: Rational
    | SetGauge of targetId: string * value: Rational
    | GrantExtraTurn of targetId: string
    | ApplyStatus of targetId: string * statusId: string * BattleStatus
    | RemoveStatus of targetId: string * statusId: string
    | SetCooldown of targetId: string * skillId: string * turns: int
    | ReduceCooldown of targetId: string * skillId: string * turns: int
    | ResetCooldown of targetId: string * skillId: string
    | QueueFollowUp of actorId: string * ActionChoice
    | RunEffectProgram of EffectProgram

and EffectProgram =
    internal | EffectProgram of (BattleState -> Result<EffectBatch, EffectEvaluationError>)

and EffectBatch =
    { Operations: BattleOperation list
      Continue: BattleEvent list -> EffectProgram option }

// Each step receives the state and events produced by preceding steps of the same action.
type EffectStep = BattleState -> BattleEvent list -> BattleOperation list

type BattleRules =
    { Choices: BattleState -> string -> ActionChoice list
      Effects: PendingAction -> EffectStep list
      // Keep or replace reserved targets, or return None to cancel the action.
      ResolveTargets: BattleState -> PendingAction -> string list option
      OnEvent: BattleState -> PendingAction option -> BattleEvent -> PendingAction list }

type BattleError =
    | ScheduleError of SimulationError
    | InvalidTeam of actorId: string
    | InvalidMaxHp of actorId: string
    | InvalidChoice of ActionChoice
    | PendingActionLimitExceeded of BattleTurn * limit: int
    | EffectFailed of PendingAction * EffectEvaluationError

type private GaugeChange =
    | AddGauge of Rational
    | ReplaceGauge of Rational

type private TurnExecution =
    { State: BattleState
      Turn: BattleTurn
      Events: BattleEvent list
      GaugeChanges: Map<string, GaugeChange>
      PendingDeaths: (string * PendingAction option) list
      FollowUps: PendingAction list
      Reactions: PendingAction list
      PendingActionsProcessed: int }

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
    let private pendingActionLimit = 1024

    let initializeWithAttack (attackByUnit: Map<string, int>) (participants: BattleParticipant list) =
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
                          Attack = Map.tryFind c.Id attackByUnit |> Option.defaultValue 0
                          IsDead = false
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

    let initialize participants = initializeWithAttack Map.empty participants

    let private alive (unit: BattleUnit) = not unit.IsDead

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
                | DeathReaction ->
                    match event with
                    | Died id -> id = action.ActorId
                    | _ -> false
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
                let hpLost = min amount unit.Hp
                let hp = unit.Hp - hpLost
                let pending =
                    if hp = 0 && unit.Hp > 0 then
                        { execution with PendingDeaths = (id, origin) :: execution.PendingDeaths }
                    else execution

                pending
                |> updateUnit id (fun target -> { target with Hp = hp })
                |> emit rules origin (Hit(id, amount, hpLost))
            | _ -> execution
        | Heal(id, amount) when amount > 0 ->
            execution |> updateUnit id (fun unit ->
                if alive unit && unit.Hp > 0 then
                    { unit with Hp = unit.Hp + min amount (unit.MaxHp - unit.Hp) }
                else unit)
        | Heal _ -> execution
        | Revive(id, hp) ->
            match Map.tryFind id execution.State.Units with
            | Some unit when not (alive unit) && hp > 0 ->
                execution
                |> updateUnit id (fun target -> { target with Hp = min hp target.MaxHp; IsDead = false })
                |> emit rules origin (Revived id)
            | _ -> execution
        | ModifyGauge(id, delta) ->
            let changes =
                execution.GaugeChanges
                |> Map.change id (function
                    | Some(ReplaceGauge value) -> Some(ReplaceGauge(Rational.add value delta))
                    | Some(AddGauge value) -> Some(AddGauge(Rational.add value delta))
                    | None -> Some(AddGauge delta))

            { execution with GaugeChanges = changes }
        | SetGauge(id, value) ->
            { execution with GaugeChanges = Map.add id (ReplaceGauge value) execution.GaugeChanges }
        | GrantExtraTurn id ->
            match execution.State.ExtraTurn, Map.tryFind id execution.State.Units with
            | None, Some unit when alive unit ->
                { execution with State = { execution.State with ExtraTurn = Some id } }
            | _ -> execution
        | ApplyStatus(id, statusId, status) when status.RemainingTurns > 0 && status.TurnStartDamage >= 0 ->
            execution |> updateUnit id (fun unit -> { unit with Statuses = Map.add statusId status unit.Statuses })
        | ApplyStatus _ -> execution
        | RemoveStatus(id, statusId) ->
            execution |> updateUnit id (fun unit -> { unit with Statuses = Map.remove statusId unit.Statuses })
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
        | RunEffectProgram _ -> invalidOp "Effect programs are executed at the action boundary."

    let private runAction rules execution action =
        let origin = Some action
        let started = emit rules origin (ActionStarted action) execution

        let newEvents before after =
            let rec collect events accumulated =
                if LanguagePrimitives.PhysicalEquality events before.Events then accumulated
                else collect (List.tail events) (List.head events :: accumulated)
            collect after.Events []

        let rec runOperations current operations =
            operations
            |> List.fold (fun result operation ->
                result |> Result.bind (fun execution ->
                    match operation with
                    | RunEffectProgram program -> runProgram execution program
                    | primitive -> Ok(apply rules origin execution primitive))) (Ok current)

        and runProgram current (EffectProgram evaluate) =
            evaluate current.State
            |> Result.mapError (fun error -> EffectFailed(action, error))
            |> Result.bind (fun batch ->
                runOperations current batch.Operations
                |> Result.bind (fun next ->
                    match batch.Continue (newEvents current next) with
                    | Some continuation -> runProgram next continuation
                    | None -> Ok next))

        rules.Effects action
        |> List.fold (fun result effect ->
            result |> Result.bind (fun current ->
                runOperations current (effect current.State (newEvents started current)))) (Ok started)
        |> Result.map (emit rules origin (ActionFinished action))

    let private settleDamage rules execution =
        let deaths = List.rev execution.PendingDeaths
        // Every observer of the batch sees all its deaths already confirmed.
        let settled =
            deaths
            |> List.fold (fun current (id, _) ->
                updateUnit id (fun unit -> { unit with IsDead = true }) current)
                { execution with PendingDeaths = [] }

        deaths |> List.fold (fun current (id, origin) -> emit rules origin (Died id) current) settled

    let private preparePending rules state action =
        Map.tryFind action.ActorId state.Units
        |> Option.filter (fun unit ->
            let eligible = if action.Kind = DeathReaction then unit.IsDead else canAct unit
            eligible && readySkill action.Choice.SkillId unit)
        |> Option.bind (fun _ -> rules.ResolveTargets state action)
        |> Option.map (fun targets -> { action with Choice = { action.Choice with Targets = targets } })

    // The front lists are FIFO. Work emitted while draining goes to the corresponding back list.
    let private drain rules execution =
        let rec run followUps reactions current =
            match followUps, current.FollowUps with
            | action :: rest, _ -> execute rest reactions current action
            | [], _ :: _ -> run (List.rev current.FollowUps) reactions { current with FollowUps = [] }
            | [], [] ->
                let settled = settleDamage rules current

                match reactions, settled.Reactions with
                | action :: rest, _ -> execute [] rest settled action
                | [], _ :: _ -> run [] (List.rev settled.Reactions) { settled with Reactions = [] }
                | [], [] -> Ok settled

        and execute followUps reactions current action =
            if current.PendingActionsProcessed >= pendingActionLimit then
                Error(PendingActionLimitExceeded(current.Turn, pendingActionLimit))
            else
                let counted = { current with PendingActionsProcessed = current.PendingActionsProcessed + 1 }

                let next =
                    match preparePending rules counted.State action with
                    | Some prepared -> runAction rules counted prepared
                    | None -> Ok(emit rules (Some action) (ActionCancelled action) counted)

                match next with
                | Ok execution -> run followUps reactions execution
                | Error error -> Error error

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

        execution
        |> emit rules None (TurnEnding execution.Turn)
        |> drain rules
        |> Result.bind (fun ending ->
            { ending with State = { ending.State with TurnsConsumed = ending.State.TurnsConsumed + 1L } }
            |> updateUnit execution.Turn.ActorId tick
            |> emit rules None (TurnConsumed execution.Turn)
            |> drain rules)
        |> Result.map (fun ended ->
            let reset = ended |> updateUnit execution.Turn.ActorId (fun unit -> { unit with Gauge = zero })

            let settled =
                reset.GaugeChanges
                |> Map.fold (fun current id change ->
                    current |> updateUnit id (fun unit ->
                        let gauge =
                            match change with
                            | AddGauge delta -> Rational.add unit.Gauge delta
                            | ReplaceGauge value -> value
                        { unit with Gauge = if Rational.compare gauge zero < 0 then zero else gauge })) reset

            TurnCompleted(settled.State, List.rev settled.Events, outcome settled.State))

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
            |> Result.bind (fun (turn, acquired) ->
                let execution =
                    { State = acquired
                      Turn = turn
                      Events = []
                      GaugeChanges = Map.empty
                      PendingDeaths = []
                      FollowUps = []
                      Reactions = []
                      PendingActionsProcessed = 0 }
                    |> emit rules None (TurnStarted turn)

                acquired.Units[turn.ActorId].Statuses
                |> Map.fold (fun current _ status ->
                    if status.TurnStartDamage > 0 then
                        apply rules None current (Damage(turn.ActorId, status.TurnStartDamage))
                    else current) execution
                |> drain rules
                |> Result.bind (fun started ->
                    let actor = started.State.Units[turn.ActorId]

                    let choices =
                        if canAct actor then
                            rules.Choices started.State actor.Id
                            |> List.filter (fun choice -> readySkill choice.SkillId actor)
                        else []

                    match choices with
                    | [] -> consumeTurn rules started
                    | _ -> Ok(AwaitAction { Execution = started; Rules = rules; Options = choices })))
        | result -> Ok(BattleEnded result)

    let resume choice decision =
        if List.contains choice decision.Options then
            let action = { ActorId = decision.Turn.ActorId; Kind = Selected; Choice = choice }

            runAction decision.Rules decision.Execution action
            |> Result.bind (drain decision.Rules)
            |> Result.bind (consumeTurn decision.Rules)
        else
            Error(InvalidChoice choice)
