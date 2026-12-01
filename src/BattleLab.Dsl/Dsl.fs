namespace BattleLab.Dsl

open System
open System.Globalization
open FParsec
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Content

type Diagnostic = { File: string; Line: int64; Column: int64; Stage: string; Message: string }
type internal Node = Atom of Position * string | Form of Position * Node list

[<RequireQualifiedAccess>]
module Dsl =
    let private trivia = skipMany (skipAnyOf " \t\r\n" <|> (skipChar ';' >>. skipRestOfLine true))
    let private document =
        let node, nodeRef = createParserForwardedToRef<Node, unit>()
        let atom = many1Satisfy (fun c -> not (Char.IsWhiteSpace c) && c <> '(' && c <> ')' && c <> ';')
        nodeRef.Value <-
            (pipe2 getPosition (between (skipChar '(' .>> trivia) (skipChar ')') (many node)) (fun p xs -> Form(p,xs))
             <|> pipe2 getPosition atom (fun p s -> Atom(p,s))) .>> trivia

        trivia >>. many node .>> eof

    exception private Semantic of Position * string

    let private pos = function Atom(p,_) | Form(p,_) -> p
    let private fail node message = raise (Semantic(pos node,message))
    let private atom = function Atom(_,s) -> s | n -> fail n "Expected an atom"
    let private parts = function Form(_,Atom(_,name)::xs) -> name,xs | n -> fail n "Expected a named form"
    let private integer low high n =
        match Int32.TryParse(atom n, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) with
        | true, value when value >= low && value <= high -> value
        | _ -> fail n $"Expected integer in [{low}, {high}]"
    let private natural = integer 0 Int32.MaxValue
    let private decimalNumber n =
        let s = atom n
        if not (Text.RegularExpressions.Regex.IsMatch(s, @"^[+-]?\d+(\.\d{1,28})?$")) then fail n "Expected decimal number"
        match Decimal.TryParse(s, NumberStyles.AllowLeadingSign ||| NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) with
        | true, value when s.Replace(".","").TrimStart('+','-','0').Length <= 28 -> value
        | _ -> fail n "Decimal exceeds the exact supported precision"
    let private ratio n =
        let s = atom n
        if s.EndsWith "%" then
            let numerator = decimalNumber (Atom(pos n,s[..s.Length-2]))
            let value = Rational.ofDecimal numerator
            Rational.tryCreate value.Numerator (100I * value.Denominator) |> Option.get
        else Rational.ofDecimal (decimalNumber n)

    let private literal n =
        let s = atom n
        if s.EndsWith "%" then
            let numerator = decimalNumber (Atom(pos n,s[..s.Length-2]))
            percent numerator
        elif s.Contains("/") then
            match s.Split('/') with
            | [| a; b |] ->
                let divisor = decimalNumber (Atom(pos n,b))
                if divisor = 0m then fail n "Zero denominator"
                Divide(Number(Rational.ofDecimal(decimalNumber (Atom(pos n,a)))), Number(Rational.ofDecimal divisor))
            | _ -> fail n "Invalid fraction"
        else Number(Rational.ofDecimal(decimalNumber n))

    let private probability n =
        let result = literal n
        let num, den =
            match result with
            | Number x -> x.Numerator,x.Denominator
            | Divide(Number a,Number b) -> a.Numerator * b.Denominator,a.Denominator * b.Numerator
            | _ -> fail n "Expected literal probability"
        if den > 0I && (num < 0I || num > den) || den < 0I && (num > 0I || num < den) then
            fail n "Probability must be between 0 and 1"
        result

    let private stat n =
        match atom n with
        | "hp" -> Hp | "max_hp" -> MaxHp | "gauge" -> Gauge | "speed" -> Speed
        | "attack" -> Attack | "defense" -> Defense | "effectiveness" -> Effectiveness | "resilience" -> Resilience
        | "critical_rate" -> CriticalRate | "critical_damage" -> CriticalDamage | "penetration" -> Penetration
        | "damage_increase" -> DamageIncrease | "damage_reduction" -> DamageReduction
        | "critical_damage_reduction" -> CriticalDamageReduction
        | "final_damage_increase" -> FinalDamageIncrease | "final_damage_reduction" -> FinalDamageReduction
        | _ -> fail n "Unknown stat"

    let private role scoped n =
        match atom n with
        | "actor" -> ActionActor | "owner" -> EffectOwner
        | "target" when scoped -> CurrentTarget
        | _ -> fail n "Unknown or unavailable unit reference"

    let rec private value scoped n =
        match n with
        | Atom _ -> literal n
        | _ ->
            let binary make a b = make(value scoped a,value scoped b)
            match parts n with
            | "stat", [ who; key ] -> StatOf(role scoped who,stat key)
            | "+", [ a;b ] -> binary Add a b | "-", [ a;b ] -> binary Subtract a b
            | "*", [ a;b ] -> binary Multiply a b | "/", [ a;b ] -> binary Divide a b
            | _ -> fail n "Unsupported value expression"

    let private reference known n =
        let id = atom n
        if not (Set.contains id known) then fail n $"Unknown reference {id}"
        id

    let rec private condition statuses scoped n =
        match parts n with
        | "alive", [ who ] -> IsAlive(role scoped who)
        | "event_status", [ id ] -> EventStatusIs(reference statuses id)
        | "has_status", [ who; id ] -> HasStatus(role scoped who, reference statuses id)
        | "not", [ x ] -> Not(condition statuses scoped x)
        | ("and" | "or") as op, [ a;b ] ->
            let a,b = condition statuses scoped a, condition statuses scoped b
            if op = "and" then And(a,b) else Or(a,b)
        | ("<" | "<=" | "=" | ">" | ">=" | "!=") as op, [ a;b ] ->
            let comparison = Map [ "<",Less; "<=",LessOrEqual; "=",Equal; ">",Greater; ">=",GreaterOrEqual; "!=",NotEqual ]
            Compare(value scoped a, comparison[op], value scoped b)
        | _ -> fail n "Unsupported condition"

    let private target n =
        let source id =
            match atom id with
            | "chosen" -> Chosen | "self" -> Self | "allies" -> Allies | "other_allies" -> OtherAllies
            | "enemies" -> Enemies | "previous" -> PreviousTargets
            | _ -> fail id "Unknown target selector"
        match n with
        | Atom _ -> Target.create (source n)
        | _ ->
            match parts n with
            | "limit", [ id; count ] -> { Target.create (source id) with Limit = Some(natural count) }
            | "highest", [ id; key ] -> { Target.create (source id) with RankBy = Some(stat key, Highest); Limit = Some 1 }
            | "random", [ id; count ] -> { Target.create (source id) with RandomOrder = true; Limit = Some(natural count) }
            | _ -> fail n "Unsupported target selector"

    let private gauge n =
        match n with
        | Atom(p,s) when s.EndsWith "%p" -> literal (Atom(p,s[..s.Length-3]))
        | Atom(_,s) when s.EndsWith "%" -> fail n "Gauge percentage points use %p"
        | _ -> value true n

    let private operation statuses skills allowInvoke n =
        match parts n with
        | "damage", [ amount ] -> DealDamage(value true amount)
        | "scaled_damage", [ scaling; multiplier ] ->
            DealScaledDamage { Scaling = value true scaling; Multiplier = value true multiplier; BaseBonus = None; Critical = RollCritical }
        | "heal", [ amount ] -> RestoreHp(value true amount)
        | "gauge", [ amount ] -> ChangeGauge(gauge amount)
        | "apply", [ id ] -> ApplyDefined(reference statuses id, number 0)
        | "apply", [ id; amount ] -> ApplyDefined(reference statuses id, value true amount)
        | "remove", [ id ] -> ClearStatus(reference statuses id)
        | "extend_status", [ id; turns ] -> ExtendDefinedStatus(reference statuses id, number (integer 1 Int32.MaxValue turns))
        | "invoke", [ id; selector ] when allowInvoke ->
            InvokeSkill(reference skills id, Some(target selector), ReactionEligibility.standard)
        | "invoke", _ -> fail n "Invocation requires a skill and selector in self scope"
        | "extra_turn", [] -> ExtraTurn
        | _ -> fail n "Unsupported operation or target selection inside a single-target scope"

    let rec private whole statuses skills n =
        match parts n with
        | "sequence", children -> Sequence(List.map (whole statuses skills) children)
        | "targets", [ selector; op ] ->
            let selected = target selector
            ForTargets(selected, operation statuses skills (selected.Source = Self) op)
        | "each", selector::children when not children.IsEmpty ->
            let selected = target selector
            let effects = List.map (single statuses skills (selected.Source = Self)) children
            ForEachTarget(selected, TargetSequence effects)
        | "when", [ test; body ] -> When(condition statuses false test,whole statuses skills body)
        | "chance", [ p; a;b ] -> Chance(probability p,whole statuses skills a,whole statuses skills b)
        | _ -> fail n "Unsupported whole effect"
    and private single statuses skills allowInvoke n =
        match parts n with
        | "sequence", children -> TargetSequence(List.map (single statuses skills allowInvoke) children)
        | "when", [ test; body ] -> TargetWhen(condition statuses true test,single statuses skills allowInvoke body)
        | "chance", [ p; a;b ] -> TargetChance(probability p,single statuses skills allowInvoke a,single statuses skills allowInvoke b)
        | "attempt", [ id; chance; resistance; immunity; body ] ->
            let activation = if atom chance = "skip" then None else Some(probability chance)
            let bonus =
                match atom resistance with
                | "normal" -> Some(number 0) | "ignore" -> None
                | _ -> fail resistance "Resistance must be normal or ignore"
            let ignoreImmunity =
                match atom immunity with
                | "check" -> false | "ignore" -> true
                | _ -> fail immunity "Immunity must be check or ignore"
            let policy =
                { ApplicationPolicy.create (StatusEffect(reference statuses id)) with
                    Activation = activation; ResistanceBonus = bonus; IgnoreImmunity = ignoreImmunity }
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
        match parts n with
        | "trigger", [ id; event; source; limit; body ] ->
            let kind =
                match atom event with
                | "turn_started" -> OnTurnStarted | "turn_ended" -> OnTurnEnded
                | "attack_hit" -> OnAttackHit | "status_applied" -> OnStatusApplied
                | "status_duration_extended" -> OnStatusDurationExtended
                | _ -> fail event "Unsupported trigger event"
            let subject =
                match atom source with
                | "any" -> AnySubject | "owner" -> Owner | "ally" -> Ally | "other_ally" -> OtherAlly | "enemy" -> Enemy
                | _ -> fail source "Unknown trigger subject"
            let plan = Trigger.create (atom id) kind (whole statuses skills body)
            { plan with Source = subject; Limit = PerBattle(integer 1 Int32.MaxValue limit) }
        | _ -> fail n "Expected (trigger ID EVENT SOURCE BATTLE_LIMIT EFFECT)"

    let private unique label rows =
        rows |> List.fold (fun acc (key,node,data) ->
            if Map.containsKey key acc then fail node $"Duplicate {label} {key}"
            Map.add key data acc) Map.empty

    let private status statuses n id children =
        let modifiers, triggers, rest =
            children |> List.fold (fun (mods,trigs,rest) item ->
                match parts item with
                | "modifier", _ -> item::mods,trigs,rest
                | "trigger", _ -> mods,item::trigs,rest
                | _ -> mods,trigs,item::rest) ([],[],[])
        let opts = byName ["duration";"stacking";"modifier_refresh";"category";"dispellable"] (List.rev rest)
        let duration =
            match Map.tryFind "duration" opts with
            | None -> Permanent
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
                | "replace" -> Replace | "refresh_duration" -> RefreshDuration | "independent" -> Independent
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
                let key =
                    match stat key with
                    | Speed -> SpeedStat | Attack -> AttackStat | Defense -> DefenseStat
                    | Effectiveness -> EffectivenessStat | Resilience -> ResilienceStat
                    | _ -> fail key "Unsupported modifier stat"
                let modifierAmount =
                    match atom mode with
                    | "flat" -> Flat(Rational.ofDecimal(decimalNumber amount))
                    | "rate" -> Rate(ratio amount)
                    | _ -> fail mode "Expected flat or rate"
                let condition =
                    match atom predicate with
                    | "always" -> Always | "living_other_ally" -> HasLivingOtherAlly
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
        let plans = List.rev triggers |> List.map (trigger statuses Set.empty)
        let ids = List.map (fun (plan: Trigger) -> plan.Id) plans
        if List.distinct ids <> ids then fail n "Duplicate status trigger"
        { Policy =
            { StatusPolicy.create id with
                Duration = duration; StackPolicy = stacking; ModifierRefresh = refresh
                Category = category; Dispellable = dispellable; Modifiers = List.rev modifiers |> List.map modifier }
          Triggers = plans }

    let private definition statuses n id children =
        let declarations =
            children |> List.choose (fun item ->
                match parts item with
                | "skill", key::tail -> Some(atom key,key,tail)
                | "passive", [_] | "unlock", [_;_;_] | "stats", _ -> None
                | _ -> fail item "Expected skill, passive or unlock")
            |> unique "skill"
        if Map.isEmpty declarations then fail n "Unit requires a skill"
        let skills = declarations |> Map.keys |> Set.ofSeq
        let change item =
            match parts item with
            | "cooldown", [count] -> SetSkillCooldown(natural count)
            | "effect", [key;body] -> PutEffect(atom key,whole statuses skills body)
            | "disable", [key] -> RemoveEffect(atom key)
            | "trigger", _ -> PutTrigger(trigger statuses skills item)
            | "disable_trigger", [key] -> RemoveTrigger(atom key)
            | _ -> fail item "Unsupported skill change"
        let definitions =
            declarations |> Map.map (fun key items ->
                let mutable cooldown = None
                let mutable levels = []
                let mutable effects = []
                let mutable triggers = []
                for item in items do
                    match parts item with
                    | "level", ordinal::changes ->
                        let supplied = integer 2 Int32.MaxValue ordinal
                        if supplied <> levels.Length + 2 then fail ordinal "Levels must be contiguous starting at 2"
                        levels <- levels @ [List.map change changes]
                    | "cooldown",[count] when cooldown.IsNone -> cooldown <- Some(natural count)
                    | "effect",[id;body] -> effects <- effects @ [atom id,id,whole statuses skills body]
                    | "trigger", _ -> triggers <- triggers @ [trigger statuses skills item]
                    | _ -> fail item "Invalid or duplicate base skill field"
                unique "effect" effects |> ignore
                { Base = { Id = key; Cooldown = cooldown |> Option.defaultValue 0
                           Effects = effects |> List.map (fun (id,_,body) -> id,body); Triggers = triggers }
                  Levels = levels })
        let passives, unlocks =
            children |> List.fold (fun (passives,unlocks) item ->
                match parts item with
                | "passive",[body] -> trigger statuses skills body :: passives,unlocks
                | "unlock",[gate;key;body] ->
                    let rule =
                        match parts gate with
                        | "growth",[count] -> Growth(natural count)
                        | "equipment",[id] -> Equipment(atom id)
                        | _ -> fail gate "Unknown unlock condition"
                    passives,(rule,reference skills key,[change body])::unlocks
                | _ -> passives,unlocks) ([],[])
        let defaults =
            match children |> List.filter (fun row -> fst(parts row) = "stats") with
            | [] -> None
            | [item] ->
                let opts = byName ["speed";"max_hp";"attack";"defense"] (snd(parts item))
                let speed = decimalNumber (required item "speed" opts)
                if speed <= 0m then fail item "Speed must be positive"
                let read key = arg item key opts |> Option.map natural |> Option.defaultValue 0
                Some { Speed = speed; MaxHp = integer 1 Int32.MaxValue (required item "max_hp" opts)
                       Attack = read "attack"; Defense = read "defense" }
            | _ -> fail n "Duplicate base stats"
        { Id = id; Defaults = defaults; Skills = definitions; Passive = List.rev passives; Unlocks = List.rev unlocks }

    let private compile nodes =
        let pick name =
            nodes |> List.choose (fun n ->
                let kind,args = parts n
                if kind = name then Some(n,args) else None)
        let named name =
            pick name |> List.map (fun (n,args) ->
                match args with | id::tail -> atom id,id,(n,tail) | _ -> fail n "Missing identifier")
            |> unique name
        nodes |> List.iter (fun n ->
            if not (List.contains (fst(parts n)) ["status";"unit";"scenario"]) then fail n "Unsupported top-level form")
        let scenarios = pick "scenario"
        match scenarios with
        | [] -> Result.Error "Missing scenario"
        | (_,_)::(n,_)::_ -> fail n "Duplicate scenario"
        | [loc, children] ->
            let statusRows = named "status"
            let knownStatuses = statusRows |> Map.keys |> Set.ofSeq
            let statuses = statusRows |> Map.toList |> List.map (fun (id,(n,args)) -> status knownStatuses n id args)
            let definitions = named "unit" |> Map.map (fun id (n,args) -> definition knownStatuses n id args)
            let plain = children |> List.filter (fun n -> not (List.contains (fst(parts n)) ["fighter";"act"]))
            let opts = byName ["seed";"max_turns"] plain
            let seedArg = required loc "seed" opts
            let seed =
                match UInt64.TryParse(atom seedArg, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true,x -> x | _ -> fail seedArg "Invalid unsigned 64-bit seed"
            let maxTurns = integer 0 100000 (required loc "max_turns" opts)
            let units =
                children |> List.choose (fun n ->
                    match parts n with
                    | "fighter", id::definitionId::team::fields ->
                        let content =
                            Map.tryFind (atom definitionId) definitions
                            |> Option.defaultWith (fun () -> fail definitionId "Unknown unit definition")
                        let opts = byName ["speed";"max_hp";"hp";"attack";"defense";"gauge";"growth";"equipment";"levels";"effectiveness";"resilience";"immunity";"restriction";"critical_rate";"critical_damage";"penetration";"damage_increase";"damage_reduction";"critical_damage_reduction";"final_damage_increase";"final_damage_reduction";"element"] fields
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
                              Team = atom team; MaxHp = hp }
                        let levels =
                            args "levels" |> List.map (fun level ->
                                match parts level with
                                | key,[v] -> key,level,integer 1 Int32.MaxValue v
                                | _ -> fail level "Expected (SKILL LEVEL)") |> unique "level"
                        let immunity =
                            args "immunity" |> List.map (fun key ->
                                if atom key = "debuff" then DebuffImmunity
                                else ImmuneToEffect(StatusEffect(reference knownStatuses key))) |> Set.ofList
                        let element =
                            match stat "element" atom "neutral" with
                            | "neutral" -> Neutral | "fire" -> Fire | "water" -> Water | "earth" -> Earth
                            | "light" -> Light | "dark" -> Dark | _ -> fail n "Unknown element"
                        let damage =
                            { DamageStats.defaults with
                                CriticalRate = stat "critical_rate" ratio DamageStats.defaults.CriticalRate
                                CriticalDamage = stat "critical_damage" ratio DamageStats.defaults.CriticalDamage
                                Penetration = stat "penetration" ratio DamageStats.defaults.Penetration
                                DamageIncrease = stat "damage_increase" ratio DamageStats.defaults.DamageIncrease
                                DamageReduction = stat "damage_reduction" ratio DamageStats.defaults.DamageReduction
                                CriticalDamageReduction = stat "critical_damage_reduction" ratio DamageStats.defaults.CriticalDamageReduction
                                FinalDamageIncrease = stat "final_damage_increase" ratio DamageStats.defaults.FinalDamageIncrease
                                FinalDamageReduction = stat "final_damage_reduction" ratio DamageStats.defaults.FinalDamageReduction
                                Element = element }
                        let input =
                            { Participant = participant; InitialHp = stat "hp" (integer 1 hp) hp
                              Attack = stat "attack" natural (content.Defaults |> Option.map _.Attack |> Option.defaultValue 0)
                              Defense = stat "defense" natural (content.Defaults |> Option.map _.Defense |> Option.defaultValue 0)
                              Damage = damage
                              Application =
                                { ApplicationProfile.defaults with
                                    Effectiveness = stat "effectiveness" (decimalNumber >> Rational.ofDecimal) (Rational.ofInt 0)
                                    Resilience = stat "resilience" (decimalNumber >> Rational.ofDecimal) (Rational.ofInt 0)
                                    InnateImmunities = immunity
                                    Restrictions = args "restriction" |> List.map (reference knownStatuses >> StatusEffect) |> Set.ofList }
                              Growth = stat "growth" natural 0; Equipment = args "equipment" |> List.map atom |> Set.ofList; Levels = levels }
                        match Content.configure content input with
                        | Result.Ok unit -> Some(unitId,id,unit)
                        | Result.Error error -> fail n error
                    | "fighter", _ -> fail n "Expected fighter ID DEFINITION TEAM"
                    | _ -> None)
            if units.IsEmpty then fail loc "Scenario must contain a fighter"
            let byId = unique "fighter" units
            let known = byId |> Map.keys |> Set.ofSeq
            let actions =
                children |> List.choose (fun n ->
                    match parts n with
                    | "act", actor::skill::targets ->
                        let id = reference known actor
                        let key = reference (byId[id].Skills |> Map.keys |> Set.ofSeq) skill
                        let choices = List.map (reference known) targets
                        if List.distinct choices <> choices then fail n "Duplicate action target"
                        Some(id,{SkillId = key; Targets = choices})
                    | "act",_ -> fail n "Expected act ID SKILL [TARGETS]"
                    | _ -> None)
            Result.Ok { Seed = seed; MaxTurns = maxTurns; Units = units |> List.map (fun (_,_,u) -> u); Statuses = statuses; Actions = actions }

    let load file source =
        match runParserOnString document () file source with
        | Failure(message,error,_) ->
            Result.Error { File = file; Line = error.Position.Line; Column = error.Position.Column; Stage = "syntax"; Message = message }
        | Success(nodes,_,_) ->
            try
                compile nodes |> Result.mapError (fun message -> { File = file; Line = 1L; Column = 1L; Stage = "semantic"; Message = message })
            with Semantic(position,message) ->
                Result.Error { File = file; Line = position.Line; Column = position.Column; Stage = "semantic"; Message = message }
