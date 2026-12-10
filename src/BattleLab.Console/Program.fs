module BattleLab.ConsoleApp

open System
open System.Globalization
open System.Numerics
open BattleLab.Engine

let private culture = CultureInfo.InvariantCulture
let private decimalStyle = NumberStyles.AllowLeadingSign ||| NumberStyles.AllowDecimalPoint
let private defaultTurnCount = 8

let private example =
    [ { Id = "A"; Name = "A"; Speed = 200m; InitialGauge = 0m }
      { Id = "B"; Name = "B"; Speed = 150m; InitialGauge = 0m }
      { Id = "C"; Name = "C"; Speed = 100m; InitialGauge = 0m } ]

let private usage =
    "Usage: BattleLab.Console [--turns N] [--actor ID:NAME:SPEED:GAUGE]...\n"
    + "       BattleLab.Console --scenario FILE [CONTENT ...]\n"
    + "       BattleLab.Console --search MAX_DEPTH MAX_NODES|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --analyze CASE SUBJECT MAX_DEPTH MAX_NODES|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --analyze-window ACTOR WINDOW MAX_DEPTH MAX_NODES|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --sweep order|intervals MAX_INPUTS|unlimited MAX_DEPTH MAX_NODES|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --policy-sweep combo|s2-first|exhaustive MAX_INPUTS|unlimited MAX_DEPTH MAX_NODES|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --seed-study paths|single|coin SEEDS MAX_SEEDS|unlimited MAX_DEPTH MAX_NODES|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --seed-sweep SEEDS MAX_SEEDS|unlimited MAX_INPUTS|unlimited THRESHOLD MAX_DEPTH MAX_NODES|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --exact single|all ACTOR MAX_DEPTH MAX_ATTEMPTS|unlimited MAX_SPLITS|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --expectimax score|goal|ame ACTOR MAX_DEPTH MAX_ATTEMPTS|unlimited MAX_SPLITS|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --expectiminimax ACTOR MAX_TEAM MIN_TEAM MAX_DEPTH MAX_ATTEMPTS|unlimited MAX_SPLITS|unlimited FILE [CONTENT ...]\n"
    + "       BattleLab.Console --record-plan paths|decision|exact|seeds all|ACTOR PREFIX|all DEPTH FILE [CONTENT ...]\n"
    + "With no --actor arguments, runs the A/B/C example. Default turns: 8.\nUse --battle-demo, --status-demo, --damage-demo, --random-demo, --formula-demo, --application-demo or --modifier-demo to run an engine example."

let private tryParseExactDecimal (input: string) =
    match Decimal.TryParse(input, decimalStyle, culture) with
    | false, _ -> None
    | true, value ->
        // TryParse can round excess digits. Compare the normalized input to the stored value.
        let parts = input.TrimStart('+', '-').Split('.')
        let integral = parts[0].TrimStart('0')
        let fractional = if parts.Length = 2 then parts[1].TrimEnd('0') else ""
        let whole = if integral = "" then "0" else integral
        let magnitude = if fractional = "" then whole else $"{whole}.{fractional}"
        let normalized = if input[0] = '-' && magnitude <> "0" then "-" + magnitude else magnitude

        if value.ToString("0.############################", culture) = normalized then Some value else None

let private parseCombatant (input: string) =
    match input.Split(':', StringSplitOptions.TrimEntries) with
    | [| id; name; speedText; gaugeText |] ->
        match tryParseExactDecimal speedText, tryParseExactDecimal gaugeText with
        | Some speed, Some gauge ->
            Ok { Id = id; Name = name; Speed = speed; InitialGauge = gauge }
        | _ -> Error $"Invalid speed or gauge in --actor '{input}'. Use numbers exactly representable as .NET decimals, with a dot."
    | _ -> Error $"Invalid --actor '{input}'. Expected ID:NAME:SPEED:GAUGE."

let private parseArguments arguments =
    let rec parse turnCount combatants remaining =
        match remaining with
        | [] ->
            let scenario = if List.isEmpty combatants then example else List.rev combatants
            Ok(defaultArg turnCount defaultTurnCount, scenario)
        | "--turns" :: value :: rest ->
            if Option.isSome turnCount then
                Error "--turns can be specified once."
            else
                match Int32.TryParse(value, NumberStyles.Integer, culture) with
                | true, count -> parse (Some count) combatants rest
                | false, _ -> Error $"Invalid turn count '{value}'."
        | "--actor" :: input :: rest ->
            match parseCombatant input with
            | Ok combatant -> parse turnCount (combatant :: combatants) rest
            | Error message -> Error message
        | [ "--turns" ] -> Error "--turns requires a count."
        | [ "--actor" ] -> Error "--actor requires ID:NAME:SPEED:GAUGE."
        | argument :: _ -> Error $"Unknown argument '{argument}'."

    parse None [] arguments

let private formatError error =
    match error with
    | InvalidCombatantCount count -> $"Expected 1 to 8 combatants, received {count}."
    | MissingCombatantId position -> $"Combatant {position} needs a nonblank ID."
    | MissingCombatantName id -> $"Combatant '{id}' needs a nonblank name."
    | DuplicateCombatantId id -> $"Duplicate combatant ID '{id}'."
    | InvalidSpeed(id, speed) -> $"Combatant '{id}' needs a positive speed. Received {speed.ToString(culture)}."
    | InvalidInitialGauge(id, gauge) ->
        $"Combatant '{id}' needs a nonnegative gauge. Received {gauge.ToString(culture)}."
    | InvalidTurnCount count -> $"Expected a nonnegative turn count, received {count}."
    | NoReadyActor -> "No actor was ready after advancing time."

let private formatFixed places (value: Rational) =
    let scale = BigInteger.Pow(10I, places)
    let scaled = value.Numerator * scale
    let quotient, remainder = BigInteger.DivRem(scaled, value.Denominator)
    // All displayed times and gauges are nonnegative. Round halfway values up.
    let rounded = if remainder * 2I >= value.Denominator then quotient + 1I else quotient
    let whole, fractional = BigInteger.DivRem(rounded, scale)
    whole.ToString(culture) + "." + fractional.ToString(culture).PadLeft(places, '0')

let private printScenario (combatants: Combatant list) (turns: Turn list) =
    let formatGauges snapshots =
        snapshots
        |> List.map (fun snapshot -> $"{snapshot.CombatantId}={formatFixed 2 snapshot.Gauge}")
        |> String.concat ", "

    printfn "Model: continuous-time turn gauge hypothesis (unverified in OUTERPLANE)."
    printfn "\nScenario"

    for combatant in combatants do
        let speed = combatant.Speed.ToString(culture)
        let gauge = combatant.InitialGauge.ToString(culture)
        printfn "%s [%s]: Speed=%s, Gauge=%s" combatant.Name combatant.Id speed gauge

    printfn "\nTurn  Time        Elapsed     Actor | Before | After"

    for turn in turns do
        let actor = if turn.ActorName = turn.ActorId then turn.ActorId else $"{turn.ActorName} [{turn.ActorId}]"
        printfn "%4d  %-10s  %-10s  %s | %s | %s"
            turn.Number (formatFixed 4 turn.Time) (formatFixed 4 turn.Elapsed) actor
            (formatGauges turn.Before) (formatGauges turn.After)

    let order = turns |> List.map (fun turn -> turn.ActorId) |> String.concat " -> "
    printfn "\nTurn Order"
    printfn "%s" (if List.isEmpty turns then "(none)" else order)

let private runBattleDemo () =
    let openTarget = EffectAst.Target.create
    let participant id gauge =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }
          Team = if id = "ally" || id = "dray" then "ally" else "enemy"
          MaxHp = 10; BattleType = None }

    let enemies = [ "enemy-luna"; "enemy-2"; "enemy-3"; "enemy-4" ]
    let attack = { SkillId = "demo-aoe"; BurstLevel = 0; Targets = enemies }
    let pass = { SkillId = "pass"; BurstLevel = 0; Targets = [] }

    let enemyLuna = { openTarget EffectAst.Chosen with Limit = Some 1 }
    let effect =
        EffectAst.Sequence
            [ EffectAst.ForTargets(openTarget EffectAst.Enemies, EffectAst.DealCriticalDamage(EffectAst.number 1))
              EffectAst.ForTargets(openTarget EffectAst.Self,
                  EffectAst.ChangeGauge(EffectAst.Multiply(
                      EffectAst.DistinctHitCount EffectAst.PreviousEffect, EffectAst.number 25)))
              EffectAst.ForTargets(enemyLuna, EffectAst.ChangeGauge(EffectAst.number 50)) ]

    let drayEffect = EffectAst.ForTargets(openTarget EffectAst.Self, EffectAst.ChangeGauge(EffectAst.number 7))
    let dray =
        { EffectAst.Trigger.create "dray-critical-passive" EffectAst.OnAttackHit drayEffect with
            Source = EffectAst.OtherAlly
            Target = EffectAst.Enemy
            Condition = Some EffectAst.EventWasCritical
            Limit = EffectAst.Activation.perTurns 1 1
            Eligibility = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false; RequiresRevivalAllowed = false } }
    let triggers = TriggerEvaluator.compile [ "dray", dray ]

    let rules =
        { Choices = fun _ id -> if id = "ally" then [ attack ] else [ pass ]
          Effects = fun action ->
              if action.Choice = attack then EffectEvaluator.steps action effect else []
          ResolveTargets = fun _ action -> Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }

    let participants =
        [ participant "ally" 100m
          participant "dray" 0m
          participant "enemy-luna" 64m
          yield! enemies.Tail |> List.map (fun id -> participant id 0m) ]

    let result =
        Battle.initialize participants
        |> Result.bind (Battle.advanceWithTriggers rules triggers)
        |> Result.bind (function
            | AwaitAction decision ->
                printfn "Turn 1: %s, time %s, selected %s"
                    decision.Turn.ActorId (formatFixed 4 decision.State.Time) attack.SkillId
                Battle.resume attack decision
            | progress -> Ok progress)
        |> Result.bind (function
            | TurnCompleted(state, events, outcome) ->
                printfn "Processed hits: %d" (events |> List.sumBy (function Hit _ -> 1 | _ -> 0))
                let activations =
                    events |> List.sumBy (function
                        | ActionStarted action when action.Choice.SkillId = "dray-critical-passive" -> 1
                        | _ -> 0)
                printfn "Draykan critical passive activations: %d" activations
                for id in [ "ally"; "dray"; "enemy-luna" ] do
                    printfn "Settled gauge %s: %s%%" id (formatFixed 2 state.Units[id].Gauge)
                printfn "Outcome: %A" outcome
                Battle.advanceWithTriggers rules triggers state
            | progress -> Ok progress)

    match result with
    | Ok(AwaitAction next) ->
        printfn "Turn 2: %s, time %s" next.Turn.ActorId (formatFixed 4 next.State.Time)
        0
    | unexpected ->
        eprintfn "Unexpected demo result: %A" unexpected
        1

let private runStatusDemo () =
    let n = EffectAst.number
    let target = EffectAst.Target.create
    let apply source operation = EffectAst.ForTargets(target source, operation)
    let skill1 = { SkillId = "s1"; BurstLevel = 0; Targets = [ "enemy-low" ] }
    let skill2 = { SkillId = "s2"; BurstLevel = 0; Targets = [] }
    let pass = { SkillId = "pass"; BurstLevel = 0; Targets = [] }
    let highest = { target EffectAst.Enemies with RankBy = Some(EffectAst.Attack, EffectAst.Highest); Limit = Some 1 }
    let passive = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false; RequiresRevivalAllowed = false }

    let reaction =
        { EffectAst.Trigger.useSkill "mandala" EffectAst.OnTurnEnded "s1" KeepCooldown with
            Source = EffectAst.OtherAlly
            Targets = Some highest
            Eligibility = passive }

    let mandala: EffectAst.StatusDefinition =
        { Policy =
            { StatusPolicy.create "mandala" with
                Duration = OwnerTurnEnd 1
                DurationTick = SkipHolderGrantTurn
                StackPolicy = RefreshDuration
                Modifiers =
                    [ { Stat = SpeedStat; Amount = Rate(Rational.ofDecimal -0.9m); Condition = HasLivingOtherAlly } ] }
          Triggers = [ reaction ]; DamageRateModifiers = [] }

    let immortal: EffectAst.StatusDefinition =
        { Policy =
            { StatusPolicy.create "immortal" with
                Duration = OwnerTurnStart 1
                Interceptors = [ DamageInterceptor.incoming (RetainHp 1) ] }
          Triggers = []; DamageRateModifiers = [] }

    let effects =
        Map [
            "s1",
            EffectAst.Sequence [
                apply EffectAst.Chosen (EffectAst.DealDamage(n 10))
                EffectAst.When(EffectAst.HasStatus(EffectAst.EffectOwner, "mandala"),
                    apply EffectAst.Self (EffectAst.ChangeGauge(n 15))) ]
            "s2",
            EffectAst.Sequence [
                apply EffectAst.Self (EffectAst.ApplyDefined("mandala", n 0))
                apply EffectAst.Self (EffectAst.ApplyDefined("immortal", n 0)) ] ]

    let triggers = TriggerEvaluator.compileWithStatuses [ mandala; immortal ] []
    let rules =
        { Choices = fun _ id -> if id = "samjang" then [ skill1; skill2 ] else [ pass ]
          Effects = fun action ->
              Map.tryFind action.Choice.SkillId effects
              |> Option.map (EffectEvaluator.steps action)
              |> Option.defaultValue []
          ResolveTargets = fun _ action ->
              if action.Choice.SkillId = "s1" then Some skill1.Targets else Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }

    let participant id team =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = 0m }
          Team = team
          MaxHp = 100; BattleType = None }

    let ready actor (state: BattleState) =
        let units = state.Units |> Map.map (fun id unit ->
            { unit with Gauge = Rational.ofInt (if id = actor then 100 else 0) })
        { state with Units = units }

    let has id (state: BattleState) = Map.containsKey id state.Units["samjang"].Statuses

    let turn label actor choice state =
        Battle.advanceWithTriggers rules triggers (ready actor state)
        |> Result.bind (function
            | AwaitAction decision ->
                printfn "\n%s: start mandala=%b immortal=%b" label
                    (has "mandala" decision.State) (has "immortal" decision.State)
                Battle.resume choice decision
            | progress -> Ok progress)
        |> Result.map (function
            | TurnCompleted(next, events, outcome) ->
                for event in events do
                    match event with
                    | SkillUsed trace ->
                        let action = trace.Action
                        printfn "  SkillUsed %s %s %A targets=%s" action.ActorId action.Choice.SkillId action.Kind
                            (String.concat ", " action.Choice.Targets)
                    | EffectActivated trace -> printfn "  EffectActivated %s" trace.Action.Choice.SkillId
                    | StatusRemoved(_, id, _, Expired) -> printfn "  Expired %s" id
                    | _ -> ()
                let holder = next.Units["samjang"]
                printfn "  end mandala=%b speed=%s gauge=%s own-turns=%d" (has "mandala" next)
                    (formatFixed 2 (EffectiveStats.value next holder SpeedStat)) (formatFixed 2 holder.Gauge) holder.TurnsConsumed
                TurnCompleted(next, events, outcome)
            | other -> other)

    let continueWith next = function
        | TurnCompleted(state, _, _) -> next state
        | progress -> Ok progress

    let result =
        Battle.initializeWithAttack (Map [ "enemy-high", 30; "enemy-low", 10 ])
            [ participant "samjang" "red"; participant "ally" "red"
              participant "enemy-high" "blue"; participant "enemy-low" "blue" ]
        |> Result.bind (turn "Enter with S2" "samjang" skill2)
        |> Result.bind (continueWith (turn "Ally turn triggers S1" "ally" pass))

    match result with
    | Ok(TurnCompleted(shared, _, _)) ->
        let selected =
            turn "Select S1 on next owner turn" "samjang" skill1 shared
            |> Result.bind (continueWith (turn "Ally turn after expiration" "ally" pass))
        let refreshed = turn "Branch: refresh with S2" "samjang" skill2 shared
        match selected, refreshed with
        | Ok(TurnCompleted(ended, _, _)), Ok(TurnCompleted(renewed, _, _))
            when not (has "mandala" ended) && has "mandala" renewed -> 0
        | unexpected ->
            eprintfn "Unexpected status demo result: %A" unexpected
            1
    | unexpected ->
        eprintfn "Unexpected status demo result: %A" unexpected
        1

let private runDamageDemo () =
    let status id interceptors: EffectAst.StatusDefinition =
        { Policy = { StatusPolicy.create id with Interceptors = interceptors }; Triggers = []; DamageRateModifiers = [] }

    let shield = status "shield" [ DamageInterceptor.incoming AbsorbWithStatusValue ]
    let immortal = status "immortal" [ DamageInterceptor.incoming (RetainHp 1) ]
    let guard =
        status "guard"
            [ { DamageInterceptor.incoming (ShareDamage(Rational.ofDecimal 0.5m)) with Scope = OtherAllyIncoming } ]
    let healing =
        { EffectAst.Trigger.create "recovery" EffectAst.OnDeath
            (EffectAst.ForTargets(EffectAst.Target.create EffectAst.Allies, EffectAst.RestoreHp(EffectAst.number 20))) with
            Target = EffectAst.OtherAlly
            Eligibility = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false; RequiresRevivalAllowed = false }
            Limit = PerBattle 1 }
    let triggers = TriggerEvaluator.compileWithStatuses [ shield; immortal; guard ] [ "a", healing ]
    let participant id team hp =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = 0m }
          Team = team; MaxHp = hp; BattleType = None}
    let initial () =
        Battle.initialize
            [ participant "enemy" "blue" 1000; participant "a" "red" 1000; participant "b" "red" 1000
              participant "c" "red" 1000; participant "dray" "red" 100 ]

    let takeTurn skill operations (state: BattleState) =
        let choice = { SkillId = skill; BurstLevel = 0; Targets = [] }
        let units = state.Units |> Map.map (fun id unit ->
            { unit with Gauge = Rational.ofInt (if id = "enemy" then 100 else 0) })
        let rules =
            { Choices = fun _ _ -> [ choice ]
              Effects = fun _ -> [ fun _ _ -> operations ]
              ResolveTargets = fun _ action -> Some action.Choice.Targets
              OnEvent = fun _ _ _ -> [] }
        Battle.advanceWithTriggers rules triggers { state with Units = units }
        |> Result.bind (function
            | AwaitAction decision -> Battle.resume choice decision
            | progress -> Ok progress)

    let run label setup damage =
        printfn "\n%s" label
        let result =
            initial ()
            |> Result.bind (takeTurn "setup" setup)
            |> Result.bind (function
                | TurnCompleted(state, _, _) -> takeTurn "attack" damage state
                | progress -> Ok progress)
        match result with
        | Ok(TurnCompleted(state, events, _)) ->
            let mutable hits = 0
            for event in events do
                match event with
                | DamageResolved row ->
                    let context = row.Context
                    let parent = context.Transfer |> Option.map (fun transfer -> string transfer.ParentId.Index) |> Option.defaultValue "-"
                    printfn "#%d %s %A parent=%s request=%d shared=%d absorbed=%d limited=%d overkill=%d HP=%d->%d"
                        context.Id.Index context.TargetId context.Profile.Kind parent context.Requested
                        row.Shared row.Absorbed row.Limited row.Overkill row.HpBefore row.HpAfter
                | AttackHit _ -> hits <- hits + 1
                | ShieldAbsorbed(_, absorption) ->
                    printfn "  shield absorbed=%d remaining=%s" absorption.Amount (formatFixed 2 absorption.Remaining)
                | StatusRemoved(id, status, _, Depleted) -> printfn "  depleted %s on %s" status id
                | Died id -> printfn "  death settled: %s" id
                | Healed change -> printfn "  heal %s: %d->%d" change.TargetId change.Before change.After
                | _ -> ()
            printfn "Attack hits: %d; Draykan final HP: %d" hits state.Units["dray"].Hp
            true
        | unexpected ->
            eprintfn "Unexpected damage demo result: %A" unexpected
            false

    let grant holder id amount = ApplyDefinedStatus(holder, id, holder, Rational.ofInt amount)
    let area targets = targets |> List.map (fun id -> Strike(id, (if id = "dray" then 200 else 300), true))
    let protective =
        run "Shield and immortality" [ grant "a" "shield" 500; grant "dray" "immortal" 0 ]
            [ Strike("a", 700, false); Strike("dray", 150, false) ]
    let shareFirst =
        run "Area attack: Draykan hit last" [ grant "dray" "guard" 0 ] (area [ "a"; "b"; "c"; "dray" ])
    let directFirst =
        run "Area attack: Draykan hit first" [ grant "dray" "guard" 0 ] (area [ "dray"; "a"; "b"; "c" ])
    if protective && shareFirst && directFirst then 0 else 1

let private runRandomDemo () =
    let n = EffectAst.number
    let target = EffectAst.Target.create
    let apply source operation = EffectAst.ForTargets(target source, operation)
    let strike = { SkillId = "attack"; BurstLevel = 0; Targets = [ "e1" ] }
    let hold = { SkillId = "hold"; BurstLevel = 0; Targets = [] }
    let randomEnemy = { target EffectAst.Enemies with RandomOrder = true; Limit = Some 1 }
    let attack =
        EffectAst.Sequence
            [ EffectAst.ForTargets(randomEnemy, EffectAst.DealDamage(n 5))
              apply EffectAst.Chosen (EffectAst.DealDamage(n 5)) ]
    let counter =
        { EffectAst.Trigger.useSkill "counter-roll" EffectAst.OnAttackHit "counter" KeepCooldown with
            Kind = Counter
            Source = EffectAst.Enemy
            Target = EffectAst.Owner
            Probability = Some(EffectAst.percent 50m)
            Limit = PerBattle 1 }
    let triggers = TriggerEvaluator.compile [ "e1", counter; "e2", counter; "e3", counter ]
    let rules =
        { Choices = fun _ _ -> [ strike; hold ]
          Effects = fun action ->
              let payload =
                  match action.Choice.SkillId with
                  | "attack" -> attack
                  | "counter" -> apply EffectAst.Chosen (EffectAst.DealDamage(n 4))
                  | _ -> EffectAst.Sequence []
              EffectEvaluator.steps action payload
          ResolveTargets = fun _ _ -> Some [ "a" ]
          OnEvent = fun _ _ _ -> [] }
    let participant id team gauge =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }; Team = team; MaxHp = 100; BattleType = None}
    let start seed =
        Battle.initializeWithSeed seed
            [ participant "a" "red" 100m; participant "e1" "blue" 0m
              participant "e2" "blue" 0m; participant "e3" "blue" 0m ]
        |> Result.bind (Battle.advanceWithTriggers rules triggers)
    let report seed (state: BattleState) events =
        printfn "Seed=%d attacker HP=%d draws=%A" seed state.Units["a"].Hp state.Random.DrawCount
        for event in events do
            match event with
            | RandomDecision trace ->
                match trace.Outcome with
                | ChanceDecided(kind, roll) ->
                    printfn "  %A %s target=%A probability=%A/%A sample=%A success=%b draws=%A->%A"
                        kind trace.SourceId trace.TargetId roll.Probability.Numerator roll.Probability.Denominator
                        roll.Sample roll.Succeeded trace.DrawsBefore trace.DrawsAfter
                | TargetSelected(count, index) ->
                    printfn "  Selected %A from %d candidates at index %d, draws=%A->%A"
                        trace.TargetId count index trace.DrawsBefore trace.DrawsAfter
                | BuffSelected(count, index, instance) ->
                    printfn "  Selected buff instance %d from %d candidates at index %d, draws=%A->%A"
                        instance count index trace.DrawsBefore trace.DrawsAfter
            | SkillUsed trace when trace.Action.Kind = Counter -> printfn "  Counter by %s" trace.Action.ActorId
            | _ -> ()

    match start 0UL, start 2UL, start 0UL with
    | Ok(AwaitAction decision), Ok(AwaitAction otherSeed), Ok(AwaitAction sameSeed) ->
        match Battle.resume strike decision, Battle.resume hold decision, Battle.resume strike otherSeed with
        | Ok(TurnCompleted(first, events, outcome)), Ok(TurnCompleted(branch, _, _)),
          Ok(TurnCompleted(other, otherEvents, _)) ->
            let replays saved =
                match Battle.resume strike saved with
                | Ok(TurnCompleted(state, history, result)) -> (state, history, result) = (first, events, outcome)
                | _ -> false
            let same = replays sameSeed
            let isolated = replays decision
            report 0UL first events
            report 2UL other otherEvents
            printfn "Same seed and choice replay: %b" same
            printfn "Same decision replay after branching: %b" isolated
            printfn "Branch draw counts (attack, hold, original): %A, %A, %A"
                first.Random.DrawCount branch.Random.DrawCount decision.State.Random.DrawCount
            if same && isolated then 0 else 1
        | errors ->
            eprintfn "Unexpected random demo result: %A" errors
            1
    | errors ->
        eprintfn "Unexpected random demo start: %A" errors
        1

let private runFormulaDemo () =
    let participant id team gauge =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }
          Team = team
          MaxHp = 10000; BattleType = None }
    let r = Rational.ofDecimal
    let attacker = { DamageStats.defaults with Penetration = r 0.3m; CriticalDamage = r 2.5m; DamageIncrease = r 0.2m }
    let defender = { DamageStats.defaults with DamageReduction = r 0.3m; CriticalDamageReduction = r 0.5m }
    let choice = { SkillId = "sample"; BurstLevel = 0; Targets = [ "defender" ] }
    let formula =
        let openTarget = EffectAst.Target.create EffectAst.Chosen
        let scaling = EffectAst.StatOf(EffectAst.ActionActor, EffectAst.Attack)
        let operation =
            EffectAst.DealScaledDamage
                { Scaling = scaling; Multiplier = EffectAst.percent 150m; BaseBonus = None; Critical = AlwaysCritical }
        EffectAst.ForTargets(openTarget, operation)
    let rules =
        { Choices = fun _ _ -> [ choice ]
          Effects = fun action -> EffectEvaluator.steps action formula
          ResolveTargets = fun _ action -> Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }
    let result =
        Battle.initializeWithDamageStats 0UL (Map.ofList [ "attacker", 5000 ]) (Map.ofList [ "defender", 2000 ])
            (Map.ofList [ "attacker", attacker; "defender", defender ])
            [ participant "attacker" "red" 100m; participant "defender" "blue" 0m ]
        |> Result.bind (Battle.advance rules)
        |> Result.bind (function AwaitAction decision -> Battle.resume choice decision | progress -> Ok progress)
    match result with
    | Ok(TurnCompleted(state, events, _)) ->
        let show = formatFixed 4
        for event in events do
            match event with
            | RandomDecision { Outcome = ChanceDecided(CriticalHitChance id, roll) } ->
                printfn "Damage #%d critical=%b sample=%A" id.Index roll.Succeeded roll.Sample
            | DamageCalculated trace ->
                let row = trace.Calculation
                printfn "%s #%d %s -> %s" row.FormulaId trace.DamageId.Index trace.SourceId trace.TargetId
                printfn "  scaling=%s coefficient=%s bonus=%s base=%s"
                    (show row.Input.ScalingStat) (show row.Input.SkillMultiplier) (show row.Input.BaseBonus) (show row.BaseDamage)
                printfn "  additive=%s -> %s floorApplied=%b" (show row.DamageMultiplierBeforeFloor) (show row.DamageMultiplier) row.FloorApplied
                printfn "  penetration=%s effectiveDefense=%s defenseMultiplier=%s (%A/%A)"
                    (show row.EffectivePenetration) (show row.EffectiveDefense) (show row.DefenseMultiplier)
                    row.DefenseMultiplier.Numerator row.DefenseMultiplier.Denominator
                printfn "  elementMultiplier=%s finalMultiplier=%s exact=%s requested=%d"
                    (show row.ElementMultiplier) (show row.FinalMultiplier) (show row.ExactDamage) row.RequestedDamage
            | DamageResolved row ->
                printfn "  Interceptor result #%d HP=%d->%d" row.Context.Id.Index row.HpBefore row.HpAfter
            | _ -> ()
        printfn "Random draws: %A; defender HP: %d" state.Random.DrawCount state.Units["defender"].Hp
        0
    | unexpected ->
        eprintfn "Unexpected formula demo result: %A" unexpected
        1

let private runApplicationDemo () =
    let participant id team gauge =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }
          Team = team
          MaxHp = 100; BattleType = None }
    let status: EffectAst.StatusDefinition =
        { Policy = { StatusPolicy.create "mark" with Category = Debuff }
          Triggers = []; DamageRateModifiers = [] }
    let triggers = TriggerEvaluator.compileWithStatuses [ status ] []
    let choice = { SkillId = "cast"; BurstLevel = 0; Targets = [ "target" ] }
    let kind = StatusEffect "mark"

    let evaluate label immune ignoresImmunity ignoresResistance expected =
        let targetProfile =
            { ApplicationProfile.defaults with
                Resilience = Rational.ofInt 100
                InnateImmunities = if immune then Set.singleton DebuffImmunity else Set.empty }
        let policy =
            { EffectAst.ApplicationPolicy.create kind with
                Activation = Some(EffectAst.percent 100m)
                ResistanceBonus = if ignoresResistance then None else Some(EffectAst.number 0)
                IgnoreImmunity = ignoresImmunity }
        let payload =
            EffectAst.Execute(EffectAst.ApplyDefined("mark", EffectAst.number 0))
        let effect = EffectAst.ForEachTarget(EffectAst.Target.create EffectAst.Chosen, EffectAst.Attempt(policy, payload))
        let rules =
            { Choices = fun _ _ -> [ choice ]
              Effects = fun action -> EffectEvaluator.steps action effect
              ResolveTargets = fun _ action -> Some action.Choice.Targets
              OnEvent = fun _ _ _ -> [] }

        let result =
            Battle.initializeWithApplicationStats 0UL Map.empty Map.empty Map.empty
                (Map.ofList [ "target", targetProfile ])
                [ participant "caster" "red" 100m; participant "target" "blue" 0m ]
            |> Result.bind (Battle.advanceWithTriggers rules triggers)
            |> Result.bind (function AwaitAction decision -> Battle.resume choice decision | progress -> Ok progress)

        match result with
        | Ok(TurnCompleted(state, events, _)) ->
            let applied = Map.containsKey "mark" state.Units["target"].Statuses
            let showRate rate = rate |> Option.map (formatFixed 2) |> Option.defaultValue "-"
            let checks = events |> List.choose (function EffectApplicationChecked check -> Some check | _ -> None)
            for check in checks do
                printfn "%s: %A activation=%s resistancePass=%s applied=%b draws=%A"
                    label check.Result (showRate check.ActivationRate) (showRate check.ResistancePassRate) applied state.Random.DrawCount
            List.map _.Result checks = [ expected ] && applied = (expected = PassedApplication)
        | unexpected ->
            eprintfn "Unexpected application demo result: %A" unexpected
            false

    let results =
        [ evaluate "Resilience" false false false ResistedApplication
          evaluate "Debuff immunity" true false false ImmuneApplication
          evaluate "Ignore resilience" false false true PassedApplication
          evaluate "Ignore immunity" true true false ResistedApplication
          evaluate "Ignore both" true true true PassedApplication ]

    if List.forall id results then 0 else 1

let private runModifierDemo () =
    let participant id team speed =
        { Combatant = { Id = id; Name = id; Speed = speed; InitialGauge = 0m }
          Team = team
          MaxHp = 100; BattleType = None }
    let field: EffectAst.StatusDefinition =
        { Policy =
            { StatusPolicy.create "demo-field" with
                Duration = OwnerTurnEnd 2
                StackPolicy = RefreshDuration
                ModifierRefresh = RecheckApplicationConditions
                Modifiers =
                    [ { Stat = SpeedStat
                        Amount = Rate(Rational.ofDecimal -0.9m)
                        Condition = OnApplication HasLivingOtherAlly } ] }
          Triggers = []; DamageRateModifiers = [] }
    let triggers = TriggerEvaluator.compileWithStatuses [ field ] []
    let r = Rational.ofInt
    let grant = ApplyDefinedStatus("holder", field.Policy.Id, "holder", r 0)
    let choice = { SkillId = "setup"; BurstLevel = 0; Targets = [] }
    let stage label commands (state: BattleState) =
        let rules =
            { Choices = fun _ _ -> [ choice ]
              Effects = fun _ -> [ fun _ _ -> commands ]
              ResolveTargets = fun _ action -> Some action.Choice.Targets
              OnEvent = fun _ _ _ -> [] }
        let units = state.Units |> Map.map (fun id unit -> { unit with Gauge = if id = "driver" then r 100 else r 0 })
        { state with Units = units }
        |> Battle.advanceWithTriggers rules triggers
        |> Result.bind (function AwaitAction decision -> Battle.resume choice decision | progress -> Ok progress)
        |> Result.map (function
            | TurnCompleted(after, _, _) ->
                let speed = EffectiveStats.value after after.Units["holder"] SpeedStat
                printfn "%s: speed=%s" label (formatFixed 0 speed)
                after, speed
            | unexpected -> failwithf "Unexpected modifier demo progress: %A" unexpected)

    let result =
        Battle.initialize [ participant "holder" "red" 200m; participant "ally" "red" 25m; participant "driver" "blue" 100m ]
        |> Result.bind (stage "Applied with an ally" [ grant ])
        |> Result.bind (fun (state, applied) ->
            stage "After ally death" [ Damage("ally", 100) ] state
            |> Result.map (fun (next, retained) -> next, applied, retained))
        |> Result.bind (fun (state, applied, retained) ->
            stage "Reapplied while alone" [ grant ] state
            |> Result.map (fun (_, reapplied) -> applied, retained, reapplied))
    match result with
    | Ok speeds when speeds = (r 20, r 20, r 200) -> 0
    | unexpected ->
        eprintfn "Unexpected modifier demo result: %A" unexpected
        1

let private withScenario paths run =
    try
        let documents = paths |> List.map (fun path -> path, System.IO.File.ReadAllText path)
        match BattleLab.Dsl.Dsl.loadMany documents with
        | Error error ->
            eprintfn "%s:%d:%d %s: %s" error.File error.Line error.Column error.Stage error.Message
            2
        | Ok scenario -> run scenario
    with
    | :? System.IO.IOException as error -> eprintfn "%s" error.Message; 2
    | :? System.UnauthorizedAccessException as error -> eprintfn "%s" error.Message; 2

let private runScenario paths =
    withScenario paths (fun scenario ->
        match BattleLab.Content.Scenario.run scenario with
        | Error message -> eprintfn "Scenario error: %s" message; 1
        | Ok result ->
            for battleEvent in result.Events do printfn "%A" battleEvent
            for id in result.State.Order do printfn "%s HP=%d" id result.State.Units[id].Hp
            printfn "Outcome: %A" result.Outcome
            0)

let private parseCount (input: string) =
    match Int32.TryParse(input, NumberStyles.None, culture) with
    | true, value -> Some value
    | _ -> None

let private parseCap input =
    if input = "unlimited" then Some None else parseCount input |> Option.filter ((<) 0) |> Option.map Some

let private parseSeeds (input: string) =
    let parse (value: string) =
        match UInt64.TryParse(value, NumberStyles.None, culture) with
        | true, seed -> Some seed
        | _ -> None
    match input.Split(':') with
    | [|"list"; values|] ->
        let seeds = values.Split(',') |> Array.map parse
        if seeds |> Array.forall Option.isSome then
            seeds |> Array.choose id |> Array.toList |> BattleLab.Content.SeedSet.Explicit |> Some
        else None
    | [|kind; start; count|] ->
        match kind, parse start, parseCount count with
        | "consecutive", Some seed, Some size -> Some(BattleLab.Content.SeedSet.Consecutive(seed, size))
        | "generated", Some seed, Some size -> Some(BattleLab.Content.SeedSet.Generated(seed, size))
        | _ -> None
    | _ -> None

let private withLimits depthArg nodesArg run =
    match parseCount depthArg, parseCap nodesArg with
    | Some depth, Some maxNodes ->
        let limits: BattleLab.Content.SearchLimits = { MaxDepth = depth; MaxNodes = maxNodes }
        run limits
    | _ -> eprintfn "%s" usage; 2

let private withSearch depthArg nodesArg paths run =
    withLimits depthArg nodesArg (fun limits ->
        withScenario paths (fun scenario ->
            match BattleLab.Content.Scenario.prepare scenario with
            | Error message -> eprintfn "Scenario error: %s" message; 1
            | Ok simulation ->
                run scenario.Seed limits simulation))

let private parseWindow (text: string) =
    let empty: BattleLab.Content.SearchWindow = { ThroughTime = None; StopAt = [] }
    let add (window: BattleLab.Content.SearchWindow) input =
        let addBoundary boundary = Some { window with StopAt = boundary :: window.StopAt }
        let count value create = parseCount value |> Option.bind (int64 >> create >> addBoundary)
        match input with
        | [|"time"; value|] when window.ThroughTime.IsNone ->
            tryParseExactDecimal value |> Option.filter (fun time -> time >= 0m)
            |> Option.map (fun time -> { window with ThroughTime = Some(Rational.ofDecimal time) })
        | [|"turns"; value|] -> count value BattleLab.Content.WindowBoundary.TotalTurns
        | [|"unit"; id; value|] -> count value (fun n -> BattleLab.Content.WindowBoundary.UnitTurns(id,n))
        | [|"team"; team; value|] -> count value (fun n -> BattleLab.Content.WindowBoundary.TeamTurns(team,n))
        | [|"battle"|] -> addBoundary BattleLab.Content.WindowBoundary.BattleEnd
        | [|"selected"; id|] ->
            addBoundary (BattleLab.Content.WindowBoundary.Event(function
                | SkillUsed trace -> trace.Action.Kind = Selected && trace.Action.ActorId = id
                | _ -> false))
        | _ -> None
    text.Split(',')
    |> Array.fold (fun state item -> state |> Option.bind (fun window -> add window (item.Split(':')))) (Some empty)

let private runSearch depthArg nodesArg paths =
    withSearch depthArg nodesArg paths (fun _ limits simulation ->
        match BattleLab.Content.Search.run limits simulation with
        | Error error -> eprintfn "Search error: %A" error; 1
        | Ok result ->
            for path in result.Paths do
                printfn "Path (%d choices, %A)" path.ChoicesConsumed path.End
                if path.DamageCoverage.UnquantifiedContacts > 0 then
                    printfn "  Damage coverage: %d unquantified contacts, %d modeled HP lost"
                        path.DamageCoverage.UnquantifiedContacts path.DamageCoverage.ModeledHpLost
                for step in path.Actions do
                    printfn "  %s %s burst=%d targets=%A" step.ActorId step.Choice.SkillId step.Choice.BurstLevel step.Choice.Targets
                printfn "%A" path.FinalState
            printfn "Nodes=%d Paths=%d MaxDepth=%d ElapsedMs=%.3f NodeLimitReached=%b"
                result.VisitedNodes result.CompletedPaths result.MaxDepthReached
                result.Elapsed.TotalMilliseconds result.NodeLimitReached
            if result.NodeLimitReached then 3 else 0)

let private runRuntime () =
    let utf8 = System.Text.UTF8Encoding(false)
    Console.InputEncoding <- utf8
    Console.OutputEncoding <- utf8
    let session = BattleLab.Runtime.RuntimeSession()
    let mutable line = Console.ReadLine()
    while not (isNull line) do
        printfn "%s" (session.Handle line)
        line <- Console.ReadLine()
    0

[<EntryPoint>]
let main args =
    match Array.toList args with
    | ["--runtime-jsonl"] -> runRuntime ()
    | "--scenario" :: path :: content -> runScenario (path :: content)
    | "--search" :: depth :: nodes :: path :: content -> runSearch depth nodes (path :: content)
    | "--analyze" :: name :: subject :: depth :: nodes :: path :: content ->
        withSearch depth nodes (path :: content) (BattleLab.ConsoleAnalysisExamples.run name subject)
    | "--analyze-window" :: subject :: window :: depth :: nodes :: path :: content ->
        match parseWindow window with
        | Some parsed -> withSearch depth nodes (path :: content) (BattleLab.ConsoleAnalysisExamples.runWindow subject parsed)
        | None -> eprintfn "Expected comma-separated time:T, turns:N, unit:ID:N, team:ID:N, selected:ID or battle."; 2
    | "--sweep" :: name :: inputs :: depth :: nodes :: path :: content ->
        match name, parseCap inputs with
        | "order", Some cap ->
            withLimits depth nodes (fun limits -> withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runOrderSweep limits cap))
        | "intervals", Some None ->
            withLimits depth nodes (fun limits -> withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runIntervalSweep limits))
        | _ -> eprintfn "%s" usage; 2
    | "--policy-sweep" :: strategy :: inputs :: depth :: nodes :: path :: content
        when List.contains strategy ["combo"; "s2-first"; "exhaustive"] ->
        match parseCap inputs with
        | Some cap ->
            withLimits depth nodes (fun limits ->
                withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runPolicySweep strategy limits cap))
        | None -> eprintfn "%s" usage; 2
    | "--seed-study" :: mode :: seeds :: seedCap :: depth :: nodes :: path :: content
        when List.contains mode ["paths"; "single"; "coin"] ->
        match parseSeeds seeds, parseCap seedCap with
        | Some set, Some cap ->
            withLimits depth nodes (fun limits ->
                withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runSeedStudy mode set cap limits))
        | _ -> eprintfn "%s" usage; 2
    | "--seed-sweep" :: seeds :: seedCap :: inputs :: threshold :: depth :: nodes :: path :: content ->
        match parseSeeds seeds, parseCap seedCap, parseCap inputs, tryParseExactDecimal threshold with
        | Some set, Some cap, Some maxInputs, Some rate ->
            withLimits depth nodes (fun limits ->
                withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runSeedSweep set cap maxInputs (float rate) limits))
        | _ -> eprintfn "%s" usage; 2
    | "--exact" :: mode :: actor :: depth :: attempts :: splits :: path :: content when List.contains mode ["single"; "all"] ->
        let splitCap = if splits = "unlimited" then Some None else parseCount splits |> Option.map Some
        match parseCount depth, parseCap attempts, splitCap with
        | Some maxDepth, Some attempts, Some splits ->
            let limits: BattleLab.Content.SearchLimits = { MaxDepth = maxDepth; MaxNodes = None }
            withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runExact mode actor attempts splits limits)
        | _ -> eprintfn "%s" usage; 2
    | "--expectimax" :: mode :: actor :: depth :: attempts :: splits :: path :: content when List.contains mode ["score"; "goal"; "ame"] ->
        let splitCap = if splits = "unlimited" then Some None else parseCount splits |> Option.map Some
        match parseCount depth, parseCap attempts, splitCap with
        | Some maxDepth, Some attempts, Some splits ->
            let limits: BattleLab.Content.SearchLimits = { MaxDepth = maxDepth; MaxNodes = None }
            withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runExpectimax mode actor attempts splits limits)
        | _ -> eprintfn "%s" usage; 2
    | "--record-plan" :: mode :: scope :: prefix :: depth :: path :: content
        when List.contains mode ["paths"; "decision"; "exact"; "seeds"] ->
        match (if prefix = "all" then Some None else parseCount prefix |> Option.map Some), parseCount depth with
        | Some prefix, Some depth -> withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runRecordedPlan mode scope prefix depth)
        | _ -> eprintfn "%s" usage; 2
    | "--expectiminimax" :: actor :: attack :: defense :: depth :: attempts :: splits :: path :: content ->
        let splitCap = if splits = "unlimited" then Some None else parseCount splits |> Option.map Some
        match parseCount depth, parseCap attempts, splitCap with
        | Some maxDepth, Some attempts, Some splits ->
            let limits: BattleLab.Content.SearchLimits = { MaxDepth = maxDepth; MaxNodes = None }
            withScenario (path :: content) (BattleLab.ConsoleAnalysisExamples.runExpectiminimax actor attack defense attempts splits limits)
        | _ -> eprintfn "%s" usage; 2
    | [ "--battle-demo" ] -> runBattleDemo ()
    | [ "--status-demo" ] -> runStatusDemo ()
    | [ "--damage-demo" ] -> runDamageDemo ()
    | [ "--random-demo" ] -> runRandomDemo ()
    | [ "--formula-demo" ] -> runFormulaDemo ()
    | [ "--application-demo" ] -> runApplicationDemo ()
    | [ "--modifier-demo" ] -> runModifierDemo ()
    | [ "--help" ] | [ "-h" ] ->
        printfn "%s" usage
        0
    | arguments ->
        match parseArguments arguments with
        | Error message ->
            eprintfn "%s\n%s" message usage
            2
        | Ok(count, combatants) ->
            match TurnSimulator.simulate count combatants with
            | Ok turns ->
                printScenario combatants turns
                0
            | Error error ->
                eprintfn "%s" (formatError error)
                if error = NoReadyActor then 1 else 2
