module BattleLab.Engine.Tests.TriggerTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private equal (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private unwrap = function Ok value -> value | Error error -> failwithf "Expected success, got %A" error
let private n = number
let private gauge = Rational.ofInt
let private target = Target.create
let private apply source operation = ForTargets(target source, operation)
let private choice id targets = { SkillId = id; BurstLevel = 0; Targets = targets }
let private cast = choice "cast" []
let private passive = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false; RequiresRevivalAllowed = false }

let private participant id team speed initial =
    { Combatant = { Id = id; Name = id; Speed = speed; InitialGauge = initial }
      Team = team
      MaxHp = 100; BattleType = None }

let private rules effect =
    { Choices = fun _ _ -> [ cast ]
      Effects = fun action -> EffectEvaluator.steps action effect
      ResolveTargets = fun _ action -> Some action.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

let private start rules triggers state =
    match Battle.advanceWithTriggers rules triggers state |> unwrap with
    | AwaitAction decision -> decision
    | other -> failwithf "Expected decision, received %A" other

let private completed = function
    | TurnCompleted(state, events, outcome) -> state, events, outcome
    | other -> failwithf "Expected completed turn, received %A" other

let private choose selected decision = Battle.resume selected decision |> unwrap |> completed
let private started events = events |> List.choose (function ActionStarted action -> Some action | _ -> None)
let private fired id events = started events |> List.filter (fun action -> action.Choice.SkillId = id)
let private hitInfo events = events |> List.choose (function AttackHit info -> Some info | _ -> None)
let private trance turns = { RemainingTurns = turns; BlocksAction = true; TurnStartDamage = 0 }

let private ready actor (state: BattleState) =
    let units = state.Units |> Map.map (fun id unit -> { unit with Gauge = gauge (if id = actor then 100 else 0) })
    { state with Units = units }

let private turnWith actor selected battleRules triggers state =
    state |> ready actor |> start battleRules triggers |> choose selected

let private onCast id limit =
    { Trigger.create id OnActionStarted (Sequence []) with
        Condition = Some(EventSkillIs "cast")
        Limit = limit
        Eligibility = passive }

[<TestCase("same", true)>]
[<TestCase("equal copy", true)>]
[<TestCase("different policy", false)>]
[<TestCase("without triggers", false)>]
let ``status trigger requires the registered policy and an attached trigger`` variant shouldFire =
    let policy = StatusPolicy.create "guard"
    let instancePolicy =
        match variant with
        | "equal copy" -> { policy with Id = policy.Id }
        | "different policy" -> { policy with Dispellable = false }
        | _ -> policy
    if variant = "equal copy" then
        equal false (obj.ReferenceEquals(policy, instancePolicy))
        equal policy instancePolicy

    let instance = StatusInstance.create 0L "b" "a" instancePolicy (gauge 0)
    let definition =
        { Policy = policy
          Triggers = if variant = "without triggers" then [] else [ onCast "guard-trigger" Unlimited ]
          DamageRateModifiers = [] }
    let triggers = TriggerEvaluator.compileWithStatuses [ definition ] []
    let state =
        [ participant "a" "blue" 100m 100m; participant "b" "red" 100m 0m ]
        |> Battle.initialize |> unwrap
    let state = { state with Units = state.Units.Add("a", { state.Units["a"] with Statuses = Map.ofList [ "guard", [ instance ] ] }) }
    let after, events, _ = state |> start (rules (Sequence [])) triggers |> choose cast
    equal (if shouldFire then [ "a" ] else []) (fired "guard-trigger" events |> List.map _.ActorId)
    equal [ instance ] after.Units["a"].Statuses["guard"]

[<Test>]
let ``ally critical hits reserve Draykan once across an area attack and follow-up until own consumption`` () =
    let resupply = choice "resupply" [ "luna" ]
    let aoe = apply Enemies (DealCriticalDamage(n 1))
    let opening =
        Sequence [ aoe; apply (RoleTarget (Single { target OtherAllies with Limit = Some 1 }))
                              (FollowUpSkill("assist", target Enemies)) ]
    let skillRules =
        { rules aoe with
            Choices = fun _ id -> if id = "dray" then [ resupply ] else [ cast ]
            Effects = fun action ->
                let effect =
                    match action.ActorId, action.Kind with
                    | "luna", Selected -> opening
                    | "dray", _ -> apply Chosen (AssignGauge(n 100))
                    | _ -> aoe
                EffectEvaluator.steps action effect }
    let dray =
        { Trigger.create "dray-crit" OnAttackHit (apply Self (ChangeGauge(n 7))) with
            Source = OtherAlly
            Target = Enemy
            Condition = Some(And(EventWasCritical, Or(EventSkillIs "cast", EventSkillIs "assist")))
            Limit = Activation.perTurns 1 1
            Eligibility = passive }
    let triggers = TriggerEvaluator.compile [ "dray", dray ]
    let state =
        [ participant "luna" "red" 100m 120m; participant "assist" "red" 100m 110m
          participant "dray" "red" 100m 100m
          for id in [ "e1"; "e2"; "e3"; "e4" ] do participant id "blue" 100m 0m ]
        |> Battle.initialize |> unwrap

    let firstDecision = start skillRules triggers state
    let after1, events1, outcome1 = choose cast firstDecision
    equal (after1, events1, outcome1) (choose cast firstDecision)
    equal 0 firstDecision.State.Activations.Count
    equal 1 (fired "dray-crit" events1).Length
    equal (gauge 107) after1.Units["dray"].Gauge
    let hits =
        hitInfo events1 |> List.choose (fun info ->
            match info.Source with
            | AttackDamage(trace, true) -> Some(trace.Id, trace.Action, info.TargetId)
            | _ -> None)
    equal 8 hits.Length
    equal [ 4; 4 ] (hits |> List.groupBy (fun (id, _, _) -> id) |> List.map (snd >> List.length))
    equal [ Selected; FollowUp ] (hits |> List.map (fun (_, action, _) -> action.Kind) |> List.distinct)

    let second = start skillRules triggers after1
    equal "assist" second.Turn.ActorId
    let after2, events2, _ = choose cast second
    equal [] (fired "dray-crit" events2)
    let third = start skillRules triggers after2
    equal "dray" third.Turn.ActorId
    let after3, _, _ = choose resupply third
    let after4, events4, _ = after3 |> start skillRules triggers |> choose cast
    equal 1 (fired "dray-crit" events4).Length
    equal (gauge 7) after4.Units["dray"].Gauge

[<Test>]
let ``Mandala follows a skipped turn and reads the settled gauge and saved turn event`` () =
    let best = { target Enemies with RankBy = Some(Attack, Highest); Limit = Some 1 }
    let prepare =
        { Trigger.create "prepare" BeforeTurnConsumed (apply (RoleTarget TurnActor) (AssignGauge(n 95))) with
            Source = OtherAlly }
    let isPrepared = Compare(StatOf(TurnActor, Gauge), Equal, n 95)
    let mandala =
        { Trigger.create "mandala" OnTurnEnded
              (Sequence
                  [ apply Chosen (DealDamage(n 10))
                    apply (RoleTarget EffectOwner) (ChangeGauge(n 15))
                    When(And(isPrepared, Compare(StatOf(ActionActor, Attack), Equal, n 20)),
                         apply (RoleTarget EventSource) (ChangeGauge(n 20))) ]) with
            Source = OtherAlly
            Condition = Some(HasStatus(EffectOwner, "mandala"))
            Targets = Some best }
    let triggers = TriggerEvaluator.compile [ "m", prepare; "m", mandala ]
    let initial =
        Battle.initializeWithAttack (Map [ "m", 20; "dead", 90; "good", 25; "other", 10 ])
            [ participant "a" "red" 100m 100m; participant "m" "red" 100m 0m
              participant "dead" "blue" 100m 0m; participant "good" "blue" 100m 0m
              participant "other" "blue" 100m 0m ]
        |> unwrap
    let units =
        initial.Units
        |> Map.add "a" { initial.Units["a"] with Statuses = Map [ "stun", [ StatusInstance.legacy -1L "a" "a" "stun" (trance 1) ] ] }
        |> Map.add "m" { initial.Units["m"] with Statuses = Map [ "mandala", [ StatusInstance.legacy -1L "m" "m" "mandala" { trance 2 with BlocksAction = false } ] ] }
        |> Map.add "dead" { initial.Units["dead"] with IsDead = true; Hp = 0 }
    let battleRules = rules (Sequence [])
    let state, events, _ =
        Battle.advanceWithTriggers battleRules triggers { initial with Units = units } |> unwrap |> completed

    let turn = { ActorId = "a"; Source = Normal }
    equal true (List.contains (ActionSkipped(turn, ActionBlocked)) events)
    let phases = events |> List.filter (function TurnAcquired _ | TurnStarted _ | TurnEnding _ | TurnConsumed _ | TurnEnded _ -> true | _ -> false)
    equal [ TurnAcquired turn; TurnStarted turn; TurnEnding turn; TurnConsumed turn; TurnEnded turn ] phases
    equal [ "good" ] ((fired "mandala" events).Head.Choice.Targets)
    equal 90 state.Units["good"].Hp
    equal (gauge 115) state.Units["a"].Gauge
    equal (gauge 15) state.Units["m"].Gauge
    let next = start battleRules triggers state
    equal "a" next.Turn.ActorId
    equal state.Time next.State.Time

[<Test>]
let ``state application triggers reserve before settlement and heal only survivors despite stun and cooldown`` () =
    let debuff = apply Enemies (AddStatus("stun", n 2, true, n 0))
    let victim = choice "cast" [ "c" ]
    let primary =
        Sequence [ apply Enemies (DealDamage(n 40)); debuff; apply Chosen (DealDamage(n 60)); apply Chosen (ClearStatus "stun") ]
    let heal =
        { Trigger.create "heal" OnStatusApplied (apply Allies (RestoreHp(n 20))) with
            Source = Enemy; Target = Ally
            Condition = Some(And(EventStatusIs "stun", HasStatus(EventTarget, "stun")))
            Eligibility = passive
            Limit = PerAction 1 }
    let counter =
        { Trigger.create "counter" OnAttackHit (apply (RoleTarget EventSource) (DealDamage(n 1))) with
            Target = Owner; Kind = Counter; Limit = PerBattle 1 }
    let initial =
        Battle.initialize
            [ participant "e" "blue" 100m 100m; participant "b" "red" 100m 0m; participant "c" "red" 100m 0m ]
        |> unwrap
    let initial =
        { initial with Units = Map.add "b" { initial.Units["b"] with Cooldowns = Map [ "heal", 5 ] } initial.Units }
    let triggerSet = TriggerEvaluator.compile [ "b", counter; "b", heal ]
    let battleRules = { rules primary with Choices = fun _ _ -> [ victim ] }
    let state, events, _ = initial |> start battleRules triggerSet |> choose victim

    equal [ "b"; "c" ] (events |> List.choose (function StatusApplied(id, "stun", _) -> Some id | _ -> None))
    let recovery = events |> List.filter (function Died _ | Healed _ -> true | _ -> false)
    equal [ Died "c"; Healed { TargetId = "b"; Before = 60; After = 80; MaxHp = 100 } ] recovery
    equal true (events |> List.exists (function ActionCancelled action -> action.Choice.SkillId = "counter" | _ -> false))
    equal (Some(BattleActivationCount 1)) (Map.tryFind ("b", "counter") state.Activations)
    equal 1 (fired "heal" events).Length
    equal 80 state.Units["b"].Hp
    equal 0 state.Units["c"].Hp

[<Test>]
let ``HP crossing is evaluated once at the event and can execute after turn settlement`` () =
    let half = Divide(n 1, n 2)
    let crosses = And(Compare(EventHpBeforeRatio, Greater, half), Compare(EventHpAfterRatio, LessOrEqual, half))
    let threshold =
        { Trigger.create "crossing" OnHpChanged
              (When(crosses, apply Self ExtraTurn)) with
            Source = Enemy; Target = Owner
            Condition = Some crosses; Boundary = AfterTurnSettlement; Eligibility = passive }
    let primary = Sequence [ apply Enemies (DealDamage(n 51)); apply Enemies (DealDamage(n 5)) ]
    let triggerSet = TriggerEvaluator.compile [ "b", threshold ]
    let initial = Battle.initialize [ participant "a" "red" 100m 100m; participant "b" "blue" 100m 0m ] |> unwrap
    let state, events, _ = initial |> start (rules primary) triggerSet |> choose cast
    let phases =
        events |> List.choose (function TurnEnded _ -> Some "end" | ActionStarted action -> Some action.Choice.SkillId | _ -> None)
    equal [ "cast"; "end"; "crossing" ] phases
    equal [ (100, 49); (49, 44) ] (events |> List.choose (function HpChanged hp -> Some(hp.Before, hp.After) | _ -> None))
    equal (Some "b") state.ExtraTurn

[<Test>]
let ``a declared death reaction can revive the owner and sees the original attacker`` () =
    let deadSelf = { target (RoleTarget EventTarget) with Life = DeadOnly }
    let revive =
        { Trigger.create "revive" OnDeath
              (ForTargets(deadSelf, Resurrect(StatOf(EventSource, Attack)))) with
            Source = Enemy; Target = Owner; Kind = DeathReaction; Eligibility = { passive with Life = DeadOnly } }
    let initial =
        Battle.initializeWithAttack (Map [ "a", 12 ])
            [ participant "a" "red" 100m 100m; participant "b" "blue" 100m 0m ]
        |> unwrap
    let state, events, outcome =
        initial |> start (rules (apply Enemies (DealDamage(n 100)))) (TriggerEvaluator.compile [ "b", revive ]) |> choose cast
    equal [ Died "b"; Revived "b" ] (events |> List.filter (function Died _ | Revived _ -> true | _ -> false))
    equal [ "revive", DeathReaction ] (events |> List.choose (function
        | EffectActivated trace -> Some(trace.Action.Choice.SkillId, trace.Action.Kind)
        | _ -> None))
    equal [ "cast" ] (events |> List.choose (function
        | SkillUsed trace -> Some trace.Action.Choice.SkillId
        | _ -> None))
    equal 12 state.Units["b"].Hp
    equal Ongoing outcome

[<Test>]
let ``turn histories and battle counts are isolated by owner and branch`` () =
    let trigger id limit =
        { Trigger.create id OnAttackHit (Sequence []) with Limit = limit; Eligibility = passive }
    let shared = trigger "shared" (PerBattle 1)
    let triggerSet =
        TriggerEvaluator.compile
            [ "p", trigger "own" (Activation.perTurns 1 1)
              "p", trigger "ally" (PerTurns(AllyTurns, 2, 1))
              "p", trigger "enemy" (PerTurns(EnemyTurns, 1, 1))
              "p", trigger "all" (PerTurns(AllTurns, 1, 1))
              "p", trigger "act" (PerAction 2)
              "p", shared; "q", shared ]
    let pulse = apply Enemies (DealDamage(n 0))
    let battleRules =
        { rules (Sequence [pulse; pulse]) with
            Choices = fun _ _ -> [ cast; choice "pass" [] ]
            Effects = fun action ->
                if action.Choice = cast then EffectEvaluator.steps action (Sequence [pulse; pulse]) else [] }
    let initial =
        Battle.initialize
            [ participant "p" "red" 100m 0m; participant "a" "red" 100m 0m
              participant "e" "blue" 100m 0m; participant "q" "blue" 100m 0m ]
        |> unwrap
    let tick actor = turnWith actor cast battleRules triggerSet
    let first, e1, _ = tick "a" initial
    let second, e2, _ = tick "a" first
    let third, e3, _ = tick "e" second
    let fourth, e4, _ = tick "a" third
    let count id events = (fired id events).Length

    equal [ 1; 0; 0; 0 ] (List.map (count "own") [ e1; e2; e3; e4 ])
    equal [ 1; 0; 1; 0 ] (List.map (count "ally") [ e1; e2; e3; e4 ])
    equal [ 1; 0; 0; 1 ] (List.map (count "enemy") [ e1; e2; e3; e4 ])
    equal [ 1; 1; 1; 1 ] (List.map (count "all") [ e1; e2; e3; e4 ])
    equal [ 2; 2; 2; 2 ] (List.map (count "act") [ e1; e2; e3; e4 ])
    equal [ "p"; "q" ] (fired "shared" e1 |> List.map _.ActorId)
    equal (Some(BattleActivationCount 1)) (Map.tryFind ("p", "shared") fourth.Activations)
    equal (Some(BattleActivationCount 1)) (Map.tryFind ("q", "shared") fourth.Activations)

    let skippedState =
        { fourth with ExtraTurn = Some "p"
                      Units = Map.add "p" { fourth.Units["p"] with Statuses = Map [ "stun", [ StatusInstance.legacy -1L "p" "p" "stun" (trance 1) ] ] } fourth.Units }
    let afterExtra, skippedEvents, _ = Battle.advanceWithTriggers battleRules triggerSet skippedState |> unwrap |> completed
    equal true (List.contains (ActionSkipped({ ActorId = "p"; Source = Extra }, ActionBlocked)) skippedEvents)
    equal 1L afterExtra.Units["p"].TurnsConsumed
    equal skippedState.Time afterExtra.Time
    let fork = afterExtra |> ready "a" |> start battleRules triggerSet
    let afterHit, e5, _ = choose cast fork
    let afterPass, _, _ = choose (choice "pass" []) fork
    equal 1 (count "own" e5)
    equal (Some(TurnActivationHistory [ 1L ])) (Map.tryFind ("p", "own") afterHit.Activations)
    equal (Some(TurnActivationHistory [ 0L ])) (Map.tryFind ("p", "own") afterPass.Activations)

[<Test>]
let ``new reactions compete by speed and equal speeds retain registration order`` () =
    let observe id event effect =
        { Trigger.create id event effect with Limit = PerBattle 1; Eligibility = passive }
    let triggerSet =
        TriggerEvaluator.compile
            [ "slow", observe "slow" OnAttackHit (Sequence [])
              "mid-1", observe "first" OnAttackHit (apply (RoleTarget EventTarget) (AddStatus("marker", n 2, false, n 0)))
              "mid-2", observe "second" OnAttackHit (Sequence [])
              "fast", observe "fast" OnStatusApplied (Sequence []) ]
    let initial =
        Battle.initialize
            [ participant "a" "red" 100m 100m; participant "e" "blue" 100m 0m
              participant "slow" "red" 50m 0m; participant "mid-1" "red" 100m 0m
              participant "mid-2" "red" 100m 0m; participant "fast" "red" 150m 0m ]
        |> unwrap
    let _, events, _ = initial |> start (rules (apply Enemies (DealDamage(n 1)))) triggerSet |> choose cast
    equal [ "cast"; "first"; "fast"; "second"; "slow" ] (started events |> List.map (fun action -> action.Choice.SkillId))

[<Test>]
let ``follow-up targeting distinguishes parent selection from the acting ally selection`` () =
    let other = { target OtherAllies with Limit = Some 1 }
    let primary =
        Sequence
            [ ForTargets(other, FollowUpSkill("fixed", other))
              ForTargets(other, FollowUpUsingSkill "own-rule") ]
    let mark name source = apply source (AddStatus(name, n 2, false, n 0))
    let follow = Sequence [ mark "chosen" Chosen; mark "self" Self; mark "turn" (RoleTarget TurnActor) ]
    let battleRules =
        { rules primary with
            Effects = fun action -> EffectEvaluator.steps action (if action.Kind = FollowUp then follow else primary)
            ResolveTargets = fun state action ->
                if action.Choice.SkillId = "own-rule" then EffectEvaluator.resolveTargets state action other |> unwrap |> Some
                else Some action.Choice.Targets }
    let initial =
        Battle.initialize
            [ participant "a" "red" 100m 100m; participant "b" "red" 100m 0m; participant "c" "red" 100m 0m
              participant "e" "blue" 100m 0m ]
        |> unwrap
    let state, events, _ = initial |> start battleRules (TriggerEvaluator.compile []) |> choose cast
    let followUps = started events |> List.filter (fun action -> action.Kind = FollowUp)
    equal [ "b", [ "b" ]; "b", [ "a" ] ] (followUps |> List.map (fun action -> action.ActorId, action.Choice.Targets))
    equal [ "chosen"; "turn" ] (state.Units["a"].Statuses |> Map.keys |> Seq.toList)
    equal [ "chosen"; "self" ] (state.Units["b"].Statuses |> Map.keys |> Seq.toList)

[<Test>]
let ``zero damage attacks and turn damage have distinct event kinds`` () =
    let initial =
        Battle.initialize [ participant "a" "red" 100m 100m; participant "b" "blue" 100m 0m ] |> unwrap
    let actor = initial.Units["a"]
    let dot = { trance 1 with BlocksAction = false; TurnStartDamage = 3 }
    let state = { initial with Units = Map.add "a" { actor with Statuses = Map [ "dot", [ StatusInstance.legacy -1L "a" "a" "dot" dot ] ] } initial.Units }
    let _, events, _ = state |> start (rules (apply Enemies (DealCriticalDamage(n 0)))) (TriggerEvaluator.compile []) |> choose cast
    let damage = events |> List.choose (function DamageApplied info -> Some(info.Source, info.Damage) | _ -> None)
    equal [ TurnDamage "a", 3 ] damage
    equal [ 0 ] (hitInfo events |> List.map _.Damage)

[<Test>]
let ``a trigger owner can delegate the action while Self stays the effect owner`` () =
    let trigger =
        { Trigger.create "delegate" OnTurnEnded
              (Sequence
                  [ apply Self (ChangeGauge(n 3))
                    apply (RoleTarget ActionActor) (ChangeGauge(n 5)) ]) with
            Source = OtherAlly
            Performer = EventSource }
    let initial =
        Battle.initialize
            [ participant "a" "red" 100m 100m; participant "owner" "red" 100m 0m; participant "enemy" "blue" 100m 0m ]
        |> unwrap
    let state, events, _ = initial |> start (rules (Sequence [])) (TriggerEvaluator.compile [ "owner", trigger ]) |> choose cast
    equal [ "a" ] (fired "delegate" events |> List.map _.ActorId)
    equal (gauge 3) state.Units["owner"].Gauge
    equal (gauge 5) state.Units["a"].Gauge

[<Test>]
let ``declared reaction loops still return the shared pending-action limit error`` () =
    let loop = Trigger.create "loop" OnActionFinished (Sequence [])
    let initial = Battle.initialize [ participant "a" "red" 100m 100m; participant "b" "blue" 100m 0m ] |> unwrap
    let decision = initial |> start (rules (Sequence [])) (TriggerEvaluator.compile [ "a", loop ])
    match Battle.resume cast decision with
    | Error(PendingActionLimitExceeded(turn, limit)) ->
        equal decision.Turn turn
        equal 1024 limit
    | result -> failwithf "Expected the pending-action limit error, got %A" result

[<Test>]
let ``three owner turns expire at the activation count plus three`` () =
    let pass = choice "pass" []
    let triggerSet = TriggerEvaluator.compile [ "p", onCast "limit" (Activation.perTurns 3 1) ]
    let battleRules = { rules (Sequence []) with Choices = fun _ _ -> [ cast; pass ] }
    let tick selected = turnWith "p" selected battleRules triggerSet
    let initial = Battle.initialize [ participant "p" "red" 100m 0m; participant "e" "blue" 100m 0m ] |> unwrap
    let first, _, _ = tick pass initial
    let atTwo, _, _ = tick pass first
    let afterTwo, events2, _ = tick cast atTwo
    let afterThree, events3, _ = tick cast afterTwo
    let afterFour, events4, _ = tick cast afterThree
    let afterFive, events5, _ = tick cast afterFour

    equal 2L atTwo.Units["p"].TurnsConsumed
    equal [ 1; 0; 0; 1 ] ([ events2; events3; events4; events5 ] |> List.map (fired "limit" >> List.length))
    equal (Some(TurnActivationHistory [ 2L ])) (Map.tryFind ("p", "limit") afterFour.Activations)
    equal (Some(TurnActivationHistory [ 5L ])) (Map.tryFind ("p", "limit") afterFive.Activations)

[<Test>]
let ``two uses in a three-turn window expire independently`` () =
    let pass = choice "pass" []
    let double = choice "double" []
    let pulse = apply Enemies (DealDamage(n 0))
    let trigger =
        { Trigger.create "limit" OnAttackHit (Sequence []) with
            Source = Owner; Limit = Activation.perTurns 3 2; Eligibility = passive }
    let triggerSet = TriggerEvaluator.compile [ "p", trigger ]
    let battleRules =
        { rules pulse with
            Choices = fun _ _ -> [ cast; double; pass ]
            Effects = fun action ->
                let effect =
                    if action.Choice = double then Sequence [ pulse; pulse ]
                    elif action.Choice = cast then pulse
                    else Sequence []
                EffectEvaluator.steps action effect }
    let initial = Battle.initialize [ participant "p" "red" 100m 0m; participant "e" "blue" 100m 0m ] |> unwrap
    let tick selected = turnWith "p" selected battleRules triggerSet
    let first, _, _ = tick pass initial
    let atTwo, events1, _ = tick cast first
    let atThree, events2, _ = tick cast atTwo
    let atFour, events3, _ = tick cast atThree
    let atFive, events4, _ = tick double atFour
    let atSix, events5, _ = tick cast atFive

    equal [ 1; 1; 0; 1; 1 ] ([ events1; events2; events3; events4; events5 ] |> List.map (fired "limit" >> List.length))
    equal 2 (hitInfo events4).Length
    equal (Some(TurnActivationHistory [ 4L; 2L ])) (Map.tryFind ("p", "limit") atFive.Activations)
    equal (Some(TurnActivationHistory [ 5L; 4L ])) (Map.tryFind ("p", "limit") atSix.Activations)

[<TestCase(true)>]
[<TestCase(false)>]
let ``rolling ally and enemy limits age only on the selected side's turns`` allyScope =
    let pass = choice "pass" []
    let scope, counted, other = if allyScope then AllyTurns, "a", "e" else EnemyTurns, "e", "a"
    let triggerSet = TriggerEvaluator.compile [ "p", onCast "limit" (PerTurns(scope, 3, 1)) ]
    let battleRules = { rules (Sequence []) with Choices = fun _ _ -> [ cast; pass ] }
    let tick actor selected = turnWith actor selected battleRules triggerSet
    let initial =
        Battle.initialize
            [ participant "p" "red" 100m 0m; participant "a" "red" 100m 0m; participant "e" "blue" 100m 0m ]
        |> unwrap
    let first, _, _ = tick counted pass initial
    let second, _, _ = tick counted pass first
    let third, events2, _ = tick counted cast second
    let fourth, uncounted, _ = tick other cast third
    let fifth, events3, _ = tick counted cast fourth
    let sixth, events4, _ = tick counted cast fifth
    let seventh, events5, _ = tick other cast sixth

    equal [ 1; 0; 0; 0; 1 ]
        ([ events2; uncounted; events3; events4; events5 ] |> List.map (fired "limit" >> List.length))
    equal (Some(TurnActivationHistory [ 5L ])) (Map.tryFind ("p", "limit") seventh.Activations)

[<Test>]
let ``a dead owner skips the condition and reserves only with an eligible owner life policy`` () =
    let delegated = { onCast "delegate" (PerBattle 1) with Performer = EventSource }
    let defaultLife =
        { delegated with Condition = Some(Compare(Divide(n 1, n 0), Equal, n 0)) }
    let deadOnly = { delegated with Id = "dead"; OwnerLife = Some DeadOnly }
    let eitherLife = { delegated with Id = "either"; OwnerLife = Some AnyLifeState }
    let initial =
        Battle.initialize
            [ participant "a" "red" 100m 100m; participant "owner" "red" 100m 0m; participant "e" "blue" 100m 0m ]
        |> unwrap
    let dead = { initial.Units["owner"] with Hp = 0; IsDead = true }
    let state = { initial with Units = Map.add dead.Id dead initial.Units }
    let triggerSet = TriggerEvaluator.compile [ "owner", defaultLife; "owner", deadOnly; "owner", eitherLife ]
    let after, events, _ = turnWith "a" cast (rules (Sequence [])) triggerSet state

    equal [] (fired "delegate" events)
    equal None (Map.tryFind ("owner", "delegate") after.Activations)
    equal [ "a" ] (fired "dead" events |> List.map _.ActorId)
    equal [ "a" ] (fired "either" events |> List.map _.ActorId)
    equal (Some(BattleActivationCount 1)) (Map.tryFind ("owner", "dead") after.Activations)
    equal (Some(BattleActivationCount 1)) (Map.tryFind ("owner", "either") after.Activations)

[<TestCase("owner", false)>]
[<TestCase("performer", false)>]
[<TestCase("owner", true)>]
let ``a delegated reservation rechecks owner policy and performer life at execution`` casualty eitherLife =
    let trigger =
        { Trigger.create "delegate" OnAttackHit (Sequence []) with
            Condition = Some(EventSkillIs "cast")
            Target = OtherAlly
            Performer = EventTarget
            OwnerLife = if eitherLife then Some AnyLifeState else None
            Limit = PerBattle 1 }
    let battleRules =
        { rules (Sequence []) with
            Effects = fun _ -> [ fun _ _ -> [ Strike("performer", 1, false); Damage(casualty, 100) ] ] }
    let initial =
        Battle.initialize
            [ participant "a" "red" 100m 100m; participant "owner" "red" 100m 0m
              participant "performer" "red" 100m 0m; participant "e" "blue" 100m 0m ]
        |> unwrap
    let triggerSet = TriggerEvaluator.compile [ "owner", trigger ]
    let after, events, _ = turnWith "a" cast battleRules triggerSet initial
    let reserved = PendingAction.create "performer" Reaction (choice "delegate" []) ExecuteEffect

    let expectedEvents =
        if eitherLife then [ Died casualty ]
        else [ Died casualty; ActionCancelled reserved ]
    equal expectedEvents (events |> List.filter (function Died _ | ActionCancelled _ -> true | _ -> false))
    equal (if eitherLife then [ reserved ] else []) (fired "delegate" events)
    equal (Some(BattleActivationCount 1)) (Map.tryFind ("owner", "delegate") after.Activations)

[<Test>]
let ``a blocked owner may trigger a passive and delegate an action to a ready ally`` () =
    let self = onCast "self-passive" (PerBattle 1)
    let delegated =
        { onCast "delegate" (PerBattle 1) with
            Performer = EventSource
            Eligibility = { Life = LivingOnly; RequiresAction = true; RequiresCooldown = true; RequiresRevivalAllowed = false } }
    let initial =
        Battle.initialize
            [ participant "a" "red" 100m 100m; participant "owner" "red" 100m 0m; participant "e" "blue" 100m 0m ]
        |> unwrap
    let blocked = { initial.Units["owner"] with Statuses = Map [ "stun", [ StatusInstance.legacy -1L "owner" "owner" "stun" (trance 1) ] ] }
    let state = { initial with Units = Map.add blocked.Id blocked initial.Units }
    let triggerSet = TriggerEvaluator.compile [ "owner", self; "owner", delegated ]
    let _, events, _ = turnWith "a" cast (rules (Sequence [])) triggerSet state

    equal [ "owner" ] (fired "self-passive" events |> List.map _.ActorId)
    equal [ "a" ] (fired "delegate" events |> List.map _.ActorId)

[<Test>]
let ``revival preserves the owner's reserved turn limit until enough owner turns are consumed`` () =
    let kill = choice "kill" []
    let revive = choice "revive" []
    let pass = choice "pass" []
    let triggerSet = TriggerEvaluator.compile [ "p", onCast "limit" (Activation.perTurns 3 1) ]
    let battleRules =
        { rules (Sequence []) with
            Choices = fun _ _ -> [ cast; kill; revive; pass ]
            Effects = fun action ->
                if action.Choice = kill then [ fun _ _ -> [ Damage("p", 100) ] ]
                elif action.Choice = revive then [ fun _ _ -> [ Revive("p", 50) ] ]
                else [] }
    let initial =
        Battle.initialize
            [ participant "p" "red" 100m 0m; participant "a" "red" 100m 0m; participant "e" "blue" 100m 0m ]
        |> unwrap
    let tick actor selected = turnWith actor selected battleRules triggerSet
    let activated, beforeDeath, _ = tick "a" cast initial
    let dead, _, _ = tick "e" kill activated
    let stillDead, whileDead, _ = tick "a" cast dead
    let restored, revival, _ = tick "a" revive stillDead
    let limited, afterRevival, _ = tick "a" cast restored
    let afterOne, _, _ = tick "p" pass limited
    let afterTwo, _, _ = tick "p" pass afterOne
    let afterThree, _, _ = tick "p" pass afterTwo
    let available, afterExpiry, _ = tick "a" cast afterThree

    equal true (List.contains (Revived "p") revival)
    equal [ 1; 0; 0; 1 ]
        ([ beforeDeath; whileDead; afterRevival; afterExpiry ] |> List.map (fired "limit" >> List.length))
    equal (Some(TurnActivationHistory [ 0L ])) (Map.tryFind ("p", "limit") limited.Activations)
    equal (Some(TurnActivationHistory [ 3L ])) (Map.tryFind ("p", "limit") available.Activations)
