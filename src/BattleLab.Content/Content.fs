namespace BattleLab.Content

open BattleLab.Engine
open BattleLab.Engine.EffectAst

type Skill =
    { Id: string
      Cooldown: int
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
            let skills =
                definition.Skills |> Map.map (fun id skill ->
                    let level = Map.tryFind id input.Levels |> Option.defaultValue 1
                    let unlocked =
                        definition.Unlocks |> List.collect (fun (gate, target, changes) ->
                            if target = id && enabled gate then changes else [])
                    let changes = (skill.Levels |> List.take (level - 1) |> List.concat) @ unlocked
                    List.fold change skill.Base changes)
            let triggers = definition.Passive @ (skills |> Map.toList |> List.collect (snd >> _.Triggers))
            let ids = List.map (fun (trigger: Trigger) -> trigger.Id) triggers
            if List.distinct ids <> ids then Error "Duplicate configured trigger ID"
            else Ok { DefinitionId = definition.Id; Input = input; Skills = skills; Triggers = triggers }

type Scenario =
    { Seed: uint64
      MaxTurns: int
      Units: ConfiguredUnit list
      Statuses: StatusDefinition list
      Actions: (string * ActionChoice) list }

type ScenarioResult = { State: BattleState; Events: BattleEvent list; Outcome: BattleOutcome }

[<RequireQualifiedAccess>]
module Scenario =
    let run (scenario: Scenario) =
        let inputs = scenario.Units |> List.map _.Input
        let byUnit get = inputs |> List.map (fun input -> input.Participant.Combatant.Id, get input) |> Map.ofList
        let units = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit) |> Map.ofList
        let triggers =
            scenario.Units |> List.collect (fun unit -> unit.Triggers |> List.map (fun trigger -> unit.Input.Participant.Combatant.Id, trigger))
            |> TriggerEvaluator.compileWithStatuses scenario.Statuses
        let rules (actions: (string * ActionChoice) list) =
            { Choices = fun _ id ->
                match actions with
                | (actor, choice) :: _ when actor = id -> [ choice ]
                | _ -> []
              ResolveTargets = fun _ action -> Some action.Choice.Targets
              Effects = fun action ->
                let skill = units[action.ActorId].Skills[action.Choice.SkillId]
                let effects =
                    Sequence ((skill.Effects |> List.map snd) @
                        [ ForTargets(Target.create Self, AssignCooldown(skill.Id, number skill.Cooldown)) ])
                EffectEvaluator.steps action effects
              OnEvent = fun _ _ _ -> [] }
        let rec loop turns (actions: (string * ActionChoice) list) state history outcome =
            let complete state history outcome =
                match actions with
                | [] -> Ok { State = state; Events = List.rev history |> List.concat; Outcome = outcome }
                | (actor, choice) :: _ -> Error $"Unconsumed action {actor}/{choice.SkillId}"
            if turns = scenario.MaxTurns then complete state history outcome
            else
                Battle.advanceWithTriggers (rules actions) triggers state
                |> Result.mapError (sprintf "%A")
                |> Result.bind (fun progress ->
                    let next remaining = function
                        | TurnCompleted(updated, events, result) -> loop (turns + 1) remaining updated (events :: history) result
                        | BattleEnded result -> complete state history result
                        | AwaitAction _ -> Error "Unexpected second decision"
                    match progress, actions with
                    | AwaitAction decision, (actor, choice) :: rest when decision.Turn.ActorId = actor ->
                        Battle.resume choice decision |> Result.mapError (sprintf "%A") |> Result.bind (next rest)
                    | AwaitAction decision, _ -> Error $"Missing action for {decision.Turn.ActorId}"
                    | other, _ -> next actions other)
        Battle.initializeWithApplicationStats scenario.Seed (byUnit _.Attack) (byUnit _.Defense)
            (byUnit _.Damage) (byUnit _.Application) (List.map _.Participant inputs)
        |> Result.mapError (sprintf "%A")
        |> Result.bind (fun state ->
            let hp = byUnit _.InitialHp
            let state = { state with Units = state.Units |> Map.map (fun id unit -> { unit with Hp = hp[id] }) }
            loop 0 scenario.Actions state [] Ongoing)
