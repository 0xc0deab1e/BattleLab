namespace BattleLab.Content

open BattleLab.Engine
open BattleLab.Engine.EffectAst

type InputTargetPolicy = NoInput | SelectTargets of Target * int | Unrestricted

type Skill =
    { Id: string
      Cooldown: int
      InputTargets: InputTargetPolicy
      Effects: (string * Effect) list
      Triggers: Trigger list }

type SkillChange =
    | SetSkillCooldown of int
    | SetInputTargets of InputTargetPolicy
    | PutEffect of string * Effect
    | RemoveEffect of string
    | PutTrigger of Trigger
    | RemoveTrigger of string

type SkillDefinition = { Base: Skill; Levels: SkillChange list list }
type Unlock = Growth of int | Equipment of string
type BaseStats = { Speed: decimal; MaxHp: int; Attack: int; Defense: int }
type UnitDefinition =
    { Id: string
      Defaults: BaseStats option
      Element: Element option
      InnateImmunities: Set<ImmunityRule>
      Skills: Map<string, SkillDefinition>
      Passive: Trigger list
      Unlocks: (Unlock * string * SkillChange list) list }

type UnitConfig =
    { Participant: BattleParticipant
      InitialHp: int
      Attack: int
      Defense: int
      Damage: DamageStats
      Application: ApplicationProfile
      Growth: int
      Equipment: Set<string>
      Levels: Map<string, int> }

type ConfiguredUnit =
    { DefinitionId: string
      Input: UnitConfig
      Skills: Map<string, Skill>
      Triggers: Trigger list }

[<RequireQualifiedAccess>]
module Content =
    let private put id value entries =
        if List.exists (fst >> (=) id) entries then
            entries |> List.map (fun (key, old) -> if key = id then key, value else key, old)
        else entries @ [ id, value ]

    let private change (skill: Skill) = function
        | SetSkillCooldown n -> { skill with Cooldown = n }
        | SetInputTargets policy -> { skill with InputTargets = policy }
        | PutEffect(id, effect) -> { skill with Effects = put id effect skill.Effects }
        | RemoveEffect id -> { skill with Effects = List.filter (fst >> (<>) id) skill.Effects }
        | PutTrigger trigger ->
            let rows = List.map (fun (item: Trigger) -> item.Id, item) skill.Triggers
            { skill with Triggers = put trigger.Id trigger rows |> List.map snd }
        | RemoveTrigger id -> { skill with Triggers = List.filter (fun (item: Trigger) -> item.Id <> id) skill.Triggers }

    let private duplicate ids = Set.count (Set.ofList ids) <> List.length ids

    let configure (definition: UnitDefinition) (input: UnitConfig) =
        let invalidLevel =
            input.Levels |> Map.toList |> List.tryFind (fun (id, level) ->
                match Map.tryFind id definition.Skills with
                | None -> true
                | Some skill -> level < 1 || level > 1 + skill.Levels.Length)
        let unknownUnlock = definition.Unlocks |> List.tryFind (fun (_, id, _) -> not (Map.containsKey id definition.Skills))
        match invalidLevel, unknownUnlock with
        | Some(id, level), _ -> Error $"Invalid level {level} for skill {id}"
        | _, Some(_, id, _) -> Error $"Unknown unlock skill {id}"
        | _ ->
            let enabled = function Growth level -> input.Growth >= level | Equipment id -> Set.contains id input.Equipment
            let configureSkill id (skill: SkillDefinition) =
                    let baseTriggers = skill.Base.Triggers |> List.map _.Id
                    let baseEffects = skill.Base.Effects |> List.map fst
                    let level = Map.tryFind id input.Levels |> Option.defaultValue 1
                    let unlocked =
                        definition.Unlocks |> List.collect (fun (gate, target, changes) ->
                            if target = id && enabled gate then changes else [])
                    let changes = (skill.Levels |> List.take (level - 1) |> List.concat) @ unlocked
                    let apply current patch =
                        match patch with
                        | RemoveEffect key when not (List.exists (fst >> (=) key) current.Effects) ->
                            Error $"Skill {id}: unknown effect {key}"
                        | RemoveTrigger key when not (List.exists (fun (t: Trigger) -> t.Id = key) current.Triggers) ->
                            Error $"Skill {id}: unknown trigger {key}"
                        | _ -> Ok(change current patch)
                    if duplicate baseTriggers || duplicate baseEffects then Error $"Skill {id}: duplicate base effect or trigger ID"
                    else changes |> List.fold (fun result patch -> Result.bind (fun current -> apply current patch) result) (Ok skill.Base)
            definition.Skills
            |> Map.fold (fun result id skill ->
                result |> Result.bind (fun built -> configureSkill id skill |> Result.map (fun configured -> Map.add id configured built))) (Ok Map.empty)
            |> Result.bind (fun skills ->
                let triggers = definition.Passive @ (skills |> Map.toList |> List.collect (snd >> _.Triggers))
                if duplicate (triggers |> List.map _.Id) then Error "Duplicate configured trigger ID"
                else
                    let application = { input.Application with InnateImmunities = Set.union input.Application.InnateImmunities definition.InnateImmunities }
                    Ok { DefinitionId = definition.Id; Input = { input with Application = application }; Skills = skills; Triggers = triggers })

type Scenario =
    { Seed: uint64
      MaxTurns: int
      Units: ConfiguredUnit list
      Statuses: StatusDefinition list
      Actions: (string * ActionChoice) list }

type ScenarioResult = { State: BattleState; Events: BattleEvent list; Outcome: BattleOutcome }


type SkillOption =
    { SkillId: string
      Policy: InputTargetPolicy
      EligibleTargets: string list }

type Simulation =
    private
        { Current: BattleState
          Rules: BattleRules
          Triggers: BattleTriggers
          Contract: ActionContract
          Describe: ActionDecision -> SkillOption list
          MaxTurns: int
          Turns: int
          Outcome: BattleOutcome }
    member simulation.State = simulation.Current
    member simulation.TurnsCompleted = simulation.Turns
    member simulation.TurnLimit = simulation.MaxTurns
    member simulation.Result = simulation.Outcome

type SimulationDecision =
    private { Simulation: Simulation; Engine: ActionDecision }
    member decision.Action = decision.Engine
    member decision.Options = decision.Simulation.Describe decision.Engine

type SimulationStep =
    | InputRequired of SimulationDecision
    | TurnAdvanced of Simulation * BattleEvent list
    | SimulationEnded of Simulation * BattleOutcome
    | TurnLimitReached of Simulation

[<RequireQualifiedAccess>]
type ScenarioRunError =
    | Preparation of string
    | MissingAction of actor: string
    | ActionOrderMismatch of expected: string * received: string
    | UnconsumedAction of actor: string * skill: string * reason: string
    | Engine of BattleError

[<RequireQualifiedAccess>]
module Scenario =
    let prepare (scenario: Scenario) =
        let inputs = scenario.Units |> List.map _.Input
        let byUnit get = inputs |> List.map (fun input -> input.Participant.Combatant.Id, get input) |> Map.ofList
        let units = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit) |> Map.ofList
        let triggers =
            scenario.Units |> List.collect (fun unit -> unit.Triggers |> List.map (fun trigger -> unit.Input.Participant.Combatant.Id, trigger))
            |> TriggerEvaluator.compileWithStatuses scenario.Statuses
        let getSkill actor id = Map.tryFind actor units |> Option.bind (fun unit -> Map.tryFind id unit.Skills)
        let inputTargets (state: BattleState) actor id =
            match units[actor].Skills[id].InputTargets with
            | NoInput -> Ok(Some 0, [])
            | Unrestricted -> Ok(None, state.Order |> List.filter (fun key -> not state.Units[key].IsDead))
            | SelectTargets(selector, count) ->
                let choice = { SkillId = id; Targets = [] }
                let action = PendingAction.create actor Selected choice (UseSkill FromSkillEffect)
                EffectEvaluator.resolveTargets state action selector |> Result.map (fun ids -> Some count, ids)
        let invalidInputPolicy =
            scenario.Units |> List.exists (fun unit ->
                unit.Skills |> Map.exists (fun _ skill ->
                    match skill.InputTargets with
                    | SelectTargets(selector, count) -> count < 0 || not (Target.isInputSelector selector)
                    | _ -> false))
        let rules =
            { Choices = fun _ actor ->
                units[actor].Skills |> Map.toList |> List.map (fun (id,_) -> { SkillId = id; Targets = [] })
              ResolveTargets = fun _ action -> Some action.Choice.Targets
              Effects = fun action ->
                let skill = units[action.ActorId].Skills[action.Choice.SkillId]
                let effects =
                    Sequence ((skill.Effects |> List.map snd) @
                        [ ForTargets(Target.create Self, AssignCooldown(skill.Id, number skill.Cooldown)) ])
                EffectEvaluator.steps action effects
              OnEvent = fun _ _ _ -> [] }
        let initial =
            Battle.initializeWithApplicationStats scenario.Seed (byUnit _.Attack) (byUnit _.Defense)
                (byUnit _.Damage) (byUnit _.Application) (List.map _.Participant inputs)
            |> Result.mapError (sprintf "%A")
            |> Result.bind (fun state ->
                let hp = byUnit _.InitialHp
                if invalidInputPolicy then Error "Invalid input target policy: requires a pre-action deterministic selector"
                elif scenario.MaxTurns < 0 then Error "Turn limit cannot be negative"
                elif state.Units |> Map.exists (fun id unit -> hp[id] < 1 || hp[id] > unit.MaxHp) then
                    Error "Initial HP is outside 1..MaxHp"
                else
                    Battle.validateTriggers triggers state
                    |> Result.mapError (sprintf "%A")
                    |> Result.map (fun () ->
                        { state with Units = state.Units |> Map.map (fun id unit -> { unit with Hp = hp[id] }) }))

        let contract =
            { HasSkill = fun actor id -> (getSkill actor id).IsSome
              InputTargets = inputTargets }
        let describe (decision: ActionDecision) =
            let actor = decision.Turn.ActorId
            decision.SkillIds |> List.map (fun id ->
                let policy = units[actor].Skills[id].InputTargets
                let _, candidates = decision.TargetCandidates id |> Option.get
                { SkillId = id; Policy = policy; EligibleTargets = candidates })
        initial |> Result.map (fun state ->
            { Current = state; Rules = rules; Triggers = triggers; Contract = contract; Describe = describe
              MaxTurns = scenario.MaxTurns; Turns = 0
              Outcome = Battle.outcome state })

    let private progress simulation = function
        | AwaitAction decision -> InputRequired { Simulation = simulation; Engine = decision }
        | TurnCompleted(state, events, outcome) ->
            TurnAdvanced({ simulation with Current = state; Turns = simulation.Turns + 1; Outcome = outcome },events)
        | BattleEnded outcome -> SimulationEnded(simulation,outcome)

    let advance simulation =
        match simulation.Outcome with
        | Ongoing when simulation.Turns >= simulation.MaxTurns -> Ok(TurnLimitReached simulation)
        | Ongoing ->
            Battle.advanceWithContract simulation.Contract simulation.Rules simulation.Triggers simulation.Current
            |> Result.map (progress simulation)
        | outcome -> Ok(SimulationEnded(simulation,outcome))

    let advanceUntilInput simulation =
        let rec loop history current =
            advance current |> Result.bind (function
                | TurnAdvanced(next, events) -> loop (events :: history) next
                | step -> Ok(step, List.rev history |> List.concat))
        loop [] simulation

    let submit choice decision =
        Battle.resume choice decision.Engine |> Result.map (progress decision.Simulation)

    let describeRunError = function
        | ScenarioRunError.Preparation message -> message
        | ScenarioRunError.MissingAction actor -> $"Missing action for {actor}"
        | ScenarioRunError.ActionOrderMismatch(expected,actual) -> $"Action order mismatch: expected {expected}, received {actual}"
        | ScenarioRunError.UnconsumedAction(actor,skill,reason) -> $"Unconsumed action {actor}/{skill} after {reason}"
        | ScenarioRunError.Engine (UnknownSkill(actor,skill)) -> $"Unknown runtime skill {actor}/{skill}"
        | ScenarioRunError.Engine (UnavailableSkill(actor,skill)) -> $"Unavailable skill {actor}/{skill}"
        | ScenarioRunError.Engine (InvalidActionTargets(actor,choice)) -> $"Invalid targets for {actor}/{choice.SkillId}"
        | ScenarioRunError.Engine error -> sprintf "%A" error

    let runDetailed (scenario: Scenario) =
        let rec consume (actions: (string * ActionChoice) list) history step =
            let finish reason (simulation: Simulation) outcome =
                match actions with
                | [] -> Ok { State = simulation.State; Events = List.rev history |> List.concat; Outcome = outcome }
                | (actor,choice) :: _ -> Error(ScenarioRunError.UnconsumedAction(actor,choice.SkillId,reason))
            match step with
            | SimulationEnded(simulation,outcome) -> finish "battle ended" simulation outcome
            | TurnLimitReached simulation -> finish "turn limit" simulation simulation.Outcome
            | TurnAdvanced(simulation,events) ->
                advance simulation |> Result.mapError ScenarioRunError.Engine |> Result.bind (consume actions (events::history))
            | InputRequired decision ->
                let actor = decision.Action.Turn.ActorId
                match actions with
                | (expected,choice) :: rest when expected = actor ->
                    submit choice decision |> Result.mapError ScenarioRunError.Engine |> Result.bind (consume rest history)
                | (expected,_) :: _ -> Error(ScenarioRunError.ActionOrderMismatch(actor,expected))
                | [] -> Error(ScenarioRunError.MissingAction actor)
        prepare scenario
        |> Result.mapError ScenarioRunError.Preparation
        |> Result.bind (advance >> Result.mapError ScenarioRunError.Engine)
        |> Result.bind (consume scenario.Actions [])

    let run scenario = runDetailed scenario |> Result.mapError describeRunError
