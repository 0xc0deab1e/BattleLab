namespace BattleLab.Content

open BattleLab.Engine
open BattleLab.Engine.EffectAst

type Skill =
    { Id: string
      Cooldown: int
      InputTargets: (Target * int) option
      Effects: (string * Effect) list
      Triggers: Trigger list }

type SkillChange =
    | SetSkillCooldown of int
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
                else Ok { DefinitionId = definition.Id; Input = input; Skills = skills; Triggers = triggers })

type Scenario =
    { Seed: uint64
      MaxTurns: int
      Units: ConfiguredUnit list
      Statuses: StatusDefinition list
      Actions: (string * ActionChoice) list }

type ScenarioResult = { State: BattleState; Events: BattleEvent list; Outcome: BattleOutcome }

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
        let eligibleTargets state actor choice selector =
            let action = PendingAction.create actor Selected choice (UseSkill FromSkillEffect)
            EffectEvaluator.resolveTargets state action selector |> Result.toOption |> Option.defaultValue []
        let living (state: BattleState) id = Map.tryFind id state.Units |> Option.exists (fun unit -> not unit.IsDead)
        let validate state actor (choice: ActionChoice) =
            let distinct = List.distinct choice.Targets = choice.Targets
            distinct &&
                match getSkill actor choice.SkillId with
                | None -> false
                | Some { InputTargets = None } -> List.forall (living state) choice.Targets
                | Some { InputTargets = Some(selector, count) } ->
                    let allowed = eligibleTargets state actor choice selector |> Set.ofList
                    choice.Targets.Length = count && List.forall (fun id -> Set.contains id allowed) choice.Targets
        let rules =
            { Choices = fun state actor ->
                units[actor].Skills |> Map.toList |> List.choose (fun (id, skill) ->
                    let choice = { SkillId = id; Targets = [] }
                    match skill.InputTargets with
                    | Some(selector, count) when (eligibleTargets state actor choice selector).Length < count -> None
                    | _ -> Some choice)
              ResolveTargets = fun state action ->
                if validate state action.ActorId action.Choice then Some action.Choice.Targets else None
              Effects = fun action ->
                match getSkill action.ActorId action.Choice.SkillId with
                | None -> []
                | Some skill ->
                    let effects =
                        Sequence ((skill.Effects |> List.map snd) @
                            [ ForTargets(Target.create Self, AssignCooldown(skill.Id, number skill.Cooldown)) ])
                    EffectEvaluator.steps action effects
              OnEvent = fun _ _ _ -> [] }
        let initial =
            Battle.initializeWithApplicationStats scenario.Seed (byUnit _.Attack) (byUnit _.Defense)
                (byUnit _.Damage) (byUnit _.Application) (List.map _.Participant inputs)
            |> Result.mapError (sprintf "%A")
            |> Result.map (fun state ->
                let hp = byUnit _.InitialHp
                { state with Units = state.Units |> Map.map (fun id unit -> { unit with Hp = hp[id] }) })
        initial |> Result.map (fun state -> state, rules, triggers, validate)

    let run (scenario: Scenario) =
        let execute state rules triggers validate =
          let rec loop turns (actions: (string * ActionChoice) list) state history outcome =
            let complete state history outcome =
                match actions with
                | [] -> Ok { State = state; Events = List.rev history |> List.concat; Outcome = outcome }
                | (actor, choice) :: _ -> Error $"Unconsumed action {actor}/{choice.SkillId}"
            if turns = scenario.MaxTurns then complete state history outcome
            else
                Battle.advanceWithTriggers rules triggers state
                |> Result.mapError (sprintf "%A")
                |> Result.bind (fun progress ->
                    let next remaining = function
                        | TurnCompleted(updated, events, result) ->
                            let missing =
                                events |> List.tryPick (function
                                    | SkillUsed trace ->
                                        let action = trace.Action
                                        let unit = scenario.Units |> List.find (fun unit -> unit.Input.Participant.Combatant.Id = action.ActorId)
                                        if Map.containsKey action.Choice.SkillId unit.Skills then None
                                        else Some $"Unknown runtime skill {action.ActorId}/{action.Choice.SkillId}"
                                    | _ -> None)
                            match missing with
                            | Some error -> Error error
                            | None -> loop (turns + 1) remaining updated (events :: history) result
                        | BattleEnded result -> complete state history result
                        | AwaitAction _ -> Error "Unexpected second decision"
                    match progress, actions with
                    | AwaitAction decision, (actor, choice) :: rest when decision.Turn.ActorId = actor ->
                        if not (List.exists (fun (option: ActionChoice) -> option.SkillId = choice.SkillId) decision.Choices) then
                            Error $"Unavailable skill {actor}/{choice.SkillId}"
                        elif not (validate decision.State actor choice) then Error $"Invalid targets for {actor}/{choice.SkillId}"
                        else Battle.resumeWithTargets validate choice decision |> Result.mapError (sprintf "%A") |> Result.bind (next rest)
                    | AwaitAction decision, (actor, _) :: _ -> Error $"Action order mismatch: expected {decision.Turn.ActorId}, received {actor}"
                    | AwaitAction decision, _ -> Error $"Missing action for {decision.Turn.ActorId}"
                    | other, _ -> next actions other)
          loop 0 scenario.Actions state [] Ongoing
        prepare scenario |> Result.bind (fun (state, rules, triggers, validate) -> execute state rules triggers validate)
