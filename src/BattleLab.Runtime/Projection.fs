namespace BattleLab.Runtime

open System.Text.Json.Nodes
open BattleLab.Engine
open BattleLab.Content

module internal Projection =
    let str (value: string) = JsonValue.Create(value) :> JsonNode
    let intNode (value: int) = JsonValue.Create(value) :> JsonNode
    let floatNode (value: float) = JsonValue.Create(value) :> JsonNode
    let flag (value: bool) = JsonValue.Create(value) :> JsonNode
    let obj (properties: (string * JsonNode) seq) =
        let node = JsonObject()
        for key, value in properties do node.Add(key,value)
        node :> JsonNode
    let array convert items =
        let result = JsonArray()
        for item in items do result.Add(convert item: JsonNode)
        result :> JsonNode
    let optional convert value = value |> Option.map convert |> Option.defaultValue null
    let label x = str (sprintf "%A" x)

    // Wire labels for the closed cases that recur in battle and analysis results.
    // Reuse strings, while creating a new node for each JSON parent.
    let private turnSource = function Normal -> "Normal" | Extra -> "Extra"
    let private actionKind = function
        | Selected -> "Selected"
        | Invoked -> "Invoked"
        | FollowUp -> "FollowUp"
        | Counter -> "Counter"
        | Revenge -> "Revenge"
        | SwiftResponse -> "SwiftResponse"
        | Reaction -> "Reaction"
        | DeathReaction -> "DeathReaction"
        | Assist -> "Assist"
        | ChainMember -> "ChainMember"
    let private skillClassification = function AttackSkill -> "AttackSkill" | NonAttackSkill -> "NonAttackSkill"
    let private durationTick = function TickOnBoundary -> "TickOnBoundary" | SkipHolderGrantTurn -> "SkipHolderGrantTurn"
    let private statusEndEvent = function
        | HolderDied -> "HolderDied"
        | SourceDied -> "SourceDied"
        | HolderRevived -> "HolderRevived"
        | ChainEnded -> "ChainEnded"
    let private damageBasis = function
        | FixedAmount -> "FixedAmount"
        | StatFormula -> "StatFormula"
        | SharedAllocation -> "SharedAllocation"
    let private damageKind = function
        | AttackDamageKind -> "AttackDamageKind"
        | PeriodicDamage -> "PeriodicDamage"
        | AdditionalDamage -> "AdditionalDamage"
        | SharedDamage -> "SharedDamage"
    let private statusRemoval = function
        | Expired -> "Expired"
        | EndCondition -> "EndCondition"
        | Dispelled -> "Dispelled"
        | Forced -> "Forced"
        | Depleted -> "Depleted"
        | SourceDeath -> "SourceDeath"
        | Inverted -> "Inverted"
        | Detonated -> "Detonated"
        | Transferred -> "Transferred"
    let verdict = function
        | Verdict.Yes -> str "Yes"
        | Verdict.No -> str "No"
        | Verdict.Unknown -> str "Unknown"

    let rational (value: Rational) =
        obj ["numerator",str (string value.Numerator); "denominator",str (string value.Denominator)]

    let private actionId (id: ActionId) = obj ["turn",str (string id.TurnNumber); "ordinal",intNode id.Ordinal]
    let private damageId (id: DamageId) = obj ["turn",str (string id.TurnNumber); "index",str (string id.Index)]
    let private applicationId (id: ApplicationId) =
        obj ["actionId",optional actionId id.CauseAction; "ordinal",str (string id.AttemptOrdinal)]
    let private turn (row: BattleTurn) = obj ["actorId",str row.ActorId; "source",str (turnSource row.Source)]
    let private action (row: PendingAction) =
        obj ["actorId",str row.ActorId; "actionKind",str (actionKind row.Kind); "skillId",str row.Choice.SkillId
             "burstLevel",intNode row.Choice.BurstLevel; "targets",array str row.Choice.Targets; "usesSkill",flag (PendingAction.usesSkill row)]
    let private policy (row: DamagePolicy) =
        let response = function
            | SuppressCounter -> "counter" | SuppressRevenge -> "revenge" | SuppressSwiftResponse -> "swift_response"
        obj ["isArea",flag row.IsArea; "preventsRevival",flag row.PreventsRevival
             "penetrationBonus",rational row.PenetrationBonus
             "suppressedResponses",array (response >> str) (Set.toList row.SuppressedResponses)]

    let private actionTrace (row: ActionTrace) =
        obj ["actionId",actionId row.Id; "action",action row.Action
             "parentAction",optional actionId row.ParentAction; "triggerId",optional str row.TriggerId
             "isArea",flag row.IsArea; "skillClassification",optional (skillClassification >> str) row.SkillClassification
             yield! if row.IsChainOpener then ["isChainOpener",flag true] else []
             yield! row.DamagePolicy |> Option.map (fun value -> "damagePolicy", policy value) |> Option.toList
             yield! row.Chain |> Option.map (fun chain ->
                 let participation =
                     obj ["chainId",actionId chain.ChainId; "position",intNode chain.Position; "count",intNode chain.Count
                          "previousActorId",optional str chain.PreviousActorId; "nextActorId",optional str chain.NextActorId
                          "reservedActorIds",array str chain.ReservedActorIds; "executedCount",intNode chain.ExecutedCount
                          "previousExecutedActorId",optional str chain.PreviousExecutedActorId]
                 "chainParticipation", participation) |> Option.toList]

    let duration (definition: StatusPolicy) =
        let kind, ending =
            match definition.Duration with
            | OwnerTurnStart _ -> "owner_turn_start", None
            | OwnerTurnEnd _ -> "owner_turn_end", None
            | UntilEvent event -> "until_event", Some(statusEndEvent event)
            | Permanent -> "permanent", None
        obj ["kind",str kind; "event",optional str ending; "tick",str (durationTick definition.DurationTick)]

    let catalog (catalog: BattleLab.Dsl.Catalog) =
        let location (p: FParsec.Position) =
            obj ["file",str p.StreamName; "line",str(string p.Line); "column",str(string p.Column)]
        let unit (row: UnitDefinition, p) =
            let skill (_, (definition: SkillDefinition)) =
                let policy,count =
                    match definition.Base.InputTargets with
                    | IfTargets _ -> "conditional",None
                    | NoInput -> "none",Some 0
                    | Unrestricted -> "unrestricted",None
                    | SelectTargets(_,count) -> "select",Some count
                obj ["id",str definition.Base.Id; "cooldown",intNode definition.Base.Cooldown
                     "maxLevel",intNode (1 + definition.Levels.Length); "policy",str policy; "count",optional intNode count]
            let unlock (gate,skillId,_) =
                let kind,value =
                    match gate with
                    | Growth level | GrowthByStatSource(level,_) -> "growth", str(string level)
                    | Equipment id | EquipmentByStatSource(id, _) | EquipmentAtLeast(id, _, _) -> "equipment",str id
                obj ["kind",str kind; "value",value; "skillId",str skillId]
            obj ["id",str row.Id; "location",location p; "skills",array skill (Map.toList row.Skills)
                 "growthRange",optional (fun (minimum, maximum) -> array intNode [minimum; maximum]) row.GrowthRange
                 "battleType",optional str row.BattleType
                 "defaults",optional (fun (stats: BaseStats) ->
                    obj ["speed",str(stats.Speed.ToString(System.Globalization.CultureInfo.InvariantCulture))
                         "maxHp",intNode stats.MaxHp; "attack",intNode stats.Attack; "defense",intNode stats.Defense
                         "criticalRate",rational stats.Damage.CriticalRate; "criticalDamage",rational stats.Damage.CriticalDamage
                         "penetration",rational stats.Damage.Penetration; "damageIncrease",rational stats.Damage.DamageIncrease
                         "damageReduction",rational stats.Damage.DamageReduction
                         "criticalDamageReduction",rational stats.Damage.CriticalDamageReduction
                         "finalDamageIncrease",rational stats.Damage.FinalDamageIncrease
                         "finalDamageReduction",rational stats.Damage.FinalDamageReduction
                         "effectiveness",rational stats.Application.Effectiveness; "resilience",rational stats.Application.Resilience]) row.Defaults
                 "unlocks",array unlock row.Unlocks]
        obj ["kind",str "catalog"; "units",array unit catalog.Units
             "equipment",array (fun ((gear: EquipmentDefinition),p) ->
                 obj ["id",str gear.Id; "displayName",optional str gear.DisplayName; "location",location p]) catalog.Equipment
             "rules",array (fun ((rule: SharedRule),p) -> obj ["id",str rule.Id; "location",location p]) catalog.Rules
             "chainOpeners",array (fun ((opener: ChainOpenerDefinition),p) ->
                 obj ["id",str opener.Id; "cpCost",intNode opener.CpCost; "memberCount",intNode opener.MemberCount
                      "memberSkill",str opener.MemberSkill; "requiresAction",flag opener.RequiresAction
                      "normalTurnOnly",flag opener.NormalTurnOnly; "location",location p]) catalog.ChainOpeners
             "statuses",array (fun (status: BattleLab.Engine.EffectAst.StatusDefinition,p) -> obj ["id",str status.Policy.Id; "location",location p; "duration",duration status.Policy]) catalog.Statuses
             "documents",array (fun (file,source) -> obj ["file",str file; "source",str source]) catalog.Documents]

    let private status (item: StatusInstance) =
        obj ["id",str item.Definition.Id; "instanceId",str (string item.InstanceId)
             "sourceId",str item.SourceId; "holderId",str item.HolderId; "value",rational item.Value
             "duration",duration item.Definition; "stacks",intNode item.Stacks; "remainingTurns",optional intNode item.RemainingTurns
             "activeModifierIndices",array intNode item.ActiveApplicationModifiers]

    let private damageContext (row: DamageContext) =
        obj ["damageId",damageId row.Id; "actorId",str row.SourceId; "targetId",str row.TargetId
             "actionId",optional (fun (trace: ActionTrace) -> actionId trace.Id) row.Origin
             "basis",str (damageBasis row.Basis); "kind",str (damageKind row.Profile.Kind); "attackHit",flag row.Profile.IsAttackHit
             "critical",flag row.Profile.IsCritical; "canKill",flag row.Profile.CanKill
             "isArea",flag row.Profile.Policy.IsArea; "preventsRevival",flag row.Profile.Policy.PreventsRevival
             if row.Profile.Policy <> DamagePolicy.standard then "damagePolicy",policy row.Profile.Policy
             yield! row.ResolvedElementMultiplier |> Option.map (fun multiplier -> "resolvedElementMultiplier", rational multiplier) |> Option.toList
             "requested",intNode row.Requested; "currentAmount",intNode row.CurrentAmount
             "transfer",optional (fun t -> obj ["parentId",damageId t.ParentId; "fromTargetId",str t.FromTargetId]) row.Transfer
             match row.Profile.DotFamily with
             | Some family -> "dotFamily", str family
             | None -> ()]
    let private damage (row: DamageResult) =
        obj ["context",damageContext row.Context; "modified",intNode row.Modified; "blocked",intNode row.Blocked
             "shared",intNode row.Shared; "sharedWith",optional str row.SharedWith; "absorbed",intNode row.Absorbed
             "hpAttempted",intNode row.HpAttempted; "hpFloor",intNode row.HpFloor; "limited",intNode row.Limited
             "hpLost",intNode row.HpLost; "overkill",intNode row.Overkill; "hpBefore",intNode row.HpBefore
             "hpAfter",intNode row.HpAfter]
    let private hp (row: HpChange) =
        obj ["targetId",str row.TargetId; "before",intNode row.Before; "after",intNode row.After; "maxHp",intNode row.MaxHp]
    let damageCoverage (coverage: DamageCoverage) =
        obj ["resolvedRequests",intNode coverage.ResolvedRequests; "unquantifiedContacts",intNode coverage.UnquantifiedContacts
             "modeledHpLost",str (string coverage.ModeledHpLost); "totalHpLost",optional (string >> str) coverage.TotalHpLost]
    let private statusEvent target id item prior reason =
        obj ["targetId",str target; "statusId",str id; "status",status item
             "previous",optional status prior; "reason",optional (statusRemoval >> str) reason]
    let private randomOutcome outcome =
            match outcome with
            | TargetSelected(count,index) ->
                obj ["kind",str "target_selection"; "candidateCount",intNode count; "index",intNode index]
            | BuffSelected(count,index,instance) ->
                obj ["kind",str "buff_selection"; "candidateCount",intNode count; "index",intNode index; "instanceId",str (string instance)]
            | ChanceDecided(source,chance) ->
                let kind, id =
                    match source with
                    | EffectChance -> "effect_chance", null
                    | TriggerChance -> "trigger_chance", null
                    | CriticalHitChance key -> "critical_hit", damageId key
                    | CriticalContactChance ordinal -> "critical_contact", str (string ordinal)
                    | ClipEvadeChance (key, group) -> "clip_evade", obj ["damageId", damageId key; "group", intNode group]
                    | ClipCriticalChance (key, group) -> "clip_critical", obj ["damageId", damageId key; "group", intNode group]
                    | ApplicationActivationChance key -> "activation_chance", applicationId key
                    | ApplicationResistanceChance key -> "resistance_chance", applicationId key
                obj ["kind",str kind; "relatedId",id; "probability",rational chance.Probability
                     "sample",optional (string >> str) chance.Sample; "succeeded",flag chance.Succeeded]
    let private rng (row: RandomTrace) =
        obj ["sourceId",str row.SourceId; "targetId",optional str row.TargetId; "actionId",optional actionId row.ActionId
             "triggerId",optional str row.TriggerId; "statusInstanceId",optional (string >> str) row.StatusInstanceId
             "drawsBefore",str (string row.DrawsBefore); "drawsAfter",str (string row.DrawsAfter); "result", randomOutcome row.Outcome]

    let event row =
        let contact (trace: ActionTrace) id prevented fields =
            "unquantified_attack_hit",
            obj (["targetId",str id; "sourceId",str trace.Action.ActorId
                  "skillId",str trace.Action.Choice.SkillId; "actionId",actionId trace.Id
                  "preventsCounter",flag prevented; "isArea",flag trace.IsArea] @ fields)
        let kind, data =
            match row with
            | RandomDecision x -> "random_decision", rng x
            | ProbabilityDecision row ->
                "probability_decision",
                obj ["sourceId",str row.SourceId; "targetId",optional str row.TargetId; "actionId",optional actionId row.ActionId
                     "triggerId",optional str row.TriggerId; "statusInstanceId",optional (string >> str) row.StatusInstanceId
                     "result",randomOutcome row.Outcome]
            | DamageCalculated trace ->
                let input, clip = trace.ReferenceInput, trace.Clip
                "damage_calculated",
                obj ["damageId",damageId trace.DamageId; "sourceId",str trace.SourceId; "targetId",str trace.TargetId
                     "actionId",optional actionId trace.ActionId; "formulaId",str QuantifiedDamage.modelId
                     "defense",str (string input.Defense); "piercePowerRate",str (string input.PiercePowerRate)
                     "flatPiercePower",str (string input.FlatPiercePower); "elementRate",str (string input.ElementRate)
                     "finalDamageReduction",str (string (QuantifiedDamage.finalReduction input))
                     if trace.ReceivedAttackMultiplier <> 1000 then
                         "receivedAttackMultiplier",intNode trace.ReceivedAttackMultiplier
                     "finalDamageIncrease",str (string trace.FinalDamageIncrease)
                     "totalFactor",str (string clip.TotalFactor); "landedHits",str (string clip.LandedHits)
                     "referenceDamage",str (string clip.ReferenceDamage); "lastHitCorrection",str (string clip.LastHitCorrection)
                     "hitRuns",array (fun (damage,count) -> obj ["damage",str (string damage); "count",intNode count]) clip.HitRuns
                     "requested",intNode (int clip.RequestedDamage)]
            | EffectApplicationChecked x | EffectResisted x ->
                let eventKind = if (match row with EffectResisted _ -> true | _ -> false) then "effect_resisted" else "effect_application_checked"
                eventKind,
                obj ["applicationId",applicationId x.Id; "effect",label x.Kind; "sourceId",str x.SourceId
                     "targetId",str x.TargetId; "triggerId",optional str x.TriggerId; "outcome",label x.Result
                     "checksActivation",flag x.ChecksActivation; "checksResistance",flag x.ChecksResistance
                     "ignoresImmunity",flag x.IgnoresImmunity
                     "activationRate",optional rational x.ActivationRate; "effectiveness",optional rational x.Effectiveness
                     "resilience",optional rational x.Resilience; "resistancePassRate",optional rational x.ResistancePassRate]
            | ActionPointsChanged(id,before,after) ->
                "action_points_changed",obj ["unitId",str id; "before",intNode before; "after",intNode after]
            | WeaknessGaugeChanged(id,before,after,origin) ->
                "weakness_gauge_changed",obj ["unitId",str id; "before",intNode before; "after",intNode after; "actionId",optional actionId origin]
            | RageEntered id -> "rage_entered",obj ["unitId",str id]
            | RageEnded(id, reason) ->
                let reason = match reason with RageExpired -> "expired" | RageBroken -> "break" | RageDied -> "death"
                "rage_ended",obj ["unitId",str id; "reason",str reason]
            | BreakEntered id -> "break_entered",obj ["unitId",str id]
            | BreakRecovered id -> "break_recovered",obj ["unitId",str id]
            | ChainPointsChanged(team,before,after) ->
                "chain_points_changed",obj ["team",str team; "before",intNode before; "after",intNode after]
            | EnteredBattle id -> "entered_battle",obj ["unitId",str id]
            | InitialGaugeRolled(id, points, gauge) ->
                "initial_gauge_rolled",obj ["unitId",str id; "bonus",intNode points; "gauge",rational gauge]
            | UnquantifiedAttackHit(trace,id,prevented) -> contact trace id prevented []
            | CriticalAttackContact(trace,id,prevented,critical) -> contact trace id prevented ["critical",flag critical]
            | PolicyAttackContact(trace,id,prevented,critical,value) ->
                contact trace id prevented ([("damagePolicy", policy value)] @ (critical |> Option.map (fun yes -> "critical",flag yes) |> Option.toList))
            | TurnAcquired x -> "turn_acquired",turn x
            | TurnStarted x -> "turn_started",turn x
            | TurnEnding x -> "turn_ending",turn x
            | TurnConsumed x -> "turn_consumed",turn x
            | TurnEnded x -> "turn_ended",turn x
            | ActionSkipped(x,reason) -> "action_skipped",obj ["turn",turn x; "reason",label reason]
            | ActionStarted x -> "action_started",action x
            | ActionCancelled x -> "action_cancelled",action x
            | ActionFinished x -> "action_finished",action x
            | ChainFinished chain ->
                let participant row =
                    obj ["reservedAction",action row.ReservedAction; "actionId",actionId row.ActionId; "executed",flag row.Executed]
                "chain_finished",obj ["chainId",actionId chain.Id; "opener",actionTrace chain.Opener
                                      "participants",array participant chain.Participants]
            | SkillUsed x -> "skill_used",actionTrace x
            | EffectActivated x -> "effect_activated",actionTrace x
            | Hit(id,amount,lost) -> "hit",obj ["targetId",str id; "damage",intNode amount; "hpLost",intNode lost]
            | AttackHit x -> "attack_hit",damage x.Result
            | DamageApplied x -> "damage_applied",damage x.Result
            | DamageResolved x -> "damage_resolved",damage x
            | DamageBlocked x -> "damage_blocked",damage x
            | DamageShared x -> "damage_shared",damage x
            | DamageConsequence(context,x) ->
                let consequence =
                    match x with
                    | DamageHpChanged change -> obj ["kind",str "hp_changed"; "change",hp change]
                    | DamageDeath -> obj ["kind",str "death"]
                    | DamageStatusRemoved(holder,id,instance) ->
                        obj ["kind",str "status_removed"; "holderId",str holder; "statusId",str id; "instanceId",str(string instance)]
                "damage_consequence",obj ["context",damageContext context; "consequence",consequence]
            | ShieldAbsorbed(context,x) ->
                "shield_absorbed",obj ["context",damageContext context; "status",status x.Instance
                                       "amount",intNode x.Amount; "remaining",rational x.Remaining]
            | Healed x -> "healed",hp x
            | HpCostPaid x -> "hp_cost_paid",hp x
            | HpChanged x -> "hp_changed",hp x
            | FormChanged(id, form) -> "form_changed",obj ["unitId",str id; "form",str form]
            | StatusApplied(id,key,x) -> "status_applied",statusEvent id key x None None
            | StatusReplaced(id,key,before,x) -> "status_replaced",statusEvent id key x (Some before) None
            | StatusRefreshed(id,key,before,x) -> "status_refreshed",statusEvent id key x (Some before) None
            | StatusDurationExtended(id,key,before,x) -> "status_duration_extended",statusEvent id key x (Some before) None
            | StatusDurationReduced(id,key,before,x) -> "status_duration_reduced",statusEvent id key x (Some before) None
            | StatusStacksChanged(id,key,before,x) -> "status_stacks_changed",statusEvent id key x (Some before) None
            | StatusRemoved(id,key,x,reason) -> "status_removed",statusEvent id key x None (Some reason)
            | Died id -> "died",obj ["targetId",str id]
            | RevivalProhibited context -> "revival_prohibited",obj ["context",damageContext context; "targetId",str context.TargetId]
            | RevivalAttemptBlocked(id, attempted) ->
                "revival_attempt_blocked",obj ["targetId",str id; "action",optional action attempted]
            | Defeated(id,cause,origin) ->
                "defeated",obj ["targetId",str id; "cause",str cause; "origin",optional actionTrace origin]
            | AttackVariantDeclared(trace,variant) ->
                "attack_variant_declared",obj ["trace",actionTrace trace; "variant",str variant]
            | Revived id -> "revived",obj ["targetId",str id]
        obj ["kind",str kind; "data", data]

    let searchAction (row: SearchAction) =
        obj ["actorId",str row.ActorId; "skillId",str row.Choice.SkillId
             "burstLevel",intNode row.Choice.BurstLevel; "targets",array str row.Choice.Targets]

    let diagnosticReplay replay =
        let site (row: ProbabilitySite) =
            let action (turnNumber, ordinal) = obj ["turn",str(string turnNumber); "ordinal",intNode ordinal]
            obj ["kind",str row.Kind; "sourceId",str row.SourceId; "targetId",optional str row.TargetId
                 "action",optional action row.Action; "triggerId",optional str row.TriggerId
                 "statusInstanceId",optional (string >> str) row.StatusInstanceId]
        let step = function
            | ExactStep.Action row -> obj ["kind",str "action"; "action",searchAction row]
            | ExactStep.Random(answer, weight) ->
                let request =
                    match answer.Request with
                    | ProbabilityRequest.Bernoulli(location, chance) ->
                        obj ["kind",str "bernoulli"; "site",site location; "probability",rational chance]
                    | ProbabilityRequest.ChooseTarget(location, candidates) ->
                        obj ["kind",str "target"; "site",site location; "candidates",array str candidates]
                    | ProbabilityRequest.InitialGauge location ->
                        obj ["kind",str "initial_gauge"; "site",site location]
                let outcome =
                    match answer.Outcome with
                    | ProbabilityOutcome.Pass passed -> flag passed
                    | ProbabilityOutcome.Target target -> str target
                    | ProbabilityOutcome.GaugeBonus points -> intNode points
                obj ["kind",str "random"; "request",request; "outcome",outcome; "conditionalWeight",rational weight]
        match replay with
        | DiagnosticReplay.Seed seed -> obj ["kind",str "seed"; "seed",str(string seed)]
        | DiagnosticReplay.Exact(weight, route) ->
            obj ["kind",str "exact"; "weight",rational weight; "route",array step route]

    let analysisCounterexample (example: AnalysisCounterexample) =
        let reason, detail =
            match example.Reason with
            | DiagnosticReason.ConditionFailed -> "condition_failed", None
            | DiagnosticReason.NoValidAction -> "no_valid_action", None
            | DiagnosticReason.LimitReached limit -> "limit_reached", Some limit
            | DiagnosticReason.UnquantifiedDamage -> "unquantified_damage", None
            | DiagnosticReason.Indeterminate -> "indeterminate", None
            | DiagnosticReason.ConstraintExcluded -> "constraint_excluded", None
            | DiagnosticReason.ExecutionError message -> "execution_error", Some message
        let condition (row: ConditionEvidence) =
            let observed (index, observed) = obj ["index",intNode index; "event",event observed]
            obj ["name",str row.Name; "verdict",verdict row.Verdict; "events",array observed row.Events]
        obj ["reason",str reason; "detail",optional str detail; "replay",diagnosticReplay example.Replay
             "end",optional label example.End; "actions",array searchAction example.Actions
             "conditions",array condition example.Conditions; "damageCoverage",optional damageCoverage example.DamageCoverage]

    let stageTurnLimit (limit: StageTurnLimit) =
        let count = match limit.Count with StageTurnCount.SettledTurns -> "settled_turns"
        let (StageTurnLimitObjective.DefeatEnemies team) = limit.Objective
        obj ["turns",intNode limit.Turns; "count",str count; "objective",str "defeat_enemies"
             "team",str team; "evidence",str limit.Evidence]

    let stageResult = function
        | StageResult.Success -> obj ["kind",str "success"]
        | StageResult.Defeated -> obj ["kind",str "failure"; "reason",str "defeated"]
        | StageResult.Draw -> obj ["kind",str "failure"; "reason",str "draw"]
        | StageResult.TurnLimit -> obj ["kind",str "failure"; "reason",str "turn_limit"]

    let outcome = function
        | Victory team -> obj ["kind",str "victory"; "team",str team]
        | Ongoing -> obj ["kind",str "ongoing"]
        | Draw -> obj ["kind",str "draw"]
        | StageTurnLimitFailed -> obj ["kind",str "stage_turn_limit_failed"]

    let state definitions seed limit (battle: BattleState) =
        let fields =
            ["attack",AttackStat; "defense",DefenseStat; "speed",SpeedStat; "effectiveness",EffectivenessStat
             "resilience",ResilienceStat; "criticalRate",CriticalRateStat; "criticalDamage",CriticalDamageStat
             "penetration",PenetrationStat; "damageIncrease",DamageIncreaseStat; "damageReduction",DamageReductionStat
             "criticalDamageReduction",CriticalDamageReductionStat; "finalDamageIncrease",FinalDamageIncreaseStat
             "finalDamageReduction",FinalDamageReductionStat]
        let unit id =
            let item = battle.Units[id]
            let stats read = fields |> List.map (fun (key,stat) -> key, rational (read item stat)) |> obj
            obj ["id",str id; "definitionId",str (Map.find id definitions); "team",str item.Team
                 "battleType",optional str item.BattleType
                 "combatTags",array label item.CombatTags
                 "hp",intNode item.Hp; "maxHp",intNode item.MaxHp; "isDead",flag item.IsDead
                 "deathCount",str (string item.DeathCount)
                 yield! item.Form |> Option.map (fun form -> "form",str form) |> Option.toList
                 "revivalProhibited",flag item.RevivalProhibited
                 "actionPoints",intNode item.ActionPoints; "gauge",rational item.Gauge; "turnsConsumed",str (string item.TurnsConsumed)
                 yield! item.MaxActionPoints |> Option.map (fun limit -> "maxActionPoints",intNode limit) |> Option.toList
                 yield! item.WeaknessGauge |> Option.map (fun gauge ->
                    "weaknessGauge",obj ["current",intNode gauge.Current; "maximum",intNode gauge.Maximum]) |> Option.toList
                 if item.WeaknessGauge.IsSome then "isBreakActive",flag item.IsBreakActive
                 match item.Rage with
                 | Some rage ->
                    "rage",obj ["active",flag item.IsRageActive; "hasEntered",flag rage.HasEntered
                                "belowThreshold",flag rage.WasBelowThreshold
                                "expiresAtOwnTurn",optional (string >> str) rage.ExpiresAtOwnTurn]
                 | None -> ()
                 "baseStats",stats EffectiveStats.baseValue; "effectiveStats",stats (EffectiveStats.value battle)
                 "element",label (EffectiveStats.element item)
                 "cooldowns",item.Cooldowns |> Map.toList |> List.map (fun (key,n) -> key,intNode n) |> obj
                 "statuses",array status (StatusInstance.all item.Statuses)]
        obj ["units",array unit battle.Order; "turnsConsumed",str(string battle.TurnsConsumed)
             "time",rational battle.Time; "nextStatusId",str(string battle.NextStatusId)
             "drawCount",str(string battle.Random.DrawCount); "extraTurn",optional str battle.ExtraTurn
             yield! if battle.TeamChainPoints.IsEmpty then [] else
                       ["teamChainPoints", battle.TeamChainPoints |> Map.toList |> List.map (fun (id, cp) -> id,intNode cp) |> obj]
             yield! if battle.TeamChainPointLimits.IsEmpty then [] else
                       ["teamChainPointLimits", battle.TeamChainPointLimits |> Map.toList |> List.map (fun (id, limit) -> id,intNode limit) |> obj]
             "seed",str(string seed); "turnLimit",intNode limit]

    let decision presentation (row: SimulationDecision) =
        let skill (option: SkillOption) =
            let kind,count =
                match option.Policy with
                | IfTargets _ -> invalidOp "Decision policy should be resolved"
                | NoInput -> "none",intNode 0
                | Unrestricted -> "unrestricted",null
                | SelectTargets(_,n) -> "select",intNode n
            obj ["skillId",str option.SkillId; "policy",str kind; "count",count
                 "eligibleTargets",array str option.EligibleTargets; "burstLevel",intNode option.BurstLevel
                 "apCost",intNode option.ApCost; "available",flag option.Available
                 yield! if option.CpCost > 0 then ["cpCost",intNode option.CpCost] else []]
        obj ["actorId",str row.Action.Turn.ActorId; "turnSource",str (turnSource row.Action.Turn.Source)
             "turn",str(string (row.Action.State.TurnsConsumed + 1L))
             "options",array skill row.Options
             yield! match presentation with
                    | None -> []
                    | Some (ordering: (string * int option * string option) list) ->
                        let metadata = ordering |> List.mapi (fun index (id, slot, name) -> id, (index, slot, name)) |> Map.ofList
                        let describe (entry: SkillPresentation) =
                            let node = skill entry.Option :?> JsonObject
                            let index, slot, name = metadata |> Map.tryFind entry.Option.SkillId |> Option.defaultValue (System.Int32.MaxValue, None, None)
                            node["order"] <- intNode index
                            node["slot"] <- optional intNode slot
                            node["name"] <- optional str name
                            node["cooldown"] <- intNode entry.Cooldown
                            node["reason"] <- optional str entry.Unavailable
                            node["extraTurn"] <- flag entry.ExtraTurn
                            node["pureHeal"] <- flag entry.PureHeal
                            node["recommendedTargets"] <- array str entry.RecommendedTargets
                            node :> JsonNode
                        ["presentation",array describe row.Presentation]]
