module BattleLab.Engine.Tests.SkillInvocationTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private ok = function Ok value -> value | Error error -> failwithf "%A" error
let private r = Rational.ofInt
let private apply source op = ForTargets(Target.create source, op)
let private passive = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false; RequiresRevivalAllowed = false }
let private strict = { Life = LivingOnly; RequiresAction = true; RequiresCooldown = true; RequiresRevivalAllowed = false }
let private choice id targets = { SkillId = id; BurstLevel = 0; Targets = targets }
let private pass = choice "pass" []
let private skill1 = choice "s1" [ "low" ]
let private skill2 = choice "s2" []

let private initial () =
    let unit id team =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = 0m }; Team = team; MaxHp = 100; BattleType = None}
    Battle.initializeWithAttack (Map [ "high", 30; "low", 10; "dead", 200 ])
        [ unit "m" "red"; unit "ally" "red"; unit "high" "blue"; unit "low" "blue"; unit "dead" "blue" ] |> ok

let private ready actor (state: BattleState) =
    let units = state.Units |> Map.map (fun id unit -> { unit with Gauge = r (if id = actor then 100 else 0) })
    { state with Units = units }

let private start actor rules triggers state =
    match Battle.advanceWithTriggers rules triggers (ready actor state) |> ok with
    | AwaitAction decision -> decision
    | other -> failwithf "Expected decision, got %A" other

let private endTurn = function
    | TurnCompleted(state, events, _) -> state, events
    | other -> failwithf "Expected completed turn, got %A" other

let private resume choice decision = Battle.resume choice decision |> ok |> endTurn
let private skills events = events |> List.choose (function SkillUsed trace -> Some trace.Action | _ -> None)

[<Test>]
let ``invocations use skill defaults or an override and do not consume the performer's turn`` () =
    let call = choice "call" []
    let effect =
        Sequence [
            apply OtherAllies (InvokeSkill("s1", None, strict))
            apply OtherAllies (InvokeSkill("s1", Some(Target.create Self), strict))
        ]
    let rules =
        { Choices = fun _ _ -> [ call ]
          Effects = fun action ->
              if action.Choice.SkillId = "call" then EffectEvaluator.steps action effect
              else EffectEvaluator.steps action (apply Chosen (DealDamage(number 4)))
          ResolveTargets = fun _ action -> if action.Choice.SkillId = "s1" then Some [ "high" ] else None
          OnEvent = fun _ _ _ -> [] }
    let state, events = initial () |> start "m" rules (TriggerEvaluator.compile []) |> resume call
    eq [ "m", Selected, []; "ally", Invoked, [ "high" ]; "ally", Invoked, [ "m" ] ]
        (skills events |> List.map (fun action -> action.ActorId, action.Kind, action.Choice.Targets))
    eq (96,96) (state.Units["high"].Hp,state.Units["m"].Hp)
    eq (0L,1L,None) (state.Units["ally"].TurnsConsumed,state.TurnsConsumed,state.ExtraTurn)

[<TestCase(true,false)>]
[<TestCase(false,true)>]
let ``action and cooldown policies are evaluated independently at the invocation boundary`` requiresAction requiresCooldown =
    let call = choice "call" []
    let eligibility = { Life = LivingOnly; RequiresAction = requiresAction; RequiresCooldown = requiresCooldown; RequiresRevivalAllowed = false }
    let ability = apply OtherAllies (InvokeSkill("s1", None, eligibility))
    let state = initial ()
    let ally = state.Units["ally"]
    let condition =
        if requiresAction then
            { ally with Statuses = Map [ "stun", [ StatusInstance.legacy -1L "m" "ally" "stun"
                                                        { RemainingTurns = 1; BlocksAction = true; TurnStartDamage = 0 } ] ] }
        else { ally with Cooldowns = Map [ "s1", 2 ] }
    let initial = { state with Units = Map.add "ally" condition state.Units }
    let rules =
        { Choices = fun _ _ -> [ call ]
          Effects = fun action -> EffectEvaluator.steps action (if action.Choice = call then ability else Sequence [])
          ResolveTargets = fun _ _ -> Some [ "high" ]
          OnEvent = fun _ _ _ -> [] }
    let _, events = initial |> start "m" rules (TriggerEvaluator.compile []) |> resume call
    eq [ "call" ] (skills events |> List.map (fun action -> action.Choice.SkillId))
    eq [ Invoked ] (events |> List.choose (function ActionCancelled action -> Some action.Kind | _ -> None))

[<Test>]
let ``non-consuming invocation chains retain the shared execution limit`` () =
    let call = choice "loop" []
    let rules =
        { Choices = fun _ _ -> [ call ]
          Effects = fun action -> EffectEvaluator.steps action (apply Self (InvokeSkill("loop", None, passive)))
          ResolveTargets = fun _ _ -> Some []
          OnEvent = fun _ _ _ -> [] }
    let decision = initial () |> start "m" rules (TriggerEvaluator.compile [])
    eq (Error(PendingActionLimitExceeded(decision.Turn, 1024))) (Battle.resume call decision)

[<Test>]
let ``Mandala calls shared S1 and stays through the next owner choice with an independent immortality`` () =
    let highest = { Target.create Enemies with RankBy = Some(Attack, Highest); Limit = Some 1 }
    let mandala =
        { Policy =
            { StatusPolicy.create "mandala" with
                Duration = OwnerTurnEnd 1
                DurationTick = SkipHolderGrantTurn
                StackPolicy = RefreshDuration }
          Triggers = [
            { Trigger.useSkill "mandala" OnTurnEnded "s1" KeepCooldown with
                Source = OtherAlly; Targets = Some highest; Eligibility = passive } ]
          DamageRateModifiers = [] }
    let immortal =
        { Policy =
            { StatusPolicy.create "immortal" with
                Duration = OwnerTurnEnd 1
                DurationTick = SkipHolderGrantTurn
                StackPolicy = RefreshDuration
                Interceptors = [ DamageInterceptor.incoming (RetainHp 1) ] }
          Triggers = []; DamageRateModifiers = [] }
    let skillWatcher =
        { Trigger.create "s1-observed" OnSkillUsed (apply Self (ChangeGauge(number 2))) with
            Condition = Some(EventSkillIs "s1"); Source = Owner; Eligibility = passive }
    let triggers = TriggerEvaluator.compileWithStatuses [ mandala; immortal ] [ "m", skillWatcher ]
    let s1 =
        Sequence [ apply Chosen (DealDamage(number 10))
                   When(HasStatus(EffectOwner, "mandala"), apply Self (ChangeGauge(number 15))) ]
    let s2 =
        Sequence [ apply Self (ApplyDefined("mandala", number 0)); apply Self (ApplyDefined("immortal", number 0)) ]
    let rules =
        { Choices = fun _ id -> if id = "m" then [ skill1; skill2 ] else [ pass ]
          Effects = fun action ->
              let effect = match action.Choice.SkillId with "s1" -> s1 | "s2" -> s2 | _ -> Sequence []
              EffectEvaluator.steps action effect
          ResolveTargets = fun _ action -> if action.Choice.SkillId = "s1" then Some skill1.Targets else Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }
    let state = initial ()
    let state = { state with Units = state.Units |> Map.add "dead" { state.Units["dead"] with Hp = 0; IsDead = true } }
    let cast actor selected = start actor rules triggers >> resume selected
    let has status (state: BattleState) = Map.containsKey status state.Units["m"].Statuses
    let entered, enter = cast "m" skill2 state
    eq [ "s2" ] (skills enter |> List.map (fun action -> action.Choice.SkillId))
    eq (Some 1) entered.Units["m"].Statuses["mandala"].Head.RemainingTurns
    let invoked, allyEvents = cast "ally" pass entered
    eq [ "pass", Selected, []; "s1", Reaction, [ "high" ] ]
        (skills allyEvents |> List.map (fun action -> action.Choice.SkillId, action.Kind, action.Choice.Targets))
    eq (90,100) (invoked.Units["high"].Hp,invoked.Units["low"].Hp)
    eq (r 17,1L,None) (invoked.Units["m"].Gauge,invoked.Units["m"].TurnsConsumed,invoked.ExtraTurn)
    eq [ "s1-observed" ] (allyEvents |> List.choose (function
        | EffectActivated trace -> Some trace.Action.Choice.SkillId
        | _ -> None))
    let decision = start "m" rules triggers invoked
    eq (true,true) (has "mandala" decision.State,has "immortal" decision.State)
    let expired, events = resume skill1 decision
    eq false (has "immortal" expired)
    eq ([ "s1" ], r 17, 90, false)
        (skills events |> List.map (fun action -> action.Choice.SkillId), expired.Units["m"].Gauge, expired.Units["low"].Hp, has "mandala" expired)
    let _, laterEvents = cast "ally" pass expired
    eq [ "pass" ] (skills laterEvents |> List.map (fun action -> action.Choice.SkillId))
    let renewed, renewedEvents = resume skill2 decision
    eq (true,true) (has "mandala" renewed,has "immortal" renewed)
    eq (Some 1) renewed.Units["m"].Statuses["immortal"].Head.RemainingTurns
    eq (Some 1) renewed.Units["m"].Statuses["mandala"].Head.RemainingTurns
    eq true (renewedEvents |> List.exists (function StatusRefreshed("m","mandala",before,after) -> before.InstanceId = after.InstanceId | _ -> false))

[<TestCase(false)>]
[<TestCase(true)>]
let ``grant turn exemption distinguishes other turns and the independent extra turn`` onOtherTurn =
    let status =
        { Policy =
            { StatusPolicy.create "short" with
                Duration = OwnerTurnEnd 1
                DurationTick = SkipHolderGrantTurn }
          Triggers = []; DamageRateModifiers = [] }
    let triggers = TriggerEvaluator.compileWithStatuses [ status ] []
    let grant = choice "grant" []
    let rules =
        { Choices = fun _ _ -> [ grant ]
          Effects = fun _ -> [ fun _ _ -> [ ApplyDefinedStatus("m","short","ally",r 0); GrantExtraTurn "m" ] ]
          ResolveTargets = fun _ _ -> Some []
          OnEvent = fun _ _ _ -> [] }
    let actor = if onOtherTurn then "ally" else "m"
    let granted, _ = initial () |> start actor rules triggers |> resume grant
    eq (if onOtherTurn then None else Some 1L) granted.Units["m"].Statuses["short"].Head.LastGrantedOnHolderTurn
    let resumed, events = granted |> start "m" { rules with Effects = fun _ -> [] } triggers |> resume grant
    eq true (events |> List.exists (function TurnAcquired { ActorId = "m"; Source = Extra } -> true | _ -> false))
    eq false (Map.containsKey "short" resumed.Units["m"].Statuses)

[<Test>]
let ``a skill and an independent reaction sharing an ID use distinct events and predicates`` () =
    let ownGauge amount = apply Self (ChangeGauge(number amount))
    let effect =
        { Trigger.create "ping" OnSkillUsed
            (When(Not(SkillIs "ping"), ownGauge 3)) with
            Source = OtherAlly; Condition = Some(EventSkillIs "pass"); Eligibility = passive }
    let direct =
        { Trigger.useSkill "direct" OnSkillUsed "ping" FromSkillEffect with
            Source = OtherAlly; Condition = Some(EventSkillIs "pass"); Eligibility = passive }
    let observer =
        { Trigger.create "see-skill" OnActionStarted (ownGauge 2) with
            Condition = Some(And(EventSkillIs "ping", EventActionKindIs Reaction)); Eligibility = passive }
    let triggers = TriggerEvaluator.compile [ "ally", effect; "ally", direct; "m", observer ]
    let rules =
        { Choices = fun _ _ -> [ pass ]
          Effects = fun action ->
              EffectEvaluator.steps action (When(SkillIs "ping", ownGauge 5))
          ResolveTargets = fun _ action -> Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }
    let initial = initial ()
    let ally = { initial.Units["ally"] with Cooldowns = Map [ "ping", 2 ] }
    let state = { initial with Units = Map.add "ally" ally initial.Units }
    let final, events = state |> start "m" rules triggers |> resume pass
    eq [ "pass", Selected; "ping", Reaction ]
        (skills events |> List.map (fun action -> action.Choice.SkillId, action.Kind))
    eq [ "ping", Reaction; "see-skill", Reaction ]
        (events |> List.choose (function EffectActivated trace -> Some(trace.Action.Choice.SkillId, trace.Action.Kind) | _ -> None))
    eq (r 8, r 2) (final.Units["ally"].Gauge, final.Units["m"].Gauge)
    eq (1L, 0L, None) (final.TurnsConsumed, final.Units["ally"].TurnsConsumed, final.ExtraTurn)

[<TestCase(true,2,0,2,false)>]
[<TestCase(true,0,2,4,true)>]
[<TestCase(false,2,0,7,true)>]
[<TestCase(false,2,1,2,true)>]
[<TestCase(false,2,2,4,true)>]
let ``direct skill cooldown checks and post-use assignments are separate`` check initialTurns policy expected executed =
    let cooldown =
        match policy with
        | 0 -> FromSkillEffect
        | 1 -> KeepCooldown
        | _ -> SetCooldownOnUse 4
    let direct =
        { Trigger.useSkill "direct" OnSkillUsed "s1" cooldown with
            Source = OtherAlly
            Condition = Some(EventSkillIs "pass")
            Eligibility = { strict with RequiresCooldown = check } }
    let rules =
        { Choices = fun _ _ -> [ pass ]
          Effects = fun action ->
              if action.Choice.SkillId <> "s1" then []
              else
                  [ fun _ _ -> [ SetCooldown(action.ActorId, "s1", 7); SetCooldown(action.ActorId, "other", 9) ]
                    fun state _ ->
                        let unit = state.Units[action.ActorId]
                        let actual = Map.tryFind "s1" unit.Cooldowns |> Option.defaultValue 0
                        eq (if policy = 0 then 7 else initialTurns) actual
                        [] ]
          ResolveTargets = fun _ _ -> Some []
          OnEvent = fun _ _ _ -> [] }
    let state = initial ()
    let ally = { state.Units["ally"] with Cooldowns = if initialTurns = 0 then Map.empty else Map [ "s1", initialTurns ] }
    let seeded = { state with Units = Map.add "ally" ally state.Units }
    let final, events = seeded |> start "m" rules (TriggerEvaluator.compile [ "ally", direct ]) |> resume pass
    let cooldowns = final.Units["ally"].Cooldowns
    eq expected (cooldowns["s1"])
    eq (if executed then Some 9 else None) (Map.tryFind "other" cooldowns)
    eq executed (skills events |> List.exists (fun action -> action.Choice.SkillId = "s1"))
    eq (not executed) (events |> List.exists (function ActionCancelled action -> action.Choice.SkillId = "s1" | _ -> false))
    eq 0L final.Units["ally"].TurnsConsumed

[<TestCase(false,"high")>]
[<TestCase(true,"m")>]
let ``direct reactions use defaults or override and execute the shared effect as the performer`` overrideTargets targetId =
    let performer = { Target.create OtherAllies with Limit = Some 1 }
    let direct =
        { Trigger.useSkill "direct" OnSkillUsed "s1" KeepCooldown with
            Performer = Single performer
            Source = Owner
            Condition = Some(EventSkillIs "pass")
            Targets = if overrideTargets then Some(Target.create Self) else None
            Limit = PerBattle 1
            Eligibility = passive }
    let effects = Sequence [ apply Chosen (DealDamage(number 4)); apply Self (ChangeGauge(number 6)) ]
    let rules =
        { Choices = fun _ _ -> [ pass ]
          Effects = fun action -> if action.Choice.SkillId = "s1" then EffectEvaluator.steps action effects else []
          ResolveTargets = fun _ _ -> Some [ "high" ]
          OnEvent = fun _ _ _ -> [] }
    let triggers = TriggerEvaluator.compile [ "m", direct ]
    let final, events = initial () |> start "m" rules triggers |> resume pass
    eq [ "m", Selected, []; "ally", Reaction, [ targetId ] ]
        (skills events |> List.map (fun action -> action.ActorId, action.Kind, action.Choice.Targets))
    eq 96 final.Units[targetId].Hp
    eq (r 6, r 0) (final.Units["ally"].Gauge, final.Units["m"].Gauge)
    eq (Some(BattleActivationCount 1)) (Map.tryFind ("m","direct") final.Activations)
    let _, next = final |> start "m" rules triggers |> resume pass
    eq [ "pass" ] (skills next |> List.map (fun action -> action.Choice.SkillId))

[<Test>]
let ``a death reaction can use a skill with explicit dead-performer eligibility`` () =
    let rise =
        { Trigger.useSkill "on-death" OnDeath "rise" (SetCooldownOnUse 3) with
            Kind = DeathReaction
            Target = Owner
            Eligibility = { passive with Life = DeadOnly } }
    let deadSelf = { Target.create Self with Life = DeadOnly }
    let rules =
        { Choices = fun _ _ -> [ pass ]
          Effects = fun action ->
              if action.Choice.SkillId = "rise" then
                  EffectEvaluator.steps action (ForTargets(deadSelf, Resurrect(number 20)))
              else [ fun _ _ -> [ Strike("ally", 100, false) ] ]
          ResolveTargets = fun _ _ -> Some []
          OnEvent = fun _ _ _ -> [] }
    let state, events =
        initial () |> start "m" rules (TriggerEvaluator.compile [ "ally", rise ]) |> resume pass
    eq [ "pass", Selected; "rise", DeathReaction ]
        (skills events |> List.map (fun action -> action.Choice.SkillId, action.Kind))
    eq [] (events |> List.choose (function EffectActivated trace -> Some trace.Action.Choice.SkillId | _ -> None))
    eq (20, false, 3, 0L) (state.Units["ally"].Hp, state.Units["ally"].IsDead,
        state.Units["ally"].Cooldowns["rise"], state.Units["ally"].TurnsConsumed)


[<Test>]
let ``strict reservations check ownership before emitting skill events`` () =
    let unknown = "missing"
    let selected = choice "cast" []
    let observed = System.Collections.Generic.List<string>()
    let rules =
        { Choices = fun _ _ -> [selected]
          Effects = fun action ->
              EffectEvaluator.steps action (apply OtherAllies (InvokeSkill(unknown, Some(Target.create Enemies), strict)))
          ResolveTargets = fun _ action -> Some action.Choice.Targets
          OnEvent = fun _ _ event ->
              match event with
              | SkillUsed trace -> observed.Add("used:" + trace.Action.Choice.SkillId)
              | ActionStarted action -> observed.Add("started:" + action.Choice.SkillId)
              | _ -> ()
              [] }
    let contract =
        { HasSkill = fun _ actor skill -> actor = "m" && skill = "cast"
          IsChainOpener = fun _ _ -> false
          SelectionAllowed = fun _ _ _ -> Ok true
          BasicSkill = fun _ -> None
          SkillTargets = fun _ action _ -> { ResolvedIds = action.Choice.Targets; IsAttack = false; IsArea = false }
          SkillInSlot = fun _ _ -> None
          EquipmentDamageRates = []
          AssistSkill = fun _ -> None
          SkillMetadata = fun _ _ -> Ok(false, None, None)
          SkillEffects = None
          CooldownSkills = fun _ -> []
          PreventsEnemyResponses = fun _ _ -> false
          BurstCost = fun _ _ _ level -> if level = 0 then Some 0 else None
          InputTargets = fun _ _ _ -> Ok(Some 0, []) }
    match Battle.advanceWithContract contract rules (TriggerEvaluator.compile []) (initial () |> ready "m") |> ok with
    | AwaitAction decision ->
        match Battle.resume selected decision with
        | Error error -> eq (UnknownSkill("ally",unknown)) error
        | Ok _ -> Assert.Fail "Expected unknown skill"
        eq ["started:cast";"used:cast"] (List.ofSeq observed)
    | _ -> Assert.Fail "Expected a decision"
