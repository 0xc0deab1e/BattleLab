module BattleLab.Engine.Tests.StatusTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private ok = function Ok value -> value | Error err -> failwithf "Expected success, got %A" err
let private r = Rational.ofInt
let private target = Target.create
let private apply source operation = ForTargets(target source, operation)
let private choice skill = { SkillId = skill; BurstLevel = 0; Targets = [] }
let private passive = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false; RequiresRevivalAllowed = false }
let private participant id team speed =
    { Combatant = { Id = id; Name = id; Speed = speed; InitialGauge = 0m }
      Team = team
      MaxHp = 100; BattleType = None }

let private fresh () =
    Battle.initializeWithStats (Map [ "a", 100 ]) (Map [ "a", 40 ])
        [ participant "a" "red" 100m; participant "b" "red" 20m; participant "e" "blue" 50m ] |> ok

let private definition id configure =
    { Policy = configure (StatusPolicy.create id); Triggers = []; DamageRateModifiers = [] }

let private grant holder id source value = ApplyDefinedStatus(holder, id, source, r value)
let private script skill operations =
    { Choices = fun _ _ -> [ choice skill ]
      Effects = fun _ -> [ fun _ _ -> operations ]
      ResolveTargets = fun _ action -> Some action.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

let private ready ids (state: BattleState) =
    let units = state.Units |> Map.map (fun id unit ->
        { unit with Gauge = if Set.contains id ids then r 100 else r 0 })
    { state with Units = units }

let private step rules triggers state =
    match Battle.advanceWithTriggers rules triggers state |> ok with
    | AwaitAction decision -> Battle.resume decision.Choices.Head decision |> ok
    | progress -> progress

let private complete = function
    | TurnCompleted(state, events, _) -> state, events
    | other -> failwithf "Expected a completed turn, got %A" other

let private turn actor skill operations triggers state =
    state |> ready (Set.singleton actor) |> step (script skill operations) triggers |> complete

let private scheduled triggers state =
    match Battle.advanceWithTriggers (script "idle" []) triggers state |> ok with
    | AwaitAction decision -> decision
    | other -> failwithf "Expected an action decision, got %A" other

let private stat stat id (state: BattleState) = EffectiveStats.value state state.Units[id] stat
let private instance holder id (state: BattleState) = state.Units[holder].Statuses[id].Head
let private actions events =
    events |> List.choose (function ActionStarted action -> Some(action.Choice.SkillId, action.ActorId) | _ -> None)

[<Test>]
let ``duration override and symmetric edits preserve instance metadata`` () =
    let buff = definition "buff" (fun p -> { p with Category = Buff; Duration = OwnerTurnEnd 5 })
    let mark = definition "mark" (fun p ->
        { p with Category = Debuff; Duration = OwnerTurnStart 3; EndsOnSourceDeath = true })
    let permanent = definition "permanent" (fun p -> { p with Category = Buff; Duration = Permanent })
    let triggers = TriggerEvaluator.compileWithStatuses [buff; mark; permanent] []
    let initial, _ =
        turn "b" "grant" [ApplyDefinedStatusFor("a", "buff", "b", r 9, 2)
                          grant "a" "mark" "e" 7; grant "a" "permanent" "b" 0] triggers (fresh ())
    let oldBuff = instance "a" "buff" initial
    let oldMark = instance "a" "mark" initial
    eq (Some 2) oldBuff.RemainingTurns
    let state, events =
        turn "b" "edit" [ExtendFiniteDebuffs("a", 2); ReduceBuffDurations("a", 2)] triggers initial
    eq { oldMark with RemainingTurns = Some 5 } (instance "a" "mark" state)
    eq (instance "a" "permanent" initial) (instance "a" "permanent" state)
    eq false (state.Units["a"].Statuses.ContainsKey "buff")
    eq [oldBuff] (events |> List.choose (function StatusRemoved("a", "buff", status, Expired) -> Some status | _ -> None))
    eq initial.Random state.Random

[<Test>]
let ``buff change restrictions preserve existing statuses and distinguish grant refresh stacks and extension`` () =
    let timed id stack =
        definition id (fun p -> { p with Category = Buff; Duration = OwnerTurnEnd 3; StackPolicy = stack })
    let refresh = timed "refresh" RefreshDuration
    let stack = timed "stack" (AddStacks 3)
    let newcomer = timed "new" Independent
    let unique = definition "form" id
    let run change operation expectedId =
        let block = definition "block" (fun p -> { p with BlockedBuffChanges = Set.singleton change })
        let triggers = TriggerEvaluator.compileWithStatuses [refresh; stack; newcomer; unique; block] []
        let before, _ =
            turn "b" "setup" [grant "a" "refresh" "b" 5; grant "a" "stack" "b" 6; grant "a" "block" "b" 0] triggers (fresh ())
        let after, events = turn "b" "attempt" [operation; grant "a" "form" "b" 0] triggers before
        eq before.Units["a"].Statuses (after.Units["a"].Statuses |> Map.remove "form")
        eq true (after.Units["a"].Statuses.ContainsKey "form")
        eq before.Random after.Random
        eq [StatusEffect expectedId, RestrictedApplication(BuffApplicationBlocked change)]
            (events |> List.choose (function EffectApplicationChecked trace -> Some(trace.Kind, trace.Result) | _ -> None))
    run NewBuff (grant "a" "new" "b" 0) "new"
    run RefreshBuff (grant "a" "refresh" "b" 0) "refresh"
    run AddBuffStack (grant "a" "stack" "b" 0) "stack"
    run ExtendBuffDuration (ExtendStatusDuration("a", "refresh", 2)) "refresh"

[<Test>]
let ``periodic instances use their own sources and snapshots and retain the legacy random stream`` () =
    let policy =
        { Family = "synthetic-burn"; Timing = DotTurnEnd; Basis = DotSourceAttack; Factor = 100
          PerStack = false; Snapshot = true; UseDefense = false; UsePierce = false; UseReduction = false }
    let poison = definition "poison" (fun p ->
        { p with Category = Debuff; Duration = OwnerTurnEnd 1; StackPolicy = Independent; PeriodicDamage = Some policy })
    let haste = definition "boost" (fun p ->
        { p with Modifiers = [ { Stat = AttackStat; Amount = Flat(r 100); Condition = Always } ] })
    let dynamic = definition "dynamic" (fun p ->
        { p with Duration = OwnerTurnEnd 1; PeriodicDamage = Some { policy with Snapshot = false } })
    let triggers = TriggerEvaluator.compileWithStatuses [poison; haste; dynamic] []
    let before, _ =
        turn "b" "setup" [grant "e" "poison" "a" 0; grant "e" "poison" "b" 0
                          grant "e" "dynamic" "a" 0; grant "a" "boost" "a" 0; grant "b" "boost" "b" 0] triggers (fresh ())
    let after, events = turn "e" "wait" [] triggers before
    eq 70 after.Units["e"].Hp
    eq before.Random after.Random
    eq [ "a", 20; "a", 10; "b", 0 ]
        (events |> List.choose (function
            | DamageResolved row when row.Context.Profile.Kind = PeriodicDamage ->
                Some(row.Context.SourceId, row.Context.Requested)
            | _ -> None))
    eq [] (events |> List.choose (function AttackHit hit -> Some hit | _ -> None))
    eq Map.empty after.Units["e"].Statuses

[<Test>]
let ``periodic instances respect lethal damage and source death endings`` () =
    let damage amount boundary =
        { Family = "test"; Timing = boundary; Basis = DotConstant amount; Factor = 1000
          PerStack = false; Snapshot = false; UseDefense = false; UsePierce = false; UseReduction = false }
    let lethal = definition "lethal" (fun p -> { p with PeriodicDamage = Some(damage 100 DotTurnEnd) })
    let tail = definition "tail" (fun p -> { p with PeriodicDamage = Some(damage 5 DotTurnEnd) })
    let tether = definition "tether" (fun p ->
        { p with PeriodicDamage = Some(damage 10 DotTurnStart); EndsOnSourceDeath = true })
    let triggers = TriggerEvaluator.compileWithStatuses [lethal; tail; tether] []
    let seeded, _ =
        turn "b" "grant" [grant "e" "lethal" "a" 0; grant "e" "tail" "b" 0; grant "b" "tether" "a" 0] triggers (fresh ())
    let after, events = turn "e" "attack" [Strike("a", 100, false)] triggers seeded
    eq true after.Units["e"].IsDead
    eq false (after.Units["b"].Statuses.ContainsKey "tether")
    eq [ "a", 100 ]
        (events |> List.choose (function
            | DamageResolved result when result.Context.Profile.Kind = PeriodicDamage ->
                Some(result.Context.SourceId, result.HpLost)
            | _ -> None))
    eq [SourceDeath] (events |> List.choose (function StatusRemoved("b", "tether", _, reason) -> Some reason | _ -> None))

[<Test>]
let ``stealing preserves the instance and leaves the source untouched on duplicate or application block`` () =
    let boost = definition "boost" (fun p ->
        { p with Category = Buff; Duration = OwnerTurnEnd 5; StackPolicy = AddStacks 3 })
    let block = definition "block" (fun p -> { p with BlockedBuffChanges = Set.singleton NewBuff })
    let triggers = TriggerEvaluator.compileWithStatuses [boost; block] []
    let seeded, _ =
        turn "b" "grant" [grant "e" "boost" "b" 19; grant "e" "boost" "b" 19] triggers (fresh ())
    let original = instance "e" "boost" seeded
    let after, events = turn "b" "steal" [TransferBuff("e", "a", "boost")] triggers seeded
    eq { original with HolderId = "a" } (instance "a" "boost" after)
    eq false (after.Units["e"].Statuses.ContainsKey "boost")
    eq [original] (events |> List.choose (function StatusRemoved("e", "boost", status, Transferred) -> Some status | _ -> None))
    eq seeded.NextStatusId after.NextStatusId
    for existing in ["boost"; "block"] do
        let guarded, _ = turn "b" "grant" [grant "a" existing "b" 7] triggers seeded
        let rejected, _ = turn "b" "steal" [TransferBuff("e", "a", "boost")] triggers guarded
        eq guarded.Units["a"].Statuses rejected.Units["a"].Statuses
        eq original (instance "e" "boost" rejected)

[<Test>]
let ``buff copies preserve effect state with a fresh identity and activation history`` () =
    let boost = definition "boost" (fun p ->
        { p with Category = Buff; Duration = OwnerTurnEnd 5; StackPolicy = AddStacks 3
                 Modifiers = [{ Stat = AttackStat; Amount = Flat(r 10); Condition = OnApplication Always }] })
    let trigger = TriggerEvaluator.compileWithStatuses [boost] []
    let cast, _ =
        turn "b" "apply" [grant "a" "boost" "b" 19; grant "a" "boost" "b" 19] trigger (fresh ())
    let original = { instance "a" "boost" cast with Activations = Map ["sample", BattleActivationCount 1] }
    let actor = cast.Units["a"]
    let withHistory =
        { cast with Units = cast.Units |> Map.add "a" { actor with Statuses = Map ["boost", [original]] } }
    let after, _ = turn "b" "copy" [CopyBuffInstances("a", "e", Some 2)] trigger withHistory
    eq original (instance "a" "boost" after)
    eq { original with InstanceId = cast.NextStatusId; HolderId = "e"; RemainingTurns = Some 2; Activations = Map.empty }
        (instance "e" "boost" after)
    let rejected, _ = turn "b" "copy" [CopyBuffInstances("a", "e", Some 1)] trigger after
    eq after.Units["e"].Statuses rejected.Units["e"].Statuses
    eq after.NextStatusId rejected.NextStatusId

[<Test>]
let ``flat and additive rates are applied in order and leave base stats intact`` () =
    let flat stat amount = { Stat = stat; Amount = Flat(r amount); Condition = Always }
    let rate stat amount = { Stat = stat; Amount = Rate(Rational.ofDecimal amount); Condition = Always }
    let left = definition "left" (fun p -> { p with Modifiers = [ flat AttackStat 20; rate AttackStat 0.5m ] })
    let right = definition "right" (fun p ->
        { p with Modifiers = [ rate AttackStat -0.25m; flat DefenseStat -10; rate SpeedStat -0.1m ] })
    let triggers = TriggerEvaluator.compileWithStatuses [ left; right ] []
    let modified, _ = turn "b" "buff" [ grant "a" "left" "b" 0; grant "a" "right" "b" 0 ] triggers (fresh ())

    eq 100 modified.Units["a"].Attack
    eq 40 modified.Units["a"].Defense
    eq (r 100) modified.Units["a"].Speed
    eq (r 150) (stat AttackStat "a" modified)
    eq (r 30) (stat DefenseStat "a" modified)
    eq (r 90) (stat SpeedStat "a" modified)

    let probe =
        When(And(Compare(StatOf(ActionActor, Attack), Equal, number 150),
                 Compare(BaseStatOf(ActionActor, AttackStat), Equal, number 100)),
             apply Enemies (DealDamage(StatOf(ActionActor, Defense))))
    let battleRules =
        { script "probe" [] with Effects = fun action -> EffectEvaluator.steps action probe }
    let measured, _ = modified |> ready (Set.singleton "a") |> step battleRules triggers |> complete
    eq 70 measured.Units["e"].Hp

    let removed, _ = turn "b" "remove" [ RemoveStatus("a", "left"); RemoveStatus("a", "right") ] triggers measured
    eq (r 100) (stat AttackStat "a" removed)
    eq (r 40) (stat DefenseStat "a" removed)

[<Test>]
let ``refresh retains a shield instance while replace overwrites its remaining value`` () =
    let shield = definition "shield" (fun p -> { p with Category = Buff })
    let timer = definition "timer" (fun p -> { p with StackPolicy = RefreshDuration; Duration = OwnerTurnEnd 3 })
    let triggers = TriggerEvaluator.compileWithStatuses [ shield; timer ] []
    let first, firstEvents =
        turn "a" "grant" [ grant "a" "shield" "a" 1000; grant "a" "timer" "a" 7 ] triggers (fresh ())
    let oldShield = instance "a" "shield" first
    let oldTimer = instance "a" "timer" first
    eq (r 1000) oldShield.Value
    eq (Some 2) oldTimer.RemainingTurns
    eq [ "shield"; "timer" ] (firstEvents |> List.choose (function StatusApplied("a", id, _) -> Some id | _ -> None))

    let original = first.Units["a"]
    let holder =
        { original with Statuses = original.Statuses |> Map.add "shield" [ { oldShield with Value = r 500 } ] }
    let partiallyAbsorbed = { first with Units = first.Units |> Map.add "a" holder }
    let replaced, events =
        turn "b" "reapply" [ grant "a" "shield" "b" 300; grant "a" "timer" "b" 11 ] triggers partiallyAbsorbed
    let current = instance "a" "shield" replaced
    let refreshed = instance "a" "timer" replaced
    eq (r 300, "b") (current.Value, current.SourceId)
    eq true (current.InstanceId <> oldShield.InstanceId)
    eq (oldTimer.InstanceId, Some 3, "a", r 7, 1)
        (refreshed.InstanceId, refreshed.RemainingTurns, refreshed.SourceId, refreshed.Value, refreshed.Stacks)
    eq [ "replace"; "refresh" ] (events |> List.choose (function
        | StatusReplaced("a", "shield", prior, next) when prior.Value = r 500 && next.Value = r 300 -> Some "replace"
        | StatusRefreshed("a", "timer", _, _) -> Some "refresh"
        | _ -> None))
    eq (r 500) (instance "a" "shield" partiallyAbsorbed).Value

[<Test>]
let ``stacking is capped and independent instances and holders retain their own values`` () =
    let stack = definition "stack" (fun p ->
        { p with StackPolicy = AddStacks 5; Modifiers = [ { Stat = AttackStat; Amount = Flat(r 3); Condition = Always } ] })
    let separate = definition "separate" (fun p -> { p with StackPolicy = Independent })
    let triggers = TriggerEvaluator.compileWithStatuses [ stack; separate ] []
    let operations =
        [ grant "a" "stack" "a" 1
          for _ in 1..6 do grant "a" "stack" "b" 2
          grant "b" "stack" "b" 2
          grant "b" "separate" "a" 4
          grant "b" "separate" "b" 9 ]
    let state, events = turn "b" "stack" operations triggers (fresh ())
    eq 5 (instance "a" "stack" state).Stacks
    eq ("a", r 1) ((instance "a" "stack" state).SourceId, (instance "a" "stack" state).Value)
    eq 1 (instance "b" "stack" state).Stacks
    eq (r 115) (stat AttackStat "a" state)
    eq [ 2; 3; 4; 5 ] (events |> List.choose (function StatusStacksChanged("a", "stack", _, next) -> Some next.Stacks | _ -> None))
    let copies = state.Units["b"].Statuses["separate"]
    eq [ "a", r 4; "b", r 9 ] (copies |> List.map (fun status -> status.SourceId, status.Value))
    eq 2 (copies |> List.map _.InstanceId |> List.distinct |> List.length)

[<Test>]
let ``start and end durations tick at their own boundary even on a blocked extra turn`` () =
    let timed id duration = definition id (fun p -> { p with Duration = duration; Dispellable = false })
    let startStatus = timed "boundary-marker" (OwnerTurnStart 1)
    let endStatus = timed "end" (OwnerTurnEnd 1)
    let late = timed "late" (OwnerTurnEnd 1)
    let burn = timed "burn" (OwnerTurnStart 1)
    let burn = { burn with Policy = { burn.Policy with TurnStartDamage = 20 } }
    let addLate =
        { Trigger.create "late" OnTurnEnded (apply Self (ApplyDefined("late", number 0))) with
            Source = Owner; Eligibility = passive; Limit = PerBattle 1 }
    let triggers = TriggerEvaluator.compileWithStatuses [ startStatus; endStatus; late; burn ] [ "a", addLate ]
    let armed, first =
        turn "b" "grant"
            [ grant "a" "boundary-marker" "b" 0; grant "a" "end" "b" 0; grant "a" "burn" "b" 0
              RemoveStatus("a", "boundary-marker")
              ApplyStatus("a", "stun", { RemainingTurns = 1; BlocksAction = true; TurnStartDamage = 0 })
              GrantExtraTurn "a" ] triggers (fresh ())
    eq true (Map.containsKey "boundary-marker" armed.Units["a"].Statuses)
    eq [] (first |> List.choose (function StatusRemoved _ -> Some () | _ -> None))
    let ended, events = armed |> step (script "unused" []) triggers |> complete
    let label = events |> List.choose (function
        | StatusRemoved(_, id, _, Expired) -> Some id
        | TurnStarted _ -> Some "start"
        | ActionSkipped({ Source = Extra }, ActionBlocked) -> Some "blocked"
        | TurnConsumed _ -> Some "consumed"
        | TurnEnded _ -> Some "ended"
        | _ -> None)
    eq [ "boundary-marker"; "burn"; "start"; "blocked"; "end"; "stun"; "consumed"; "ended" ] label
    eq 100 ended.Units["a"].Hp
    eq (Some 1) (instance "a" "late" ended).RemainingTurns
    eq 1L ended.Units["a"].TurnsConsumed
    let final, events = turn "a" "unused" [] triggers ended
    eq false (Map.containsKey "late" final.Units["a"].Statuses)
    eq true (events |> List.exists (function StatusRemoved("a", "late", _, Expired) -> true | _ -> false))

[<Test>]
let ``new statuses tick only if their boundary is still ahead`` () =
    let timed id duration = definition id (fun p -> { p with Duration = duration })
    let before = timed "before" (OwnerTurnStart 1)
    let duringStart = timed "during-start" (OwnerTurnStart 1)
    let duringEnd = timed "during-end" (OwnerTurnEnd 1)
    let atAcquire =
        { Trigger.create "acquire" OnTurnAcquired (apply Self (ApplyDefined("before", number 0))) with
            Source = Owner; Eligibility = passive }
    let triggers = TriggerEvaluator.compileWithStatuses [ before; duringStart; duringEnd ] [ "a", atAcquire ]
    let state, events =
        turn "a" "grant" [ grant "a" "during-start" "a" 0; grant "a" "during-end" "a" 0 ] triggers (fresh ())
    eq [ "before"; "during-end" ] (events |> List.choose (function StatusRemoved(_, id, _, Expired) -> Some id | _ -> None))
    eq (Some 1) (instance "a" "during-start" state).RemainingTurns

[<Test>]
let ``ordered phase reactions run before faster later phases, with effective speed within a phase`` () =
    let timed = definition "timed" (fun p -> { p with Duration = OwnerTurnEnd 1 })
    let speed = definition "speed" (fun p ->
        { p with Modifiers = [ { Stat = SpeedStat; Amount = Flat(r 150); Condition = Always } ] })
    let prepare = TriggerEvaluator.compileWithStatuses [ timed; speed ] []
    let seeded, _ = turn "e" "prepare" [ grant "a" "timed" "e" 0; grant "b" "speed" "e" 0 ] prepare (fresh ())
    let observe id kind =
        { Trigger.create id kind (Sequence []) with Eligibility = passive; Limit = PerBattle 1 }
    let triggers =
        TriggerEvaluator.compileWithStatuses [ timed; speed ]
            [ "e", observe "acquired" OnTurnAcquired
              "b", observe "start" OnTurnStarted
              "b", { observe "deferred" OnTurnAcquired with Boundary = AfterTurnSettlement }
              "e", observe "expire" OnStatusRemoved
              "b", observe "consumed" OnTurnConsumed
              "b", observe "end-fast" OnTurnEnded
              "a", observe "end-slow" OnTurnEnded ]
    let _, events = turn "a" "selected" [] triggers seeded
    eq [ "acquired", "e"; "start", "b"; "selected", "a"; "expire", "e"
         "consumed", "b"; "end-fast", "b"; "end-slow", "a"; "deferred", "b" ] (actions events)

[<Test>]
let ``event removal bypasses dispel immunity and forced removal is distinguished`` () =
    let eventStatus = definition "bound" (fun p -> { p with Dispellable = false; Duration = UntilEvent SourceDied })
    let locked = definition "locked" (fun p -> { p with Dispellable = false })
    let triggers = TriggerEvaluator.compileWithStatuses [ eventStatus; locked ] []
    let seeded, _ = turn "a" "grant" [ grant "a" "bound" "b" 0; grant "a" "locked" "b" 0 ] triggers (fresh ())
    let after, events =
        turn "e" "clear" [ RemoveStatus("a", "bound"); RemoveStatus("a", "locked")
                           ForceRemoveStatus("a", "locked"); Damage("b",100) ] triggers seeded
    eq Map.empty after.Units["a"].Statuses
    eq [ "locked", Forced; "bound", EndCondition ] (events |> List.choose (function
        | StatusRemoved("a", id, _, reason) -> Some(id, reason)
        | _ -> None))

[<TestCase(false)>]
[<TestCase(true)>]
let ``status trigger limits are isolated and replacement refresh and removal have distinct lifetimes`` rolling =
    let limit = if rolling then Activation.perTurns 100 1 else PerBattle 1
    let same = { Trigger.create "same" OnActionStarted (Sequence []) with
                    Condition = Some(EventSkillIs "cast"); Limit = limit; Eligibility = passive }
    let a = { definition "a" (fun p -> { p with StackPolicy = Independent }) with Triggers = [ same ] }
    let b = { definition "b" (fun p -> { p with StackPolicy = RefreshDuration }) with Triggers = [ same ] }
    let c = { definition "c" id with Triggers = [ same ] }
    let triggers = TriggerEvaluator.compileWithStatuses [ a; b; c ] [ "a", same ]
    let grant id = grant "a" id "a" 0
    let initial, _ = turn "a" "setup" [ grant "a"; grant "a"; grant "b"; grant "c" ] triggers (fresh ())
    let cast state = turn "a" "cast" [] triggers state
    let count events = actions events |> List.filter (fun (id, _) -> id = "same") |> List.length
    let used, events = cast initial
    eq 5 (count events)
    eq 5 (cast initial |> snd |> count)
    eq 0 (cast used |> snd |> count)
    let refreshed, _ = turn "a" "reapply" [ grant "b"; grant "c"; RemoveStatus("a", "a") ] triggers used
    let after, events = cast refreshed
    eq 1 (count events)
    let retained = if rolling then TurnActivationHistory [ 1L ] else BattleActivationCount 1
    eq (Some retained) (Map.tryFind "same" (instance "a" "b" after).Activations)
    let reapplied, _ = turn "a" "reapply" [ grant "a"; RemoveStatus("a", "b"); grant "b" ] triggers after
    eq 2 (cast reapplied |> snd |> count)

[<Test>]
let ``each status instance has an independent action limit and effect context`` () =
    let effect = apply (RoleTarget StatusSource) (ChangeGauge(Multiply(StatusValue, StatusStacks)))
    let trigger = { Trigger.create "same" OnAttackHit effect with Limit = PerAction 1; Eligibility = passive }
    let inherent = { trigger with Payload = IndependentEffect(Sequence []) }
    let marks = { definition "marks" (fun p -> { p with StackPolicy = Independent }) with Triggers = [ trigger ] }
    let triggers = TriggerEvaluator.compileWithStatuses [ marks ] [ "b", inherent ]
    let initial, _ = turn "a" "setup" [ grant "b" "marks" "a" 4; grant "b" "marks" "b" 9 ] triggers (fresh ())
    let state, events =
        turn "e" "attack" [ Strike("a", 0, false); Strike("b", 0, false) ] triggers initial
    eq [ "attack", "e"; "same", "b"; "same", "b"; "same", "b" ] (actions events)
    eq (r 4, r 9) (state.Units["a"].Gauge, state.Units["b"].Gauge)

[<TestCase(true)>]
[<TestCase(false)>]
let ``status-bound reservations honor their execution policy after removal`` requiresStatus =
    let trigger =
        { Trigger.create "pending" OnActionStarted (apply Self (ChangeGauge StatusValue)) with
            Limit = PerAction 1; Eligibility = passive; RequiresStatus = requiresStatus
            Condition = Some(EventSkillIs "clear") }
    let status = { definition "mark" id with Triggers = [ trigger ] }
    let triggers = TriggerEvaluator.compileWithStatuses [ status ] []
    let initial, _ = turn "a" "setup" [ grant "b" "mark" "a" 7 ] triggers (fresh ())
    let after, events = turn "a" "clear" [ RemoveStatus("b", "mark") ] triggers initial
    eq (if requiresStatus then r 0 else r 7) after.Units["b"].Gauge
    eq requiresStatus (events |> List.exists (function ActionCancelled action -> action.Choice.SkillId = "pending" | _ -> false))

[<Test>]
let ``Mandala uses live ally facts and effective enemy attack through skipped turns and removal`` () =
    let enemy = { target Enemies with RankBy = Some(Attack, Highest); Limit = Some 1 }
    let strike =
        { Trigger.create "strike" OnTurnEnded
            (Sequence [ apply Chosen (DealDamage(number 10)); apply Self (ChangeGauge(number 15)) ]) with
            Source = OtherAlly; Targets = Some enemy; Eligibility = passive }
    let mandala =
        { definition "mandala" (fun p ->
            { p with Modifiers = [ { Stat = SpeedStat; Amount = Rate(Rational.ofDecimal -0.9m)
                                     Condition = HasLivingOtherAlly } ] }) with Triggers = [ strike ] }
    let attackBoost = definition "attack" (fun p ->
        { p with Modifiers = [ { Stat = AttackStat; Amount = Flat(r 50); Condition = Always } ] })
    let triggers = TriggerEvaluator.compileWithStatuses [ mandala; attackBoost ] []
    let initial =
        Battle.initializeWithAttack (Map [ "e", 40; "boosted", 20; "dead", 200 ])
            [ participant "a" "red" 20m; participant "m" "red" 100m
              participant "e" "blue" 50m; participant "boosted" "blue" 50m; participant "dead" "blue" 100m ] |> ok
    let seeded, _ =
        turn "e" "setup"
            [ Damage("dead",100); grant "m" "mandala" "a" 0; grant "boosted" "attack" "e" 0
              ApplyStatus("a", "stun", { RemainingTurns = 1; BlocksAction = true; TurnStartDamage = 0 }) ] triggers initial
    let slowed = seeded |> ready Set.empty |> scheduled triggers
    eq "e" slowed.Turn.ActorId
    eq (r 2) slowed.State.Time
    let tied = seeded |> ready (Set.ofList [ "m"; "e" ]) |> scheduled triggers
    eq "e" tied.Turn.ActorId
    eq (r 10) (stat SpeedStat "m" seeded)
    let reacted, events = turn "a" "unused" [] triggers seeded
    eq true (events |> List.exists (function ActionSkipped(_, ActionBlocked) -> true | _ -> false))
    eq 90 reacted.Units["boosted"].Hp
    eq 100 reacted.Units["e"].Hp
    eq (r 15) reacted.Units["m"].Gauge
    eq [ "strike", "m" ] (actions events)

    let lone, _ = turn "e" "kill" [ Damage("a", 100) ] triggers reacted
    eq (r 100) (stat SpeedStat "m" lone)
    eq "m" (lone |> ready Set.empty |> scheduled triggers).Turn.ActorId
    let restored, _ = turn "m" "revive" [ Revive("a", 50) ] triggers lone
    eq (r 10) (stat SpeedStat "m" restored)
    let cleared, events = turn "a" "dispel" [ RemoveStatus("m", "mandala") ] triggers restored
    eq [ "dispel", "a" ] (actions events)
    eq true (events |> List.exists (function StatusRemoved("m", "mandala", _, Dispelled) -> true | _ -> false))
    eq (r 100) (stat SpeedStat "m" cleared)
    let reapplied, events = turn "a" "reapply" [ grant "m" "mandala" "a" 0 ] triggers cleared
    eq (r 10) (stat SpeedStat "m" reapplied)
    eq [ "reapply", "a"; "strike", "m" ] (actions events)

let private snapshotSlow id refresh stacking =
    definition id (fun p ->
        { p with
            Duration = OwnerTurnEnd 2
            DurationTick = SkipHolderGrantTurn
            StackPolicy = stacking
            ModifierRefresh = refresh
            Modifiers =
                [ { Stat = SpeedStat
                    Amount = Rate(Rational.ofDecimal -0.9m)
                    Condition = OnApplication HasLivingOtherAlly } ] })

let private snapshotBattle () =
    Battle.initialize
        [ participant "a" "red" 200m; participant "b" "red" 25m; participant "e" "blue" 200m ]
    |> ok

[<Test>]
let ``captured modifier uses current ally facts at application and opted-in reapplication`` () =
    let slow = snapshotSlow "snapshot" RecheckApplicationConditions RefreshDuration
    let boost =
        definition "boost" (fun p ->
            { p with Modifiers = [ { Stat = SpeedStat; Amount = Flat(r 100); Condition = Always } ] })
    let tracked =
        { Trigger.create "tracked" OnTurnEnded (Sequence []) with Source = Enemy; Limit = PerBattle 1 }
    let triggers = TriggerEvaluator.compileWithStatuses [ { slow with Triggers = [ tracked ] }; boost ] []
    let run label operations state = turn "e" label operations triggers state
    let speed = stat SpeedStat "a"
    let initial = snapshotBattle ()
    let slowed, _ = run "grant" [ grant "a" "snapshot" "a" 8; grant "e" "snapshot" "e" 0 ] initial
    eq (r 200, r 20, r 200) (speed initial, speed slowed, stat SpeedStat "e" slowed)
    let lone, _ = run "kill" [ Damage("b", 100) ] slowed
    eq (true, r 20) (lone.Units["b"].IsDead, speed lone)

    let prior = instance "a" "snapshot" lone
    eq false (Map.isEmpty prior.Activations)
    let extension = apply Chosen (ExtendDefinedStatus("snapshot", number 3))
    let extensionRules =
        { script "extend" [] with
            Choices = fun _ _ -> [ { SkillId = "extend"; BurstLevel = 0; Targets = [ "a" ] } ]
            Effects = fun action -> EffectEvaluator.steps action extension }
    let extended, events = lone |> ready (Set.singleton "e") |> step extensionRules triggers |> complete
    let lengthened = instance "a" "snapshot" extended
    eq { prior with RemainingTurns = Some 5 } lengthened
    eq (r 20) (speed extended)
    eq [ StatusDurationExtended("a", "snapshot", prior, lengthened) ]
        (events |> List.filter (function StatusDurationExtended _ | StatusRefreshed _ -> true | _ -> false))

    let faster, _ = run "boost" [ grant "a" "boost" "e" 0 ] extended
    let steady, _ = run "clear boost" [ RemoveStatus("a", "boost") ] faster
    eq (r 30, r 20) (speed faster, speed steady)
    let regranted, _ = run "regrant" [ grant "a" "snapshot" "e" 99 ] steady
    let renewed = instance "a" "snapshot" regranted
    eq { prior with RemainingTurns = Some 2; ActiveApplicationModifiers = Set.empty } renewed
    eq (r 200) (speed regranted)

    // A revival changing only a later application is a model hypothesis.
    let revived, _ = run "revive" [ Revive("b", 100) ] regranted
    let slowedAgain, _ = run "regrant" [ grant "a" "snapshot" "e" 0 ] revived
    let cleared, _ = run "clear" [ RemoveStatus("a", "snapshot") ] slowedAgain
    eq (r 200, r 20, r 200) (speed revived, speed slowedAgain, speed cleared)

[<Test>]
let ``ordinary duration refresh and stacking preserve captured conditions`` () =
    let keep = snapshotSlow "keep" KeepApplicationConditions RefreshDuration
    let stacks = snapshotSlow "stacks" KeepApplicationConditions (AddStacks 2)
    let triggers = TriggerEvaluator.compileWithStatuses [ keep; stacks ] []
    let run label operations state = turn "e" label operations triggers state
    let armed, _ = snapshotBattle () |> run "setup" [ grant "a" "keep" "e" 0; grant "a" "stacks" "e" 0 ]
    let alone, _ = run "kill" [ Damage("b", 100) ] armed
    let renewed, _ = run "again" [ grant "a" "keep" "e" 0; grant "a" "stacks" "e" 0 ] alone
    for id in [ "keep"; "stacks" ] do
        eq (instance "a" id alone).ActiveApplicationModifiers (instance "a" id renewed).ActiveApplicationModifiers
    eq 2 (instance "a" "stacks" renewed).Stacks

[<Test>]
let ``captured conditions are independent across immutable resumes`` () =
    let slow = snapshotSlow "snapshot" RecheckApplicationConditions RefreshDuration
    let triggers = TriggerEvaluator.compileWithStatuses [ slow ] []
    let seeded, _ =
        snapshotBattle ()
        |> turn "e" "setup" [ grant "a" "snapshot" "e" 0; Damage("b", 100) ] triggers
    let options = [ choice "alone"; choice "revived" ]
    let rules =
        { script "unused" [] with
            Choices = fun _ _ -> options
            Effects = fun action ->
                [ fun _ _ ->
                    [ if action.Choice.SkillId = "revived" then Revive("b", 100)
                      grant "a" "snapshot" "e" 0 ] ] }
    let decision =
        match seeded |> ready (Set.singleton "e") |> Battle.advanceWithTriggers rules triggers |> ok with
        | AwaitAction decision -> decision
        | other -> failwithf "Expected decision, got %A" other
    let run option = Battle.resume option decision |> ok |> complete
    let alone = run options[0]
    let revived = run options[1]
    eq (r 200, r 20, r 20) (stat SpeedStat "a" (fst alone), stat SpeedStat "a" (fst revived), stat SpeedStat "a" decision.State)
    eq alone (run options[0])
