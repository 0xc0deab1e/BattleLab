module BattleLab.Engine.Tests.BattleRandomTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private ok = function Ok value -> value | Error error -> failwithf "Expected success, got %A" error
let private target = Target.create
let private apply source operation = ForTargets(target source, operation)
let private noEffect = Sequence []
let private cast = { SkillId = "cast"; BurstLevel = 0; Targets = [ "e1"; "e2" ] }
let private wait = { SkillId = "wait"; BurstLevel = 0; Targets = [] }

let private sample seed count =
    let rec loop remaining state acc =
        if remaining = 0 then List.rev acc, state
        else
            let word, next = BattleRandom.next state
            loop (remaining - 1) next (word :: acc)
    loop count (BattleRandom.initialize seed) []

[<Test>]
let ``SplitMix64 has a fixed sequence for seed zero and replay is stable`` () =
    let expected = [ 0xe220a8397b1dcdafUL; 0x6e789e6aa1b965f4UL; 0x06c45d188009454fUL
                     0xf88bb8a8724c81ecUL; 0x1b39896a51a8749bUL ]
    let first, state = sample 0UL 5
    eq expected first
    eq (first, state) (sample 0UL 5)
    eq false (first = fst (sample 42UL 5))
    eq 5I state.DrawCount

[<Test>]
let ``range sampling rejects out-of-range words and handles wide bounds`` () =
    let seed = BattleRandom.initialize 0UL
    let picked, used = BattleRandom.nextBelow 3I seed |> ok
    eq (0I, 2I) (picked, used.DrawCount)
    eq (0I, seed) (BattleRandom.nextBelow 1I seed |> ok)
    eq (Error(InvalidRandomBound 0I)) (BattleRandom.nextBelow 0I seed)
    let wide, used = BattleRandom.nextBelow (1I <<< 65) seed |> ok
    eq (bigint 0xe220a8397b1dcdafUL <<< 1, 2I) (wide, used.DrawCount)

[<Test>]
let ``three-way range distribution stays within a fixed generous tolerance`` () =
    let rec count remaining state (counts: int array) =
        if remaining = 0 then counts
        else
            let index, next = BattleRandom.nextBelow 3I state |> ok
            counts[int index] <- counts[int index] + 1
            count (remaining - 1) next counts
    let counts = count 4096 (BattleRandom.initialize 42UL) (Array.zeroCreate 3)
    eq true (counts |> Array.forall (fun n -> n >= 1260 && n <= 1475))

[<Test>]
let ``probability boundaries retain state and invalid values return errors`` () =
    let state = BattleRandom.initialize 3UL
    for input, expected in [ 0, false; 1, true ] do
        let result, next = BattleRandom.roll (Rational.ofInt input) state |> ok
        eq (expected, None, state) (result.Succeeded, result.Sample, next)
    for input in [ -0.01m; 1.01m ] do
        let probability = Rational.ofDecimal input
        eq (Error(InvalidProbability probability)) (BattleRandom.roll probability state)

let private initial seed =
    let unit id team gauge =
        { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }; Team = team; MaxHp = 100; BattleType = None}
    Battle.initializeWithStatsAndSeed seed (Map [ "e1",10; "e2",20; "e3",30; "e5",5 ]) Map.empty
        [ unit "a" "red" 100m; unit "b" "red" 0m; unit "e1" "blue" 0m; unit "e2" "blue" 0m
          unit "e3" "blue" 0m; unit "e4" "blue" 0m; unit "e5" "blue" 0m ] |> ok

let private rules effects =
    { Choices = fun _ _ -> [ cast; wait ]
      Effects = effects
      ResolveTargets = fun _ _ -> Some [ "a" ]
      OnEvent = fun _ _ event ->
          match event with RandomDecision _ -> failwith "Diagnostics should bypass OnEvent" | _ -> [] }

let private start rules triggers state =
    match Battle.advanceWithTriggers rules triggers state |> ok with
    | AwaitAction decision -> decision
    | other -> failwithf "Expected action, got %A" other

let private resume choice decision =
    match Battle.resume choice decision |> ok with
    | TurnCompleted(state, events, _) -> state, events
    | other -> failwithf "Expected completed turn, got %A" other

let private run seed effect =
    initial seed |> start (rules (fun action -> EffectEvaluator.steps action effect)) (TriggerEvaluator.compile [])
    |> resume cast

let private traces events = events |> List.choose (function RandomDecision trace -> Some trace | _ -> None)
let private chances origin events =
    traces events |> List.choose (fun trace ->
        match trace.Outcome with ChanceDecided(source, result) when source = origin -> Some(trace, result) | _ -> None)
let private hp id (state: BattleState) = state.Units[id].Hp

[<Test>]
let ``effect chance branches and reads the latest HP for a subsequent probability`` () =
    let injured = Compare(StatOf(Single { target Chosen with Limit = Some 1 }, Hp), Less, number 99)
    let effect =
        Sequence [
            Chance(percent 50m, apply Chosen (DealDamage(number 7)), apply Chosen (DealDamage(number 3)))
            Chance(IfValue(injured, percent 100m, percent 0m), apply Chosen (DealDamage(number 1)), noEffect) ]
    let failed, first = run 0UL effect
    let passed, second = run 2UL effect
    eq (96, 92) (hp "e1" failed, hp "e1" passed)
    eq [ false; true ] (chances EffectChance first |> List.map (snd >> _.Succeeded))
    eq [ true; true ] (chances EffectChance second |> List.map (snd >> _.Succeeded))
    eq [ Some 1I; None ] (chances EffectChance first |> List.map (snd >> _.Sample))
    eq [ 0I,1I; 1I,1I ] (traces first |> List.map (fun trace -> trace.DrawsBefore, trace.DrawsAfter))
    eq true (traces first |> List.forall (fun trace -> trace.SourceId = "a" && trace.ActionId.IsSome))

[<Test>]
let ``one whole roll differs from distinct target rolls`` () =
    let attack source value = apply source (DealDamage(number value))
    let whole = Chance(percent 50m, attack Chosen 10, attack Chosen 2)
    let hit amount = Execute(DealDamage(number amount))
    let each = ForEachTarget(target Chosen, TargetChance(percent 50m, hit 10, hit 2))
    let all, wholeEvents = run 0UL whole
    let split, eachEvents = run 0UL each
    eq (98,98) (hp "e1" all,hp "e2" all)
    eq (98,90) (hp "e1" split,hp "e2" split)
    eq (1I,2I) (all.Random.DrawCount,split.Random.DrawCount)
    eq [ None ] (traces wholeEvents |> List.map _.TargetId)
    eq [ Some "e1"; Some "e2" ] (traces eachEvents |> List.map _.TargetId)

[<Test>]
let ``random target selection filters first and samples without replacement`` () =
    let opponents =
        { target Enemies with
            RandomOrder = true
            Limit = Some 2
            Filters = [ Compare(StatOf(CurrentTarget, Attack), GreaterOrEqual, number 10) ] }
    let state = initial 0UL
    let excluded = { state.Units["e4"] with Hp = 0; IsDead = true; Attack = 100 }
    let state = { state with Units = state.Units |> Map.add "e4" excluded }
    let effect = ForTargets(opponents, DealDamage(number 4))
    let after, events =
        state |> start (rules (fun action -> EffectEvaluator.steps action effect)) (TriggerEvaluator.compile [])
        |> resume cast
    eq [ Some "e1"; Some "e3" ] (traces events |> List.map _.TargetId)
    eq [ TargetSelected(3,0); TargetSelected(2,1) ] (traces events |> List.map _.Outcome)
    eq [ 96;100;96;0;100 ] ([ "e1";"e2";"e3";"e4";"e5" ] |> List.map (fun id -> hp id after))
    eq 3I after.Random.DrawCount

[<TestCase(0,2)>]
[<TestCase(1,2)>]
[<TestCase(2,2)>]
[<TestCase(2,0)>]
let ``random selector leaves the stream untouched when the chosen set is fixed`` candidates count =
    let pick = { target Chosen with RandomOrder = true; Limit = Some count }
    let choice = { cast with Targets = List.take candidates cast.Targets }
    let battleRules =
        { rules (fun action -> EffectEvaluator.steps action (ForTargets(pick, DealDamage(number 4)))) with
            Choices = fun _ _ -> [ choice ] }
    let after, events = initial 0UL |> start battleRules (TriggerEvaluator.compile []) |> resume choice
    eq 0I after.Random.DrawCount
    eq [] (traces events)
    eq (min candidates count) (events |> List.filter (function AttackHit _ -> true | _ -> false) |> List.length)

let private counter =
    { Trigger.useSkill "coin" OnAttackHit "counter" KeepCooldown with
        Kind = Counter
        Source = Enemy
        Target = Owner
        Probability = Some(percent 50m)
        Limit = PerBattle 1 }

let private attackRules repeats =
    let choice = { cast with Targets = [ "e1" ] }
    { rules (fun action ->
        let effect = if action.Choice.SkillId = "counter" then noEffect else Sequence(List.replicate repeats (apply Chosen (DealDamage(number 1))))
        EffectEvaluator.steps action effect) with
        Choices = fun _ _ -> [ choice ] }, choice

[<Test>]
let ``failed trigger rolls do not reserve and a full limit does not roll again`` () =
    let battleRules, choice = attackRules 3
    let after, events =
        initial 0UL |> start battleRules (TriggerEvaluator.compile [ "e1", counter ]) |> resume choice
    eq [ false; true ] (chances TriggerChance events |> List.map (snd >> _.Succeeded))
    eq [ Some 1I; Some 0I ] (chances TriggerChance events |> List.map (snd >> _.Sample))
    eq [ Some "coin"; Some "coin" ] (traces events |> List.map _.TriggerId)
    eq 2I after.Random.DrawCount
    eq (Some(BattleActivationCount 1)) (Map.tryFind ("e1","coin") after.Activations)
    eq 1 (events |> List.filter (function SkillUsed trace when trace.Action.Kind = Counter -> true | _ -> false) |> List.length)

[<Test>]
let ``cancelled reservations still spend their roll and limit and draw no targets`` () =
    let battleRules, choice = attackRules 2
    let single = { target Enemies with RandomOrder = true; Limit = Some 1 }
    let blocked = { counter with Targets = Some single }
    let state = initial 2UL
    let victim = { state.Units["e1"] with Cooldowns = Map [ "counter", 2 ] }
    let state = { state with Units = Map.add "e1" victim state.Units }
    let after, events = state |> start battleRules (TriggerEvaluator.compile [ "e1", blocked ]) |> resume choice
    eq [ true ] (chances TriggerChance events |> List.map (snd >> _.Succeeded))
    eq 1 (traces events).Length
    eq 1I after.Random.DrawCount
    eq (Some(BattleActivationCount 1)) (Map.tryFind ("e1","coin") after.Activations)
    eq 1 (events |> List.filter (function ActionCancelled action when action.Kind = Counter -> true | _ -> false) |> List.length)

[<Test>]
let ``ineligible conditions and zero percent do not consume RNG or usage`` () =
    let battleRules, choice = attackRules 2
    let unmet = { counter with Id = "unmet"; Condition = Some(EventSkillIs "other"); Probability = Some(percent 101m) }
    let zero = { counter with Probability = Some(percent 0m) }
    let after, events =
        initial 0UL |> start battleRules (TriggerEvaluator.compile [ "e1", unmet; "e1", zero ]) |> resume choice
    eq [ false,None; false,None ] (chances TriggerChance events |> List.map (fun (_, r) -> r.Succeeded, r.Sample))
    eq (Map.empty, 0I) (after.Activations,after.Random.DrawCount)

[<Test>]
let ``success draws target only when executing and never rerolls its trigger`` () =
    let battleRules, choice = attackRules 1
    let single = { target Enemies with RandomOrder = true; Limit = Some 1 }
    let plan = { counter with Targets = Some single }
    let after, events = initial 2UL |> start battleRules (TriggerEvaluator.compile [ "e1", plan ]) |> resume choice
    match traces events with
    | [ roll; selection ] ->
        eq (0I,1I,1I,2I) (roll.DrawsBefore,roll.DrawsAfter,selection.DrawsBefore,selection.DrawsAfter)
        eq (Some "a", TargetSelected(2,0)) (selection.TargetId, selection.Outcome)
    | other -> failwithf "Unexpected random traces: %A" other
    eq 2I after.Random.DrawCount

[<Test>]
let ``action decision replay and alternate choices have isolated RNG states`` () =
    let coin = Chance(percent 50m, apply Chosen (DealDamage(number 7)), apply Chosen (DealDamage(number 2)))
    let battleRules =
        rules (fun action -> EffectEvaluator.steps action (if action.Choice = cast then Sequence [ coin; coin ] else coin))
    let triggers = TriggerEvaluator.compile []
    let decision = initial 0UL |> start battleRules triggers
    let first, events = resume cast decision
    let alternate, _ = resume wait decision
    eq (first, events) (resume cast decision)
    eq (first, events) (initial 0UL |> start battleRules triggers |> resume cast)
    eq (0I,2I,1I) (decision.State.Random.DrawCount,first.Random.DrawCount,alternate.Random.DrawCount)

[<Test>]
let ``invalid dynamic probabilities and random pure filters return explicit errors`` () =
    let bad = Chance(percent 101m, noEffect, noEffect)
    let state = initial 0UL
    let triggers = TriggerEvaluator.compile []
    let resolve effect =
        let choice = state |> start (rules (fun action -> EffectEvaluator.steps action effect)) triggers
        match Battle.resume cast choice with
        | Error(EffectFailed(_, error)) -> error
        | other -> failwithf "Expected effect error, got %A" other
    eq (RandomEvaluationFailed(InvalidProbability(Rational.ofDecimal 1.01m))) (resolve bad)
    let pureTarget = { target Enemies with RandomOrder = true; Limit = Some 1 }
    eq RandomTargetOutsideExecution (resolve (When(IsEmpty pureTarget, noEffect)))
    eq 0I state.Random.DrawCount

[<Test>]
let ``status-bound rolls keep distinct activation histories and trace instance IDs`` () =
    let status =
        { Policy = { StatusPolicy.create "defense" with StackPolicy = Independent }
          Triggers = [ counter ]; DamageRateModifiers = [] }
    let targets = { target Chosen with Limit = Some 1 }
    let effect =
        Sequence [
            ForTargets(targets, ApplyDefined("defense", number 0))
            ForTargets(targets, ApplyDefined("defense", number 0))
            ForTargets(targets, DealDamage(number 1))
            ForTargets(targets, DealDamage(number 1)) ]
    let battleRules =
        rules (fun action ->
            EffectEvaluator.steps action (if action.Choice = cast then effect else noEffect))
    let after, events =
        initial 2UL |> start battleRules (TriggerEvaluator.compileWithStatuses [ status ] []) |> resume cast
    eq [ Some 0L; Some 1L ] (traces events |> List.map _.StatusInstanceId)
    eq true (chances TriggerChance events |> List.forall (snd >> _.Succeeded))
    eq [ Some(BattleActivationCount 1); Some(BattleActivationCount 1) ]
        (after.Units["e1"].Statuses["defense"] |> List.map (fun item -> Map.tryFind "coin" item.Activations))
    eq (Map.empty, 2I) (after.Activations, after.Random.DrawCount)
