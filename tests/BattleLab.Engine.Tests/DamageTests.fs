module BattleLab.Engine.Tests.DamageTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private ok = function Ok value -> value | Error error -> failwithf "Expected success: %A" error
let private r = Rational.ofInt
let private apply source operation = ForTargets(Target.create source, operation)
let private passive = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false; RequiresRevivalAllowed = false }

let private participant id team hp =
    { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = 0m }
      Team = team; MaxHp = hp ; BattleType = None}

let private fresh () =
    [ participant "e" "blue" 1000; participant "a" "red" 1000; participant "b" "red" 1000
      participant "c" "red" 1000; participant "d" "red" 100 ]
    |> Battle.initialize |> ok

let private define id rules =
    { Policy = { StatusPolicy.create id with Interceptors = rules }; Triggers = []; DamageRateModifiers = [] }

let private shield = define "shield" [ DamageInterceptor.incoming AbsorbWithStatusValue ]
let private immortal = define "immortal" [ DamageInterceptor.incoming (RetainHp 1) ]
let private invincible = define "invincible" [ DamageInterceptor.incoming BlockDamage ]
let private share id rate priority =
    define id [ { DamageInterceptor.incoming (ShareDamage(Rational.ofDecimal rate)) with
                    Scope = OtherAllyIncoming; Priority = priority } ]

let private grant holder status amount = ApplyDefinedStatus(holder, status, holder, r amount)
let private value holder status (state: BattleState) = state.Units[holder].Statuses[status].Head.Value
let private results events = events |> List.choose (function DamageResolved result -> Some result | _ -> None)
let private hits events = events |> List.choose (function AttackHit info -> Some info | _ -> None)

let private arm actor (state: BattleState) =
    let units = state.Units |> Map.map (fun id unit -> { unit with Gauge = r (if id = actor then 100 else 0) })
    { state with Units = units }

let private rule skill effects =
    { Choices = fun _ _ -> [ { SkillId = skill; BurstLevel = 0; Targets = [] } ]
      Effects = effects
      ResolveTargets = fun _ action -> Some action.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

let private complete battleRules triggers state =
    let result =
        match Battle.advanceWithTriggers battleRules triggers state |> ok with
        | AwaitAction decision -> Battle.resume decision.Choices.Head decision |> ok
        | progress -> progress
    match result with
    | TurnCompleted(state, events, _) -> state, events
    | other -> failwithf "Expected completed turn: %A" other

let private turn actor skill operations triggers state =
    state |> arm actor |> complete (rule skill (fun _ -> [ fun _ _ -> operations ])) triggers

[<TestCase(false, false, 4500)>]
[<TestCase(false, true, 3900)>]
[<TestCase(true, false, 3500)>]
[<TestCase(true, true, 2900)>]
let sameTurnBlocksLaterHitsPerReceiverAndTracksOptionalSpend includeShield spendPeriodic expected =
    let normal = Set.ofList [AttackDamageKind; AdditionalDamage; SharedDamage]
    let budget =
        { MaxHpFraction = Rational.ofDecimal 0.45m
          Basis = if includeShield then HpLossAndShield else HpLoss
          CappedKinds = normal
          ConsumingKinds = if spendPeriodic then Set.add PeriodicDamage normal else normal }
    let cap = define "budget" [DamageInterceptor.incoming (SharedTurnBudget budget)]
    let triggers = TriggerEvaluator.compileWithStatuses [cap; shield] []
    let initial =
        [participant "e" "blue" 10000; participant "a" "red" 10000; participant "b" "red" 10000]
        |> Battle.initialize |> ok
    let hitsOnA = List.replicate 12 (Strike("a", 600, false))
    let first, events =
        turn "e" "strike"
            ([ grant "a" "budget" 0; grant "b" "budget" 0
               InflictDamage("a", 600, DamageProfile.periodic); grant "a" "shield" 1000 ]
             @ hitsOnA @ [Strike("b", 6000, false); GrantExtraTurn "e"]) triggers initial
    let firstStrikes = hits events |> List.filter (fun hit -> hit.TargetId = "a")
    eq 12 firstStrikes.Length
    eq 0 (List.last firstStrikes).HpLost
    eq expected (firstStrikes |> List.sumBy _.HpLost)
    eq (9400 - expected, 5500) (first.Units["a"].Hp, first.Units["b"].Hp)
    let second, secondEvents = turn "e" "strike" [Strike("b", 6000, false)] triggers first
    eq [4500] (hits secondEvents |> List.map _.HpLost)
    eq (Some Extra) (secondEvents |> List.tryPick (function TurnAcquired picked -> Some picked.Source | _ -> None))
    let _, thirdEvents = turn "e" "strike" [Strike("b", 6000, false)] triggers second
    eq [1000] (hits thirdEvents |> List.map _.HpLost)
    eq (Some Normal) (thirdEvents |> List.tryPick (function TurnAcquired picked -> Some picked.Source | _ -> None))

[<Test>]
let mixedClipSettlesOnceBeforeSharingShieldFloorsAndSourceDeath () =
    let mark = { Policy = { StatusPolicy.create "mark" with Duration = OwnerTurnEnd 2; EndsOnSourceDeath = true }; Triggers = []; DamageRateModifiers = [] }
    let guard = share "guard" 0.4m 0
    let triggers = TriggerEvaluator.compileWithStatuses [shield; immortal; guard; mark] []
    let initial = fresh ()
    let units = initial.Units |> Map.add "a" { initial.Units["a"] with Hp = 33 }
                              |> Map.add "d" { initial.Units["d"] with Hp = 12 }
    let initial = { initial with Units = units }
    let input =
        { AttackStat = 101I; SkillFactor = 1000I; HitFactor = 1000I; Defense = 1000I; PiercePowerRate = 0I
          FlatPiercePower = 0I; DamageRate = 1000I; ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    let plan =
        { Input = input; CriticalDamageRate = 1500I; FinalDamageIncrease = 0I; EvadeChance = r 0; CriticalChance = r 0
          OpeningDecision = ResolveHitAs CriticalHit; Hits = [400, 2, None; 200, 0, Some(ResolveHitAs MissedHit)] }
    let after, events =
        turn "e" "cast"
            [ grant "a" "shield" 12; grant "d" "shield" 8; grant "d" "guard" 0; grant "a" "immortal" 0
              ApplyDefinedStatus("d", "mark", "a", r 0)
              ApplyScaledDamage("a", plan, (DamageProfile.attack false).Policy)
              RemoveStatus("a", "immortal"); Damage("a", 1) ] triggers initial
    let damage = results events
    // 30 + 30 + 5 is corrected to 75 by the critical total-factor reference.
    // The guard receives 30; shields absorb 12 and 8; both units reach their floors.
    eq [("a",75,30,12,32,1); ("d",30,0,8,11,11); ("a",1,0,0,1,0)]
        (damage |> List.map (fun x -> x.Context.TargetId,x.Context.Requested,x.Shared,x.Absorbed,x.HpLost,x.Limited))
    eq 1 (hits events).Length
    eq true (hits events).Head.Result.Context.Profile.IsCritical
    eq 0I after.Random.DrawCount
    eq (true, 1L, 1) (after.Units["a"].IsDead, after.Units["a"].DeathCount, after.Units["d"].Hp)
    let order = events |> List.choose (function
        | DamageResolved x -> Some $"damage:{x.Context.TargetId}"
        | ShieldAbsorbed(context, _) -> Some $"shield:{context.TargetId}"
        | Died "a" -> Some "death:a"
        | StatusRemoved("d", "mark", _, SourceDeath) -> Some "end:mark"
        | _ -> None)
    eq ["damage:a"; "shield:a"; "damage:d"; "shield:d"; "damage:a"; "death:a"; "end:mark"] order

[<Test>]
let ``attack critical and damage cause are independent with action and target history`` () =
    let flags = { DamageProfile.additional with IsAttackHit = true; IsCritical = true }
    let triggers = TriggerEvaluator.compile []
    let _, events =
        turn "e" "cast"
            [ Strike("a", 0, false); Damage("b", 5); InflictDamage("c", 7, flags)
              InflictDamage("a", 2, { flags with IsAttackHit = false }) ] triggers (fresh ())
    let all = results events
    eq [ 1L; 2L; 3L; 4L ] (all |> List.map (fun x -> x.Context.Id.Index))
    eq [ "a"; "c" ] (hits events |> List.map _.TargetId)
    eq [ "b"; "c"; "a" ] (events |> List.choose (function DamageApplied info -> Some info.TargetId | _ -> None))
    eq [ AttackDamageKind; AdditionalDamage; AdditionalDamage; AdditionalDamage ]
        (all |> List.map (fun x -> x.Context.Profile.Kind))
    eq [ false; false; true; true ] (all |> List.map (fun x -> x.Context.Profile.IsCritical))
    for item in all do
        eq "e" item.Context.SourceId
        eq (Some { TurnNumber = 1L; Ordinal = 1 }) (item.Context.Origin |> Option.map _.Id)
        eq (Some "cast") (item.Context.Origin |> Option.map (fun trace -> trace.Action.Choice.SkillId))
        eq (Some Selected) (item.Context.Origin |> Option.map (fun trace -> trace.Action.Kind))

[<Test>]
let ``shields absorb partially and fully then deplete or replace without mutating the input`` () =
    let triggers = TriggerEvaluator.compileWithStatuses [ shield ] []
    let initial, _ = turn "e" "buff" [ grant "a" "shield" 500; grant "b" "shield" 500; grant "c" "shield" 1000 ] triggers (fresh ())
    let perform = turn "e" "cast" [ Strike("a",300,false); Strike("b",700,false); Strike("c",500,false) ] triggers
    let after, events = perform initial
    eq (after, events) (perform initial)
    eq (r 500) (value "a" "shield" initial)
    eq (1000, r 200) (after.Units["a"].Hp, value "a" "shield" after)
    eq (800, false) (after.Units["b"].Hp, Map.containsKey "shield" after.Units["b"].Statuses)
    eq (r 500) (value "c" "shield" after)
    eq initial.Units["a"].Statuses["shield"].Head.InstanceId after.Units["a"].Statuses["shield"].Head.InstanceId
    eq [ 300, 0; 500, 200; 500, 0 ] (results events |> List.map (fun x -> x.Absorbed, x.HpLost))
    eq [ "a"; "b"; "c" ] (hits events |> List.map _.TargetId)
    eq [ "b" ] (events |> List.choose (function StatusRemoved(id, "shield", _, Depleted) -> Some id | _ -> None))
    let replaced, _ = turn "e" "refresh" [ grant "c" "shield" 300 ] triggers after
    eq (r 300) (value "c" "shield" replaced)

[<Test>]
let ``modifier priority precedes transfer and shields and invincibility prevents both`` () =
    let modify =
        define "modify"
            [ { DamageInterceptor.incoming (AddDamage 20) with Priority = 10 }
              { DamageInterceptor.incoming (ScaleDamage(Rational.ofDecimal 0.5m)) with Priority = 5 } ]
    let shares = share "share" 0.5m 100
    let highShield = define "high" [ { DamageInterceptor.incoming AbsorbWithStatusValue with Priority = 20 } ]
    let triggers = TriggerEvaluator.compileWithStatuses [ invincible; modify; shares; shield; highShield ] []
    let initial, _ =
        turn "e" "buff"
            [ grant "a" "invincible" 0; grant "a" "modify" 0; grant "a" "shield" 20
              grant "a" "high" 10; grant "d" "share" 0 ] triggers (fresh ())
    let blocked, events = turn "e" "blocked" [ Strike("a",100,true) ] triggers initial
    let result = (results events).Head
    eq (60,60,0,0,0) (result.Modified,result.Blocked,result.Shared,result.Absorbed,result.HpLost)
    eq 1 (hits events).Length
    eq 0 (events |> List.filter (function DamageApplied _ -> true | _ -> false) |> List.length)
    eq (r 20, r 10) (value "a" "shield" blocked, value "a" "high" blocked)
    let _, events = turn "e" "unblocked" [ RemoveStatus("a","invincible"); Strike("a",100,false) ] triggers blocked
    let root, child = (results events)[0], (results events)[1]
    eq (60,30,30,0) (root.Modified,root.Shared,root.Absorbed,root.HpLost)
    eq [ "high"; "shield" ] (events |> List.choose (function ShieldAbsorbed(_, used) -> Some used.Instance.Definition.Id | _ -> None))
    eq ("d",30) (child.Context.TargetId,child.HpLost)

[<Test>]
let ``immortality cannot heal zero and protects through the owner's periodic damage`` () =
    let timed = { immortal with Policy = { immortal.Policy with Duration = OwnerTurnEnd 1; DurationTick = SkipHolderGrantTurn; StackPolicy = RefreshDuration } }
    let triggers = TriggerEvaluator.compileWithStatuses [ timed ] []
    let setup, events =
        turn "e" "hit"
            [ grant "d" "immortal" 0; Strike("d",150,false); Damage("d",5)
              ApplyStatus("d","dot",{ RemainingTurns = 1; BlocksAction = false; TurnStartDamage = 5 }) ] triggers (fresh ())
    eq 1 setup.Units["d"].Hp
    eq [ 99,51; 0,5 ] (results events |> List.map (fun x -> x.HpLost,x.Limited))
    let ended, events = turn "d" "unused" [] triggers setup
    eq (1,false) (ended.Units["d"].Hp,ended.Units["d"].IsDead)
    let dot = (results events).Head
    eq (1,0,5) (dot.HpFloor,dot.HpLost,dot.Limited)
    eq ("e", None) (dot.Context.SourceId, dot.Context.Origin)
    eq [ "dot"; "expired" ] (events |> List.choose (function
        | StatusRemoved("d","immortal",_,Expired) -> Some "expired"
        | DamageResolved value when value.Context.Profile.Kind = PeriodicDamage -> Some "dot"
        | Died "d" -> Some "death"
        | _ -> None))
    let _, events =
        turn "e" "zero"
            [ Strike("d",200,false); grant "d" "immortal" 0; Damage("d",25) ] triggers (fresh ())
    let last = results events |> List.last
    eq (0,0,25) (last.HpBefore,last.HpAfter,last.Limited)

[<Test>]
let ``transfer truncates selects one candidate and reenters only non-transfer stages`` () =
    let best = share "best" 0.25m 10
    let fallback = share "fallback" 0.5m 0
    let triggers = TriggerEvaluator.compileWithStatuses [ best; fallback; invincible ] []
    let initial, _ =
        turn "e" "buff" [ grant "b" "fallback" 0; grant "d" "best" 0; grant "d" "invincible" 0 ] triggers (fresh ())
    let after, events = turn "e" "cast" [ Strike("a",101,true) ] triggers initial
    let root, child = (results events)[0], (results events)[1]
    eq (25,76,924) (root.Shared,root.HpLost,after.Units["a"].Hp)
    eq (SharedDamage,false,false,false,25,0) (child.Context.Profile.Kind,child.Context.Profile.IsAttackHit,
        child.Context.Profile.IsCritical,child.Context.Profile.CanKill,child.Blocked,child.Shared)
    eq (Some { ParentId = root.Context.Id; FromTargetId = "a" }) child.Context.Transfer
    eq root.Context.Origin child.Context.Origin
    eq 1 (hits events).Length
    eq 1000 after.Units["b"].Hp

[<TestCase(false)>]
[<TestCase(true)>]
let ``area damage shares in target order and settles direct death before survivor healing`` directFirst =
    let guard = share "guard" 0.5m 0
    let heal =
        { Trigger.create "heal" OnDeath (apply Allies (RestoreHp(number 20))) with
            Target = OtherAlly; Limit = PerBattle 1; Eligibility = passive }
    let triggers = TriggerEvaluator.compileWithStatuses [ guard ] [ "a", heal ]
    let initial, _ = turn "e" "buff" [ grant "d" "guard" 0 ] triggers (fresh ())
    let targets = if directFirst then [ "d"; "a"; "b"; "c" ] else [ "a"; "b"; "c"; "d" ]
    let ops = targets |> List.map (fun id -> Strike(id,(if id = "d" then 200 else 300),true))
    let after, events = turn "e" "aoe" ops triggers initial
    let all = results events
    eq targets (hits events |> List.map _.TargetId)
    eq 4 (hits events |> List.filter (fun hit -> hit.Result.Context.Profile.IsCritical) |> List.length)
    eq (if directFirst then [ "d"; "a"; "b"; "c" ] else [ "a"; "d"; "b"; "d"; "c"; "d"; "d" ])
        (all |> List.map (fun hit -> hit.Context.TargetId))
    eq (if directFirst then [] else [ 99; 0; 0 ])
        (all |> List.choose (fun hit -> hit.Context.Transfer |> Option.map (fun _ -> hit.HpLost)))
    eq 1100 (all |> List.sumBy _.HpAttempted)
    eq true after.Units["d"].IsDead
    eq 0 after.Units["d"].Hp
    for id in [ "a"; "b"; "c" ] do eq (if directFirst then 720 else 870) after.Units[id].Hp
    eq [ "death"; "a"; "b"; "c" ] (events |> List.choose (function
        | Died "d" -> Some "death" | Healed change -> Some change.TargetId | _ -> None))

[<Test>]
let ``DSL totals include both damage allocations and count the source hit once`` () =
    let guard = share "guard" 0.5m 0
    let triggers = TriggerEvaluator.compileWithStatuses [ guard ] []
    let initial, _ = turn "e" "guard" [ grant "d" "guard" 0 ] triggers (fresh ())
    let attack =
        Sequence
            [ ForTargets({ Target.create Enemies with Limit = Some 1 }, DealCriticalDamage(number 300))
              When(Compare(HitCount CurrentAction, Equal, number 1),
                   apply Self (ChangeGauge(TotalDamage CurrentAction)))
              When(Compare(DistinctHitCount CurrentAction, Equal, number 1),
                   apply Self (ChangeGauge(TotalHpLost CurrentAction))) ]
    let after, _ =
        initial |> arm "e" |> complete (rule "cast" (fun action -> EffectEvaluator.steps action attack)) triggers
    eq (r 549) after.Units["e"].Gauge

[<Test>]
let ``attached effects read current stacks and current shield values even within one action`` () =
    let reaction =
        { Trigger.create "read" OnActionStarted
            (Sequence [ apply Self (DealDamageWith(DamageProfile.additional,number 4))
                        apply Self (ChangeGauge(Add(StatusValue,StatusStacks)))
                        apply Self (ChangeGauge(Add(StatusValueAtEvent,StatusStacksAtEvent))) ]) with
            Condition = Some(EventSkillIs "cast"); Eligibility = passive; Limit = PerBattle 1 }
    let stackShield = { shield with Policy = { shield.Policy with StackPolicy = AddStacks 5 }; Triggers = [ reaction ] }
    let triggers = TriggerEvaluator.compileWithStatuses [ stackShield ] []
    let initial, _ = turn "e" "setup" [ grant "a" "shield" 10 ] triggers (fresh ())
    let after, _ = turn "e" "cast" [ grant "a" "shield" 20 ] triggers initial
    eq (r 6) (value "a" "shield" after)
    eq (Some(BattleActivationCount 1)) (after.Units["a"].Statuses["shield"].Head.Activations |> Map.tryFind "read")
    eq (r 19) after.Units["a"].Gauge

[<Test>]
let ``a shield depleted by the running reaction exposes its terminal value`` () =
    let reaction =
        { Trigger.create "read" OnActionStarted
            (Sequence [ apply Self (DealDamageWith(DamageProfile.additional,number 10))
                        apply Self (ChangeGauge StatusValue) ]) with
            Condition = Some(EventSkillIs "cast"); Eligibility = passive }
    let triggers = TriggerEvaluator.compileWithStatuses [ { shield with Triggers = [ reaction ] } ] []
    let initial, _ = turn "e" "setup" [ grant "a" "shield" 10 ] triggers (fresh ())
    let after, events = turn "e" "cast" [] triggers initial
    eq (r 0) after.Units["a"].Gauge
    eq true (events |> List.exists (function StatusRemoved("a","shield",_,Depleted) -> true | _ -> false))

[<TestCase(false)>]
[<TestCase(true)>]
let ``replacement never rebinds an existing reservation to the new status ID instance`` requiresStatus =
    let reaction =
        { Trigger.create "read" OnActionStarted (apply Self (ChangeGauge StatusValue)) with
            RequiresStatus = requiresStatus; Condition = Some(EventSkillIs "cast"); Eligibility = passive }
    let status = { shield with Triggers = [ reaction ] }
    let triggers = TriggerEvaluator.compileWithStatuses [ status ] []
    let initial, _ = turn "e" "setup" [ grant "a" "shield" 10 ] triggers (fresh ())
    let after, events = turn "e" "cast" [ RemoveStatus("a","shield"); grant "a" "shield" 50 ] triggers initial
    eq (r 50) (value "a" "shield" after)
    eq (r (if requiresStatus then 0 else 10)) after.Units["a"].Gauge
    eq requiresStatus (events |> List.exists (function ActionCancelled action -> action.Choice.SkillId = "read" | _ -> false))

[<TestCase(false)>]
[<TestCase(true)>]
let ``sharing shield deltas preserve the reservation ledger of the same instance`` rolling =
    let limit = if rolling then Activation.perTurns 2 1 else PerBattle 1
    let reaction =
        { Trigger.create "guard-crit" OnAttackHit (apply Self (ChangeGauge(number 1))) with
            Source = Enemy; Condition = Some EventWasCritical
            Limit = limit; RequiresStatus = false; Eligibility = passive }
    let guard =
        { shield with
            Policy = { shield.Policy with Interceptors = shield.Policy.Interceptors @ (share "share" 0.5m 0).Policy.Interceptors }
            Triggers = [ reaction ]; DamageRateModifiers = [] }
    let triggers = TriggerEvaluator.compileWithStatuses [ guard ] []
    let seed, _ = turn "e" "setup" [ grant "d" "shield" 150 ] triggers (fresh ())
    let attack amount = Strike("a",amount,true)
    let cast = turn "e" "cast" [ attack 100; attack 100 ] triggers
    let fired events = events |> List.filter (function EffectActivated trace -> trace.Action.Choice.SkillId = "guard-crit" | _ -> false)
    let after, events = cast seed
    eq 1 (fired events).Length
    eq (after, events) (cast seed)
    let active = after.Units["d"].Statuses["shield"].Head
    eq (r 50) active.Value
    eq (Some(if rolling then TurnActivationHistory [ 0L ] else BattleActivationCount 1)) (Map.tryFind "guard-crit" active.Activations)
    eq Map.empty seed.Units["d"].Statuses["shield"].Head.Activations

    let depleted, follow = turn "e" "follow" [ attack 100 ] triggers after
    eq [] (fired follow)
    let removed = follow |> List.choose (function StatusRemoved("d","shield",status,Depleted) -> Some status | _ -> None)
    eq [ active.Activations ] (removed |> List.map _.Activations)
    eq false (Map.containsKey "shield" depleted.Units["d"].Statuses)
    let _, oneTurnDepleted = turn "e" "triple" [ attack 100; attack 100; attack 100 ] triggers seed
    eq 1 (fired oneTurnDepleted).Length

[<Test>]
let ``periodic damage carries its applier through HP death and depletion events`` () =
    let check id event =
        { Trigger.create id event
            (When(And(Compare(StatOf(EventSource, MaxHp), Equal, number 1000),
                       Compare(StatOf(TurnActor, MaxHp), Equal, number 100)),
                apply (RoleTarget EventSource) (ChangeGauge(number 1)))) with
            Source = Enemy; Eligibility = passive }
    let triggers =
        TriggerEvaluator.compileWithStatuses [ shield ]
            [ "a", check "hp" OnHpChanged; "a", check "death" OnDeath; "a", check "depleted" OnStatusRemoved ]
    let initial, _ =
        turn "e" "apply" [ grant "d" "shield" 10
                           ApplyStatus("d","dot",{ RemainingTurns = 1; BlocksAction = false; TurnStartDamage = 200 }) ]
            triggers (fresh ())
    let after, events = turn "d" "unused" [] triggers initial
    eq (r 3) after.Units["e"].Gauge
    eq (r 0) after.Units["d"].Gauge
    let dot = (results events).Head.Context
    eq ("e", "d", None) (dot.SourceId, dot.TargetId, dot.Origin)
    eq [ "shield"; "hp"; "death" ] (events |> List.choose (function
        | DamageConsequence(context, kind) ->
            eq dot context
            match kind with DamageStatusRemoved(_, "shield", _) -> Some "shield" | DamageHpChanged _ -> Some "hp" | DamageDeath -> Some "death" | _ -> None
        | _ -> None))

[<Test>]
let ``the first lethal hit keeps its actor and action after a different follow-up overkills`` () =
    let effects (action: PendingAction) =
        [ fun _ _ ->
            if action.Kind = FollowUp then [ Strike("d",70,false) ]
            else [ Strike("d",150,false); QueueFollowUp("b", { SkillId = "assist"; BurstLevel = 0; Targets = [ "d" ] }) ] ]
    let triggers = TriggerEvaluator.compile []
    let _, events = fresh () |> arm "e" |> complete (rule "lethal" effects) triggers
    let first, overkill = (results events)[0], (results events)[1]
    eq ("e", "b", 0, 70) (first.Context.SourceId,overkill.Context.SourceId,overkill.HpLost,overkill.Overkill)
    eq [ first.Context; first.Context ] (events |> List.choose (function
        | DamageConsequence(context, DamageHpChanged _) | DamageConsequence(context, DamageDeath) -> Some context
        | _ -> None))
    eq [ "first"; "overkill"; "death" ] (events |> List.choose (function
        | DamageResolved result -> Some(if result.HpLost > 0 then "first" else "overkill")
        | Died "d" -> Some "death"
        | _ -> None))

[<Test>]
let ``shield values are truncated on grant and empty or negative grants leave existing status intact`` () =
    let ordinary = define "ordinary" []
    let triggers = TriggerEvaluator.compileWithStatuses [ shield; ordinary ] []
    let grantValue holder id amount = ApplyDefinedStatus(holder, id, "e", Rational.ofDecimal amount)
    let state, events =
        turn "e" "shield"
            [ grantValue "a" "shield" 100.5m
              grantValue "b" "shield" 0.5m
              grantValue "c" "shield" 0m
              grantValue "d" "shield" -25m
              grantValue "a" "shield" 0.5m
              grantValue "a" "ordinary" 0.5m ] triggers (fresh ())
    eq (r 100, Rational.ofDecimal 0.5m) (value "a" "shield" state, value "a" "ordinary" state)
    for id in ["b";"c";"d"] do eq false (Map.containsKey "shield" state.Units[id].Statuses)
    eq [ "a" ] (events |> List.choose (function StatusApplied(id,"shield",_) -> Some id | _ -> None))
    eq [] (events |> List.choose (function StatusReplaced(id,"shield",_,_) -> Some id | _ -> None))
    let after, _ = turn "e" "poke" [ Strike("a",40,false) ] triggers state
    eq (r 60) (value "a" "shield" after)
