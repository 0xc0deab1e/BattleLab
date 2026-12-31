namespace BattleLab.Content

open BattleLab.Engine
open BattleLab.Engine.EffectAst

type InputTargetPolicy =
    | NoInput
    | SelectTargets of Target * int
    | Unrestricted
    | IfTargets of Condition * InputTargetPolicy * InputTargetPolicy

type Skill =
    { Id: string
      Cooldown: int
      SetCooldownBeforeEffects: bool
      PreventsEnemyResponses: bool
      ChainCost: int
      InputTargets: InputTargetPolicy
      Selectable: bool
      SelectionCondition: Condition option
      ApplicationBonus: Value option
      DamagePolicy: DamagePolicy
      DamagePolicyRules: DamagePolicyRule list
      Classification: SkillClassification option
      Effects: (string * Effect) list
      Triggers: Trigger list
      Burst: BurstTier list }

and BurstTier =
    { Cost: int
      MinimumGrowth: int
      Changes: SkillChange list }

and SkillChange =
    | SetSkillCooldown of int
    | SetPreventsEnemyResponses of bool
    | SetInputTargets of InputTargetPolicy
    | SetApplicationBonus of Value
    | SetDamagePolicy of DamagePolicy
    | AddDamagePolicyRule of DamagePolicyRule
    | PutEffect of string * Effect
    | RemoveEffect of string
    | PutTrigger of Trigger
    | RemoveTrigger of string

type SkillDefinition = { Base: Skill; Levels: SkillChange list list }
type EquipmentRank = { Stars: int option; Enhancement: int option; Breakthrough: int option }

[<RequireQualifiedAccess>]
type EquipmentStaticStat = MaxHp | Defense

type EquipmentFamily =
    { Aliases: Map<string, int>
      StatStages: Map<EquipmentStaticStat * string, Map<int, Rational>> }

type Unlock = Growth of int | GrowthByStatSource of int * assembled: bool | Equipment of string
            | EquipmentByStatSource of string * assembled: bool
            | EquipmentAtLeast of string * EquipmentRank * assembled: bool option

type EffectContribution =
    { Passives: (Unlock option * Trigger) list
      AdvantageAttackStartAp: (Unlock * int) list
      TeamReceivedHealing: (Unlock * int) list
      EnemyAttackReduction: (Unlock * int) list
      AdvantageAttackStartCp: (Unlock * int) list
      WeaknessBonuses: (Unlock option * string * Value) list
      WeaknessModifiers: (Unlock option * string * (WeaknessScope * WeaknessAmount)) list
      DamagePolicyRules: (Unlock option * string * DamagePolicyRule) list
      DamageRateModifiers: (Unlock option * string * (DamageRateScope * DamageRateModifier)) list }

type EquipmentDefinition =
    { Id: string
      DisplayName: string option
      Contribution: EffectContribution }

type BaseStats =
    { Speed: decimal
      MaxHp: int
      Attack: int
      Defense: int
      Damage: DamageStats
      Application: ApplicationProfile }
type UnitDefinition =
    { Id: string
      GrowthRange: (int * int) option
      EquipmentMaxHp: Map<string, Rational>
      EquipmentDefense: Map<string, Rational>
      EquipmentFamilies: Map<string, EquipmentFamily>
      WeaknessBonuses: (Unlock * Value) list
      WeaknessModifiers: (Unlock option * (WeaknessScope * WeaknessAmount)) list
      AllyGrowthMaxHp: Map<int, Rational>
      Defaults: BaseStats option
      Element: Element option
      BattleType: string option
      CombatTags: Set<CombatTag>
      UltimateSkill: string option
      SkillSlots: Map<int, string>
      BasicSkill: string option
      AssistSkill: string option
      InnateImmunities: Set<ImmunityRule>
      LethalForm: (LethalForm * Map<string, string>) option
      Skills: Map<string, SkillDefinition>
      Passive: (Unlock option * Trigger) list
      Unlocks: (Unlock * string * SkillChange list) list }

[<RequireQualifiedAccess>]
module TeamTalisman =
    let statEffect = function
        | "max_hp" -> Some TeamMaxHpRate
        | "attack" -> Some (TeamStatRate AttackStat)
        | "defense" -> Some (TeamStatRate DefenseStat)
        | "effectiveness" -> Some (TeamStatRate EffectivenessStat)
        | "resilience" -> Some (TeamStatRate ResilienceStat)
        | "critical_rate" -> Some (TeamStatAdd CriticalRateStat)
        | "critical_damage" -> Some (TeamStatAdd CriticalDamageStat)
        | "damage_increase" -> Some (TeamStatAdd DamageIncreaseStat)
        | "damage_reduction" -> Some (TeamStatAdd DamageReductionStat)
        | _ -> None

type AffinityBattleInput =
    { AttackDelta: int
      DefenseDelta: int
      HpDelta: int
      DailyGiftEligibility: int }

type UnitConfig =
    { Participant: BattleParticipant
      InitialHp: int
      InitialAp: int
      MaxAp: int option
      InitialWeaknessGauge: WeaknessGauge option
      Attack: int
      Defense: int
      Damage: DamageStats
      Application: ApplicationProfile
      Growth: int
      AssembledStats: bool
      Affinity: AffinityBattleInput option
      BreakDamageBonusPermille: int
      RevengeSetTier: int
      PatienceSetTier: int
      SwiftnessSetTier: int
      FortificationCharges: int
      WeaknessDamageBonusPermille: int
      AugmentationDamageBonusPermille: int
      ArmorEntryAp: int
      ExclusiveKillAp: int
      ExclusiveHitAp: int
      ArmorEntryImmunity: bool
      LifestealPermille: int
      CounterRatePermille: int
      ArmorDamageReductionPermille: int
      TeamStatOptions: TeamStatOption list
      Equipment: Set<string>
      EquipmentRanks: Map<string, EquipmentRank>
      Levels: Map<string, int> }

type ConfiguredUnit =
    { Definition: UnitDefinition
      EquipmentDefinitions: Map<string, EquipmentDefinition>
      UltimateSkill: string option
      Input: UnitConfig
      EquippedHp: int * int
      Skills: Map<string, Skill>
      WeaknessBonuses: Value list
      WeaknessModifiers: (WeaknessScope * WeaknessAmount) list
      DamagePolicyRules: DamagePolicyRule list
      DamageRateModifiers: (DamageRateScope * DamageRateModifier) list
      AdvantageAttackStartAp: int option
      TeamReceivedHealing: int
      EnemyAttackReductionPermille: int
      AdvantageAttackStartCp: int option
      Triggers: Trigger list }
    member unit.DefinitionId = unit.Definition.Id

[<RequireQualifiedAccess>]
module Content =
    let private put id value entries =
        if List.exists (fst >> (=) id) entries then
            entries |> List.map (fun (key, old) -> if key = id then key, value else key, old)
        else entries @ [ id, value ]

    let private change (skill: Skill) = function
        | SetSkillCooldown n -> { skill with Cooldown = n }
        | SetPreventsEnemyResponses enabled -> { skill with PreventsEnemyResponses = enabled }
        | SetInputTargets policy -> { skill with InputTargets = policy }
        | SetApplicationBonus value -> { skill with ApplicationBonus = Some value }
        | SetDamagePolicy policy -> { skill with DamagePolicy = policy; DamagePolicyRules = [] }
        | AddDamagePolicyRule rule -> { skill with DamagePolicyRules = skill.DamagePolicyRules @ [rule] }
        | PutEffect(id, effect) -> { skill with Effects = put id effect skill.Effects }
        | RemoveEffect id -> { skill with Effects = List.filter (fst >> (<>) id) skill.Effects }
        | PutTrigger trigger ->
            let rows = List.map (fun (item: Trigger) -> item.Id, item) skill.Triggers
            { skill with Triggers = put trigger.Id trigger rows |> List.map snd }
        | RemoveTrigger id -> { skill with Triggers = List.filter (fun (item: Trigger) -> item.Id <> id) skill.Triggers }

    let internal burstVariant level (skill: Skill) =
        skill.Burst
        |> List.take level
        |> List.collect _.Changes
        |> List.fold change skill

    let private duplicate ids = Set.count (Set.ofList ids) <> List.length ids

    let private activeEffects enabled entries =
        entries |> List.fold (fun active (gate, id, value) ->
            if Option.forall enabled gate then put id value active else active) []

    let internal scopedPassives source (id: string) enabled passives =
        let prefix = source + "/" + System.Uri.EscapeDataString id + "/"
        passives
        |> List.map (fun (gate, (trigger: Trigger)) -> gate, trigger.Id, trigger)
        |> activeEffects enabled
        |> List.map (fun (id, trigger) -> { trigger with Id = prefix + id })

    let private familyMembers id family =
        family.Aliases |> Map.add id 0

    let internal equipmentStatRate stat (definition: UnitDefinition) (input: UnitConfig) =
        let baseRate = Rational.ofInt 1
        if input.AssembledStats then baseRate
        else
            let legacy =
                match stat with
                | EquipmentStaticStat.MaxHp -> definition.EquipmentMaxHp
                | EquipmentStaticStat.Defense -> definition.EquipmentDefense
            let families = definition.EquipmentFamilies |> Map.toList
            let familyRate rate (id, family) =
                let members = familyMembers id family
                let equippedRanks =
                    members |> Map.toList |> List.choose (fun (memberId, implicitRank) ->
                        if not (Set.contains memberId input.Equipment) then None
                        else
                            let explicitRank = Map.tryFind memberId input.EquipmentRanks |> Option.bind _.Enhancement
                            Some(max implicitRank (defaultArg explicitRank 0)))
                match equippedRanks with
                | [] -> rate
                | _ ->
                    let enhancement = List.max equippedRanks
                    let bonusAt stages =
                        stages |> Map.toList |> List.tryFindBack (fun (rank, _) -> rank <= enhancement) |> Option.map snd
                    let legacyStages =
                        members |> Map.toList |> List.choose (fun (memberId, rank) ->
                            Map.tryFind memberId legacy |> Option.map (fun bonus -> rank, bonus))
                        |> Map.ofList
                    let bonuses =
                        family.StatStages |> Map.toList |> List.choose (fun ((kind, _), stages) ->
                            if kind = stat then bonusAt stages else None)
                    Option.toList (bonusAt legacyStages) @ bonuses |> List.fold Rational.add rate
            let familyIds =
                families |> List.collect (fun (id, family) -> familyMembers id family |> Map.keys |> List.ofSeq) |> Set.ofList
            let legacyRate =
                legacy |> Map.fold (fun rate id bonus ->
                    if Set.contains id input.Equipment && not (Set.contains id familyIds) then Rational.add rate bonus else rate) baseRate
            List.fold familyRate legacyRate families

    let configureWithEquipment (equipmentDefinitions: Map<string, EquipmentDefinition>) (definition: UnitDefinition) (input: UnitConfig) =
        let hpRate = equipmentStatRate EquipmentStaticStat.MaxHp definition input
        let scaleHp hp = bigint (hp: int) * hpRate.Numerator / hpRate.Denominator
        let maxHp = scaleHp input.Participant.MaxHp
        let initialHp = scaleHp input.InitialHp
        let invalidLevel =
            input.Levels |> Map.toList |> List.tryFind (fun (id, level) ->
                match Map.tryFind id definition.Skills with
                | None -> true
                | Some skill -> level < 1 || level > 1 + skill.Levels.Length)
        let unknownUnlock = definition.Unlocks |> List.tryFind (fun (_, id, _) -> not (Map.containsKey id definition.Skills))
        match definition.GrowthRange, invalidLevel, unknownUnlock with
        | Some(minimum, maximum), _, _ when input.Growth < minimum || input.Growth > maximum ->
            Error $"Growth {input.Growth} for {definition.Id} is outside {minimum}–{maximum}."
        | _, Some(id, level), _ -> Error $"Invalid level {level} for skill {id}"
        | _, _, Some(_, id, _) -> Error $"Unknown unlock skill {id}"
        | _ when input.InitialWeaknessGauge |> Option.exists (fun gauge -> gauge.Current < 1 || gauge.Current > gauge.Maximum) ->
            Error "Initial weakness gauge must be between 1 and its maximum"
        | _ when maxHp > bigint System.Int32.MaxValue || initialHp > bigint System.Int32.MaxValue ->
            Error "Maximum or initial HP with equipment exceeds the supported range"
        | _ ->
            let enabled = function
                | Growth level -> input.Growth >= level
                | GrowthByStatSource(level, assembled) -> input.Growth >= level && input.AssembledStats = assembled
                | Equipment id -> Set.contains id input.Equipment
                | EquipmentByStatSource(id, assembled) -> input.AssembledStats = assembled && Set.contains id input.Equipment
                | EquipmentAtLeast(id, minimum, assembled) ->
                    let meets threshold actual = threshold |> Option.forall (fun bound -> actual |> Option.exists (fun rank -> rank >= bound))
                    Set.contains id input.Equipment && Option.forall ((=) input.AssembledStats) assembled
                    && (input.EquipmentRanks |> Map.tryFind id |> Option.exists (fun rank ->
                        meets minimum.Stars rank.Stars && meets minimum.Enhancement rank.Enhancement
                        && meets minimum.Breakthrough rank.Breakthrough))
            let configureSkill id (skill: SkillDefinition) =
                    let baseTriggers = skill.Base.Triggers |> List.map _.Id
                    let baseEffects = skill.Base.Effects |> List.map fst
                    let sourceSkill =
                        definition.LethalForm
                        |> Option.bind (fun (_, replacements) -> replacements |> Map.tryPick (fun source variant -> if variant = id then Some source else None))
                        |> Option.defaultValue id
                    let level = Map.tryFind sourceSkill input.Levels |> Option.defaultValue 1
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
                let passives = definition.Passive |> List.choose (fun (gate, trigger) -> if Option.forall enabled gate then Some trigger else None)
                let equipped = input.Equipment |> Set.toList |> List.choose (fun id -> Map.tryFind id equipmentDefinitions)
                let equipmentTriggers =
                    equipped |> List.collect (fun gear ->
                        scopedPassives "equipment" gear.Id enabled gear.Contribution.Passives)
                let setCounterRate = Number(Rational.ofDecimal (decimal input.CounterRatePermille / 1000m))
                let isEquipmentSelfCounter (trigger: Trigger) =
                    trigger.Payload = EquipmentCounter && trigger.Target = Owner
                let equipmentTriggers =
                    equipmentTriggers |> List.map (fun trigger ->
                        if input.CounterRatePermille = 0 || not (isEquipmentSelfCounter trigger) then trigger
                        else
                            let total = Add(defaultArg trigger.Probability (number 0), setCounterRate)
                            let one = number 1
                            { trigger with Probability = Some(IfValue(Compare(total, Greater, one), one, total)) })
                // Keep the set independent of dispellable buffs. Cap each enemy HP loss
                // before it enters the common receiver-side Heal settlement.
                let lifesteal =
                    if input.LifestealPermille = 0 then []
                    else
                        let ratio value = Number(Rational.ofDecimal value)
                        let raw = Multiply(EventHpLost, ratio (decimal input.LifestealPermille / 1000m))
                        let cap = Multiply(StatOf(EffectOwner, MaxHp), ratio 0.25m)
                        let heal = RestoreHp(IfValue(Compare(raw, Greater, cap), cap, raw))
                        [ { Trigger.create "armor-set-lifesteal" OnAttackHit (ForTargets(Target.create Self, heal)) with
                                Source = Owner; Target = Enemy
                                Condition = Some(Compare(EventHpLost, Greater, ratio 0m))
                                Limit = Unlimited } ]
                let armorCounter =
                    if input.CounterRatePermille = 0 || List.exists isEquipmentSelfCounter equipmentTriggers then []
                    else
                        [ { Trigger.equipmentCounter "armor-set-counter" with
                                Source = Enemy; Target = Owner
                                Probability = Some setCounterRate; Limit = PerAction 1 } ]
                let triggers = lifesteal @ passives @ (skills |> Map.toList |> List.collect (snd >> _.Triggers)) @ equipmentTriggers @ armorCounter
                if duplicate (triggers |> List.map _.Id) then Error "Duplicate configured trigger ID"
                else
                    let application = { input.Application with InnateImmunities = Set.union input.Application.InnateImmunities definition.InnateImmunities }
                    let innateBonuses = definition.WeaknessBonuses |> List.choose (fun (gate, bonus) -> if enabled gate then Some bonus else None)
                    let equipmentBonuses =
                        equipped |> List.collect (fun gear -> activeEffects enabled gear.Contribution.WeaknessBonuses |> List.map snd)
                    let armorDamageBonuses =
                        let hasStatus unit category = Compare(StatusCount(unit, category), Greater, number 0)
                        [ IsBreakActive CurrentTarget, input.BreakDamageBonusPermille
                          hasStatus CurrentTarget Debuff, input.WeaknessDamageBonusPermille
                          hasStatus Actor Buff, input.AugmentationDamageBonusPermille ]
                        |> List.choose (fun (condition, amount) ->
                            if amount = 0 then None
                            else Some(OwnDamageRate, { Condition = condition; Amount = Number (Rational.ofInt amount) }))
                    let advantageReward select =
                        equipped |> List.tryPick (fun gear ->
                            select gear.Contribution
                            |> List.rev
                            |> List.tryPick (fun (gate, amount) -> if enabled gate then Some amount else None))
                    Ok { Definition = definition; EquipmentDefinitions = equipmentDefinitions; UltimateSkill = definition.UltimateSkill
                         Input = { input with Application = application }; EquippedHp = int maxHp, int initialHp
                         Skills = skills; Triggers = triggers
                         AdvantageAttackStartAp = advantageReward _.AdvantageAttackStartAp
                         TeamReceivedHealing = advantageReward _.TeamReceivedHealing |> Option.defaultValue 0
                         EnemyAttackReductionPermille = advantageReward _.EnemyAttackReduction |> Option.defaultValue 0
                         AdvantageAttackStartCp = advantageReward _.AdvantageAttackStartCp
                         WeaknessBonuses = innateBonuses @ equipmentBonuses
                         WeaknessModifiers =
                            (definition.WeaknessModifiers |> List.choose (fun (gate, modifier) -> if Option.forall enabled gate then Some modifier else None))
                            @ (equipped |> List.collect (fun gear -> activeEffects enabled gear.Contribution.WeaknessModifiers |> List.map snd))
                         DamagePolicyRules = equipped |> List.collect (fun gear -> activeEffects enabled gear.Contribution.DamagePolicyRules |> List.map snd)
                         DamageRateModifiers = armorDamageBonuses @ (equipped |> List.collect (fun gear -> activeEffects enabled gear.Contribution.DamageRateModifiers |> List.map snd)) })

    let configure definition input = configureWithEquipment Map.empty definition input

    let reconfigure (unit: ConfiguredUnit) input = configureWithEquipment unit.EquipmentDefinitions unit.Definition input

type ChainPointPool = { Initial: int; Maximum: int option }

type RuleScope = ParticipantRule | TeamRule

type SharedRule =
    { Id: string
      Scope: RuleScope
      Passives: Trigger list }

type EnabledRule =
    { Definition: SharedRule
      Team: TeamId option
      Excluded: Set<string> }

type ChainOpenerDefinition =
    { Id: string
      CpCost: int
      MemberCount: int
      MemberSkill: string
      MemberTargets: Target option
      RequiresAction: bool
      NormalTurnOnly: bool
      SelectionCondition: Condition option }

type EnabledChainOpener =
    { Definition: ChainOpenerDefinition
      Openers: Set<string>
      Members: Map<string, string> }

[<RequireQualifiedAccess>]
type StageTurnCount = SettledTurns

[<RequireQualifiedAccess>]
type StageTurnLimitObjective = DefeatEnemies of team: TeamId

type StageTurnLimit =
    { Turns: int
      Count: StageTurnCount
      Objective: StageTurnLimitObjective
      Evidence: string }

[<RequireQualifiedAccess>]
type StageResult = Success | Defeated | Draw | TurnLimit

[<RequireQualifiedAccess>]
module StageTurnLimit =
    let count limit (state: BattleState) =
        match limit.Count with
        | StageTurnCount.SettledTurns -> state.TurnsConsumed

    let result limit outcome =
        match limit.Objective, outcome with
        | _, Ongoing -> None
        | StageTurnLimitObjective.DefeatEnemies team, Victory winner when winner = team -> Some StageResult.Success
        | _, Victory _ -> Some StageResult.Defeated
        | _, Draw -> Some StageResult.Draw
        | _, StageTurnLimitFailed -> Some StageResult.TurnLimit

type Scenario =
    { Seed: uint64
      Mode: BattleMode
      DailyGiftActor: (string * string) option
      RandomizeInitialGauge: bool
      MaxTurns: int
      StageTurnLimit: StageTurnLimit option
      Units: ConfiguredUnit list
      ChainPointPools: Map<TeamId, ChainPointPool>
      EnabledRules: EnabledRule list
      EnabledChainOpeners: EnabledChainOpener list
      Statuses: StatusDefinition list
      Actions: (string * ActionChoice) list }

type ScenarioResult = { State: BattleState; Events: BattleEvent list; Outcome: BattleOutcome }


type SkillOption =
    { SkillId: string
      BurstLevel: int
      ApCost: int
      CpCost: int
      Available: bool
      Policy: InputTargetPolicy
      EligibleTargets: string list }

type SkillPresentation =
    { Option: SkillOption
      Cooldown: int
      Unavailable: string option
      ExtraTurn: bool
      PureHeal: bool
      RecommendedTargets: string list }

type Simulation =
    private
        { Current: BattleState
          BeforeEntry: BattleState
          RandomizeInitialGauge: bool
          EntryEvents: BattleEvent list
          Rules: BattleRules
          Triggers: BattleTriggers
          Contract: ActionContract
          Describe: bool -> ActionDecision -> SkillPresentation list
          MaxTurns: int
          StageTurnLimit: StageTurnLimit option
          Turns: int
          Outcome: BattleOutcome }
    member simulation.State = simulation.Current
    member internal simulation.EntryState = simulation.BeforeEntry
    member simulation.InitialEvents = simulation.EntryEvents
    member simulation.TurnsCompleted = simulation.Turns
    member simulation.TurnLimit = simulation.MaxTurns
    member simulation.Result = simulation.Outcome

type SimulationDecision =
    private { Simulation: Simulation; Engine: ActionDecision }
    member decision.Action = decision.Engine
    member decision.Options = decision.Simulation.Describe false decision.Engine |> List.map _.Option
    member decision.Presentation = decision.Simulation.Describe true decision.Engine
    member internal decision.SettledSimulation = decision.Simulation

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
    let internal build (scenario: Scenario) =
        let scale value (rate: Rational) = value * rate.Numerator / rate.Denominator
        let configured =
            scenario.Units |> List.map (fun unit ->
                let maxHp, initialHp = unit.EquippedHp
                let ownerId = unit.Input.Participant.Combatant.Id
                let affinity = unit.Input.Affinity |> Option.filter (fun _ -> BattleMode.appliesAffinity scenario.Mode)
                let hpBonus = affinity |> Option.map _.HpDelta |> Option.defaultValue 0
                let defenseBonus = affinity |> Option.map _.DefenseDelta |> Option.defaultValue 0
                let attack = bigint unit.Input.Attack + bigint (affinity |> Option.map _.AttackDelta |> Option.defaultValue 0)
                let gift =
                    if BattleMode.isPve scenario.Mode && scenario.DailyGiftActor = Some(ownerId, unit.DefinitionId) then
                        unit.Input.Affinity |> Option.map _.DailyGiftEligibility |> Option.defaultValue 0
                    else 0
                let owner = unit.Input.Participant
                let hpRate =
                    scenario.Units |> List.fold (fun rate source ->
                        let actor = source.Input.Participant
                        if actor.Team = owner.Team &&
                           (actor.Combatant.Id <> owner.Combatant.Id || not unit.Input.AssembledStats) then
                            source.Definition.AllyGrowthMaxHp |> Map.fold (fun acc growth bonus ->
                                if source.Input.Growth >= growth then Rational.add acc bonus else acc) rate
                        else rate) (Rational.ofInt 1)
                let defenseRate = Content.equipmentStatRate EquipmentStaticStat.Defense unit.Definition unit.Input
                let maximum = scale (bigint maxHp + bigint hpBonus) hpRate
                let hp = if initialHp = maxHp then maximum else scale (bigint initialHp) hpRate
                let defense = scale (bigint unit.Input.Defense + bigint defenseBonus) defenseRate
                if List.exists (fun value -> value > bigint System.Int32.MaxValue) [maximum; hp; attack; defense] then
                    Error "Initial stats with growth or equipment exceed the supported range"
                else
                    let damage = unit.Input.Damage
                    Ok { unit.Input with Participant = { owner with MaxHp = int maximum }; InitialHp = int hp
                                         Attack = int attack; Defense = int defense
                                         Damage = { damage with DamageIncrease = Rational.add damage.DamageIncrease (Rational.ofDecimal (decimal gift / 1000m)) } })
        let inputs = List.choose (function Ok input -> Some input | Error _ -> None) configured
        let byUnit get = inputs |> List.map (fun input -> input.Participant.Combatant.Id, get input) |> Map.ofList
        let units = scenario.Units |> List.map (fun unit -> unit.Input.Participant.Combatant.Id, unit) |> Map.ofList
        let sharedTriggers =
            scenario.EnabledRules
            |> List.collect (fun rule ->
                let matching =
                    scenario.Units |> List.map (fun unit -> unit.Input.Participant)
                    |> List.filter (fun unit ->
                        Option.forall ((=) unit.Team) rule.Team && not (rule.Excluded.Contains unit.Combatant.Id))
                let owners =
                    match rule.Definition.Scope with
                    | ParticipantRule -> matching
                    | TeamRule -> List.distinctBy _.Team matching
                let scoped =
                    rule.Definition.Passives |> List.map (fun trigger ->
                        if rule.Definition.Scope = TeamRule then
                            None, { trigger with OwnerLife = Some AnyLifeState
                                                 Eligibility = { trigger.Eligibility with Life = AnyLifeState; RequiresAction = false } }
                        else None, trigger)
                    |> Content.scopedPassives "rule" rule.Definition.Id (fun _ -> true)
                owners |> List.collect (fun owner -> scoped |> List.map (fun trigger -> owner.Combatant.Id, trigger)))
        let armorImmunity =
            { Policy = { StatusPolicy.create "armor-set-18-immunity" with
                            Category = Buff; Immunities = Set.singleton DebuffImmunity; Duration = OwnerTurnEnd 1 }
              Triggers = []; DamageRateModifiers = [] }
        let armorReduction =
            { Policy = { StatusPolicy.create "armor-set-18-damage-reduction" with
                            Duration = Permanent; Dispellable = false; EndsOnHolderDeath = false
                            Modifiers = [{ Stat = DamageReductionStat; Condition = Always
                                           Amount = Flat(Rational.ofDecimal 0.30m) }] }
              Triggers = []; DamageRateModifiers = [] }
        let lostHpArmorStatuses =
            let definition (name, stat, permille, tier) =
                if tier = 0 then None
                else
                    let threshold = if tier = 2 then Rational.ofDecimal 0.5m else Rational.ofInt 1
                    let rate = Rational.ofDecimal (decimal permille / 1000m)
                    Some { Policy = { StatusPolicy.create $"armor-lost-hp-{name}-{tier}" with
                                        Dispellable = false
                                        Modifiers = [{ Stat = stat; Condition = Always
                                                       Amount = LostHpRate(rate, threshold, BaseStat) }] }
                           Triggers = []; DamageRateModifiers = [] }
            units |> Map.map (fun _ unit ->
                let input = unit.Input
                [ "revenge", AttackStat, 1600, input.RevengeSetTier
                  "patience", DefenseStat, 1600, input.PatienceSetTier
                  "swiftness", SpeedStat, 1000, input.SwiftnessSetTier ]
                |> List.choose definition)
        let fortificationProtection =
            { Policy = { StatusPolicy.create "armor-set-8-protection" with
                            Dispellable = false; UsesAttackContactCharges = true }
              Triggers = []; DamageRateModifiers = [] }
        let fortificationSlow =
            { Policy = { StatusPolicy.create "armor-set-8-speed-decrease" with
                            Category = Debuff; Duration = OwnerTurnEnd 1; Dispellable = false
                            Modifiers = [{ Stat = SpeedStat; Condition = Always
                                           Amount = Rate(Rational.ofDecimal -0.30m) }] }
              Triggers = []; DamageRateModifiers = [] }
        let armorTriggers =
            scenario.Units |> List.choose (fun unit ->
                let input = unit.Input
                let effects =
                    [ for status in lostHpArmorStatuses[input.Participant.Combatant.Id] do
                          ApplyDefined(status.Policy.Id, number 0)
                      if input.FortificationCharges > 0 then
                          ApplyDefined(fortificationProtection.Policy.Id, number input.FortificationCharges)
                          ApplyDefined(fortificationSlow.Policy.Id, number 0)
                      if input.ArmorEntryImmunity then ApplyDefined(armorImmunity.Policy.Id, number 0)
                      if input.ArmorDamageReductionPermille = 300 then ApplyDefined(armorReduction.Policy.Id, number 0)
                      if input.ArmorEntryAp > 0 then ChangeActionPoints(number input.ArmorEntryAp) ]
                    |> List.map (fun effect -> ForTargets(Target.create Self, effect))
                if effects.IsEmpty then None
                else
                    let trigger = Trigger.create "armor-set-entry" OnEnteredBattle (Sequence effects)
                    Some(input.Participant.Combatant.Id, { trigger with Source = Owner }))
        let triggerRows =
            scenario.Units |> List.collect (fun unit -> unit.Triggers |> List.map (fun trigger -> unit.Input.Participant.Combatant.Id, trigger))
        let exclusiveApTriggers =
            inputs |> List.collect (fun input ->
                let owner = input.Participant.Combatant.Id
                let gain id event source target limit condition amount =
                    let trigger = Trigger.create id event (ForTargets(Target.create Self, ChangeActionPoints(number amount)))
                    owner, { trigger with Source = source; Target = target; Limit = limit; Condition = condition
                                          Eligibility = { trigger.Eligibility with RequiresAction = false } }
                [ if input.ExclusiveKillAp > 0 then
                      gain "exclusive-kill-ap" OnDeath Owner Enemy Unlimited None input.ExclusiveKillAp
                  if input.ExclusiveHitAp > 0 then
                      gain "exclusive-hit-ap" OnAttackHit Enemy Owner (PerAction 1) (Some EventWasLandedAttackHit) input.ExclusiveHitAp ])
        let allTriggers = armorTriggers @ exclusiveApTriggers @ triggerRows @ sharedTriggers
        let triggers =
            let statuses =
                [ yield! lostHpArmorStatuses |> Map.values |> Seq.concat |> Seq.distinctBy (fun status -> status.Policy.Id)
                  if inputs |> List.exists (fun input -> input.FortificationCharges > 0) then
                      fortificationProtection
                      fortificationSlow
                  if scenario.Units |> List.exists (fun unit -> unit.Input.ArmorEntryImmunity) then armorImmunity
                  if scenario.Units |> List.exists (fun unit -> unit.Input.ArmorDamageReductionPermille = 300) then armorReduction ]
            TriggerEvaluator.compileWithStatuses (scenario.Statuses @ statuses) allTriggers
        let modifiers =
            scenario.Units |> List.collect (fun unit ->
                unit.WeaknessModifiers |> List.map (fun modifier -> unit.Input.Participant.Combatant.Id, modifier))
        let intrinsicSkill actor id = Map.tryFind actor units |> Option.bind (fun unit -> Map.tryFind id unit.Skills)
        let openers =
            scenario.EnabledChainOpeners
            |> List.collect (fun enabled ->
                let definition = enabled.Definition
                let skill =
                    { Id = definition.Id; Cooldown = 0; SetCooldownBeforeEffects = false; PreventsEnemyResponses = false
                      ChainCost = definition.CpCost; Selectable = true; SelectionCondition = definition.SelectionCondition
                      InputTargets = SelectTargets(Target.create Allies, definition.MemberCount); ApplicationBonus = None
                      DamagePolicy = DamagePolicy.standard; DamagePolicyRules = []; Classification = None
                      Effects = []; Triggers = []; Burst = [] }
                enabled.Openers |> Set.toList |> List.map (fun actor -> (actor, definition.Id), (enabled, skill)))
            |> Map.ofList
        let getSkill actor id =
            intrinsicSkill actor id |> Option.orElseWith (fun () -> Map.tryFind (actor, id) openers |> Option.map snd)
        let activeSkill (state: BattleState) actor id =
            let replacement =
                units[actor].Definition.LethalForm
                |> Option.filter (fun (form, _) -> state.Units[actor].Form = Some form.Id)
                |> Option.bind (fun (_, replacements) -> Map.tryFind id replacements)
            match replacement with
            | Some variant -> intrinsicSkill actor variant |> Option.map (fun skill -> { skill with Id = id })
            | None -> getSkill actor id
        let selectableSkills actor =
            let common =
                openers |> Map.toList |> List.choose (fun ((owner, id), (_, skill)) ->
                    if actor = owner then Some(id, skill) else None)
            (units[actor].Skills |> Map.toList |> List.filter (snd >> _.Selectable)) @ common
        let burstCost (state: BattleState) actor id level =
            if level = 0 then Some 0
            elif level < 0 then None
            else
                activeSkill state actor id |> Option.bind (fun skill ->
                    skill.Burst |> List.tryItem (level - 1)
                    |> Option.filter (fun tier -> units[actor].Input.Growth >= tier.MinimumGrowth)
                    |> Option.map (fun tier ->
                        let numerator, denominator =
                            state.Units[actor].Statuses
                            |> StatusInstance.all
                            |> Seq.fold (fun (left, leftDenominator) instance ->
                                let right = instance.Definition.BurstCostReduction
                                left * right.Denominator + right.Numerator * leftDenominator,
                                leftDenominator * right.Denominator) (0I, 1I)
                        let boundedNumerator = min numerator denominator
                        int (bigint tier.Cost * (denominator - boundedNumerator) / denominator)))
        let selectionAction actor choice = PendingAction.create actor Selected choice (UseSkill FromSkillEffect)
        let variant actor (choice: ActionChoice) =
            getSkill actor choice.SkillId |> Option.get |> Content.burstVariant choice.BurstLevel
        let activeVariant state actor (choice: ActionChoice) =
            activeSkill state actor choice.SkillId |> Option.get |> Content.burstVariant choice.BurstLevel
        let rec resolvePolicy state action = function
            | IfTargets(test, yes, no) ->
                EffectEvaluator.matchesInput state action test
                |> Result.bind (fun passes -> resolvePolicy state action (if passes then yes else no))
            | policy -> Ok policy
        let directCandidates (state: BattleState) actor classification ids =
            let hidden (unit: BattleUnit) =
                unit.Statuses |> StatusInstance.all |> Seq.exists _.Definition.Stealthed
            let eligible id =
                let unit = state.Units[id]
                unit.Team = state.Units[actor].Team || unit.IsDead || not (hidden unit)
                || not (state.Order |> List.exists (fun key ->
                    let ally = state.Units[key]
                    ally.Team = unit.Team && not ally.IsDead && not (hidden ally)))
            if classification = Some AttackSkill then List.filter eligible ids else ids

        let inputTargets (state: BattleState) actor choice =
            let action = selectionAction actor choice
            match Map.tryFind (actor, choice.SkillId) openers with
            | Some(enabled, _) ->
                let team = state.Units[actor].Team
                let eligible =
                    state.Order |> List.filter (fun id ->
                        let unit = state.Units[id]
                        unit.Team = team && not unit.IsDead
                        && (not enabled.Definition.RequiresAction || Battle.canAct unit)
                        && (Map.tryFind id enabled.Members |> Option.exists (fun skillId -> (intrinsicSkill id skillId).IsSome)))
                Ok(Some enabled.Definition.MemberCount, eligible)
            | None ->
              let skill = activeVariant state actor choice
              let direct = directCandidates state actor skill.Classification
              resolvePolicy state action skill.InputTargets |> Result.bind (function
                | NoInput -> Ok(Some 0, [])
                | Unrestricted -> Ok(None, state.Order |> List.filter (fun key -> not state.Units[key].IsDead) |> direct)
                | SelectTargets(selector, count) ->
                    EffectEvaluator.resolveTargets state action selector |> Result.map (fun ids -> Some count, (if count = 1 then direct ids else ids))
                | IfTargets _ -> invalidOp "Target policy should be resolved")
        let canAffordChain (state: BattleState) actor cost =
            let team = state.Units[actor].Team
            cost <= (Map.tryFind team state.TeamChainPoints |> Option.defaultValue 0)
        let selectionAllowed state (turn: BattleTurn) (choice: ActionChoice) =
            let actor = turn.ActorId
            let skill = activeVariant state actor choice
            let normalOnly = Map.tryFind (actor, choice.SkillId) openers |> Option.exists (fst >> _.Definition.NormalTurnOnly)
            if not (canAffordChain state actor skill.ChainCost) || (normalOnly && turn.Source <> Normal) then Ok false
            else
                match skill.SelectionCondition with
                | None -> Ok true
                | Some condition -> EffectEvaluator.matchesInput state (selectionAction actor choice) condition
        let rec validPolicy = function
            | SelectTargets(selector, count) -> count >= 0 && Target.isInputSelector selector
            | IfTargets(test, yes, no) -> Target.isInputCondition test && validPolicy yes && validPolicy no
            | _ -> true
        let invalidInputPolicy =
            scenario.Units |> List.exists (fun unit ->
                unit.Skills |> Map.exists (fun _ skill ->
                    [0..skill.Burst.Length] |> List.exists (fun level -> not (validPolicy (Content.burstVariant level skill).InputTargets))))
        let reserveCommonMembers (enabled: EnabledChainOpener) (action: PendingAction) : EffectStep =
            fun _ _ ->
                action.Choice.Targets |> List.map (fun actor ->
                    let skill = enabled.Members[actor]
                    let selector =
                        enabled.Definition.MemberTargets |> Option.map (fun targets -> fun state ->
                            let choice = { SkillId = skill; Targets = []; BurstLevel = 0 }
                            let memberAction = PendingAction.create actor ChainMember choice (UseSkill KeepCooldown)
                            EffectEvaluator.resolveTargets state memberAction targets
                            |> Result.map (fun ids -> { TargetIds = ids; Random = state.Random; Traces = [] }))
                    QueueChainMember(actor, skill, [], selector))
        let isChainOpener actor choice =
            let skill = variant actor choice
            Map.containsKey (actor, choice.SkillId) openers
            || (skill.Effects |> List.collect (snd >> EffectEvaluator.allOperations)
                |> List.exists (function UseChainMember _ -> true | _ -> false))
        let skillEffects (action: PendingAction) (skill: Skill) =
                let cooldown = ForTargets(Target.create Self, AssignCooldown(skill.Id, number skill.Cooldown))
                let body = skill.Effects |> List.map snd
                let ordered = if skill.SetCooldownBeforeEffects then cooldown :: body else body @ [cooldown]
                let spending =
                    if action.Kind = Selected && skill.ChainCost > 0 then
                        [ForTargets(Target.create Self, ChangeChainPoints(number (-skill.ChainCost)))]
                    else []
                let effects = Sequence(spending @ ordered)
                let unit = units[action.ActorId]
                let advantageRewards =
                    [ if action.Kind = Selected && skill.Classification <> Some NonAttackSkill then
                          match unit.AdvantageAttackStartAp with
                          | Some ap -> yield ModifyActionPoints(action.ActorId, ap)
                          | None -> ()
                          match unit.AdvantageAttackStartCp with
                          | Some cp -> yield ModifyChainPoints(action.ActorId, cp)
                          | None -> () ]
                let steps =
                    let opensChain = action.Kind = Selected && isChainOpener action.ActorId action.Choice
                    EffectEvaluator.stepsWithAttackStartRewards opensChain advantageRewards unit.WeaknessBonuses modifiers
                        skill.ApplicationBonus skill.DamagePolicy action effects
                match Map.tryFind (action.ActorId, action.Choice.SkillId) openers with
                | Some(enabled, _) -> steps @ [reserveCommonMembers enabled action]
                | None -> steps
        let rules =
            { Choices = fun state actor ->
                selectableSkills actor |> List.collect (fun (id,_) ->
                    let skill = activeSkill state actor id |> Option.get
                    [0..skill.Burst.Length] |> List.map (fun level ->
                        { SkillId = id; BurstLevel = level; Targets = [] }))
              ResolveTargets = fun _ action -> Some action.Choice.Targets
              Effects = fun action -> skillEffects action (variant action.ActorId action.Choice)
              OnEvent = fun _ _ _ -> [] }
        let initial =
            (match configured |> List.tryPick (function Error error -> Some error | Ok _ -> None) with
             | Some error -> Error error
             | None ->
                 Battle.initializeWithApplicationStats scenario.Seed (byUnit _.Attack) (byUnit _.Defense)
                     (byUnit _.Damage) (byUnit _.Application) (List.map _.Participant inputs)
                 |> Result.mapError (sprintf "%A"))
            |> Result.bind (fun state ->
                let hp = byUnit _.InitialHp
                let ap = byUnit _.InitialAp
                let maxAp = byUnit _.MaxAp
                let teams = state.Units |> Map.values |> Seq.map _.Team |> Set.ofSeq
                let invalidPool =
                    scenario.ChainPointPools |> Map.tryPick (fun team pool ->
                        if not (Set.contains team teams) then Some $"Unknown CP team {team}"
                        elif pool.Initial < 0 || Option.exists (fun maximum -> pool.Initial > maximum) pool.Maximum then
                            Some $"Initial CP for {team} must be between zero and its maximum"
                        else None)
                if (scenario.EnabledRules |> List.distinctBy (fun rule -> rule.Definition.Id)).Length <> scenario.EnabledRules.Length then
                    Error "Duplicate enabled rule"
                elif (allTriggers |> List.distinctBy (fun (owner, trigger) -> owner, trigger.Id)).Length <> allTriggers.Length then
                    Error "Duplicate configured trigger ID"
                elif (scenario.EnabledChainOpeners |> List.distinctBy _.Definition.Id).Length <> scenario.EnabledChainOpeners.Length then
                    Error "Duplicate enabled chain opener"
                elif scenario.EnabledChainOpeners |> List.exists (fun enabled ->
                    let definition = enabled.Definition
                    definition.CpCost < 0 || definition.MemberCount < 1 || enabled.Openers.IsEmpty || enabled.Members.IsEmpty
                    || (definition.SelectionCondition |> Option.exists (Target.isActionPolicyCondition >> not))
                    || (definition.MemberTargets |> Option.exists (Target.isInputSelector >> not))
                    || (enabled.Members |> Map.exists (fun id _ -> not (Map.containsKey id units)))
                    || (enabled.Openers |> Set.exists (fun id ->
                        match Map.tryFind id units with
                        | None -> true
                        | Some unit -> Map.containsKey definition.Id unit.Definition.Skills))) then
                    Error "Invalid chain opener configuration or conflicting skill ID"
                elif invalidInputPolicy then Error "Invalid input target policy: requires a pre-action deterministic selector"
                elif ap |> Map.exists (fun _ value -> value < 0) then Error "Initial AP must be nonnegative"
                elif maxAp |> Map.exists (fun id -> Option.exists (fun maximum -> ap[id] > maximum)) then
                    Error "Initial AP must not exceed its maximum"
                elif scenario.MaxTurns < 0 then Error "Turn limit cannot be negative"
                elif scenario.StageTurnLimit |> Option.exists (fun limit ->
                    let (StageTurnLimitObjective.DefeatEnemies team) = limit.Objective
                    not (BattleMode.isPve scenario.Mode) || limit.Turns < 1 || System.String.IsNullOrWhiteSpace limit.Evidence
                    || not (state.Units |> Map.exists (fun _ unit -> unit.Team = team))) then
                    Error "Stage turn limit requires PvE, a participating team, positive turns and evidence"
                elif state.Units |> Map.exists (fun id unit -> hp[id] < 1 || hp[id] > unit.MaxHp) then
                    Error "Initial HP is outside 1..MaxHp"
                else
                    match invalidPool with
                    | Some message -> Error message
                    | None ->
                        let characterBaseSpeed id (unit: BattleUnit) =
                            let configured = units[id]
                            if configured.Input.AssembledStats then
                                configured.Definition.Defaults |> Option.map (fun stats -> Rational.ofDecimal stats.Speed)
                                |> Option.defaultValue (Rational.ofInt 0)
                            else unit.Speed
                        let updated =
                            state.Units |> Map.map (fun id unit ->
                                { unit with
                                    Hp = hp[id]; ActionPoints = ap[id]; MaxActionPoints = maxAp[id]
                                    EntryActionPoints = ap[id]
                                    LethalForm = units[id].Definition.LethalForm |> Option.map fst
                                    CharacterBaseSpeed = characterBaseSpeed id unit
                                    WeaknessGauge = units[id].Input.InitialWeaknessGauge
                                    UltimateSkill = units[id].UltimateSkill
                                    CombatTags = units[id].Definition.CombatTags
                                    TeamReceivedHealing = units[id].TeamReceivedHealing
                                    EnemyAttackReductionPermille = units[id].EnemyAttackReductionPermille
                                    TeamStatOptions = units[id].Input.TeamStatOptions })
                        let pools = scenario.ChainPointPools |> Map.filter (fun _ pool -> pool.Initial > 0) |> Map.map (fun _ pool -> pool.Initial)
                        let limits = scenario.ChainPointPools |> Map.toSeq |> Seq.choose (fun (team, pool) ->
                            pool.Maximum |> Option.map (fun limit -> team, limit)) |> Map.ofSeq
                        Ok (EffectiveStats.reconcileTeamStats { state with Mode = scenario.Mode; Units = updated; TeamChainPoints = pools; TeamChainPointLimits = limits }))

        let contract =
            { HasSkill = fun kind actor id ->
                if kind = Selected then (getSkill actor id).IsSome else (intrinsicSkill actor id).IsSome
              IsChainOpener = isChainOpener
              SelectionAllowed = selectionAllowed
              BasicSkill = fun actor -> Map.tryFind actor units |> Option.bind (fun unit -> unit.Definition.BasicSkill)
              AssistSkill = fun actor -> Map.tryFind actor units |> Option.bind (fun unit -> unit.Definition.AssistSkill)
              SkillMetadata = fun state action ->
                let skill = activeVariant state action.ActorId action.Choice
                let rules = skill.DamagePolicyRules @ units[action.ActorId].DamagePolicyRules
                let resolve current (rule: DamagePolicyRule) =
                    let matches = rule.Condition |> Option.map (EffectEvaluator.matchesInput state action) |> Option.defaultValue (Ok true)
                    matches |> Result.map (fun active ->
                        if active then Some(DamagePolicy.apply (defaultArg current skill.DamagePolicy) rule.Patches) else current)
                rules |> List.fold (fun result rule -> Result.bind (fun current -> resolve current rule) result) (Ok None)
                |> Result.map (fun policy -> (defaultArg policy skill.DamagePolicy).IsArea, skill.Classification, policy)
              SkillEffects = Some(fun state action -> skillEffects action (activeVariant state action.ActorId action.Choice))
              SkillTargets = fun state action roles ->
                let skill = activeVariant state action.ActorId action.Choice
                EffectEvaluator.resolveSkillTargets state action roles skill.Classification (Sequence(List.map snd skill.Effects))
              SkillInSlot = fun actor slot -> Map.tryFind actor units |> Option.bind (fun unit -> Map.tryFind slot unit.Definition.SkillSlots)
              EquipmentDamageRates =
                  scenario.Units |> List.choose (fun unit ->
                      let owner = unit.Input.Participant.Combatant.Id
                      let rules = unit.DamageRateModifiers
                      if unit.Input.FortificationCharges > 0 then
                          let protection =
                              ReceivedDamageReduction, { Condition = HasStatus(CurrentTarget, fortificationProtection.Policy.Id)
                                                         Amount = number 400 }
                          let withProtection = EffectEvaluator.compileDamageRates (Some owner) (protection :: rules)
                          let withoutProtection = EffectEvaluator.compileDamageRates (Some owner) rules
                          Some(fun roles action isBasicSkill isArea state target ->
                              let evaluate =
                                  if state.Units[action.ActorId].Team <> target.Team then withProtection else withoutProtection
                              evaluate roles action isBasicSkill isArea state target)
                      elif rules.IsEmpty then None
                      else Some(EffectEvaluator.compileDamageRates (Some owner) rules))
              CooldownSkills = fun actor ->
                let unit = units[actor]
                unit.Skills |> Map.toList |> List.choose (fun (id, skill) ->
                    if skill.Selectable && skill.Cooldown > 0 && unit.Definition.BasicSkill <> Some id then Some id else None)
              PreventsEnemyResponses = fun actor choice -> (variant actor choice).PreventsEnemyResponses
              BurstCost = burstCost
              InputTargets = inputTargets }
        let describe presentation (decision: ActionDecision) =
            let actor = decision.Turn.ActorId
            let state = decision.State
            let owner = state.Units[actor]
            let skills =
                if presentation then selectableSkills actor |> List.map fst
                else decision.SkillIds
            skills |> List.collect (fun id ->
                let skill = activeSkill state actor id |> Option.get
                (0 :: (skill.Burst |> List.map _.Cost)) |> List.mapi (fun level cost ->
                    let candidates = decision.TargetCandidates(id, level)
                    let choice = { SkillId = id; BurstLevel = level; Targets = [] }
                    let policy =
                        match resolvePolicy decision.State (selectionAction actor choice) (activeVariant state actor choice).InputTargets, candidates with
                        | Ok Unrestricted, Some(Some count, _) -> SelectTargets(Target.create Enemies, count)
                        | Ok policy, _ -> policy
                        | Error _, _ -> NoInput
                    let currentCost =
                        contract.BurstCost decision.State actor id level |> Option.defaultValue cost
                    let option =
                        { SkillId = id; BurstLevel = level; ApCost = currentCost; CpCost = skill.ChainCost; Available = candidates.IsSome
                          Policy = policy; EligibleTargets = candidates |> Option.map snd |> Option.defaultValue [] }
                    let cooldown = owner.Cooldowns |> Map.tryFind id |> Option.defaultValue 0
                    let reason =
                        if option.Available then None
                        elif cooldown > 0 then Some "cooldown"
                        elif (contract.BurstCost state actor id level).IsNone then Some "locked"
                        elif currentCost > owner.ActionPoints then Some "ap"
                        elif not (canAffordChain state actor skill.ChainCost) then Some "cp"
                        elif Battle.selectionAllowed contract state decision.Turn choice = Ok false then Some "condition"
                        else Some "targets"
                    let effects = if presentation then (activeVariant state actor choice).Effects |> List.map snd else []
                    let operations = List.collect EffectEvaluator.allOperations effects
                    let pureHeal =
                        not operations.IsEmpty && operations |> List.forall (function RestoreHp _ -> true | _ -> false)
                    let attacks =
                        operations |> List.exists (function
                            | MarkUnquantifiedHit _ | MarkResponseProtectedHit | MarkCriticalContact _ | DealDamage _ | DealCriticalDamage _
                            | DealDamageWith _ | DealScaledDamage _ -> true
                            | _ -> false)
                    let restores = operations |> List.exists (function RestoreHp _ -> true | _ -> false)
                    let inParticipantOrder ids =
                        let eligible = Set.ofList ids
                        state.Order |> List.filter (fun id -> Set.contains id eligible)
                    let targets =
                        match candidates with
                        | Some(Some 1, ids) when attacks && (ids |> List.forall (fun target -> state.Units[target].Team <> owner.Team)) ->
                            inParticipantOrder ids |> List.sortWith (fun left right ->
                                Rational.compare (EffectiveStats.value state state.Units[right] AttackStat) (EffectiveStats.value state state.Units[left] AttackStat))
                            |> List.truncate 1
                        | Some(Some 1, ids) when restores && (ids |> List.forall (fun target -> state.Units[target].Team = owner.Team)) ->
                            inParticipantOrder ids |> List.sortBy (fun id ->
                                let target = state.Units[id]
                                decimal target.Hp / decimal target.MaxHp)
                            |> List.truncate 1
                        | Some(Some count, ids) -> List.truncate count ids
                        | Some(None, _) | None -> []
                    let extraTurn =
                        if not option.Available then false
                        else
                            let action = selectionAction actor { choice with Targets = targets }
                            effects |> List.exists (fun effect ->
                                EffectEvaluator.possibleOperations state action effect |> List.contains ExtraTurn)
                    { Option = option; Cooldown = cooldown; Unavailable = reason; ExtraTurn = extraTurn
                      PureHeal = pureHeal; RecommendedTargets = targets }))
        initial
        |> Result.map (fun initial ->
            { Current = initial; BeforeEntry = initial; RandomizeInitialGauge = scenario.RandomizeInitialGauge
              EntryEvents = []; Rules = rules; Triggers = triggers; Contract = contract; Describe = describe
              MaxTurns = scenario.MaxTurns; StageTurnLimit = scenario.StageTurnLimit
              Turns = 0; Outcome = Battle.outcome initial })

    let private enterWithSelection select observe (simulation: Simulation) =
        Battle.prepareEntryWithGaugeSelection select simulation.RandomizeInitialGauge observe simulation.Contract simulation.Rules simulation.Triggers simulation.Current
        |> Result.mapError (sprintf "%A")
        |> Result.map (fun (state, events) ->
            { simulation with Current = state; EntryEvents = events; Outcome = Battle.outcome state })

    let private enter observe = enterWithSelection (fun _ rolled -> rolled) observe

    let internal enterWithInitialGauge seed mode (initial: Simulation) =
        let before = { initial.Current with Random = BattleRandom.initialize seed }
        let input randomize state =
            { initial with Current = state; BeforeEntry = state; RandomizeInitialGauge = randomize }
        match mode with
        | Choice1Of2 randomize -> enter None (input randomize before)
        | Choice2Of2 (bonuses: Map<string, int>, true) ->
            enterWithSelection (fun id _ -> bonuses[id]) None (input true before)
        | Choice2Of2 (bonuses, false) ->
            let units = before.Units |> Map.map (fun id unit ->
                { unit with Gauge = Rational.add unit.Gauge (Rational.ofInt bonuses[id]) })
            enter None (input false { before with Units = units })

    let prepareObserved observe scenario = build scenario |> Result.bind (enter observe)

    let prepare scenario = prepareObserved None scenario

    let internal prepareSeedBatch firstSeed scenario =
        build { scenario with Seed = firstSeed }
        |> Result.map (fun initial ->
            let first = enter None initial
            fun seed ->
                if seed = firstSeed then first
                else
                    let random = BattleRandom.initialize seed
                    let beforeEntry = { initial.Current with Random = random }
                    match first with
                    // Entry has no policy input. An unchanged RNG means that no
                    // entry transition depended on a sampled value.
                    | Ok prepared when prepared.Current.Random = initial.Current.Random ->
                        Ok { prepared with
                               Current = { prepared.Current with Random = random }
                               BeforeEntry = beforeEntry }
                    | _ ->
                        enter None { initial with Current = beforeEntry; BeforeEntry = beforeEntry })

    let private mapRandom map (simulation: Simulation) =
        { simulation with Current = { simulation.Current with Random = map simulation.Current.Random } }

    let internal enterReplay cursor simulation =
        enter None (mapRandom (BattleRandom.attach cursor) simulation)
        |> Result.map (mapRandom BattleRandom.detach)

    let private progress simulation = function
        | AwaitAction decision -> InputRequired { Simulation = simulation; Engine = decision }
        | TurnCompleted(state, events, outcome) ->
            let outcome =
                match outcome, simulation.StageTurnLimit with
                | Ongoing, Some limit when StageTurnLimit.count limit state >= int64 limit.Turns -> StageTurnLimitFailed
                | _ -> outcome
            TurnAdvanced({ simulation with Current = state; Turns = simulation.Turns + 1; Outcome = outcome },events)
        | BattleEnded outcome -> SimulationEnded(simulation,outcome)

    let advanceObserved observe simulation =
        match simulation.Outcome with
        | Ongoing when simulation.Turns >= simulation.MaxTurns -> Ok(TurnLimitReached simulation)
        | Ongoing ->
            Battle.advanceObserved observe simulation.Contract simulation.Rules simulation.Triggers simulation.Current
            |> Result.map (progress simulation)
        | outcome -> Ok(SimulationEnded(simulation,outcome))

    let advance simulation = advanceObserved None simulation

    let internal advanceThroughObserved observe latest simulation =
        match latest, simulation.Outcome with
        | Some time, Ongoing when simulation.Turns < simulation.MaxTurns ->
            Battle.tryAdvanceWithContractThroughObserved observe time simulation.Contract simulation.Rules simulation.Triggers simulation.Current
            |> Result.map (Option.map (progress simulation))
        | _ -> advanceObserved observe simulation |> Result.map Some

    let internal advanceThrough latest simulation = advanceThroughObserved None latest simulation

    let advanceUntilInput simulation =
        let rec loop history current =
            advance current |> Result.bind (function
                | TurnAdvanced(next, events) -> loop (events :: history) next
                | step -> Ok(step, List.rev history |> List.concat))
        loop [] simulation

    let submitObserved observe choice decision =
        Battle.resumeObserved observe choice decision.Engine |> Result.map (progress decision.Simulation)

    let submit choice decision = submitObserved None choice decision

    let private detachStep = function
        | InputRequired decision ->
            InputRequired
                { Simulation = mapRandom BattleRandom.detach decision.Simulation
                  Engine = Battle.mapDecisionRandom BattleRandom.detach decision.Engine }
        | TurnAdvanced(simulation, events) -> TurnAdvanced(mapRandom BattleRandom.detach simulation, events)
        | SimulationEnded(simulation, outcome) -> SimulationEnded(mapRandom BattleRandom.detach simulation, outcome)
        | TurnLimitReached simulation -> TurnLimitReached(mapRandom BattleRandom.detach simulation)

    let internal advanceReplay cursor latest simulation =
        advanceThrough latest (mapRandom (BattleRandom.attach cursor) simulation)
        |> Result.map (Option.map detachStep)

#if C05
    exception internal C05SubmitPaused of ProbabilityRequest * ProbabilityAnswer list * (ReplayCursor -> Result<SimulationStep, BattleError>)

    let private submitWithResearch decision run =
        let rec invoke run =
            try run () |> Result.map (progress decision.Simulation >> detachStep)
            with C05TurnPaused(point, prefix, resume) ->
                raise (C05SubmitPaused(point, prefix, fun cursor -> invoke (fun () -> resume cursor)))
        invoke run
#endif

    let internal submitReplay cursor choice decision =
        let replay = { decision with Engine = Battle.mapDecisionRandom (BattleRandom.attach cursor) decision.Engine }
#if C05
        if cursor.Research.IsSome then
            submitWithResearch replay (fun () -> Battle.resume choice replay.Engine)
        else
            submit choice replay |> Result.map detachStep
#else
        submit choice replay |> Result.map detachStep
#endif

    let describeRunError = function
        | ScenarioRunError.Preparation message -> message
        | ScenarioRunError.MissingAction actor -> $"Missing action for {actor}"
        | ScenarioRunError.ActionOrderMismatch(expected,actual) -> $"Action order mismatch: expected {expected}, received {actual}"
        | ScenarioRunError.UnconsumedAction(actor,skill,reason) -> $"Unconsumed action {actor}/{skill} after {reason}"
        | ScenarioRunError.Engine (UnknownSkill(actor,skill)) -> $"Unknown runtime skill {actor}/{skill}"
        | ScenarioRunError.Engine (UnavailableBurst(actor,choice)) -> $"Unavailable burst {actor}/{choice.SkillId} level {choice.BurstLevel}"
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
        |> Result.bind (fun simulation ->
            advance simulation |> Result.mapError ScenarioRunError.Engine
            |> Result.bind (consume scenario.Actions [simulation.InitialEvents]))

    let run scenario = runDetailed scenario |> Result.mapError describeRunError

    /// Evaluate complete recorded policies from the same initial scenario.
    /// Each branch owns its plan remainder and retains its own event history.
    let runPlans (scenario: Scenario) (plans: (string * ActionChoice) list array) =
        let results = Array.zeroCreate<Result<ScenarioResult, ScenarioRunError>> plans.Length
        let mutable advances, submissions, turns, events = 0, 0, 0, 0L
        let mutable reusedSubmissions, reusedAdvances = 0L, 0L
        let reject paths error =
            for index, _ in paths do results[index] <- Error error
        let finish (paths: (int * (string * ActionChoice) list) list) history (simulation: Simulation) reason =
            let result = lazy { State = simulation.State; Events = List.rev history |> List.concat; Outcome = simulation.Result }
            for index, remaining in paths do
                results[index] <-
                    match remaining with
                    | [] -> Ok result.Value
                    | (actor, choice) :: _ -> Error(ScenarioRunError.UnconsumedAction(actor, choice.SkillId, reason))
        let rec advance paths history simulation =
            advances <- advances + 1
            reusedAdvances <- reusedAdvances + int64 (List.length paths - 1)
            consume paths history (advanceObserved None simulation)
        and consume paths history step =
            match step with
            | Error error -> reject paths (ScenarioRunError.Engine error)
            | Ok(TurnAdvanced(next, added)) ->
                turns <- turns + 1
                events <- events + int64 (List.length added)
                advance paths (added :: history) next
            | Ok(SimulationEnded(simulation, _)) -> finish paths history simulation "battle ended"
            | Ok(TurnLimitReached simulation) -> finish paths history simulation "turn limit"
            | Ok(InputRequired decision) ->
                let actor = decision.Action.Turn.ActorId
                let branches =
                    paths |> List.choose (fun (index, remaining) ->
                        match remaining with
                        | (expected, choice) :: tail when expected = actor -> Some(choice, (index, tail))
                        | (expected, _) :: _ ->
                            results[index] <- Error(ScenarioRunError.ActionOrderMismatch(actor, expected))
                            None
                        | [] ->
                            results[index] <- Error(ScenarioRunError.MissingAction actor)
                            None)
                    |> List.groupBy fst
                for choice, routes in branches do
                    let children = List.map snd routes
                    submissions <- submissions + 1
                    reusedSubmissions <- reusedSubmissions + int64 (List.length children - 1)
                    consume children history (submit choice decision)
        if plans.Length > 0 then
            let indexed = Array.indexed plans |> Array.toList
            match prepare scenario with
            | Error message -> reject indexed (ScenarioRunError.Preparation message)
            | Ok simulation ->
                events <- int64 (List.length simulation.InitialEvents)
                advance indexed [simulation.InitialEvents] simulation
        {| Results = results; Advances = advances; Submissions = submissions; SettledTurns = turns
           GeneratedEvents = events; ReusedSubmissions = reusedSubmissions; ReusedAdvances = reusedAdvances |}
