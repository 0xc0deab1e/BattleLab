module BattleLab.Engine.Tests.SkillInvocationTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private ok = function Ok value -> value | Error error -> failwithf "%A" error
let private r = Rational.ofInt
let private apply source op = ForTargets(Target.create source, op)
let private passive = { RequiresAction = false; RequiresCooldown = false }
let private strict = { RequiresAction = true; RequiresCooldown = true }
let private choice id targets = { SkillId = id; Targets = targets }
let private pass = choice "pass" []
let private skill1 = choice "s1" [ "low" ]
let private skill2 = choice "s2" []

let private initial () =
    let unit id team =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = 0m }; Team = team; MaxHp = 100 }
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
    let eligibility = { RequiresAction = requiresAction; RequiresCooldown = requiresCooldown }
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
            { Trigger.create "mandala" OnTurnEnded (apply Self (InvokeSkill("s1", Some highest, passive))) with
                Source = OtherAlly; Eligibility = passive } ] }
    let immortal =
        { Policy =
            { StatusPolicy.create "immortal" with
                Duration = OwnerTurnStart 1
                Interceptors = [ DamageInterceptor.incoming (RetainHp 1) ] }
          Triggers = [] }
    let skillWatcher =
        { Trigger.create "s1-observed" OnSkillUsed (apply Self (ChangeGauge(number 2))) with
            Condition = Some(EventSkillIs "s1"); Source = Owner; Eligibility = passive }
    let passiveWatcher =
        { Trigger.create "passive-observed" OnEffectActivated (apply Self (ChangeGauge(number 1))) with
            Condition = Some(EventActionKindIs Reaction); Source = Owner; Limit = PerBattle 1; Eligibility = passive }
    let triggers =
        TriggerEvaluator.compileWithStatuses [ mandala; immortal ] [ "m", skillWatcher; "m", passiveWatcher ]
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
    eq [ "pass", Selected, []; "s1", Invoked, [ "high" ] ]
        (skills allyEvents |> List.map (fun action -> action.Choice.SkillId, action.Kind, action.Choice.Targets))
    eq (90,100) (invoked.Units["high"].Hp,invoked.Units["low"].Hp)
    eq (r 18,1L,None) (invoked.Units["m"].Gauge,invoked.Units["m"].TurnsConsumed,invoked.ExtraTurn)
    let decision = start "m" rules triggers invoked
    eq (true,false) (has "mandala" decision.State,has "immortal" decision.State)
    let expired, events = resume skill1 decision
    eq ([ "s1" ], r 17, 90, false)
        (skills events |> List.map (fun action -> action.Choice.SkillId), expired.Units["m"].Gauge, expired.Units["low"].Hp, has "mandala" expired)
    let _, laterEvents = cast "ally" pass expired
    eq [ "pass" ] (skills laterEvents |> List.map (fun action -> action.Choice.SkillId))
    let renewed, renewedEvents = resume skill2 decision
    eq (true,true) (has "mandala" renewed,has "immortal" renewed)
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
          Triggers = [] }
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
