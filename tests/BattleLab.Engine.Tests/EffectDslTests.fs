module BattleLab.Engine.Tests.EffectDslTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private equal (expected: 'T) (actual: 'T) =
    Assert.That<'T>(actual, Is.EqualTo(box expected))

let private unwrap = function
    | Ok value -> value
    | Error error -> failwithf "Expected success, received %A" error

let private participant id team gauge attack =
    { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }
      Team = team
      MaxHp = 100; BattleType = None }, (id, attack)

let private initialize participants =
    let units, attacks = List.unzip participants
    Battle.initializeWithAttack (Map.ofList attacks) units

let private choice skill targets = { SkillId = skill; BurstLevel = 0; Targets = targets }
let private cast = choice "cast" []
let private skillAction actor kind choice = PendingAction.create actor kind choice (UseSkill FromSkillEffect)
let private effectAction actor kind choice = PendingAction.create actor kind choice ExecuteEffect
let private targets = Target.create
let private apply source operation = ForTargets(targets source, operation)

let private rules effect =
    { Choices = fun _ _ -> [ cast ]
      Effects = fun pending -> EffectEvaluator.steps pending effect
      ResolveTargets = fun _ pending -> Some pending.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

let private start rules state =
    match Battle.advance rules state |> unwrap with
    | AwaitAction pending -> pending
    | progress -> failwithf "Expected action decision, received %A" progress

let private finish selected decision =
    match Battle.resume selected decision |> unwrap with
    | TurnCompleted(state, events, outcome) -> state, events, outcome
    | progress -> failwithf "Expected completed turn, received %A" progress

let private damageEvents = List.choose (function Hit(id, damage, loss) -> Some(id, damage, loss) | _ -> None)
let private duel () =
    initialize [ participant "a" "red" 100m 10; participant "b" "blue" 64m 5 ] |> unwrap

[<Test>]
let ``target defaults and stable ranks respect confirmed death and source order`` () =
    let initial =
        [ participant "a" "red" 100m 3; participant "ally" "red" 0m 2
          participant "dead" "blue" 0m 90; participant "z" "blue" 0m 20
          participant "b" "blue" 0m 20; participant "low" "blue" 0m 10 ]
        |> initialize
        |> unwrap
    let units =
        initial.Units
        |> Map.change "dead" (Option.map (fun unit -> { unit with Hp = 0; IsDead = true }))
        |> Map.change "ally" (Option.map (fun unit -> { unit with Hp = 0; IsDead = true }))
        |> Map.change "z" (Option.map (fun unit -> { unit with Hp = 0 }))
    let state = { initial with Units = units }
    let selected = skillAction "a" Selected (choice "cast" [ "b"; "z"; "b"; "missing" ])
    let resolve target = EffectEvaluator.resolveTargets state selected target |> unwrap
    let top = { targets Enemies with RankBy = Some(Attack, Highest); Limit = Some 1 }
    equal LivingOnly top.Life
    equal [ "z" ] (resolve top)
    equal [ "low" ] (resolve { top with RankBy = Some(Attack, Lowest) })
    equal [ "dead" ] (resolve { top with Life = AnyLifeState })
    equal [ "ally" ] (resolve { targets OtherAllies with Life = DeadOnly })
    equal [ "a"; "ally" ] (resolve { targets Allies with Life = AnyLifeState })
    equal [ "b"; "z" ] (resolve (targets Chosen))
    equal [] (resolve (targets OtherAllies))

[<Test>]
let ``ordered status and HP changes affect subsequent dynamic target selection`` () =
    let marked = HasStatus(Actor, "boost")
    let attack = DealDamage(IfValue(marked, StatOf(Actor, Attack), number 2))
    let weak =
        { targets Enemies with
            Filters =
                [ And(IsAlive CurrentTarget,
                      And(Compare(HpRatio CurrentTarget, LessOrEqual, Divide(number 9, number 10)),
                          Not(HasStatus(CurrentTarget, "immune")))) ] }
    let addBoost = apply Self (AddStatus("boost", number 3, false, number 0))
    let strike = apply Enemies attack
    let scenario order =
        let effect =
            Sequence(order @
                [ When(Or(IsEmpty weak, Not marked), apply Self (ChangeGauge(number 5)))
                  ForTargets(weak, RestoreHp(Multiply(TargetCount weak, number 2)))
                  apply Self (ClearStatus "boost")
                  When(marked, apply Self (ChangeGauge(Divide(number 1, number 0)))) ])
        duel () |> start (rules effect) |> finish cast

    let boosted, boostedEvents, _ = scenario [ addBoost; strike ]
    let unboosted, plainEvents, _ = scenario [ strike; addBoost ]
    equal [ "b", 10, 10 ] (damageEvents boostedEvents)
    equal [ "b", 2, 2 ] (damageEvents plainEvents)
    equal 92 boosted.Units["b"].Hp
    equal 98 unboosted.Units["b"].Hp
    equal Map.empty boosted.Units["a"].Statuses
    equal (Rational.ofInt 0) boosted.Units["a"].Gauge
    equal (Rational.ofInt 5) unboosted.Units["a"].Gauge

[<Test>]
let ``previous target and hit scopes preserve overkill and distinguish hits from units`` () =
    let survivingUntilSettlement =
        { targets (HitTargets PreviousEffect) with
            Filters = [ And(IsAlive CurrentTarget, Compare(StatOf(CurrentTarget, Hp), Equal, number 0)) ] }
    let effect =
        Sequence
            [ apply Enemies (DealDamage(number 150))
              ForTargets(survivingUntilSettlement, DealDamage(number 20))
              apply PreviousTargets (ChangeGauge(TotalHpLost CurrentAction))
              When(And(Compare(HitCount CurrentAction, Equal, number 2),
                       Compare(DistinctHitCount CurrentAction, Equal, number 1)),
                   apply Self (AssignGauge(Subtract(TotalDamage CurrentAction, TotalHpLost CurrentAction)))) ]

    let state, events, outcome = duel () |> start (rules effect) |> finish cast
    equal [ "b", 150, 100; "b", 20, 0 ] (damageEvents events)
    equal [ Died "b" ] (events |> List.filter (function Died _ -> true | _ -> false))
    equal (Rational.ofInt 70) state.Units["a"].Gauge
    equal (Rational.ofInt 164) state.Units["b"].Gauge
    equal (Victory "red") outcome

[<Test>]
let ``deferred gauge replacement respects order and exact fractions across turn effects`` () =
    let current = StatOf(Actor, Gauge)
    let third = Divide(number 1, number 3)
    let late = choice "late" []
    let primary =
        Sequence
            [ apply Self (ChangeGauge(number 20))
              apply Self (AssignGauge(Multiply(current, Divide(number 1, number 100))))
              apply Self (ChangeGauge(Divide(number 1, number -3)))
              apply Enemies (AssignGauge(number 7))
              apply Enemies (ChangeGauge(third)) ]
    let battleRules =
        { rules primary with
            Effects = fun pending ->
                if pending.Choice = late then
                    EffectEvaluator.steps pending (apply Self (ChangeGauge(Divide(number 1, number 7))))
                else EffectEvaluator.steps pending primary
            OnEvent = fun _ _ -> function TurnConsumed _ -> [ effectAction "a" Reaction late ] | _ -> [] }

    let state, _, _ = duel () |> start battleRules |> finish cast
    let ratio id =
        let gauge = state.Units[id].Gauge
        gauge.Numerator, gauge.Denominator
    equal (17I, 21I) (ratio "a")
    equal (22I, 3I) (ratio "b")

[<Test>]
let ``test Luna AST uses distinct hits and passes the turn without charging`` () =
    let enemies = [ "luna"; "b"; "c"; "d" ]
    let opening = choice "test-luna-3" [ "luna" ]
    let initial =
        participant "a" "red" 100m 3
        :: (enemies |> List.map (fun id -> participant id "blue" (if id = "luna" then 64m else 0m) 1))
        |> initialize
        |> unwrap
    let effect =
        Sequence
            [ apply Enemies (DealDamage(StatOf(Actor, Attack)))
              apply Self (ChangeGauge(Multiply(DistinctHitCount PreviousEffect, number 25)))
              apply Chosen (ChangeGauge(number 50)) ]
    let battleRules = { rules effect with Choices = fun _ id -> if id = "a" then [ opening ] else [ cast ] }

    let state, events, outcome = initial |> start battleRules |> finish opening
    equal enemies (damageEvents events |> List.map (fun (id, _, _) -> id))
    equal (Rational.ofInt 100) state.Units["a"].Gauge
    equal (Rational.ofInt 114) state.Units["luna"].Gauge
    equal Ongoing outcome
    let next = start battleRules state
    equal "luna" next.Turn.ActorId
    equal state.Time next.State.Time

[<Test>]
let ``test Mandala AST resolves the highest living enemy at execution and cancels when empty`` () =
    let mandala = choice "test-mandala" [ "high" ]
    let pending = effectAction "a" Reaction mandala
    let top = { targets Enemies with RankBy = Some(Attack, Highest); Limit = Some 1 }
    let primary = apply Chosen (DealDamage(number 100))
    let initial =
        initialize
            [ participant "a" "red" 100m 3; participant "high" "blue" 0m 50
              participant "next" "blue" 0m 20 ]
        |> unwrap
    let selected = choice "cast" [ "high" ]
    let battleRules =
        { rules primary with
            Choices = fun _ _ -> [ selected ]
            Effects = fun action ->
                let effect = if action.Kind = Reaction then apply Chosen (DealDamage(number 100)) else primary
                EffectEvaluator.steps action effect
            ResolveTargets = fun state action ->
                match EffectEvaluator.resolveTargets state action top |> unwrap with
                | [] -> None
                | resolved -> Some resolved
            OnEvent = fun _ _ -> function TurnConsumed _ -> [ pending; pending ] | _ -> [] }

    let _, events, outcome = initial |> start battleRules |> finish selected
    let phases =
        events |> List.filter (function Died _ | TurnConsumed _ | ActionCancelled _ -> true | _ -> false)
    equal [ Died "high"; TurnConsumed { ActorId = "a"; Source = Normal }; Died "next"; ActionCancelled pending ] phases
    equal (Victory "red") outcome

[<Test>]
let ``DSL schedules follow-ups and executes death reactions before the outcome`` () =
    let deadSelf = { targets Self with Life = DeadOnly }
    let revive =
        { effectAction "b" DeathReaction (choice "revive" []) with
            Eligibility = { ReactionEligibility.standard with Life = DeadOnly; RequiresAction = false } }
    let followUp = choice "assist" [ "b" ]
    let primary =
        Sequence
            [ apply Self (AssignCooldown("reserved", number 6))
              apply Self (LowerCooldown("reserved", number 2))
              apply Self (AssignCooldown("reset", number 3))
              apply Self (ClearCooldown "reset")
              apply Self ExtraTurn
              apply Enemies (DealDamage(number 100))
              apply Self (FollowUpSkill("assist", targets (HitTargets PreviousEffect))) ]
    let battleRules =
        { rules primary with
            Effects = fun pending ->
                let effect =
                    match pending.Kind with
                    | DeathReaction -> ForTargets(deadSelf, Resurrect(number 6))
                    | FollowUp -> apply Chosen (DealDamage(number 10))
                    | _ -> primary
                EffectEvaluator.steps pending effect
            OnEvent = fun _ _ -> function Died "b" -> [ revive ] | _ -> [] }

    let next, events, outcome = duel () |> start battleRules |> finish cast
    equal [ "b", 100, 100; "b", 10, 0 ] (damageEvents events)
    equal true (List.contains (ActionStarted(skillAction "a" FollowUp followUp)) events)
    equal [ Died "b"; Revived "b" ] (events |> List.filter (function Died _ | Revived _ -> true | _ -> false))
    equal 6 next.Units["b"].Hp
    equal (Map [ "reserved", 3 ]) next.Units["a"].Cooldowns
    equal (Some "a") next.ExtraTurn
    equal Ongoing outcome

[<Test>]
let ``empty sets are no-ops and evaluated invalid values return typed errors`` () =
    let empty = targets OtherAllies
    let neverNeeded = DealDamage(Divide(number 1, number 0))
    let state, events, _ = duel () |> start (rules (ForTargets(empty, neverNeeded))) |> finish cast
    equal [] (damageEvents events)
    equal 100 state.Units["b"].Hp

    let expectError expected effect =
        let pending = duel () |> start (rules effect)
        match Battle.resume cast pending with
        | Error(EffectFailed(failed, error)) ->
            equal (skillAction "a" Selected cast) failed
            equal expected error
            equal 100 pending.State.Units["b"].Hp
        | other -> failwithf "Expected DSL error, received %A" other

    expectError DivisionByZero (Sequence [ apply Enemies (DealDamage(number 1)); apply Enemies neverNeeded ])
    expectError (ExpectedSingleTarget 0) (apply Self (ChangeGauge(StatOf(Single empty, Hp))))
    expectError (InvalidEffectValue("damage", Rational.ofDecimal -0.5m))
        (apply Enemies (DealDamage(Divide(number -1, number 2))))
    let _, rounded, _ =
        duel () |> start (rules (apply Enemies (DealDamage(Divide(number 5, number 2))))) |> finish cast
    equal [ "b", 2, 2 ] (damageEvents rounded)

[<Test>]
let ``DSL and function steps share action events without sharing previous effect scope`` () =
    let effect =
        Sequence
            [ When(Not(SkillIs "cast"), apply Self (ChangeGauge(Divide(number 1, number 0))))
              apply Enemies (DealDamage(number 3))
              When(Not(SkillIs "cast"), apply OtherAllies ExtraTurn)
              When(And(Compare(HitCount PreviousEffect, Equal, number 1),
                       Compare(HitCount CurrentAction, Equal, number 1)),
                   apply PreviousTargets
                       (ChangeGauge(Add(TotalDamage CurrentAction, StatOf(Single(targets Self), Attack))))) ]
    let battleRules =
        { rules effect with
            Effects = fun pending ->
                [ yield fun _ _ -> [ Damage("b", 2) ]
                  yield! EffectEvaluator.steps pending effect
                  yield fun _ events ->
                      equal [ "b", 2, 2; "b", 3, 3 ] (damageEvents events)
                      [] ] }

    let next, _, _ = duel () |> start battleRules |> finish cast
    equal (Rational.ofInt 79) next.Units["b"].Gauge

[<Test>]
let ``a whole condition stays true for the cast while a target condition reads each latest state`` () =
    let initial =
        initialize [ participant "a" "red" 100m 10; participant "ally" "red" 0m 7; participant "b" "blue" 0m 5 ]
        |> unwrap
    let state =
        { initial with
            Units = initial.Units |> Map.map (fun id unit -> { unit with Hp = if id = "b" then 100 else 40 }) }
    let low = Compare(HpRatio ActionActor, LessOrEqual, percent 50m)
    let heal = Execute(RestoreHp(number 20))
    let whole = When(low, ForEachTarget(targets Allies, heal))
    let scoped = ForEachTarget(targets Allies, TargetWhen(low, heal))
    let byTarget =
        ForEachTarget(targets Allies, TargetWhen(Compare(StatOf(CurrentTarget, Attack), Less, number 10), heal))
    let play effect =
        let after, events, _ = state |> start (rules effect) |> finish cast
        let healed = events |> List.choose (function Healed change -> Some change.TargetId | _ -> None)
        (after.Units["a"].Hp, after.Units["ally"].Hp), healed
    equal ((60, 60), [ "a"; "ally" ]) (play whole)
    equal ((60, 40), [ "a" ]) (play scoped)
    equal ((40, 60), [ "ally" ]) (play byTarget)

[<Test>]
let ``snapshot attacks read pre-batch HP while target execution reads earlier damage before death settlement`` () =
    let state =
        initialize [ participant "a" "red" 100m 10; participant "b" "blue" 0m 9; participant "c" "blue" 0m 5 ]
        |> unwrap
    let firstOpponent = { targets Enemies with Limit = Some 1 }
    let amount = DealDamage(StatOf(Single firstOpponent, Hp))
    let play effect = state |> start (rules effect) |> finish cast
    let snapshot, snapshotEvents, _ = play (ForTargets(targets Enemies, amount))
    let sequential, sequentialEvents, _ = play (ForEachTarget(targets Enemies, Execute amount))
    equal [ "b", 100, 100; "c", 100, 100 ] (damageEvents snapshotEvents)
    equal [ "b", 100, 100; "c", 0, 0 ] (damageEvents sequentialEvents)
    let boundaries =
        List.choose (function ActionFinished _ -> Some "finished" | Died id -> Some id | _ -> None)
    equal [ "finished"; "b"; "c" ] (boundaries snapshotEvents)
    equal [ "finished"; "b" ] (boundaries sequentialEvents)
    equal (true, false, 100) (snapshot.Units["c"].IsDead, sequential.Units["c"].IsDead, sequential.Units["c"].Hp)
