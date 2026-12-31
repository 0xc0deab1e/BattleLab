namespace BattleLab.Dsl

open System
open System.Globalization
open FParsec
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Content

type Catalog =
    { Units: (UnitDefinition * Position) list
      Equipment: (EquipmentDefinition * Position) list
      ChainOpeners: (ChainOpenerDefinition * Position) list
      Rules: (SharedRule * Position) list
      Statuses: (StatusDefinition * Position) list
      Documents: (string * string) list }

[<RequireQualifiedAccess>]
module Dsl =
    exception private Semantic of position: Position * code: string * message: string

    let private pos = function Atom(p,_) | Form(p,_) -> p
    let private failWith code node message = raise (Semantic(pos node,code,message))
    let private fail node message = failWith "dsl_semantic" node message
    let private atom = function Atom(_,s) -> s | n -> fail n "Expected an atom"

    let private boolean n =
        match atom n with
        | "true" -> true | "false" -> false | _ -> fail n "Expected Boolean"

    let private life n =
        match atom n with
        | "living" -> LivingOnly | "dead" -> DeadOnly | "any" -> AnyLifeState
        | _ -> fail n "Unknown life filter"
    let private statusCategory n =
        match atom n with
        | "buff" -> Buff | "debuff" -> Debuff | "unique" -> Unique
        | _ -> fail n "Expected buff, debuff or unique"
    let private parts = function Form(_,Atom(_,name)::xs) -> name,xs | n -> fail n "Expected a named form"
    let private integer low high n =
        match Int32.TryParse(atom n, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) with
        | true, value when value >= low && value <= high -> value
        | _ -> fail n $"Expected integer in [{low}, {high}]"
    let private natural = integer 0 Int32.MaxValue
    let private equipmentRank node fields =
        let add rank field =
            match parts field with
            | "stars", [value] when rank.Stars.IsNone -> { rank with Stars = Some(integer 1 Int32.MaxValue value) }
            | "enhancement", [value] when rank.Enhancement.IsNone -> { rank with Enhancement = Some(natural value) }
            | "breakthrough", [value] when rank.Breakthrough.IsNone -> { rank with Breakthrough = Some(integer 0 4 value) }
            | _ -> fail field "Expected one field per rank: (stars N), (enhancement N), (breakthrough 0..4)"
        if List.isEmpty fields then fail node "Expected at least one equipment rank field"
        List.fold add { Stars = None; Enhancement = None; Breakthrough = None } fields

    let private actionKind n =
        match atom n with
        | "selected" -> Selected | "reaction" -> Reaction | "counter" -> Counter
        | "death_reaction" -> DeathReaction | "follow_up" -> FollowUp | "invoked" -> Invoked | "assist" -> Assist
        | "chain_member" -> ChainMember | "revenge" -> Revenge | "swift_response" -> SwiftResponse
        | _ -> fail n "Unknown action kind"
    let private element n =
        match atom n with
        | "neutral" -> Neutral | "fire" -> Fire | "water" -> Water | "earth" -> Earth
        | "light" -> Light | "dark" -> Dark | _ -> fail n "Unknown element"
    let private decimalNumber n =
        let s = atom n
        if not (Text.RegularExpressions.Regex.IsMatch(s, @"^[+-]?\d+(\.\d{1,28})?$")) then fail n "Expected decimal number"
        match Decimal.TryParse(s, NumberStyles.AllowLeadingSign ||| NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) with
        | true, value when s.Replace(".","").TrimStart('+','-','0').Length <= 28 -> value
        | _ -> fail n "Decimal exceeds the exact supported precision"
    let private ratio n =
        let s = atom n
        let parse text = decimalNumber (Atom(pos n,text)) |> Rational.ofDecimal
        let make a b = Rational.tryCreate a b |> Option.defaultWith (fun () -> fail n "Division by zero")
        if s.EndsWith "%" then
            let value = parse s[..s.Length-2]
            make value.Numerator (100I * value.Denominator)
        elif s.Contains "/" then
            match s.Split '/' with
            | [|a;b|] ->
                let x,y = parse a,parse b
                make (x.Numerator * y.Denominator) (x.Denominator * y.Numerator)
            | _ -> fail n "Invalid fraction"
        else parse s

    let private literal n = Number(ratio n)

    let private probabilityLiteral n =
        let amount = ratio n
        if amount.Numerator < 0I || amount.Numerator > amount.Denominator then
            fail n "Probability must be between 0 and 1"
        Number amount

    let private stat n =
        match atom n with
        | "hp" -> Hp | "max_hp" -> MaxHp | "hp_ratio" -> HpRatioStat | "gauge" -> Gauge | "speed" -> Speed
        | "attack" -> Attack | "defense" -> Defense | "effectiveness" -> Effectiveness | "resilience" -> Resilience
        | "critical_rate" -> CriticalRate | "critical_damage" -> CriticalDamage | "penetration" -> Penetration
        | "damage_increase" -> DamageIncrease | "damage_reduction" -> DamageReduction
        | "critical_damage_reduction" -> CriticalDamageReduction
        | "final_damage_increase" -> FinalDamageIncrease | "final_damage_reduction" -> FinalDamageReduction
        | _ -> fail n "Unknown stat"

    let private role scoped n =
        match atom n with
        | "actor" -> ActionActor | "owner" -> EffectOwner
        | "turn_actor" -> TurnActor | "event_source" -> EventSource | "event_target" -> EventTarget
        | "status_source" -> StatusSource
        | "parent_actor" -> ParentActor
        | "target" when scoped -> CurrentTarget
        | _ -> fail n "Unknown or unavailable unit reference"

    let private hitScope n =
        match atom n with
        | "previous" -> PreviousEffect | "action" -> CurrentAction
        | _ -> fail n "Unknown hit scope"

    let private constantBinary op (a: Rational) (b: Rational) =
        let l = a.Numerator * b.Denominator
        let r = b.Numerator * a.Denominator
        let den = a.Denominator * b.Denominator
        match op with
        | "+" -> Rational.tryCreate (l + r) den
        | "-" -> Rational.tryCreate (l - r) den
        | "*" -> Rational.tryCreate (a.Numerator * b.Numerator) den
        | _ -> Rational.tryCreate l r

    let private arithmetic n op x y =
        match x,y with
        | _, Number b when op = "/" && b.Numerator = 0I -> fail n "Division by zero"
        | Number a, Number b -> Number(constantBinary op a b |> Option.get)
        | _ ->
            match op with
            | "+" -> Add(x,y) | "-" -> Subtract(x,y) | "*" -> Multiply(x,y) | _ -> Divide(x,y)

    let private reference known n =
        let id = atom n
        if not (Set.contains id known) then fail n $"Unknown reference {id}"
        id

    let private statusImmunity known n =
        match n with
        | Atom _ -> ImmuneToEffect(StatusEffect(reference known n))
        | _ ->
            match parts n with
            | "group", [group] -> ImmuneToStatusGroup(atom group)
            | _ -> fail n "Expected a status ID or (group GROUP)"

    let private modifierStat n =
        match atom n with
        | "gauge_gain_rate" -> GaugeGainRateStat
        | _ ->
          match stat n with
          | Attack -> AttackStat | Defense -> DefenseStat | Speed -> SpeedStat
          | Effectiveness -> EffectivenessStat | Resilience -> ResilienceStat
          | CriticalRate -> CriticalRateStat | CriticalDamage -> CriticalDamageStat | Penetration -> PenetrationStat
          | DamageIncrease -> DamageIncreaseStat | DamageReduction -> DamageReductionStat
          | CriticalDamageReduction -> CriticalDamageReductionStat
          | FinalDamageIncrease -> FinalDamageIncreaseStat | FinalDamageReduction -> FinalDamageReductionStat
          | _ -> fail n "Stat has no modifier representation"

    let private combatTag node =
        match atom node with
        | "boss" -> Boss | "irregular" -> Irregular
        | "glicys_underling" -> GlicysUnderling
        | _ -> fail node "Expected boss or irregular"

    let rec private value statuses scoped n =
        match n with
        | Atom(_, "burst_level") -> BurstLevel
        | Atom(_, "event_burst_level") -> EventBurstLevel
        | Atom(_, "parent_burst_level") -> ParentBurstLevel
        | Atom(_, "chain_position") -> ChainPosition
        | Atom(_, "chain_count") -> ChainCount
        | Atom(_, "chain_executed_count") -> ChainExecutedCount
        | Atom(_, "status_value") -> StatusValue
        | Atom(_, "status_stacks") -> StatusStacks
        | Atom(_, "status_value_at_event") -> StatusValueAtEvent
        | Atom(_, "status_stacks_at_event") -> StatusStacksAtEvent
        | Atom(_, "event_hp_before") -> EventHpBefore
        | Atom(_, "event_hp_after") -> EventHpAfter
        | Atom(_, "event_hp_before_ratio") -> EventHpBeforeRatio
        | Atom(_, "event_hp_after_ratio") -> EventHpAfterRatio
        | Atom(_, "ended_status_value") -> EndedStatus PreviousValue
        | Atom(_, "ended_status_stacks") -> EndedStatus PreviousStacks
        | Atom(_, "ended_status_turns") -> EndedStatus PreviousTurns
        | Atom(_, "event_absorbed_damage") -> EventAbsorbedDamage
        | Atom(_, "event_hp_lost") -> EventHpLost
        | Atom(_, "event_clip_hits") -> EventClipHits
        | Atom _ -> literal n
        | _ ->
            match parts n with
            | "stat", [ who; key ] -> StatOf(readRole statuses scoped who,stat key)
            | "base_stat", [who; key] -> BaseStatOf(readRole statuses scoped who,modifierStat key)
            | "status_stacks", [who; id] -> StatusStacksOf(readRole statuses scoped who,reference statuses id)
            | "status_count", [who; category] ->
                StatusCount(readRole statuses scoped who, statusCategory category)
            | "dot_count", who :: family :: source when source.Length <= 1 ->
                DotCount(readRole statuses scoped who, atom family, source |> List.tryHead |> Option.map (readRole statuses scoped))
            | ("target_count" | "death_count") as kind, [selector] ->
                let selected = target statuses selector
                if selected.RandomOrder then fail selector "Random selection is not available in value expressions"
                if kind = "death_count" then DeathCount selected else TargetCount selected
            | "if", [test; yes; no] -> IfValue(condition statuses scoped test,value statuses scoped yes,value statuses scoped no)
            | "hp_ratio", [who] -> HpRatio(readRole statuses scoped who)
            | "shield_remaining", [who] -> ShieldRemaining(readRole statuses scoped who)
            | "hits", [scope] -> HitCount(hitScope scope)
            | "contacts", [scope] -> ContactCount(hitScope scope)
            | "dispelled_enemy_buffs", [scope] -> DispelledEnemyBuffCount(hitScope scope)
            | "distinct_hits", [scope] -> DistinctHitCount(hitScope scope)
            | "total_damage", [scope] -> TotalDamage(hitScope scope)
            | "total_hp_lost", [scope] -> TotalHpLost(hitScope scope)
            | ("+" | "-" | "*" | "/") as op, [a;b] -> arithmetic n op (value statuses scoped a) (value statuses scoped b)
            | _ -> fail n "Unsupported value expression"

    and private condition statuses scoped n =
        match parts n with
        | "element_advantage", [a;b] -> HasElementAdvantage(readRole statuses scoped a, readRole statuses scoped b)
        | "same_element", [a;b] -> SameElement(readRole statuses scoped a, readRole statuses scoped b)
        | "alive", [ who ] -> IsAlive(readRole statuses scoped who)
        | "is_rage_active", [who] -> IsRageActive(readRole statuses scoped who)
        | "is_break_active", [who] -> IsBreakActive(readRole statuses scoped who)
        | "event_status", [ id ] -> EventStatusIs(reference statuses id)
        | "event_status_expired", [ id ] -> EventStatusExpired(reference statuses id)
        | "event_status_end", [kind] ->
            let reason =
                match atom kind with
                | "expired" -> RemovedAs Expired | "dispelled" -> RemovedAs Dispelled
                | "forced" -> RemovedAs Forced | "depleted" -> RemovedAs Depleted
                | "source_death" -> RemovedAs SourceDeath | "end_condition" -> RemovedAs EndCondition
                | "inverted" -> RemovedAs Inverted | "detonated" -> RemovedAs Detonated | "transferred" -> RemovedAs Transferred
                | "replaced" -> ReplacedEnding
                | _ -> fail kind "Unknown status ending"
            EventStatusEndedAs reason
        | "skill", [id] -> SkillIs(atom id)
        | "event_skill", [id] -> EventSkillIs(atom id)
        | "event_basic_skill", [] -> EventIsBasicSkill
        | "parent_skill", [id] -> ParentSkillIs(atom id)
        | "has_parent_action", [] -> HasParentAction
        | "event_critical", [] -> EventWasCritical
        | "event_resolved_advantage", [] -> EventResolvedAdvantage
        | "event_area", [] -> EventWasArea
        | "event_action_single_target", [] -> EventActionHasSingleTarget
        | "event_action_attack", [] -> EventActionIsAttack
        | "event_action_dispelled", [category; targets] ->
            EventActionDispelled(statusCategory category, target statuses targets)
        | "event_action_area", [] -> EventActionIsArea
        | "event_single_target", [] -> EventHasSingleTarget
        | "action_area", [] -> ActionIsArea
        | "event_skill_class", [kind] ->
            match atom kind with
            | "attack" -> EventSkillClassifiedAs AttackSkill
            | "non_attack" -> EventSkillClassifiedAs NonAttackSkill
            | _ -> fail kind "Expected attack or non_attack"
        | "event_attack_defeat", [] -> EventWasAttackDefeat
        | "has_shield", [who] -> Compare(ShieldRemaining(readRole statuses scoped who), Greater, number 0)
        | "event_chain_opener", [] -> EventChainOpener
        | "event_action_kind", [name] -> EventActionKindIs(actionKind name)
        | "action_kind", [name] -> ActionKindIs(actionKind name)
        | "parent_action_kind", [name] -> ParentActionKindIs(actionKind name)
        | "event_turn_source", [source] ->
            match atom source with
            | "normal" -> EventTurnSourceIs Normal
            | "extra" -> EventTurnSourceIs Extra
            | _ -> fail source "Expected normal or extra"
        | "battle_type", [who; kind] -> BattleTypeIs(readRole statuses scoped who, atom kind)
        | "combat_tag", [who; tag] -> HasCombatTag(readRole statuses scoped who, combatTag tag)
        | "element_is", [who; kind] -> ElementIs(readRole statuses scoped who, element kind)
        | "empty", [selector] ->
            let selected = target statuses selector
            if selected.RandomOrder then fail selector "Random selection is not available in conditions"
            IsEmpty selected
        | "has_status", [ who; id ] -> HasStatus(readRole statuses scoped who, reference statuses id)
        | "has_status_group", [who; group] -> HasStatusGroup(readRole statuses scoped who, atom group)
        | "form_is", [who; form] -> FormIs(readRole statuses scoped who, atom form)
        | "not", [ x ] -> Not(condition statuses scoped x)
        | ("and" | "or") as op, [ a;b ] ->
            let a,b = condition statuses scoped a, condition statuses scoped b
            if op = "and" then And(a,b) else Or(a,b)
        | ("<" | "<=" | "=" | ">" | ">=" | "!=") as op, [ a;b ] ->
            let comparison = Map [ "<",Less; "<=",LessOrEqual; "=",Equal; ">",Greater; ">=",GreaterOrEqual; "!=",NotEqual ]
            Compare(value statuses scoped a, comparison[op], value statuses scoped b)
        | _ -> fail n "Unsupported condition"

    and private target statuses n =
        let source id =
            match atom id with
            | "event_action_targets" -> EventActionTargets
            | "event_action_selected" -> EventActionSelected
            | "chosen" -> Chosen | "self" -> Self | "allies" -> Allies | "other_allies" -> OtherAllies
            | "enemies" -> Enemies | "previous" -> PreviousTargets
            | "chain_previous" -> PreviousChainMember | "chain_next" -> NextChainMember
            | "chain_previous_executed" -> PreviousExecutedChainMember
            | "chain_participants" -> ReservedChainMembers
            | "chain_executed" -> ExecutedChainMembers | "chain_cancelled" -> CancelledChainMembers
            | _ -> fail id "Unknown target selector"
        match n with
        | Atom _ -> Target.create (source n)
        | _ ->
            match parts n with
            | "chosen_plus", [selector] ->
                let extra = target statuses selector
                if extra.RandomOrder then fail selector "chosen_plus requires deterministic selection"
                Target.create (ChosenPlus extra)
            | "hits", [scope] -> Target.create (HitTargets(hitScope scope))
            | "contacts", [scope] -> Target.create (ContactTargets(hitScope scope))
            | "role", [who] -> Target.create (RoleTarget(readRole statuses false who))
            | "where", [selector; test] ->
                let selected = target statuses selector
                { selected with Filters = selected.Filters @ [condition statuses true test] }
            | "life", [selector; filter] -> { target statuses selector with Life = life filter }
            | "limit", [selector; count] -> { target statuses selector with Limit = Some(natural count) }
            | ("highest" | "lowest") as direction, (selector :: key :: rest) when rest.Length <= 1 ->
                let count = rest |> List.tryHead |> Option.map natural |> Option.defaultValue 1
                { target statuses selector with
                    RankBy = Some(stat key, if direction = "highest" then Highest else Lowest)
                    Limit = Some count }
            | "random", [selector; count] -> { target statuses selector with RandomOrder = true; Limit = Some(natural count) }
            | _ -> fail n "Unsupported target selector"

    and private readRole statuses scoped n =
        match n with
        | Atom _ -> role scoped n
        | _ ->
            match parts n with
            | "single", [selector] ->
                let selected = target statuses selector
                if selected.RandomOrder then fail selector "Random selection is not available in unit references"
                Single selected
            | _ -> fail n "Unsupported unit reference"

    let private probability statuses scoped n =
        match n with
        | Atom _ -> probabilityLiteral n
        | _ ->
            match value statuses scoped n with
            | Number amount when amount.Numerator < 0I || amount.Numerator > amount.Denominator ->
                fail n "Probability must be between 0 and 1"
            | expression -> expression

    type private GaugeUnit = Scalar | Percentage | Points

    let private gauge statuses n =
        let rec convert node =
            match node with
            | Atom(p,s) when s.EndsWith "%p" -> Points, literal (Atom(p,s[..s.Length-3]))
            | Atom(_,s) when s.EndsWith "%" -> Percentage, literal node
            | Form _ ->
                match parts node with
                | op,[a;b] when List.contains op ["+";"-";"*";"/"] ->
                    let u,x = convert a
                    let v,y = convert b
                    let unit =
                        match op,u,v with
                        | ("+" | "-"), Percentage, other
                        | ("+" | "-"), other, Percentage when other <> Percentage ->
                            fail node "Cannot add a percentage to gauge points"
                        | ("+" | "-"), Points, _ | ("+" | "-"), _, Points ->
                            Points
                        | ("+" | "-"), _, _ -> u
                        | "*", Points, Points | "/", _, Points -> fail node "Invalid gauge arithmetic units"
                        | "*", Points, _ | "*", _, Points -> Points
                        | "*", Percentage, Percentage -> Percentage
                        | "*", _, _ -> Scalar
                        | "/", _, _ -> u
                        | _ -> fail node "Unsupported gauge arithmetic"
                    unit, arithmetic node op x y
                | "stat", [_; key] when atom key = "gauge" -> Points, value statuses true node
                | _ -> Scalar, value statuses true node
            | _ -> Scalar, value statuses true node
        match convert n with
        | Percentage,_ -> fail n "Gauge percentage points use %p"
        | _,expr -> expr

    let private battleMode node =
        match atom node with
        | "pve" -> PvE
        | "pvp" -> PvP
        | _ -> fail node "Expected pve or pvp"

    let private damageScope node =
        match atom node with "area" -> true | "single" -> false | _ -> fail node "Expected single or area"

    let private revivalBlocked node =
        match atom node with
        | "block_revival" -> true | "allow_revival" -> false
        | _ -> fail node "Expected allow_revival or block_revival"

    let private penetrationBonus node =
        let value = ratio node
        if value.Numerator < 0I then fail node "Penetration bonus cannot be negative"
        value

    let private responses node kinds =
        let values = kinds |> List.map (fun kind ->
            match atom kind with
            | "counter" -> SuppressCounter | "revenge" -> SuppressRevenge | "swift_response" -> SuppressSwiftResponse
            | _ -> fail kind "Expected counter, revenge, or swift_response")
        let result = Set.ofList values
        if result.Count <> values.Length then fail node "Duplicate suppressed response"
        result

    let private policyPatches node fields =
        if List.isEmpty fields then fail node "Expected at least one damage policy change"
        fields |> List.map (fun field ->
            match parts field with
            | "scope", [scope] -> SetArea(damageScope scope)
            | "revival", [policy] -> SetRevivalBlocked(revivalBlocked policy)
            | "penetration_bonus", [amount] -> SetPenetrationBonus(penetrationBonus amount)
            | "suppress_responses", kinds when not kinds.IsEmpty -> AddSuppressedResponses(responses field kinds)
            | "allow_responses", kinds when not kinds.IsEmpty -> RemoveSuppressedResponses(responses field kinds)
            | "replace_suppressed_responses", kinds -> ReplaceSuppressedResponses(responses field kinds)
            | _ -> fail field "Invalid damage policy change")

    let private damagePolicyRule statuses node fields =
        match fields with
        | (Form(_, Atom(_, "when") :: _) as guard) :: patches ->
            match snd(parts guard) with
            | [test] ->
                let test = condition statuses false test
                if not (Target.isActionPolicyCondition test) then fail guard "Damage policy requires an action-start condition"
                { Condition = Some test; Patches = policyPatches node patches }
            | _ -> fail guard "Expected (when CONDITION)"
        | _ -> { Condition = None; Patches = policyPatches node fields }

    let private weaknessAmount statuses n =
        match parts n with
        | "flat", [amount] -> FlatWeakness(value statuses true amount)
        | "rate", [rounding; amount] ->
            let mode =
                match atom rounding with
                | "floor" -> RoundDown | "ceil" -> RoundUp
                | _ -> fail rounding "Expected WG rounding floor or ceil"
            RelativeWeakness(mode, value statuses true amount)
        | _ -> fail n "Expected (flat VALUE) or (rate floor|ceil VALUE)"

    let private weaknessModifier statuses scope amount =
        let mode =
            match atom scope with
            | "self" -> OwnWeakness | "other_allies" -> OtherAlliesWeakness
            | "received_ordinary" -> ReceivedOrdinaryWeakness
            | _ -> fail scope "Expected WG modifier scope self, other_allies or received_ordinary"
        mode, weaknessAmount statuses amount

    let rec private operation statuses skills allowInvoke n =
        let turns node =
            if (match node with Atom(_,s) -> s.EndsWith("%") | _ -> false) then
                fail node "Cooldown turns are not percentages"
            match value statuses true node with
            | Number amount when amount.Denominator <> 1I || amount.Numerator < 0I || amount.Numerator > bigint Int32.MaxValue ->
                fail node "Cooldown requires a nonnegative integral turn count"
            | expression -> expression
        let cooldownReference node byId bySlot =
            match node with
            | Atom _ -> byId (reference skills node)
            | _ ->
                match parts node with
                | "equipped_ultimate", [] -> ChangeSlotCooldown(UltimateSlot, bySlot)
                | "skill_slot", [slot] -> ChangeSlotCooldown(NumberedSlot(integer 1 3 slot), bySlot)
                | _ -> fail node "Expected a skill ID, (equipped_ultimate), or (skill_slot 1|2|3)"
        match parts n with
        | "with_wg_modifier", [amount; body] ->
            let request = operation statuses skills allowInvoke body
            match request with
            | AssistAttack _ | InvokeSkill _ | InvokeSkillWithContract _ | FollowUpSkill _ | FollowUpUsingSkill _
            | WithQueuedWeaknessModifier _ ->
                WithQueuedWeaknessModifier(weaknessAmount statuses amount, request)
            | _ -> fail body "with_wg_modifier requires assist, invoke or follow_up"
        | "with_damage_policy", fields when fields.Length >= 2 ->
            let body = List.last fields
            let patches = fields |> List.take (fields.Length - 1) |> policyPatches n
            let command = operation statuses skills allowInvoke body
            match command with
            | DealDamage _ | DealCriticalDamage _ | DealDamageWith _ | DealScaledDamage _
            | MarkUnquantifiedHit _ | MarkResponseProtectedHit | MarkCriticalContact _ | WithDamagePolicy _ ->
                WithDamagePolicy(patches, command)
            | _ -> fail body "with_damage_policy requires a damage or attack contact operation"
        | "attack_contact", [Atom(_, "prevent_responses")] -> MarkResponseProtectedHit
        | "attack_contact", [] -> MarkUnquantifiedHit false
        | "attack_contact", [Atom(_, "prevent_counter")] -> MarkUnquantifiedHit true
        | "attack_contact", Atom(_, "roll_critical") :: options ->
            let mutable protection = None
            let bonuses =
                options |> List.choose (fun optionNode ->
                    match optionNode with
                    | Atom(_, ("prevent_counter" | "prevent_responses" as mode)) when protection.IsNone ->
                        protection <- Some mode
                        None
                    | Form _ ->
                        match parts optionNode with
                        | "critical_rate", [bonus] -> Some(value statuses true bonus)
                        | _ -> fail optionNode "Expected (critical_rate VALUE)"
                    | _ -> fail optionNode "Invalid or duplicate critical contact option")
            MarkCriticalContact(protection.IsSome, (protection = Some "prevent_responses"), bonuses)
        | "ap", [amount] -> ChangeActionPoints(value statuses true amount)
        | "wg_damage", [amount] -> DealWeaknessDamage(value statuses true amount)
        | "restore_wg", [] -> RestoreWeakness
        | "recover_wg", [amount] -> RecoverWeakness(value statuses true amount)
        | "cp", [amount] -> ChangeChainPoints(value statuses true amount)
        | "extend_buffs", [amount] -> ExtendBuffs(turns amount)
        | "extend_debuffs", [amount] -> ExtendDebuffs(turns amount)
        | "shorten_buffs", [amount] -> ShortenBuffs(turns amount)
        | "damage", [ amount ] -> DealDamage(value statuses true amount)
        | "integer_damage", factor :: outcome :: options
        | "scaled_damage", factor :: (Atom(_, ("normal" | "critical" | "missed" | "roll")) as outcome) :: options ->
            let read = value statuses true
            let hit node =
                match atom node with
                | "normal" -> ResolveHitAs NormalHit
                | "critical" -> ResolveHitAs CriticalHit
                | "missed" -> ResolveHitAs MissedHit
                | "roll" -> RollHit
                | _ -> fail node "Expected normal, critical, missed or roll"
            let initial = SkillDamage.create UseAttack (read factor) (hit outcome)
            let update skill node =
                match parts node with
                | "attack_rate", [stat; rate] -> { skill with AttackBasis = ReplaceAttack(read stat, true, read rate) }
                | "attack_add", [stat; amount] -> { skill with AttackBasis = ReplaceAttack(read stat, false, read amount) }
                | "flat_pierce", [amount] -> { skill with FlatPierce = read amount }
                | "pierce_rate", [amount] -> { skill with PierceRateBonus = read amount }
                | "ignore_defense", [] -> { skill with DefenseBypass = IgnoreDefense }
                | "ignore_defense", [selector] ->
                    let selected = target statuses selector
                    if selected.RandomOrder then fail selector "Defense bypass requires a deterministic selector"
                    { skill with DefenseBypass = IgnoreDefenseFor selected }
                | "evade_rate", [rate] -> { skill with EvadeChance = read rate }
                | "marked", [] -> { skill with Marked = true }
                | "damage_rate", [amount] -> { skill with RateBonuses = AddDamageRate(read amount) :: skill.RateBonuses }
                | "stat_rate", [stat; factor] ->
                    { skill with RateBonuses = AddStatDamageRate(read stat, read factor) :: skill.RateBonuses }
                | "missing_targets_rate", [count; factor] ->
                    { skill with RateBonuses = AddMissingTargetsDamageRate(read count, read factor) :: skill.RateBonuses }
                | "hit", [factor; count; outcome] ->
                    let selected = if atom outcome = "reuse" then None else Some(hit outcome)
                    let group = integer 0 Int32.MaxValue factor, integer 0 Int32.MaxValue count, selected
                    { skill with Hits = group :: skill.Hits }
                | _ -> fail node "Unsupported scaled damage option"
            let skill = List.fold update initial options
            DealScaledDamage { skill with RateBonuses = List.rev skill.RateBonuses; Hits = List.rev skill.Hits }
        | "scaled_damage", scaling :: multiplier :: options ->
            let read = value statuses true
            let scaling, multiplier = read scaling, read multiplier
            let initial = SkillDamage.create (ScaleValue(scaling, multiplier, None)) (number 1) RollHit
            let update skill node =
                let add bonus = { skill with Bonuses = bonus :: skill.Bonuses }
                match parts node with
                | "critical", [policy] ->
                    let decision =
                        match atom policy with
                        | "roll" -> RollHit
                        | "never" -> ResolveHitAs NormalHit
                        | "always" -> ResolveHitAs CriticalHit
                        | _ -> fail policy "Unknown critical policy"
                    { skill with Decision = decision }
                | "base_bonus", [amount] -> { skill with AttackBasis = ScaleValue(scaling, multiplier, Some(read amount)) }
                | "penetration", [amount] -> add (BonusPenetration(read amount))
                | "critical_rate", [amount] -> add (BonusCriticalRate(read amount))
                | "critical_damage", [amount] -> add (BonusCriticalDamage(read amount))
                | "damage_increase", [amount] -> add (BonusDamageIncrease(read amount))
                | "final_damage_increase", [amount] -> add (BonusFinalDamageIncrease(read amount))
                | _ -> fail node "Unsupported scaled damage option"
            let skill = List.fold update initial options
            DealScaledDamage { skill with Bonuses = List.rev skill.Bonuses }
        | "dot_damage", [stat; rate] -> DealDotDamage(value statuses true stat, value statuses true rate, number 0)
        | "dot_damage", [stat; rate; flat] -> DealDotDamage(value statuses true stat, value statuses true rate, value statuses true flat)
        | "explode_dot", selector :: factor :: consumption :: reduction when reduction.Length <= 1 ->
            let selection, source =
                match parts selector with
                | "status", [id] -> DotStatus(reference statuses id), None
                | "status", [id; from; role] when atom from = "from" -> DotStatus(reference statuses id), Some(readRole statuses true role)
                | "family", [id] -> DotFamily(atom id), None
                | "family", [id; from; role] when atom from = "from" -> DotFamily(atom id), Some(readRole statuses true role)
                | _ -> fail selector "Expected (status ID [from ROLE]) or (family ID [from ROLE])"
            let consume =
                match atom consumption with
                | "consume" -> true | "keep" -> false
                | _ -> fail consumption "Expected consume or keep"
            ExplodeDots(selection, source, value statuses true factor, consume, List.tryHead reduction |> Option.map turns |> Option.defaultValue (number 0))
        | "heal", [ amount ] -> RestoreHp(value statuses true amount)
        | "spend_hp", [amount] when allowInvoke -> PayHpCost(value statuses true amount)
        | "gauge", [ amount ] -> ChangeGauge(gauge statuses amount)
        | "apply", [ id ] -> ApplyDefined(reference statuses id, number 0)
        | "apply", [ id; amount ] -> ApplyDefined(reference statuses id, value statuses true amount)
        | "invert_buff", buff :: debuff :: amounts when amounts.Length <= 1 ->
            let amount = List.tryHead amounts |> Option.map (value statuses true) |> Option.defaultValue (number 0)
            InvertBuff(reference statuses buff, reference statuses debuff, amount)
        | "apply_for", [id; duration] -> ApplyDefinedFor(reference statuses id, number 0, turns duration)
        | "apply_for", [id; duration; amount] -> ApplyDefinedFor(reference statuses id, value statuses true amount, turns duration)
        | "steal_buff", [id] -> StealBuff(reference statuses id)
        | "steal_all_buffs", [] -> StealAllBuffs
        | "steal_random_buffs", [count] -> StealRandomBuffs(value statuses true count)
        | "transfer_all_buffs", [] -> TransferBuffsToAllies None
        | "transfer_buffs", [count] -> TransferBuffsToAllies(Some(value statuses true count))
        | "copy_buffs", [] -> CopyBuffs None
        | "copy_buffs", [duration] -> CopyBuffs(Some(turns duration))
        | "remove", [ id ] -> ClearStatus(reference statuses id)
        | ("clear_debuffs" | "clear_buffs") as kind, [count] ->
            let limit = if atom count = "all" then None else Some(integer 1 Int32.MaxValue count)
            if kind = "clear_buffs" then ClearBuffs limit else ClearDebuffs limit
        | "extend_status", [ id; turns ] -> ExtendDefinedStatus(reference statuses id, number (integer 1 Int32.MaxValue turns))
        | "shorten_debuffs", [amount] -> ShortenDebuffs(turns amount)
        | "assist", [] -> AssistAttack(number 0)
        | "assist", [option] ->
            match parts option with
            | "damage_rate", [rate] -> AssistAttack(value statuses true rate)
            | _ -> fail option "Expected (damage_rate VALUE)"
        | "chain_member", skill :: args ->
            let id = if allowInvoke && not (Set.isEmpty skills) then reference skills skill else atom skill
            if String.IsNullOrWhiteSpace id then fail skill "Expected a participant skill ID"
            match args with
            | [] -> UseChainMember(id, None)
            | [selector] -> UseChainMember(id, Some(target statuses selector))
            | _ -> fail n "Expected chain_member SKILL [SELECTOR]"
        | "invoke", id :: args ->
            let skill = if allowInvoke && not (Set.isEmpty skills) then reference skills id else atom id
            match args with
            | [] -> InvokeSkill(skill, None, ReactionEligibility.standard)
            | [selector] -> InvokeSkill(skill, Some(target statuses selector), ReactionEligibility.standard)
            | [selector; Atom(_, "replace_contract")] ->
                InvokeSkillWithContract(skill, target statuses selector, ReactionEligibility.standard, ReplaceInputContract)
            | _ -> fail n "Expected invoke ID [SELECTOR [replace_contract]]"
        | "follow_up", [id] ->
            let skill = if allowInvoke && not (Set.isEmpty skills) then reference skills id else atom id
            FollowUpUsingSkill skill
        | "follow_up", [id; selector] ->
            let selected = target statuses selector
            if selected.RandomOrder then fail selector "Follow-up uses a deterministic selector"
            let skill = if allowInvoke && not (Set.isEmpty skills) then reference skills id else atom id
            FollowUpSkill(skill, selected)
        | "lower_all_cooldowns", [amount] -> LowerAllCooldowns(turns amount)
        | "raise_ultimate_cooldown", [amount] -> RaiseUltimateCooldown(turns amount)
        | "raise_cooldown", [id; amount] ->
            let duration = turns amount
            cooldownReference id (fun skill -> RaiseCooldown(skill, duration)) (RaiseSlotCooldown duration)
        | "raise_all_cooldowns", [scope; amount] ->
            match atom scope with
            | "active" -> RaiseAllCooldowns(turns amount, false)
            | "configured" -> RaiseAllCooldowns(turns amount, true)
            | _ -> fail scope "Expected active or configured"
        | "lower_cooldown", [id; amount] ->
            let duration = turns amount
            cooldownReference id (fun skill -> LowerCooldown(skill, duration)) (LowerSlotCooldown duration)
        | "set_cooldown", [id; amount] ->
            let duration = turns amount
            cooldownReference id (fun skill -> AssignCooldown(skill, duration)) (SetSlotCooldown duration)
        | "clear_cooldown", [id] -> cooldownReference id ClearCooldown ClearSlotCooldown
        | "clear_all_cooldowns", [] -> ClearAllCooldowns
        | "revive", [hp] -> Resurrect(value statuses true hp)
        | "defeat", [cause] -> DefeatTarget(atom cause)
        | "attack_variant", [variant] -> MarkAttackVariant(atom variant)
        | "force_remove", [id] -> ForceClearStatus(reference statuses id)
        | "additional_damage", [amount] -> DealDamageWith(DamageProfile.additional, value statuses true amount)
        | "profile_damage", [kind; hit; critical; lethal; amount] ->
            let kind =
                match atom kind with
                | "attack" -> AttackDamageKind | "additional" -> AdditionalDamage
                | "periodic" -> PeriodicDamage | "shared" -> SharedDamage
                | _ -> fail kind "Unknown damage kind"
            DealDamageWith({ Kind = kind; IsAttackHit = boolean hit; IsCritical = boolean critical; CanKill = boolean lethal; Policy = DamagePolicy.standard; DotFamily = None },value statuses true amount)
        | "extra_turn", [] -> ExtraTurn
        | _ -> fail n "Unsupported operation or target selection inside a single-target scope"

    let rec private whole statuses skills n =
        match parts n with
        | "sequence", children -> Sequence(List.map (whole statuses skills) children)
        | "targets", [ selector; op ] ->
            let selected = target statuses selector
            ForTargets(selected, operation statuses skills (selected.Source = Self) op)
        | "each", selector::children when not children.IsEmpty ->
            let selected = target statuses selector
            let effects = List.map (single statuses skills (selected.Source = Self)) children
            ForEachTarget(selected, TargetSequence effects)
        | "if", [test; yes; no] -> Choose(condition statuses false test, whole statuses skills yes, whole statuses skills no)
        | "when", [ test; body ] -> When(condition statuses false test,whole statuses skills body)
        | "chance", [ p; a;b ] -> Chance(probability statuses false p,whole statuses skills a,whole statuses skills b)
        | _ -> fail n "Unsupported whole effect"
    and private single statuses skills allowInvoke n =
        match parts n with
        | "sequence", children -> TargetSequence(List.map (single statuses skills allowInvoke) children)
        | "when", [ test; body ] -> TargetWhen(condition statuses true test,single statuses skills allowInvoke body)
        | "chance", [ p; a;b ] -> TargetChance(probability statuses true p,single statuses skills allowInvoke a,single statuses skills allowInvoke b)
        | "attempt", id :: chance :: resistance :: immunity :: rest when not rest.IsEmpty ->
            let body = List.last rest
            let kind =
                match id with
                | Atom(_, "gauge_reduction") -> GaugeReduction
                | Atom(_, "cooldown_increase") -> CooldownIncrease
                | Atom(_, "buff_dispel") -> BuffDispel
                | Atom(_, "buff_steal") -> BuffSteal
                | Atom(_, "ap_reduction") -> ActionPointReduction
                | Form _ ->
                    match parts id with
                    | "status", [key] -> StatusEffect(reference statuses key)
                    | _ -> fail id "Unknown application kind"
                | _ -> StatusEffect(reference statuses id)
            let activation =
                match chance with
                | Atom(_, "skip") -> None
                | _ -> Some(probability statuses true chance)
            let bonus =
                match resistance with
                | Atom(_, "normal") -> Some(number 0) | Atom(_, "ignore") -> None
                | Form _ ->
                    match parts resistance with
                    | "bonus", [amount] -> Some(value statuses true amount)
                    | _ -> fail resistance "Invalid resistance option"
                | _ -> fail resistance "Resistance must be normal, ignore or (bonus VALUE)"
            let ignoreImmunity =
                match atom immunity with
                | "check" -> false | "ignore" -> true
                | _ -> fail immunity "Immunity must be check or ignore"
            let policy =
                let mutable policy =
                    { ApplicationPolicy.create kind with
                        Activation = activation; ResistanceBonus = bonus; IgnoreImmunity = ignoreImmunity }
                for option in List.take (rest.Length-1) rest do
                    match parts option with
                    | "life", [filter] -> policy <- { policy with TargetLife = life filter }
                    | "when", [test] -> policy <- { policy with Requirement = Some(condition statuses true test) }
                    | _ -> fail option "Unknown application option"
                policy
            Attempt(policy,single statuses skills allowInvoke body)
        | _ -> Execute(operation statuses skills allowInvoke n)


    let private fields allowed nodes =
        nodes |> List.fold (fun seen n ->
            let key, args = parts n
            if not (Set.contains key allowed) then fail n $"Unsupported field {key}"
            if Map.containsKey key seen then fail n $"Duplicate field {key}"
            Map.add key args seen) Map.empty

    let private byName names = fields (Set.ofList names)
    let private arg owner key fields =
        match Map.tryFind key fields with
        | None -> None
        | Some [x] -> Some x
        | _ -> fail owner $"Expected one value for {key}"
    let private required owner key fields =
        arg owner key fields |> Option.defaultWith (fun () -> fail owner $"Missing {key}")

    let private trigger statuses skills n =
        let subject node =
            match atom node with
            | "any" -> AnySubject | "owner" -> Owner | "ally" -> Ally
            | "other_ally" -> OtherAlly | "enemy" -> Enemy
            | _ -> fail node "Unknown trigger subject"
        let limit node =
            let count = integer 1 Int32.MaxValue
            match node with
            | Atom _ when atom node = "unlimited" -> Unlimited
            | Atom _ -> PerBattle(count node)
            | _ ->
                match parts node with
                | "per_battle", [x] -> PerBattle(count x)
                | "per_action", [x] -> PerAction(count x)
                | "per_action_target", [x] -> PerActionTarget(count x)
                | "per_turns", [scope; turns; x] ->
                    let scope =
                        match atom scope with
                        | "owner" -> OwnerTurns | "ally" -> AllyTurns | "enemy" -> EnemyTurns | "all" -> AllTurns
                        | _ -> fail scope "Unknown activation turn scope"
                    PerTurns(scope,count turns,count x)
                | _ -> fail node "Unknown activation limit"

        match parts n with
        | "trigger", id :: event :: source :: bound :: rest when not rest.IsEmpty ->
            let eventKind =
                match atom event with
                | "turn_acquired" -> OnTurnAcquired
                | "turn_started" -> OnTurnStarted
                | "before_turn_consumed" -> BeforeTurnConsumed
                | "turn_consumed" -> OnTurnConsumed
                | "turn_ended" -> OnTurnEnded
                | "action_skipped" -> OnActionSkipped
                | "before_skill_effects" -> OnBeforeSkillEffects
                | "action_started" -> OnActionStarted
                | "action_finished" -> OnActionFinished
                | "chain_finished" -> OnChainFinished
                | "counter_skill_finished" -> OnCounterSkillFinished
                | "action_cancelled" -> OnActionCancelled
                | "skill_used" -> OnSkillUsed
                | "effect_activated" -> OnEffectActivated
                | "entered_battle" -> OnEnteredBattle
                | "attack_contact" -> OnAttackContact
                | "rage_entered" -> OnRageEntered
                | "rage_ended" -> OnRageEnded
                | "break_entered" -> OnBreakEntered
                | "break_recovered" -> OnBreakRecovered
                | "attack_hit" -> OnAttackHit
                | "damage_applied" -> OnDamageApplied
                | "damage_blocked" -> OnDamageBlocked
                | "damage_shared" -> OnDamageShared
                | "shield_absorbed" -> OnShieldAbsorbed
                | "healed" -> OnHealed
                | "hp_changed" -> OnHpChanged
                | "status_applied" -> OnStatusApplied
                | "status_replaced" -> OnStatusReplaced
                | "status_refreshed" -> OnStatusRefreshed
                | "status_duration_extended" -> OnStatusDurationExtended
                | "status_duration_reduced" -> OnStatusDurationReduced
                | "debuff_applied" -> OnDebuffApplied
                | "status_stacks_changed" -> OnStatusStacksChanged
                | "status_removed" -> OnStatusRemoved
                | "death" -> OnDeath
                | "revival" -> OnRevival
                | "effect_resisted" -> OnEffectResisted
                | _ -> fail event "Unsupported trigger event"
            let options = byName ["when";"probability";"target";"targets";"owner_life";"requires_status";"eligibility";"kind";"performer";"boundary";"target_contract"] (List.take (rest.Length-1) rest)
            let body = List.last rest
            let performer = arg n "performer" options |> Option.map (role false) |> Option.defaultValue EffectOwner
            let plan =
                match parts body with
                | "use_skill", [key; policy] ->
                    let cooldown =
                        match policy with
                        | Atom _ when atom policy = "keep" -> KeepCooldown
                        | Atom _ when atom policy = "effect" -> FromSkillEffect
                        | node ->
                            match parts node with
                            | "set", [turns] -> SetCooldownOnUse(natural turns)
                            | _ -> fail node "Invalid cooldown policy"
                    // A status trigger resolves the performing unit's skill at execution.
                    let skill =
                        if Set.isEmpty skills || performer <> EffectOwner then atom key else reference skills key
                    Trigger.useSkill (atom id) eventKind skill cooldown
                | "counter_basic", [] ->
                    match eventKind with
                    | OnAttackContact | OnAttackHit | OnDamageApplied -> Trigger.basicCounter (atom id) eventKind
                    | _ -> fail body "counter_basic requires an attack contact, hit or damage event"
                | _ -> Trigger.create (atom id) eventKind (whole statuses skills body)
            if eventKind = OnBeforeSkillEffects then
                match plan.Payload, subject source with
                | IndependentEffect _, Owner when Map.isEmpty (Map.remove "probability" (Map.remove "when" options)) -> ()
                | _ -> fail body "before_skill_effects requires an independent owner effect with optional when and probability"
            let read key convert fallback =
                arg n key options |> Option.map convert |> Option.defaultValue fallback
            let eligibility =
                match Map.tryFind "eligibility" options with
                | None -> plan.Eligibility
                | Some [filter; action; cooldown] ->
                    { Life = life filter; RequiresAction = boolean action; RequiresCooldown = boolean cooldown; RequiresRevivalAllowed = false }
                | Some [filter; action; cooldown; revival] ->
                    { Life = life filter; RequiresAction = boolean action; RequiresCooldown = boolean cooldown; RequiresRevivalAllowed = boolean revival }
                | _ -> fail n "Expected eligibility LIFE ACTION COOLDOWN [REVIVAL_ALLOWED]"
            let contract =
                match arg n "target_contract" options |> Option.map atom with
                | None | Some "preserve" -> PreserveInputContract
                | Some "replace" when Map.containsKey "targets" options -> ReplaceInputContract
                | _ -> fail n "Replacement requires an explicit targets selector"
            { plan with
                TargetContract = contract
                Source = subject source; Limit = limit bound
                Target = read "target" subject plan.Target
                Targets = arg n "targets" options |> Option.map (target statuses)
                Condition = arg n "when" options |> Option.map (condition statuses false)
                Probability = arg n "probability" options |> Option.map (probability statuses false)
                OwnerLife = arg n "owner_life" options |> Option.map life
                Performer = performer
                RequiresStatus = read "requires_status" boolean plan.RequiresStatus
                Eligibility = eligibility
                Kind = read "kind" (fun node ->
                    match atom node with
                    | "reaction" -> Reaction | "counter" -> Counter | "death_reaction" -> DeathReaction
                    | "revenge" -> Revenge | "swift_response" -> SwiftResponse
                    | _ -> fail node "Unknown reaction kind") plan.Kind
                Boundary = read "boundary" (fun node ->
                    match atom node with
                    | "after_action" -> AfterAction | "after_turn_settlement" -> AfterTurnSettlement
                    | _ -> fail node "Unknown trigger boundary") plan.Boundary }
        | _ -> fail n "Expected trigger ID EVENT SOURCE LIMIT [OPTIONS] BODY"

    let private unique label rows =
        rows |> List.fold (fun acc (key,node,data) ->
            if Map.containsKey key acc then fail node $"Duplicate {label} {key}"
            Map.add key data acc) Map.empty

    let private interceptor n =
        let damageKind kind =
            match atom kind with
            | "attack" -> AttackDamageKind | "additional" -> AdditionalDamage
            | "periodic" -> PeriodicDamage | "shared" -> SharedDamage
            | _ -> fail kind "Unknown damage kind"
        match parts n with
        | "interceptor", scope :: priority :: effect :: conditions ->
            let scope =
                match atom scope with
                | "incoming" -> Incoming | "other_ally_incoming" -> OtherAllyIncoming | "enemy_incoming" -> EnemyIncoming
                | _ -> fail scope "Unknown damage scope"
            let intervention =
                match parts effect with
                | "block", [] -> BlockDamage
                | "shield", [] when scope = Incoming -> AbsorbWithStatusValue
                | "retain_hp", [ hp ] -> RetainHp(natural hp)
                | "request_cap", [maximum] when scope = Incoming -> CapIncomingRequest(natural maximum)
                | "add", [ amount ] -> AddDamage(integer Int32.MinValue Int32.MaxValue amount)
                | "scale", [ rate ] ->
                    let factor = ratio rate
                    if factor.Numerator < 0I then fail rate "Scale cannot be negative"
                    ScaleDamage factor
                | "turn_budget", [ rate; basis; capped; consumed ] when scope = Incoming ->
                    let factor = ratio rate
                    if factor.Numerator < 0I || factor.Numerator > factor.Denominator then fail rate "Budget rate must be in 0..1"
                    let basis =
                        match atom basis with
                        | "hp_loss" -> HpLoss | "hp_and_shield" -> HpLossAndShield
                        | _ -> fail basis "Unknown damage budget basis"
                    let kinds name node =
                        match parts node with
                        | key, items when key = name -> Set.ofList (List.map damageKind items)
                        | _ -> fail node $"Expected ({name} KIND...)"
                    let cappedKinds = kinds "cap" capped
                    if cappedKinds.IsEmpty then fail capped "Specify at least one capped damage kind"
                    SharedTurnBudget
                        { MaxHpFraction = factor; Basis = basis; CappedKinds = cappedKinds
                          ConsumingKinds = kinds "consume" consumed }
                | ("share" | "share_by_max_hp") as policy, [ rate ] when scope = OtherAllyIncoming ->
                    let factor = ratio rate
                    if factor.Numerator < 0I || factor.Numerator > factor.Denominator then fail rate "Share must be in 0..1"
                    if policy = "share_by_max_hp" then ShareDamageByMaxHp factor else ShareDamage factor
                | _ -> fail effect "Unsupported intervention or scope"
            let condition x =
                match parts x with
                | "critical", [b] -> DamageIsCritical(boolean b)
                | "attack_hit", [b] -> DamageIsAttackHit(boolean b)
                | "area", [b] -> DamageIsArea(boolean b)
                | "minimum", [amount] -> DamageAtLeast(natural amount)
                | "source_element", [kind] -> DamageSourceElementIs(element kind)
                | "target_element", [kind] -> DamageTargetElementIs(element kind)
                | "dot_family", [family] -> DamageDotFamilyIs(atom family)
                | "chain", [flag] -> DamageFromChain(boolean flag)
                | "has_action", [flag] -> DamageHasAction(boolean flag)
                | "source", [source] when atom source = "status_source" -> DamageFromStatusSource
                | "source", [source] when atom source = "ally_of_holder" -> DamageFromHolderAlly
                | "basis", [basis] ->
                    match atom basis with
                    | "fixed" -> DamageBasisIs FixedAmount | "formula" -> DamageBasisIs StatFormula
                    | "shared" -> DamageBasisIs SharedAllocation | _ -> fail basis "Unknown damage basis"
                | "kind", [kind] -> DamageKindIs(damageKind kind)
                | "only_living_battle_type", [kind] -> HolderIsOnlyLivingBattleType(atom kind)
                | _ -> fail x "Unsupported damage condition"
            { Scope = scope; Priority = integer Int32.MinValue Int32.MaxValue priority
              Condition = if conditions.IsEmpty then AnyDamage else AllDamageConditions(List.map condition conditions)
              Intervention = intervention }
        | _ -> fail n "Expected interceptor scope, priority, intervention"

    let private damageRateModifier statuses node = function
        | [guard; amount] ->
            let test =
                match parts guard with
                | "when", [predicate] -> condition statuses true predicate
                | _ -> fail guard "Expected (when CONDITION)"
            if not (Target.isDamageRateCondition test) then fail guard "Damage rate modifier requires a damage-request condition"
            let expression = value statuses true amount
            if not (Target.isDamageRateValue expression) then fail amount "Damage rate modifier requires a damage-request value"
            { Condition = test; Amount = expression }
        | _ -> fail node "Expected (when CONDITION) PERMILLE"

    let private status statuses n id children =
        let rateFields, children = List.partition (fun item -> fst(parts item) = "damage_rate_modifier") children
        let rates =
            rateFields |> List.map (fun field ->
                match snd(parts field) with
                | key :: options -> atom key, key, damageRateModifier statuses field options
                | _ -> fail field "Expected damage_rate_modifier ID (when CONDITION) PERMILLE")
        unique "status damage rate modifier" rates |> ignore
        let interceptors, children = List.partition (fun item -> fst(parts item) = "interceptor") children
        let modifiers, triggers, rest =
            children |> List.fold (fun (mods,trigs,rest) item ->
                match parts item with
                | "modifier", _ -> item::mods,trigs,rest
                | "trigger", _ -> mods,item::trigs,rest
                | _ -> mods,trigs,item::rest) ([],[],[])
        let opts = byName ["duration";"duration_tick";"ends_on_holder_death";"ends_on_source_death";"attack_contact_charges";"lethal_recovery";"stacking";"modifier_refresh";"category";"semantic_group";"dispellable";"blocks_action";"blocks_reaction_skills";"stealthed";"basic_skill_only";"provoke_to_source";"blocks_healing";"blocks_survival_effects";"block_buffs";"turn_start_damage";"periodic_damage";"element";"attack_element_advantage";"immunity";"burst_cost_reduction";"received_attack_multiplier"] (List.rev rest)
        let periodic =
            match Map.tryFind "periodic_damage" opts with
            | None -> None
            | Some (family :: boundary :: basis :: coefficient :: calculation :: stacking :: options) ->
                let timing =
                    match atom boundary with
                    | "owner_turn_start" -> DotTurnStart | "owner_turn_end" -> DotTurnEnd
                    | _ -> fail boundary "Expected owner_turn_start or owner_turn_end"
                let scaling =
                    match basis with
                    | Form _ ->
                        match parts basis with
                        | "fixed", [amount] -> DotConstant(natural amount)
                        | _ -> fail basis "Expected (fixed AMOUNT)"
                    | _ ->
                        match atom basis with
                        | "value" -> DotValue | "remaining_turns" -> DotRemainingTurns
                        | "source_attack" -> DotSourceAttack | "source_max_hp" -> DotSourceMaxHp
                        | "holder_max_hp" -> DotHolderMaxHp
                        | _ -> fail basis "Unknown periodic damage basis"
                let snapshot =
                    match atom calculation with
                    | "snapshot" -> true | "dynamic" -> false
                    | _ -> fail calculation "Expected snapshot or dynamic"
                let perStack =
                    match atom stacking with
                    | "per_stack" -> true | "once" -> false
                    | _ -> fail stacking "Expected per_stack or once"
                let layers =
                    options |> List.map (fun node ->
                        match atom node with
                        | "defense" | "pierce" | "reduction" as layer -> layer
                        | _ -> fail node "Expected defense, pierce or reduction") |> Set.ofList
                Some {
                    Family = atom family; Timing = timing; Basis = scaling; Factor = natural coefficient
                    PerStack = perStack; Snapshot = snapshot; UseDefense = Set.contains "defense" layers
                    UsePierce = Set.contains "pierce" layers; UseReduction = Set.contains "reduction" layers }
            | Some _ -> fail n "Expected periodic_damage FAMILY BOUNDARY BASIS FACTOR EVALUATION STACKING [LAYERS...]"
        let duration =
            match Map.tryFind "duration" opts with
            | None -> Permanent
            | Some [kind] when atom kind = "permanent" -> Permanent
            | Some [kind; event] when atom kind = "until" ->
                match atom event with
                | "holder_died" -> UntilEvent HolderDied | "source_died" -> UntilEvent SourceDied
                | "holder_revived" -> UntilEvent HolderRevived | "chain_finished" -> UntilEvent ChainEnded
                | _ -> fail event "Unknown status end event"
            | Some [ kind; turns ] ->
                let turns = integer 1 Int32.MaxValue turns
                match atom kind with
                | "owner_turn_end" -> OwnerTurnEnd turns | "owner_turn_start" -> OwnerTurnStart turns
                | _ -> fail kind "Unknown duration"
            | _ -> fail n "Expected duration boundary and turns"
        let stacking =
            match Map.tryFind "stacking" opts with
            | None -> Replace
            | Some [ tag ] ->
                match atom tag with
                | "replace" -> Replace | "replace_per_source" -> ReplacePerSource
                | "refresh_duration" -> RefreshDuration | "independent" -> Independent
                | _ -> fail tag "Unknown stacking policy"
            | Some [tag; count] when atom tag = "add_stacks" -> AddStacks(integer 1 Int32.MaxValue count)
            | _ -> fail n "Invalid stacking policy"
        let refresh =
            match arg n "modifier_refresh" opts with
            | None -> KeepApplicationConditions
            | Some a ->
                match atom a with
                | "keep_application_conditions" -> KeepApplicationConditions
                | "recheck_application_conditions" when stacking = RefreshDuration -> RecheckApplicationConditions
                | _ -> fail a "Recheck requires refresh_duration stacking"
        let modifier node =
            match parts node with
            | "modifier", [ key; mode; amount; predicate; timing ] ->
                let key = modifierStat key
                let modifierAmount =
                    match atom mode with
                    | "flat" ->
                        if (atom amount).EndsWith("%") then fail amount "Flat modifiers require stat units"
                        Flat(ratio amount)
                    | "rate" -> Rate(ratio amount)
                    | "lost_hp_base_speed_rate" when key = SpeedStat && atom timing = "dynamic" ->
                        LostHpRate(ratio amount, Rational.ofInt 1, CharacterSpeed)
                    | _ -> fail mode "Expected flat, rate, or dynamic lost_hp_base_speed_rate for speed"
                let condition =
                    match atom predicate with
                    | "always" -> Always | "living_other_ally" -> HasLivingOtherAlly
                    | "non_basic_skill" when key = FinalDamageReductionStat && atom timing = "dynamic" -> NonBasicSkillAttack
                    | _ -> fail predicate "Unknown modifier condition"
                let condition =
                    match atom timing with
                    | "dynamic" -> condition | "on_application" -> OnApplication condition
                    | _ -> fail timing "Expected dynamic or on_application"
                { Stat = key; Amount = modifierAmount; Condition = condition }
            | _ -> fail node "Expected modifier stat mode amount condition timing"
        let category =
            match arg n "category" opts |> Option.map atom with
            | None | Some "unique" -> Unique | Some "buff" -> Buff | Some "debuff" -> Debuff
            | _ -> fail n "Unknown status category"
        let dispellable =
            match arg n "dispellable" opts |> Option.map atom with
            | None | Some "true" -> true | Some "false" -> false
            | _ -> fail n "Expected Boolean dispellable"
        let tick =
            match arg n "duration_tick" opts |> Option.map atom with
            | None | Some "tick_on_boundary" -> TickOnBoundary
            | Some "skip_holder_grant_turn" -> SkipHolderGrantTurn
            | _ -> fail n "Unknown duration tick policy"
        let immunity =
            Map.tryFind "immunity" opts |> Option.defaultValue []
            |> List.map (fun node ->
                match node with
                | Atom(_, "debuff") -> DebuffImmunity
                | Atom(_, "gauge_reduction") -> ImmuneToEffect GaugeReduction
                | Atom(_, "cooldown_increase") -> ImmuneToEffect CooldownIncrease
                | Atom(_, "buff_dispel") -> ImmuneToEffect BuffDispel
                | Atom(_, "buff_steal") -> ImmuneToEffect BuffSteal
                | Atom(_, "ap_reduction") -> ImmuneToEffect ActionPointReduction
                | _ -> statusImmunity statuses node)
            |> Set.ofList
        let elementOverride = arg n "element" opts |> Option.map element
        let attackAdvantage =
            match Map.tryFind "attack_element_advantage" opts with
            | None -> Set.empty
            | Some [Atom(_, "all")] -> Set.ofList [Fire; Water; Earth; Light; Dark]
            | Some [] -> fail n "Expected all or one or more target elements"
            | Some targets ->
                targets |> List.map (fun node ->
                    match element node with
                    | Neutral -> fail node "An untyped target cannot be listed as an element"
                    | target -> target) |> Set.ofList
        let plans = List.rev triggers |> List.map (trigger statuses Set.empty)
        let ids = List.map (fun (plan: Trigger) -> plan.Id) plans
        if List.distinct ids <> ids then fail n "Duplicate status trigger"
        { Policy =
            { StatusPolicy.create id with
                Duration = duration; StackPolicy = stacking; ModifierRefresh = refresh
                Category = category; Dispellable = dispellable; Modifiers = List.rev modifiers |> List.map modifier
                SemanticGroup = arg n "semantic_group" opts |> Option.map atom
                DurationTick = tick; Immunities = immunity; ElementOverride = elementOverride
                AttackAdvantageAgainst = attackAdvantage
                EndsOnHolderDeath = arg n "ends_on_holder_death" opts |> Option.map boolean |> Option.defaultValue false
                EndsOnSourceDeath = arg n "ends_on_source_death" opts |> Option.map boolean |> Option.defaultValue false
                UsesAttackContactCharges = arg n "attack_contact_charges" opts |> Option.map boolean |> Option.defaultValue false
                LethalRecovery =
                    arg n "lethal_recovery" opts
                    |> Option.map (fun value ->
                        let fraction = ratio value
                        if fraction.Numerator <= 0I || fraction.Numerator > fraction.Denominator then
                            fail value "Lethal recovery must be greater than 0 and at most 100%"
                        fraction)
                BlocksAction = arg n "blocks_action" opts |> Option.map boolean |> Option.defaultValue false
                BlocksReactionSkills = arg n "blocks_reaction_skills" opts |> Option.map boolean |> Option.defaultValue false
                Stealthed = arg n "stealthed" opts |> Option.map boolean |> Option.defaultValue false
                SelectBasicSkillOnly = arg n "basic_skill_only" opts |> Option.map boolean |> Option.defaultValue false
                ProvokeToSource = arg n "provoke_to_source" opts |> Option.map boolean |> Option.defaultValue false
                BlocksHealing = arg n "blocks_healing" opts |> Option.map boolean |> Option.defaultValue false
                BlocksSurvivalEffects = arg n "blocks_survival_effects" opts |> Option.map boolean |> Option.defaultValue false
                BlockedBuffChanges =
                    Map.tryFind "block_buffs" opts
                    |> Option.defaultValue []
                    |> List.map (fun node ->
                        match atom node with
                        | "new" -> NewBuff
                        | "refresh" -> RefreshBuff
                        | "stack" -> AddBuffStack
                        | "extend" -> ExtendBuffDuration
                        | _ -> fail node "Expected new, refresh, stack or extend")
                    |> Set.ofList
                TurnStartDamage = arg n "turn_start_damage" opts |> Option.map natural |> Option.defaultValue 0
                PeriodicDamage = periodic
                BurstCostReduction =
                    arg n "burst_cost_reduction" opts
                    |> Option.map (fun value ->
                        let reduction = ratio value
                        if reduction.Numerator < 0I || reduction.Numerator > reduction.Denominator then
                            fail value "Burst cost reduction must be between 0 and 100%"
                        reduction)
                    |> Option.defaultValue (Rational.ofInt 0)
                ReceivedAttackMultiplier =
                    arg n "received_attack_multiplier" opts |> Option.map (integer 1000 Int32.MaxValue) |> Option.defaultValue 1000
                Interceptors = List.map interceptor interceptors }
          Triggers = plans; DamageRateModifiers = rates |> List.map (fun (_, _, rule) -> rule) }

    let private unlockCondition gate =
        let statSource source =
            match atom source with
            | "manual" -> false | "assembled" -> true
            | _ -> fail source "Expected manual or assembled"
        match parts gate with
        | "growth",[count] -> Growth(natural count)
        | "growth",[count;source] -> GrowthByStatSource(natural count, statSource source)
        | "equipment",[id] -> Equipment(atom id)
        | "equipment",[id; (Atom _ as source)] -> EquipmentByStatSource(atom id, statSource source)
        | "equipment", id :: fields ->
            let source, ranks =
                match List.tryLast fields with
                | Some(Atom _ as source) -> Some(statSource source), List.take (fields.Length - 1) fields
                | _ -> None, fields
            EquipmentAtLeast(atom id, equipmentRank gate ranks, source)
        | _ -> fail gate "Unknown unlock condition"

    let private definition statuses n id children =
        let orderedSkills =
            children |> List.choose (fun item ->
                match parts item with
                | "skill", key::tail -> Some(atom key,key,tail)
                | "passive", [_] | "passive", [_;_] | "unlock", [_;_;_] | "stats", _ | "element", _
                | "battle_type", [_] | "combat_tags", _ | "innate_immunity", _ | "ultimate", [_] | "growth_range", [ _; _ ]
                | "assist_skill", [_] | "wg_bonus", [_;_] | "wg_modifier", ([_;_] | [_;_;_])
                | "equipment_family", _ :: _
                | "rage", _
                | "lethal_form", _ :: _ :: _
                | "equipment_max_hp", [ _; _ ] | "equipment_defense", [ _; _ ] | "ally_growth_max_hp", [ _; _ ] -> None
                | _ -> fail item "Expected skill, passive or unlock")
        let declarations = orderedSkills |> unique "skill"
        if Map.isEmpty declarations then fail n "Unit requires a skill"
        let skills = declarations |> Map.keys |> Set.ofSeq
        let rec policy args item =
            match args with
            | [Atom(_, "none")] -> NoInput
            | [Atom(_, "unrestricted")] -> Unrestricted
            | [branch] ->
                match parts branch with
                | "if", [test; yes; no] ->
                    let test = condition statuses false test
                    if not (Target.isInputCondition test) then fail branch "Target policy requires a pre-action condition"
                    let read node = policy (snd(parts node)) node
                    if fst(parts yes) <> "targets" || fst(parts no) <> "targets" then fail branch "Expected (targets ...) branches"
                    IfTargets(test, read yes, read no)
                | _ -> fail branch "Expected conditional target policy"
            | [selector; count] ->
                let selected = target statuses selector
                if not (Target.isInputSelector selected) then
                    fail selector "Input targets require a deterministic pre-action selector without chosen targets or event context"
                SelectTargets(selected,natural count)
            | _ -> fail item "Expected none, unrestricted, or a selector and count"
        let inputPolicy item = policy (snd(parts item)) item
        let damagePolicy item =
            match snd(parts item) with
            | scope :: revival :: extra ->
                let isArea = damageScope scope
                let blocks = revivalBlocked revival
                let parse (penetration, suppressed) node =
                    match node with
                    | Atom _ when Option.isNone penetration ->
                        Some(penetrationBonus node), suppressed
                    | Form _ when Option.isNone suppressed ->
                        match parts node with
                        | "suppress_responses", kinds when not kinds.IsEmpty ->
                            penetration, Some(responses node kinds)
                        | _ -> fail node "Expected suppress_responses KIND..."
                    | _ -> fail node "Duplicate damage policy option"
                let penetration, suppressed = List.fold parse (None, None) extra
                { IsArea = isArea; PreventsRevival = blocks
                  PenetrationBonus = defaultArg penetration (Rational.ofInt 0)
                  SuppressedResponses = defaultArg suppressed Set.empty }
            | _ -> fail item "Expected damage_policy SCOPE REVIVAL [PENETRATION_BONUS] [(suppress_responses KIND...)]"
        let change item =
            match parts item with
            | "cooldown", [count] -> SetSkillCooldown(natural count)
            | "prevents_enemy_responses", [flag] -> SetPreventsEnemyResponses(boolean flag)
            | "input_targets", _ -> SetInputTargets(inputPolicy item)
            | "application_bonus", [amount] -> SetApplicationBonus(value statuses true amount)
            | "damage_policy", _ -> SetDamagePolicy(damagePolicy item)
            | "damage_policy_patch", fields -> AddDamagePolicyRule(damagePolicyRule statuses item fields)
            | "effect", [key;body] -> PutEffect(atom key,whole statuses skills body)
            | "disable", [key] -> RemoveEffect(atom key)
            | "trigger", _ -> PutTrigger(trigger statuses skills item)
            | "disable_trigger", [key] -> RemoveTrigger(atom key)
            | _ -> fail item "Unsupported skill change"
        let definitions =
            declarations |> Map.map (fun key items ->
                let mutable cooldown = None
                let mutable chainCost = None
                let mutable inputTargets = None
                let mutable cooldownBeforeEffects = None
                let mutable preventsResponses = None
                let mutable damage = None
                let mutable damageRules = []
                let mutable classification = None
                let mutable selectable = None
                let mutable selectionCondition = None
                let mutable levels = []
                let mutable tiers = []
                let mutable effects = []
                let mutable triggers = []
                let mutable slot = None
                let mutable display = false
                for item in items do
                    match parts item with
                    | "level", ordinal::changes ->
                        let supplied = integer 2 Int32.MaxValue ordinal
                        if supplied <> levels.Length + 2 then fail ordinal "Levels must be contiguous starting at 2"
                        levels <- levels @ [List.map change changes]
                    | "burst", ordinal::cost::growth::changes ->
                        let level = integer 1 3 ordinal
                        if level <> tiers.Length + 1 then fail ordinal "Burst levels must be contiguous starting at 1"
                        let cost = integer 1 Int32.MaxValue cost
                        let minimumGrowth = natural growth
                        match List.tryLast tiers with
                        | Some prior when cost <= prior.Cost || minimumGrowth < prior.MinimumGrowth ->
                            fail item "Burst costs must increase and growth requirements cannot decrease"
                        | _ -> ()
                        let patches = changes |> List.map (fun row ->
                            match fst(parts row) with
                            | "effect" | "input_targets" | "damage_policy" | "damage_policy_patch" -> change row
                            | _ -> fail row "Burst can override an effect, target policy or damage policy")
                        tiers <- tiers @ [{ Cost = cost; MinimumGrowth = minimumGrowth; Changes = patches }]
                    | "cooldown",[count] when cooldown.IsNone -> cooldown <- Some(natural count)
                    | "chain_cost",[cost] when chainCost.IsNone -> chainCost <- Some(integer 1 Int32.MaxValue cost)
                    | "slot",[value] when slot.IsNone -> slot <- Some(integer 1 3 value)
                    | "display_name",words when not display && not words.IsEmpty ->
                        words |> List.iter (atom >> ignore)
                        display <- true
                    | "cooldown_before_effects",[flag] when cooldownBeforeEffects.IsNone -> cooldownBeforeEffects <- Some(boolean flag)
                    | "prevents_enemy_responses",[flag] when preventsResponses.IsNone -> preventsResponses <- Some(boolean flag)
                    | "selectable",[flag] when selectable.IsNone -> selectable <- Some(boolean flag)
                    | "select_when",[test] when selectionCondition.IsNone ->
                        let predicate = condition statuses false test
                        if not (Target.isInputCondition predicate) then fail test "Skill availability requires a deterministic pre-action condition"
                        selectionCondition <- Some predicate
                    | "input_targets",_ when inputTargets.IsNone ->
                        inputTargets <- Some(inputPolicy item)
                    | "damage_policy",_ when damage.IsNone ->
                        damage <- Some(damagePolicy item)
                        damageRules <- []
                    | "damage_policy_patch", fields -> damageRules <- damagePolicyRule statuses item fields :: damageRules
                    | "skill_class", [kind] when classification.IsNone ->
                        classification <-
                            match atom kind with
                            | "attack" -> Some AttackSkill | "non_attack" -> Some NonAttackSkill
                            | _ -> fail kind "Expected attack or non_attack"
                    | "effect",[id;body] -> effects <- effects @ [atom id,id,whole statuses skills body]
                    | "trigger", _ -> triggers <- triggers @ [trigger statuses skills item]
                    | _ -> fail item "Invalid or duplicate base skill field"
                unique "effect" effects |> ignore
                { Base = { Id = key; Cooldown = cooldown |> Option.defaultValue 0
                           SetCooldownBeforeEffects = defaultArg cooldownBeforeEffects false; InputTargets = inputTargets |> Option.defaultValue Unrestricted
                           PreventsEnemyResponses = defaultArg preventsResponses false
                           ChainCost = defaultArg chainCost 0
                           Selectable = defaultArg selectable true; ApplicationBonus = None; DamagePolicy = defaultArg damage DamagePolicy.standard
                           DamagePolicyRules = List.rev damageRules
                           SelectionCondition = selectionCondition
                           Classification = classification
                           Effects = effects |> List.map (fun (id,_,body) -> id,body); Triggers = triggers; Burst = tiers }
                  Levels = levels })
        let passives, unlocks =
            children |> List.fold (fun (passives,unlocks) item ->
                match parts item with
                | "passive",[body] -> (None, trigger statuses skills body) :: passives,unlocks
                | "passive",[gate;body] -> (Some(unlockCondition gate), trigger statuses skills body) :: passives,unlocks
                | "unlock",[gate;key;body] ->
                    passives,(unlockCondition gate,reference skills key,[change body])::unlocks
                | _ -> passives,unlocks) ([],[])
        let defaults =
            match children |> List.filter (fun row -> fst(parts row) = "stats") with
            | [] -> None
            | [item] ->
                let opts = byName ["speed";"max_hp";"attack";"defense";"critical_rate";"critical_damage";"penetration";"damage_increase";"damage_reduction";"critical_damage_reduction";"final_damage_increase";"final_damage_reduction";"effectiveness";"resilience"] (snd(parts item))
                let speed = decimalNumber (required item "speed" opts)
                if speed <= 0m then fail item "Speed must be positive"
                let read key = arg item key opts |> Option.map natural |> Option.defaultValue 0
                let rate key fallback = arg item key opts |> Option.map ratio |> Option.defaultValue fallback
                let damage =
                    { DamageStats.defaults with
                        CriticalRate = rate "critical_rate" DamageStats.defaults.CriticalRate
                        CriticalDamage = rate "critical_damage" DamageStats.defaults.CriticalDamage
                        Penetration = rate "penetration" DamageStats.defaults.Penetration
                        DamageIncrease = rate "damage_increase" DamageStats.defaults.DamageIncrease
                        DamageReduction = rate "damage_reduction" DamageStats.defaults.DamageReduction
                        CriticalDamageReduction = rate "critical_damage_reduction" DamageStats.defaults.CriticalDamageReduction
                        FinalDamageIncrease = rate "final_damage_increase" DamageStats.defaults.FinalDamageIncrease
                        FinalDamageReduction = rate "final_damage_reduction" DamageStats.defaults.FinalDamageReduction }
                let application =
                    { ApplicationProfile.defaults with
                        Effectiveness = arg item "effectiveness" opts |> Option.map (decimalNumber >> Rational.ofDecimal) |> Option.defaultValue (Rational.ofInt 0)
                        Resilience = arg item "resilience" opts |> Option.map (decimalNumber >> Rational.ofDecimal) |> Option.defaultValue (Rational.ofInt 0) }
                Some { Speed = speed; MaxHp = integer 1 Int32.MaxValue (required item "max_hp" opts)
                       Attack = read "attack"; Defense = read "defense"; Damage = damage; Application = application }
            | _ -> fail n "Duplicate base stats"
        let profile =
            children |> List.filter (fun row -> List.contains (fst(parts row)) ["element";"innate_immunity";"ultimate";"growth_range";"assist_skill"])
            |> byName ["element";"innate_immunity";"ultimate";"growth_range";"assist_skill"]
        let growthRange =
            Map.tryFind "growth_range" profile |> Option.map (function
                | [minimum; maximum] -> let low = natural minimum in low, integer low Int32.MaxValue maximum
                | _ -> fail n "Expected growth_range MIN MAX")
        let equipmentStat field =
            children |> List.choose (fun row ->
                match parts row with
                | key, [id; amount] when key = field ->
                    let bonus = ratio amount
                    if bonus.Numerator < 0I then fail amount "Equipment bonus cannot be negative"
                    Some(atom id, id, bonus)
                | _ -> None) |> unique field
        let equipmentMaxHp = equipmentStat "equipment_max_hp"
        let equipmentDefense = equipmentStat "equipment_defense"
        let equipmentFamilies =
            let read (baseId, rows) =
                let aliases, stats = rows |> List.partition (fun row -> fst(parts row) = "alias")
                let aliasRows =
                    aliases |> List.map (fun row ->
                        match parts row with
                        | "alias", [id; rank] -> atom id, id, natural rank
                        | _ -> fail row "Expected alias ID ENHANCEMENT")
                let members = (atom baseId, baseId, 0) :: aliasRows
                for legacy in [equipmentMaxHp; equipmentDefense] do
                    members
                    |> List.choose (fun (id, node, rank) ->
                        Map.tryFind id legacy |> Option.map (fun bonus -> rank, node, bonus))
                    |> unique "legacy equipment stat enhancement"
                    |> ignore
                let statStages =
                    stats |> List.map (fun row ->
                        match parts row with
                        | (("max_hp" | "defense") as stat), [key; rank; amount] ->
                            let kind = if stat = "max_hp" then EquipmentStaticStat.MaxHp else EquipmentStaticStat.Defense
                            let bonus = ratio amount
                            if bonus.Numerator < 0I then fail amount "Equipment bonus cannot be negative"
                            (kind, atom key), (natural rank, rank, bonus)
                        | _ -> fail row "Expected max_hp or defense KEY MIN_ENHANCEMENT RATE")
                    |> List.groupBy fst
                    |> List.map (fun (stat, stages) -> stat, stages |> List.map snd |> unique "equipment stat enhancement")
                    |> Map.ofList
                atom baseId, { Aliases = unique "equipment alias" aliasRows; StatStages = statStages }, members
            let families =
                children |> List.choose (fun row ->
                    match parts row with
                    | "equipment_family", id :: rows -> Some(read (id, rows))
                    | _ -> None)
            families |> List.collect (fun (_, _, members) -> members) |> unique "equipment family member" |> ignore
            families |> List.map (fun (id, family, _) -> id, family) |> Map.ofList
        let allyGrowthMaxHp =
            children |> List.choose (fun row ->
                match parts row with
                | "ally_growth_max_hp", [growth; amount] ->
                    let bonus = ratio amount
                    if bonus.Numerator < 0I then fail amount "Ally HP bonus cannot be negative"
                    Some(natural growth, bonus)
                | "ally_growth_max_hp", _ -> fail row "Expected ally_growth_max_hp GROWTH RATE"
                | _ -> None)
            |> List.fold (fun acc (growth, bonus) ->
                if Map.containsKey growth acc then fail n "Duplicate ally_growth_max_hp growth"
                Map.add growth bonus acc) Map.empty
        let skillSlots =
            orderedSkills |> List.rev |> List.fold (fun slots (key, _, fields) ->
                fields |> List.tryPick (fun row ->
                    match parts row with "slot", [slot] -> Some(natural slot) | _ -> None)
                |> Option.map (fun slot -> Map.add slot key slots) |> Option.defaultValue slots) Map.empty
        let basic =
            let selectable key = definitions[key].Base.Selectable
            Map.tryFind 1 skillSlots
            |> Option.orElseWith (fun () -> orderedSkills |> List.map (fun (key, _, _) -> key) |> List.tryFind selectable)
            |> Option.filter selectable
        let immunities =
            Map.tryFind "innate_immunity" profile |> Option.defaultValue []
            |> List.map (statusImmunity statuses) |> Set.ofList
        let battleType =
            children |> List.tryPick (fun item ->
                match parts item with
                | "battle_type", [kind] -> Some(atom kind)
                | "battle_type", _ -> fail item "Expected battle_type NAME"
                | _ -> None)
        if children |> List.filter (fun item -> fst(parts item) = "battle_type") |> List.length > 1 then fail n "Duplicate battle_type"
        let tags =
            children |> List.choose (fun item ->
                match parts item with
                | "combat_tags", names -> Some(names |> List.map combatTag |> Set.ofList)
                | _ -> None)
        let combatTags =
            match tags with
            | [] -> Set.empty | [declared] -> declared
            | _ -> fail n "Duplicate combat_tags"
        let weaknessBonuses =
            children |> List.choose (fun item ->
                match parts item with
                | "wg_bonus", [gate; amount] -> Some(unlockCondition gate, value statuses true amount)
                | _ -> None)
        let weaknessModifiers =
            children |> List.choose (fun item ->
                match parts item with
                | "wg_modifier", [scope; amount] -> Some(None, weaknessModifier statuses scope amount)
                | "wg_modifier", [gate; scope; amount] -> Some(Some(unlockCondition gate), weaknessModifier statuses scope amount)
                | _ -> None)
        let lethalForm =
            children |> List.choose (fun item ->
                match parts item with
                | "lethal_form", id :: entry :: fields ->
                    let entry = reference skills entry
                    let replacements, removals =
                        fields |> List.fold (fun (replacements, removals) field ->
                            match parts field with
                            | "replace", [source; variant] ->
                                let source, variant = reference skills source, reference skills variant
                                if source = variant || Map.containsKey source replacements || definitions[variant].Base.Selectable
                                    || definitions[source].Levels.Length <> definitions[variant].Levels.Length then
                                    fail field "Form replacements require distinct hidden variants with matching levels"
                                Map.add source variant replacements, removals
                            | "remove_status", [status] -> replacements, Set.add (reference statuses status) removals
                            | _ -> fail field "Expected (replace SKILL VARIANT) or (remove_status STATUS)") (Map.empty, Set.empty)
                    let variants = replacements |> Map.values |> Seq.toList
                    if definitions[entry].Base.Selectable || List.distinct variants <> variants
                       || List.exists (fun variant -> Map.containsKey variant replacements) variants then
                        fail item "Form entry must be hidden and variants must be independent"
                    Some({ Id = atom id; EntrySkill = entry; RemovedStatuses = removals }, replacements)
                | _ -> None)
            |> function
                | [] -> None
                | [form] -> Some form
                | _ -> fail n "Duplicate lethal_form"
        let rage =
            children |> List.choose (fun item ->
                match parts item with
                | "rage", trigger :: duration :: expiry :: repeat :: breakRule :: actions ->
                    let trigger =
                        match parts trigger with
                        | "own_turns", [count] -> OwnTurns(integer 1 Int32.MaxValue count)
                        | "hp_at_most", [threshold] -> HpThreshold(integer 1 1000 threshold)
                        | _ -> fail trigger "Expected (own_turns COUNT) or (hp_at_most PERMILLE)"
                    let expiry =
                        match atom expiry with
                        | "before_own_turn" -> BeforeOwnTurn
                        | "after_own_turn" -> AfterOwnTurn
                        | _ -> fail expiry "Expected before_own_turn or after_own_turn"
                    let toggle yes no node =
                        match atom node with
                        | value when value = yes -> true
                        | value when value = no -> false
                        | _ -> fail node $"Expected {yes} or {no}"
                    let options = byName ["enter"; "exit"] actions
                    let skill key =
                        arg item key options |> Option.map (fun node ->
                            let id = reference skills node
                            if definitions[id].Base.Selectable || definitions[id].Base.InputTargets <> NoInput then
                                fail node "Rage transition skill must be hidden and take no input targets"
                            id)
                    Some { Trigger = trigger; OwnTurnDuration = integer 1 Int32.MaxValue duration; Expiry = expiry
                           Repeat = toggle "repeat" "once" repeat; CancelOnBreak = toggle "cancel_on_break" "keep_on_break" breakRule
                           EntrySkill = skill "enter"; ExitSkill = skill "exit" }
                | "rage", _ -> fail item "Expected (rage TRIGGER DURATION EXPIRY REENTRY BREAK_RULE [(enter SKILL)] [(exit SKILL)])"
                | _ -> None)
            |> function [] -> None | [rage] -> Some rage | _ -> fail n "Duplicate rage"
        { Id = id; GrowthRange = growthRange; EquipmentMaxHp = equipmentMaxHp; WeaknessBonuses = weaknessBonuses
          WeaknessModifiers = weaknessModifiers
          EquipmentDefense = equipmentDefense; EquipmentFamilies = equipmentFamilies; AllyGrowthMaxHp = allyGrowthMaxHp; BasicSkill = basic
          SkillSlots = skillSlots
          AssistSkill = arg n "assist_skill" profile |> Option.map (reference skills)
          Defaults = defaults; Element = arg n "element" profile |> Option.map element
          BattleType = battleType
          CombatTags = combatTags
          UltimateSkill = arg n "ultimate" profile |> Option.map (reference skills)
          InnateImmunities = immunities; LethalForm = lethalForm; Rage = rage; Skills = definitions; Passive = List.rev passives; Unlocks = List.rev unlocks }

    let private equipmentDefinition statuses id fields =
        let attackStartRewards key fields =
            let declarations, remaining = List.partition (fun item -> fst(parts item) = key) fields
            let rewards =
                declarations |> List.map (fun field ->
                    match snd(parts field) with
                    | [gate; amount] -> unlockCondition gate, integer 1 Int32.MaxValue amount, field
                    | _ -> fail field $"Expected {key} GATE AMOUNT")
            rewards |> List.map (fun (gate, _, node) -> gate, node, ())
            |> unique key |> ignore
            rewards |> List.map (fun (gate, amount, _) -> gate, amount), remaining
        let advantageAp, fields = attackStartRewards "advantage_attack_start_ap" fields
        let advantageCp, fields = attackStartRewards "advantage_attack_start_cp" fields
        let rateFields, fields = List.partition (fun item -> fst(parts item) = "damage_rate_modifier") fields
        let rates =
            rateFields |> List.map (fun field ->
                let modifier key gate scope options =
                    let scope =
                        match atom scope with
                        | "self" -> OwnDamageRate
                        | "other_allies" -> OtherAlliesDamageRate
                        | "recipient" -> ReceivedDamageReduction
                        | _ -> fail scope "Expected self, other_allies or recipient"
                    gate, atom key, (scope, damageRateModifier statuses field options), key
                match snd(parts field) with
                | [key; scope; guard; amount] -> modifier key None scope [guard; amount]
                | [key; gate; scope; guard; amount] -> modifier key (Some(unlockCondition gate)) scope [guard; amount]
                | _ -> fail field "Expected damage_rate_modifier ID [GATE] SCOPE (when CONDITION) PERMILLE")
        rates |> List.map (fun (gate, key, _, node) -> (key, gate), node, ())
        |> unique "equipment damage rate modifier declaration" |> ignore
        let name, passives, bonuses, policyRules, modifiers =
            fields |> List.fold (fun (name, passives, bonuses, policyRules, modifiers) field ->
                let passive gate body = name, (gate, trigger statuses Set.empty body, field) :: passives, bonuses, policyRules, modifiers
                let bonus gate key amount = name, passives, (gate, atom key, value statuses true amount, field) :: bonuses, policyRules, modifiers
                let modifier gate key scope amount =
                    name, passives, bonuses, policyRules, (gate, atom key, weaknessModifier statuses scope amount, field) :: modifiers
                match parts field with
                | "display_name", words when Option.isNone name && not words.IsEmpty ->
                    Some(String.concat " " (List.map atom words)), passives, bonuses, policyRules, modifiers
                | "passive", [body] -> passive None body
                | "passive", [gate; body] -> passive (Some(unlockCondition gate)) body
                | "wg_bonus", [key; amount] -> bonus None key amount
                | "wg_bonus", [key; gate; amount] -> bonus (Some(unlockCondition gate)) key amount
                | "wg_modifier", [key; scope; amount] -> modifier None key scope amount
                | "wg_modifier", [key; gate; scope; amount] -> modifier (Some(unlockCondition gate)) key scope amount
                | "damage_policy_patch", key :: changes ->
                    let gate, patches =
                        match changes with
                        | (Form(_, Atom(_, ("equipment" | "growth")) :: _) as gate) :: rest -> Some(unlockCondition gate), rest
                        | _ -> None, changes
                    let rule = damagePolicyRule statuses field patches
                    name, passives, bonuses, (gate, atom key, rule, field) :: policyRules, modifiers
                | _ -> fail field "Expected equipment display_name, passive, wg_bonus, wg_modifier or damage_policy_patch") (None, [], [], [], [])
        passives |> List.rev |> List.map (fun (gate, trigger, node) -> (trigger.Id, gate), node, ())
        |> unique "equipment trigger declaration" |> ignore
        bonuses |> List.rev |> List.map (fun (gate, key, _, node) -> (key, gate), node, ())
        |> unique "equipment WG bonus declaration" |> ignore
        policyRules |> List.rev |> List.map (fun (gate, key, _, node) -> (key, gate), node, ())
        |> unique "equipment damage policy declaration" |> ignore
        modifiers |> List.rev |> List.map (fun (gate, key, _, node) -> (key, gate), node, ())
        |> unique "equipment WG modifier declaration" |> ignore
        { Id = id; DisplayName = name
          Contribution =
            { Passives = passives |> List.rev |> List.map (fun (gate, trigger, _) -> gate, trigger)
              AdvantageAttackStartAp = advantageAp
              TeamReceivedHealing = []
              EnemyAttackReduction = []
              AdvantageAttackStartCp = advantageCp
              WeaknessBonuses = bonuses |> List.rev |> List.map (fun (gate, key, amount, _) -> gate, key, amount)
              WeaknessModifiers = modifiers |> List.rev |> List.map (fun (gate, key, amount, _) -> gate, key, amount)
              DamagePolicyRules = policyRules |> List.rev |> List.map (fun (gate, key, rule, _) -> gate, key, rule)
              DamageRateModifiers = rates |> List.map (fun (gate, key, rule, _) -> gate, key, rule) } }

    let private ruleDefinition statuses (id: string) node fields =
        let scope, rest =
            match fields with
            | scope :: rest ->
                match parts scope with
                | "scope", [kind] ->
                    match atom kind with
                    | "unit" -> ParticipantRule, rest
                    | "team" -> TeamRule, rest
                    | _ -> fail kind "Expected rule scope unit or team"
                | _ -> fail scope "Expected (scope unit|team)"
            | [] -> fail node "Missing rule scope"
        if rest.IsEmpty then fail node "Expected at least one rule passive"
        let triggers =
            rest |> List.map (fun item ->
                match parts item with
                | "passive", [body] ->
                    let parsed = trigger statuses Set.empty body
                    match parsed.Payload with
                    | IndependentEffect _ -> parsed.Id, body, parsed
                    | _ -> fail body "Shared rules require an independent effect"
                | _ -> fail item "Expected (passive TRIGGER)")
        unique "rule trigger" triggers |> ignore
        { Id = id; Scope = scope; Passives = triggers |> List.map (fun (_, _, row) -> row) }

    let private chainOpenerDefinition statuses id node fields =
        let options =
            byName ["chain_cost";"member_count";"member_skill";"member_targets";"requires_action";"normal_turn_only";"select_when"] fields
        let selector = arg node "member_targets" options |> Option.map (target statuses)
        if selector |> Option.exists (Target.isInputSelector >> not) then
            fail node "member_targets requires a deterministic selector"
        let eligibility = arg node "select_when" options |> Option.map (condition statuses false)
        if eligibility |> Option.exists (Target.isActionPolicyCondition >> not) then
            fail node "select_when requires a deterministic pre-action condition"
        { Id = id; CpCost = natural (required node "chain_cost" options)
          MemberCount = integer 1 Int32.MaxValue (required node "member_count" options)
          MemberSkill = atom (required node "member_skill" options); MemberTargets = selector
          RequiresAction = arg node "requires_action" options |> Option.map boolean |> Option.defaultValue true
          NormalTurnOnly = arg node "normal_turn_only" options |> Option.map boolean |> Option.defaultValue false
          SelectionCondition = eligibility }

    let private topLevel nodes =
        let pick name =
            nodes |> List.choose (fun n ->
                let kind,args = parts n
                if kind = name then Some(n,args) else None)
        let named name =
            pick name |> List.map (fun (n,args) ->
                match args with | id::tail -> atom id,id,(n,tail) | _ -> fail n "Missing identifier")
            |> unique name
        nodes |> List.iter (fun n ->
            if not (List.contains (fst(parts n)) ["status";"unit";"equipment";"rule";"chain_opener";"scenario"]) then fail n "Unsupported top-level form")
        pick, named

    let private definitions named =
        let statusRows = named "status"
        let knownStatuses = statusRows |> Map.keys |> Set.ofSeq
        let statuses = statusRows |> Map.toList |> List.map (fun (id,(n,args)) -> status knownStatuses n id args, pos n)
        let units = named "unit" |> Map.map (fun id (n,args) -> definition knownStatuses n id args, pos n)
        let equipment = named "equipment" |> Map.map (fun id (n,args) -> equipmentDefinition knownStatuses id args, pos n)
        let rules = named "rule" |> Map.map (fun id (n,args) -> ruleDefinition knownStatuses id n args, pos n)
        let chainOpeners = named "chain_opener" |> Map.map (fun id (n,args) -> chainOpenerDefinition knownStatuses id n args, pos n)
        units, statuses, equipment, rules, chainOpeners

    // Read authoritative embedded normal-equipment fallback documents with
    // the same parser and policy builder as authored statuses. Parse once:
    // candidate composition reuses the built definitions.
    let private parseFallbackStatusDefinitions (documents: (string * string) list) =
        let rows =
            documents |> List.map (fun (expectedId, source) ->
                let file = $"normal-equipment/{expectedId}.battle"
                match Syntax.parse file source with
                | Result.Ok [node] ->
                    match parts node with
                    | "status", id :: fields when atom id = expectedId -> expectedId, node, fields
                    | _ -> invalidOp $"Invalid normal equipment fallback status {expectedId}"
                | Result.Ok _ -> invalidOp $"Expected one normal equipment fallback status {expectedId}"
                | Result.Error diagnostic -> invalidOp $"Invalid normal equipment fallback status {expectedId}: {diagnostic.Message}")
        let known = rows |> List.map (fun (id, _, _) -> id) |> Set.ofList
        if Set.count known <> rows.Length then invalidOp "Duplicate normal equipment fallback status"
        rows |> List.map (fun (id, node, fields) -> status known node id fields)

    let private normalStatusFallbacks = lazy (parseFallbackStatusDefinitions NormalEquipment.canonicalStatusDocuments)

    let private compileWith readDefinitions (replacements: Map<string, Node>) nodes =
        let pick, named = topLevel nodes
        let scenarios = pick "scenario"
        match scenarios with
        | [] -> Result.Error "Missing scenario"
        | (_,_)::(n,_)::_ -> fail n "Duplicate scenario"
        | [loc, children] ->
            let unitRows, statusRows, equipmentRows, (rules: Map<string, SharedRule * Position>), chainOpeners =
                readDefinitions named
            let children =
                if replacements.IsEmpty then children
                else children |> List.map (fun node ->
                    match parts node with
                    | "fighter", id :: _ -> Map.tryFind (atom id) replacements |> Option.defaultValue node
                    | _ -> node)
            let definitions = unitRows |> Map.map (fun _ -> fst)
            let equipmentDefinitions =
                equipmentRows |> Map.fold (fun built id (definition, position) ->
                    if (NormalEquipment.slot id).IsSome then fail (Atom(position, id)) "Reserved normal equipment ID"
                    Map.add id definition built) NormalEquipment.definitions
            statusRows |> List.iter (fun ((item: StatusDefinition), position) ->
                if NormalEquipment.isReservedStackStatus item.Policy.Id then
                    fail (Atom(position, item.Policy.Id)) "Reserved normal equipment stack status ID")
            let authoredStatuses = statusRows |> List.map fst
            let knownStatuses = authoredStatuses |> List.map (fun (item: StatusDefinition) -> item.Policy.Id) |> Set.ofList
            // Supply built-in gear status policies before the battle starts.
            // Candidate gear/opponent projections reconfigure the existing units
            // without reparsing the scenario, so definitions must not depend on
            // initially equipped gear. Only the equipped trigger activates them.
            let fallbacks = normalStatusFallbacks.Value |> List.filter (fun item -> not (Set.contains item.Policy.Id knownStatuses))
            let recovery = NormalEquipment.recoveryStatuses |> List.filter (fun item -> not (Set.contains item.Policy.Id knownStatuses))
            let statuses = authoredStatuses @ fallbacks @ recovery @ NormalEquipment.stackStatuses
            let plain = children |> List.filter (fun n -> not (List.contains (fst(parts n)) ["fighter";"act";"team_cp";"enable_rule";"enable_chain"]))
            let opts = byName ["seed";"max_turns";"initial_gauge_random";"battle_mode";"stage_turn_limit"] plain
            let randomizeGauge =
                arg loc "initial_gauge_random" opts
                |> Option.map (fun node ->
                    match atom node with
                    | "on" -> true
                    | "off" -> false
                    | _ -> fail node "Expected on or off for initial_gauge_random")
                |> Option.defaultValue false
            let seedArg = required loc "seed" opts
            let seed =
                match UInt64.TryParse(atom seedArg, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true,x -> x | _ -> fail seedArg "Invalid unsigned 64-bit seed"
            let maxTurns = integer 0 100000 (required loc "max_turns" opts)
            let stageTurnLimit =
                match Map.tryFind "stage_turn_limit" opts with
                | None -> None
                | Some [turns; count; objective; evidence] ->
                    let count =
                        match atom count with
                        | "settled_turns" -> StageTurnCount.SettledTurns
                        | _ -> fail count "Expected settled_turns"
                    let objective =
                        match parts objective with
                        | "defeat_enemies", [team] -> StageTurnLimitObjective.DefeatEnemies(atom team)
                        | _ -> fail objective "Expected (defeat_enemies TEAM)"
                    Some { Turns = integer 1 100000 turns; Count = count; Objective = objective; Evidence = atom evidence }
                | _ -> fail loc "Expected (stage_turn_limit TURNS settled_turns (defeat_enemies TEAM) EVIDENCE)"
            let units =
                children |> List.choose (fun n ->
                    match parts n with
                    | "fighter", id::definitionId::team::fields ->
                        let content =
                            Map.tryFind (atom definitionId) definitions
                            |> Option.defaultWith (fun () -> fail definitionId "Unknown unit definition")
                        let opts = byName ["speed";"max_hp";"hp";"attack";"defense";"gauge";"ap";"max_ap";"weakness_gauge";"growth";"equipment";"levels";"effectiveness";"resilience";"immunity";"restriction";"critical_rate";"critical_damage";"penetration";"damage_increase";"damage_reduction";"critical_damage_reduction";"final_damage_increase";"final_damage_reduction";"element";"stat_source";"break_damage_bonus";"team_talisman"
                                           "exclusive_kill_ap";"exclusive_hit_ap";"armor_entry_ap";"armor_entry_immunity";"lifesteal";"counter_rate";"armor_damage_reduction";"revenge_set_tier";"patience_set_tier";"swiftness_set_tier";"fortification_charges";"weakness_damage_bonus";"augmentation_damage_bonus"] fields
                        let assembled =
                            match arg n "stat_source" opts |> Option.map atom with
                            | None | Some "manual" -> false
                            | Some "assembled" ->
                                for key in ["speed";"max_hp";"attack";"defense";"effectiveness";"resilience";"critical_rate";
                                            "critical_damage";"penetration";"damage_increase";"damage_reduction";"critical_damage_reduction"] do
                                    required n key opts |> ignore
                                true
                            | _ -> fail n "Unknown stat source"
                        let stat key parse defaultValue = arg n key opts |> Option.map parse |> Option.defaultValue defaultValue
                        let args key = Map.tryFind key opts |> Option.defaultValue []
                        let readBase key parse get =
                            match arg n key opts, content.Defaults with
                            | Some input, _ -> parse input
                            | None, Some baseStats -> get baseStats
                            | None, None -> fail n $"Missing {key}"
                        let hp = readBase "max_hp" (integer 1 Int32.MaxValue) (fun data -> data.MaxHp)
                        let speed = readBase "speed" decimalNumber (fun data -> data.Speed)
                        if speed <= 0m then fail n "Speed must be positive"
                        let gauge = stat "gauge" decimalNumber 0m
                        if gauge < 0m then fail n "Initial gauge must be nonnegative"
                        let unitId = atom id
                        let participant =
                            { Combatant = { Id = unitId; Name = unitId; Speed = speed; InitialGauge = gauge }
                              Team = atom team; MaxHp = hp; BattleType = content.BattleType }
                        let levels =
                            args "levels" |> List.map (fun level ->
                                match parts level with
                                | key,[v] -> key,level,integer 1 Int32.MaxValue v
                                | _ -> fail level "Expected (SKILL LEVEL)") |> unique "level"
                        let immunity =
                            args "immunity" |> List.map (fun key ->
                                match key with
                                | Atom(_, "debuff") -> DebuffImmunity
                                | _ -> statusImmunity knownStatuses key) |> Set.ofList
                        let element = stat "element" element (content.Element |> Option.defaultValue Neutral)
                        let defaultDamage = content.Defaults |> Option.map _.Damage |> Option.defaultValue DamageStats.defaults
                        let damage =
                            { defaultDamage with
                                CriticalRate = stat "critical_rate" ratio defaultDamage.CriticalRate
                                CriticalDamage = stat "critical_damage" ratio defaultDamage.CriticalDamage
                                Penetration = stat "penetration" ratio defaultDamage.Penetration
                                DamageIncrease = stat "damage_increase" ratio defaultDamage.DamageIncrease
                                DamageReduction = stat "damage_reduction" ratio defaultDamage.DamageReduction
                                CriticalDamageReduction = stat "critical_damage_reduction" ratio defaultDamage.CriticalDamageReduction
                                FinalDamageIncrease = stat "final_damage_increase" ratio defaultDamage.FinalDamageIncrease
                                FinalDamageReduction = stat "final_damage_reduction" ratio defaultDamage.FinalDamageReduction
                                Element = element }
                        let defaultApplication = content.Defaults |> Option.map _.Application |> Option.defaultValue ApplicationProfile.defaults
                        let weaknessGauge =
                            match Map.tryFind "weakness_gauge" opts with
                            | None -> None
                            | Some [maximum] ->
                                let capacity = integer 1 Int32.MaxValue maximum
                                Some { Current = capacity; Maximum = capacity }
                            | Some [maximum; current] ->
                                let capacity = integer 1 Int32.MaxValue maximum
                                Some { Current = integer 1 capacity current; Maximum = capacity }
                            | Some _ -> fail n "Expected (weakness_gauge MAXIMUM [INITIAL])"
                        let maxAp = arg n "max_ap" opts |> Option.map natural
                        let initialAp = stat "ap" (integer 0 (defaultArg maxAp Int32.MaxValue)) 0
                        let equipment =
                            args "equipment" |> List.map (function
                                | Atom(_, id) -> id, None
                                | node -> let id, fields = parts node in id, Some(node, equipmentRank node fields))
                        let ranks =
                            equipment |> List.choose (fun (id, rank) -> rank |> Option.map (fun (node, details) -> id, node, details))
                            |> unique "equipment rank"
                        let normalSlots = equipment |> List.choose (fst >> NormalEquipment.slot)
                        if (List.distinct normalSlots).Length <> normalSlots.Length then
                            fail n "Equip at most one normal weapon and one normal accessory"
                        let input =
                            { Participant = participant; InitialHp = stat "hp" (integer 1 hp) hp; InitialAp = initialAp; MaxAp = maxAp
                              InitialWeaknessGauge = weaknessGauge
                              Attack = stat "attack" natural (content.Defaults |> Option.map _.Attack |> Option.defaultValue 0)
                              Defense = stat "defense" natural (content.Defaults |> Option.map _.Defense |> Option.defaultValue 0)
                              Damage = damage
                              Application =
                                { defaultApplication with
                                    Effectiveness = stat "effectiveness" (decimalNumber >> Rational.ofDecimal) defaultApplication.Effectiveness
                                    Resilience = stat "resilience" (decimalNumber >> Rational.ofDecimal) defaultApplication.Resilience
                                    InnateImmunities = Set.union defaultApplication.InnateImmunities immunity
                                    Restrictions = args "restriction" |> List.map (reference knownStatuses >> StatusEffect) |> Set.ofList }
                              Growth = stat "growth" natural (content.GrowthRange |> Option.map fst |> Option.defaultValue 0)
                              AssembledStats = assembled
                              BreakDamageBonusPermille = stat "break_damage_bonus" natural 0
                              RevengeSetTier = stat "revenge_set_tier" (integer 0 2) 0
                              PatienceSetTier = stat "patience_set_tier" (integer 0 2) 0
                              SwiftnessSetTier = stat "swiftness_set_tier" (integer 0 2) 0
                              FortificationCharges = stat "fortification_charges" (integer 0 2) 0
                              WeaknessDamageBonusPermille = stat "weakness_damage_bonus" natural 0
                              AugmentationDamageBonusPermille = stat "augmentation_damage_bonus" natural 0
                              ExclusiveKillAp = stat "exclusive_kill_ap" (integer 0 20) 0
                              ExclusiveHitAp = stat "exclusive_hit_ap" (integer 0 10) 0
                              ArmorEntryAp = stat "armor_entry_ap" (integer 0 25) 0
                              ArmorEntryImmunity = stat "armor_entry_immunity" (integer 0 1) 0 = 1
                              LifestealPermille = stat "lifesteal" (integer 0 1000) 0
                              CounterRatePermille = stat "counter_rate" (integer 0 1000) 0
                              ArmorDamageReductionPermille = stat "armor_damage_reduction" (fun value ->
                                  let points = integer 0 300 value
                                  if points <> 0 && points <> 300 then fail value "Expected 0 or 300 permille of armor set reduction"
                                  points) 0
                              TeamStatOptions =
                                  Map.tryFind "team_talisman" opts |> Option.defaultValue []
                                  |> List.map (fun field ->
                                      match field with
                                      | Form(_, name :: [id; amount]) ->
                                          let effect =
                                              TeamTalisman.statEffect (atom name)
                                              |> Option.defaultWith (fun () -> fail name "Unsupported team talisman stat")
                                          { SourceId = integer 1 Int32.MaxValue id; Effect = effect; Permille = integer 1 1000 amount }
                                      | _ -> fail field "Expected (STAT OPTION_ID PERMILLE)")
                              Equipment = equipment |> List.map fst |> Set.ofList; EquipmentRanks = ranks; Levels = levels }
                        match Content.configureWithEquipment equipmentDefinitions content input with
                        | Result.Ok unit -> Some(unitId,id,unit)
                        | Result.Error error -> fail n error
                    | "fighter", _ -> fail n "Expected fighter ID DEFINITION TEAM"
                    | _ -> None)
            if units.IsEmpty then fail loc "Scenario must contain a fighter"
            match Battle.validateTeams true (units |> Seq.map (fun (_, _, unit) -> unit.Input.Participant.Team)) with
            | Result.Error(InvalidTeamCount count) -> failWith "invalid_team_count" loc $"A battle requires exactly two teams with participants. Found {count}."
            | _ -> ()
            let byId = unique "fighter" units
            let known = byId |> Map.keys |> Set.ofSeq
            let teams = units |> List.map (fun (_, _, unit) -> unit.Input.Participant.Team) |> Set.ofList
            let enabledRules =
                children |> List.choose (fun item ->
                    match parts item with
                    | "enable_rule", id :: options ->
                        let definition = Map.tryFind (atom id) rules |> Option.map fst |> Option.defaultWith (fun () -> fail id "Unknown rule")
                        let fields = byName ["team";"except"] options
                        let team = arg item "team" fields |> Option.map (reference teams)
                        let excluded =
                            Map.tryFind "except" fields |> Option.defaultValue []
                            |> List.map (reference known) |> Set.ofList
                        Some(definition.Id, id, { Definition = definition; Team = team; Excluded = excluded })
                    | "enable_rule", [] -> fail item "Expected enable_rule ID"
                    | _ -> None)
            unique "enabled rule" enabledRules |> ignore
            let enabledChains =
                children |> List.choose (fun item ->
                    match parts item with
                    | "enable_chain", id :: options ->
                        let definition = Map.tryFind (atom id) chainOpeners |> Option.map fst |> Option.defaultWith (fun () -> fail id "Unknown chain opener")
                        let options = byName ["openers";"members"] options
                        let participants key =
                            match Map.tryFind key options with
                            | Some (_ :: _ as rows) -> rows
                            | _ -> fail item $"Expected at least one fighter for {key}"
                        let openers =
                            participants "openers" |> List.map (fun row ->
                                let actor = reference known row
                                if Map.containsKey definition.Id byId[actor].Definition.Skills then
                                    fail row $"Chain opener conflicts with skill {definition.Id}"
                                actor, row, ())
                            |> unique "chain opener fighter" |> Map.keys |> Set.ofSeq
                        let members =
                            participants "members" |> List.map (fun row ->
                                match row with
                                | Atom _ -> reference known row, row, definition.MemberSkill
                                | Form(_, fighter :: [skill]) -> reference known fighter, fighter, atom skill
                                | _ -> fail row "Expected fighter ID or (ID SKILL)")
                            |> unique "chain member fighter"
                        Some(definition.Id, id, { Definition = definition; Openers = openers; Members = members })
                    | "enable_chain", [] -> fail item "Expected enable_chain ID"
                    | _ -> None)
                |> unique "enabled chain opener"
                |> Map.values |> Seq.toList
            let chainPointPools =
                children |> List.choose (fun n ->
                    match parts n with
                    | "team_cp", team :: initial :: tail when tail.Length <= 1 ->
                        let maximum = tail |> List.tryHead |> Option.map natural
                        let pool = { Initial = integer 0 (defaultArg maximum Int32.MaxValue) initial; Maximum = maximum }
                        Some(reference teams team, team, pool)
                    | "team_cp", _ -> fail n "Expected team_cp TEAM INITIAL [MAXIMUM]"
                    | _ -> None)
                |> unique "team CP pool"
            let actions =
                children |> List.choose (fun n ->
                    match parts n with
                    | "act", actor::skill::targets ->
                        let id = reference known actor
                        let key = atom skill
                        let shared = enabledChains |> List.exists (fun chain -> chain.Definition.Id = key && chain.Openers.Contains id)
                        if not shared && not (Map.containsKey key byId[id].Skills) then
                            failWith "unknown_skill" skill $"Unknown reference {key}"
                        let level, targets =
                            match targets with
                            | (Form _ as burst) :: rest ->
                                match parts burst with
                                | "burst", [level] -> integer 0 3 level, rest
                                | _ -> fail burst "Expected (burst LEVEL) before targets"
                            | _ -> 0, targets
                        let choices = targets |> List.map (fun target ->
                            let targetId = atom target
                            if not (Set.contains targetId known) then
                                failWith "invalid_action" target $"Unknown reference {targetId}"
                            targetId)
                        if List.distinct choices <> choices then failWith "invalid_action" n "Duplicate action target"
                        Some(id,{SkillId = key; BurstLevel = level; Targets = choices})
                    | "act",_ -> fail n "Expected act ID SKILL [TARGETS]"
                    | _ -> None)
            let mode = arg loc "battle_mode" opts |> Option.map battleMode |> Option.defaultValue PvE
            Result.Ok { Seed = seed; Mode = mode; RandomizeInitialGauge = randomizeGauge; MaxTurns = maxTurns; Units = units |> List.map (fun (_,_,u) -> u)
                        StageTurnLimit = stageTurnLimit
                        ChainPointPools = chainPointPools; EnabledRules = enabledRules |> List.map (fun (_,_,rule) -> rule)
                        EnabledChainOpeners = enabledChains; Statuses = statuses; Actions = actions }

    let private parseDocuments documents =
        documents |> List.fold (fun result (file, source) ->
            result |> Result.bind (fun groups ->
                Syntax.parse file source |> Result.map (fun nodes -> (file,source,nodes) :: groups))) (Result.Ok [])
        |> Result.map List.rev

    let private compileDocuments documents compile =
        parseDocuments documents |> Result.bind (fun groups ->
            try compile groups
            with Semantic(position,code,message) ->
                Result.Error { File = position.StreamName; Line = position.Line; Column = position.Column
                               Stage = "semantic"; Code = code; Message = message })

    let loadCatalog documents =
        compileDocuments documents (fun groups ->
            let _,named = groups |> List.collect (fun (_,_,nodes) -> nodes) |> topLevel
            let units,statuses,equipment,rules,chainOpeners = definitions named
            let content =
                groups |> List.choose (fun (file,source,nodes) ->
                    if nodes |> List.exists (fun n -> fst(parts n) <> "scenario") then
                        let chars = source.ToCharArray()
                        List.zip nodes (List.skip (min 1 nodes.Length) nodes |> List.map (pos >> _.Index >> int) |> fun offsets -> offsets @ [source.Length])
                        |> List.iter (fun (node, finish) ->
                            if fst(parts node) = "scenario" then
                                for i in int (pos node).Index .. finish - 1 do
                                    if chars[i] <> '\n' && chars[i] <> '\r' then chars[i] <- ' ')
                        Some(file, String(chars))
                    else None)
            Result.Ok { Units = units |> Map.toList |> List.map snd; Equipment = equipment |> Map.toList |> List.map snd
                        ChainOpeners = chainOpeners |> Map.values |> Seq.toList
                        Rules = rules |> Map.values |> Seq.toList
                        Statuses = statuses; Documents = content })

    let loadMany documents =
        compileDocuments documents (fun groups ->
            groups |> List.collect (fun (_,_,nodes) -> nodes) |> compileWith definitions Map.empty
            |> Result.mapError (fun message ->
                { File = documents |> List.tryHead |> Option.map fst |> Option.defaultValue ""; Line = 1L; Column = 1L
                  Stage = "semantic"; Code = "dsl_semantic"; Message = message }))

    /// Reuse parsed definitions and replace only fighter forms, in their original positions.
    let prepareParty documents =
        let diagnostic file message =
            { File = file; Line = 1L; Column = 1L; Stage = "semantic"; Code = "dsl_semantic"; Message = message }
        let asResult file = Result.mapError (diagnostic file)
        let semantic work =
            try work ()
            with Semantic(position,code,message) ->
                Result.Error
                    { File = position.StreamName; Line = position.Line; Column = position.Column
                      Stage = "semantic"; Code = code; Message = message }
        compileDocuments documents (fun groups ->
            let nodes = groups |> List.collect (fun (_,_,items) -> items)
            let _, named = topLevel nodes
            let catalog = definitions named
            let build replacements =
                semantic (fun () -> compileWith (fun _ -> catalog) replacements nodes |> asResult "")
            build Map.empty |> Result.map (fun baseline ->
                let variant (choices: (string * string * string * string) list) =
                    let collect parsed (actor, team, definition, source) =
                        let file = $"party:{actor}"
                        parsed |> Result.bind (fun replacements ->
                            Syntax.parse file source |> Result.bind (function
                                | [Form(_, Atom(_, "fighter") :: Atom(_, id) :: Atom(_, name) :: Atom(_, side) :: _) as fighter]
                                    when id = actor && name = definition && side = team ->
                                    Result.Ok(Map.add actor fighter replacements)
                                | _ -> Result.Error(diagnostic file "Expected one fighter matching the slot, definition and team.")))
                    choices |> List.fold collect (Result.Ok Map.empty) |> Result.bind build
                baseline, variant))

    /// Presentation order is kept separately from the engine's ordered action contract.
    let skillPresentation documents =
        compileDocuments documents (fun groups ->
            let units =
                groups |> List.collect (fun (_,_,nodes) -> nodes) |> List.choose (fun node ->
                    match parts node with
                    | "unit", id::fields ->
                        let skills =
                            fields |> List.choose (fun field ->
                                match parts field with
                                | "skill", key::body ->
                                    let slot = body |> List.tryPick (fun item ->
                                        match parts item with "slot",[value] -> Some(integer 1 3 value) | _ -> None)
                                    let display = body |> List.tryPick (fun item ->
                                        match parts item with "display_name",words -> Some(String.concat " " (List.map atom words)) | _ -> None)
                                    Some(atom key, slot, display)
                                | _ -> None)
                        Some(atom id, skills)
                    | _ -> None)
            Result.Ok(Map.ofList units))

    let load file source = loadMany [file, source]
