module BattleLab.Engine.Tests.EffectApplicationTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private ok = function Ok value -> value | Error error -> failwithf "Expected success: %A" error
let private r = Rational.ofInt
let private rd = Rational.ofDecimal
let private apply target command = ForTargets(Target.create target, command)
let private onChosen policy effect = ForEachTarget(Target.create Chosen, Attempt(policy, effect))
let private define policy = { Policy = policy; Triggers = []; DamageRateModifiers = [] }
let private poison = define { StatusPolicy.create "poison" with Category = Debuff; StackPolicy = AddStacks 3 }
let private frost = define { StatusPolicy.create "frost" with Category = Debuff; Duration = OwnerTurnEnd 2; StackPolicy = RefreshDuration }
let private mark = define { StatusPolicy.create "mark" with Category = Unique }
let private ward =
    define { StatusPolicy.create "ward" with Category = Buff; Immunities = Set.singleton DebuffImmunity }
let private timedWard = define { ward.Policy with Duration = OwnerTurnStart 1 }
let private grant target id = apply target (ApplyDefined(id, number 0))
let private grantHere id = Execute(ApplyDefined(id, number 0))
let private normal kind = { ApplicationPolicy.create kind with ResistanceBonus = Some(number 0) }
let private guarded id = onChosen (normal (StatusEffect id)) (grantHere id)
let private choices = [ { SkillId = "cast"; BurstLevel = 0; Targets = [ "b"; "c" ] }; { SkillId = "wait"; BurstLevel = 0; Targets = [] } ]

let private rules effect =
    { Choices = fun _ _ -> choices
      Effects = fun action -> if action.Choice.SkillId = "cast" then EffectEvaluator.steps action effect else []
      ResolveTargets = fun _ action -> Some action.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

let private participant id team gauge =
    { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }; Team = team; MaxHp = 4000; BattleType = None}

let private fresh seed profiles =
    Battle.initializeWithApplicationStats seed
        (Map.ofList [ "a", 1000 ]) (Map.ofList [ "b", 2000 ])
        (Map.ofList [ "a", { DamageStats.defaults with CriticalRate = rd 0.2m; Penetration = rd 0.2m } ])
        (Map.ofList profiles)
        [ participant "a" "red" 100m; participant "b" "blue" 70m; participant "c" "blue" 60m ]
    |> ok

let private profile resistance = { ApplicationProfile.defaults with Resilience = r resistance }

let private beginTurn battleRules definitions triggers state =
    match Battle.advanceWithTriggers battleRules (TriggerEvaluator.compileWithStatuses definitions triggers) state |> ok with
    | AwaitAction decision -> decision
    | other -> failwithf "Expected a decision: %A" other

let private finish choice decision =
    match Battle.resume choice decision |> ok with
    | TurnCompleted(state, events, _) -> state, events
    | other -> failwithf "Expected completed turn: %A" other

let private run definitions effect state =
    state |> beginTurn (rules effect) definitions [] |> finish choices.Head

let private reports events = events |> List.choose (function EffectApplicationChecked check -> Some check | _ -> None)
let private rolls events =
    events |> List.choose (function RandomDecision trace -> Some trace | _ -> None)
let private outcomes events = reports events |> List.map (fun check -> check.TargetId, check.Result)
let private has id status (state: BattleState) = Map.containsKey status state.Units[id].Statuses

[<TestCase(200, 100, 100)>]
[<TestCase(100, 100, 100)>]
[<TestCase(50, 150, 50)>]
[<TestCase(100, 400, 25)>]
[<TestCase(50, 950, 10)>]
let ``resistance fits the published guide points`` effectiveness resilience expected =
    eq (rd (decimal expected / 100m)) (EffectResistance.passRate (r effectiveness) (r resilience))

[<Test>]
let ``activation failure does not roll resistance and activation success can still be resisted`` () =
    let policy = { normal (StatusEffect "poison") with Activation = Some(percent 50m) }
    let original = fresh 0UL [ "b", profile 100; "c", profile 100 ]
    let after, events = original |> run [ poison ] (onChosen policy (grantHere "poison"))
    let all = reports events
    eq [ "b", ActivationFailed; "c", ResistedApplication ] (outcomes events)
    eq [ None; Some(rd 0.5m) ] (all |> List.map _.ResistancePassRate)
    eq [ 0I, 1I; 1I, 2I; 2I, 3I ] (rolls events |> List.map (fun entry -> entry.DrawsBefore, entry.DrawsAfter))
    eq [ ApplicationActivationChance all[0].Id; ApplicationActivationChance all[1].Id; ApplicationResistanceChance all[1].Id ]
        (rolls events |> List.map (fun entry -> match entry.Outcome with ChanceDecided(kind, _) -> kind | _ -> failwith "Expected chance"))
    eq (3I, original.NextStatusId) (after.Random.DrawCount, after.NextStatusId)
    eq (false, false) (has "b" "poison" after, has "c" "poison" after)

[<Test>]
let ``bypasses are independent and immunity stops real rolls`` () =
    let immune = { profile 100 with InnateImmunities = Set.singleton DebuffImmunity }
    let spell policy = onChosen policy (grantHere "poison")
    let execute policy =
        fresh 0UL [ "b", immune; "c", immune ] |> run [ poison ] (spell policy)
    let policy = normal (StatusEffect "poison")
    let after, events = execute { policy with Activation = Some(percent 50m); ResistanceBonus = None }
    eq [ "b", ImmuneApplication; "c", ImmuneApplication ] (outcomes events)
    eq (0I, 0) (after.Random.DrawCount, (rolls events).Length)
    let after, events = execute { policy with IgnoreImmunity = true }
    eq [ "b", ResistedApplication; "c", PassedApplication ] (outcomes events)
    eq (false, true) (has "b" "poison" after, has "c" "poison" after)
    let _, events = execute { policy with IgnoreImmunity = true; ResistanceBonus = None; Activation = Some(percent 50m) }
    eq [ "b", ActivationFailed; "c", PassedApplication ] (outcomes events)

[<Test>]
let ``specific status immunity and boss restrictions are separate`` () =
    let boss =
        { profile 0 with
            InnateImmunities = Set.singleton (ImmuneToEffect(StatusEffect "poison"))
            Restrictions = Set.singleton (StatusEffect "frost") }
    let frostEvenIfImmune = { ApplicationPolicy.create (StatusEffect "frost") with IgnoreImmunity = true }
    let spell =
        Sequence [ guarded "poison"; onChosen frostEvenIfImmune (grantHere "frost"); guarded "mark" ]
    let after, events = fresh 0UL [ "b", boss ] |> run [ poison; frost; mark ] spell
    eq [ "b", ImmuneApplication; "c", PassedApplication
         "b", RestrictedApplication TargetRestriction; "c", PassedApplication
         "b", PassedApplication; "c", PassedApplication ] (outcomes events)
    eq (false, false, true) (has "b" "poison" after, has "b" "frost" after, has "b" "mark" after)
    eq 0I after.Random.DrawCount

[<Test>]
let ``ward uses the holder and a successful removal is visible to the next attempt`` () =
    let dispel = onChosen (ApplicationPolicy.create BuffDispel) (Execute(ClearStatus "ward"))
    let spell = Sequence [ grant Chosen "ward"; guarded "poison"; dispel; guarded "poison" ]
    let after, events = fresh 0UL [] |> run [ ward; poison ] spell
    eq [ "b", ImmuneApplication; "c", ImmuneApplication
         "b", PassedApplication; "c", PassedApplication
         "b", PassedApplication; "c", PassedApplication ] (outcomes events)
    eq (true, false, false) (has "b" "poison" after, has "b" "ward" after, has "a" "ward" after)
    eq [ "a"; "a" ] (events |> List.choose (function StatusApplied(_, "ward", status) -> Some status.SourceId | _ -> None))

[<Test>]
let ``ward preserves existing statuses and blocks refresh stacking and allocation`` () =
    let spell = Sequence [ grant Chosen "frost"; grant Chosen "poison"; grant Chosen "ward"; guarded "frost"; guarded "poison" ]
    let initial = fresh 0UL []
    let after, events = initial |> run [ ward; poison; frost ] spell
    eq (initial.NextStatusId + 6L) after.NextStatusId
    for id in [ "b"; "c" ] do
        eq 1 after.Units[id].Statuses["poison"].Head.Stacks
        eq (Some 2) after.Units[id].Statuses["frost"].Head.RemainingTurns
    eq [ "b", ImmuneApplication; "c", ImmuneApplication; "b", ImmuneApplication; "c", ImmuneApplication ] (outcomes events)
    eq [] (events |> List.choose (function StatusRefreshed _ | StatusStacksChanged _ -> Some () | _ -> None))

[<Test>]
let ``ward expiration enables a later debuff`` () =
    let arm id (state: BattleState) =
        { state with Units = state.Units |> Map.map (fun key unit -> { unit with Gauge = r (if key = id then 100 else 0) }) }
    let definitions = [ timedWard; poison ]
    let state, _ = fresh 0UL [] |> run definitions (grant Chosen "ward")
    let afterB, _ = state |> arm "b" |> beginTurn (rules (Sequence [])) definitions [] |> finish choices[1]
    let after, events = afterB |> arm "a" |> run definitions (guarded "poison")
    eq [ "b", PassedApplication; "c", ImmuneApplication ] (outcomes events)
    eq (true, false) (has "b" "poison" after, has "c" "poison" after)

[<Test>]
let ``buff and dispel default to no resistance and dispellability stays independent`` () =
    let sealedBuff = define { StatusPolicy.create "sealed" with Category = Buff; Dispellable = false }
    let immune = { profile 900 with InnateImmunities = Set.singleton DebuffImmunity }
    let spell =
        Sequence [ onChosen (ApplicationPolicy.create (StatusEffect "ward")) (grantHere "ward")
                   onChosen (ApplicationPolicy.create (StatusEffect "sealed")) (grantHere "sealed")
                   onChosen (ApplicationPolicy.create BuffDispel)
                       (TargetSequence [ Execute(ClearStatus "sealed"); Execute(ClearStatus "ward") ]) ]
    let after, events = fresh 0UL [ "b", immune; "c", immune ] |> run [ ward; sealedBuff ] spell
    eq (true, false) (has "b" "sealed" after, has "b" "ward" after)
    eq (List.replicate 6 PassedApplication) (reports events |> List.map _.Result)
    eq [] (rolls events)

[<Test>]
let ``gauge reduction respects resistance and explicitly typed immunity`` () =
    let c = { profile 0 with InnateImmunities = Set.singleton (ImmuneToEffect GaugeReduction) }
    let b = { profile 100 with InnateImmunities = Set.singleton DebuffImmunity }
    let spell = onChosen (normal GaugeReduction) (Execute(ChangeGauge(number -20)))
    let runSeed seed = fresh seed [ "b", b; "c", c ] |> run [] spell
    let failed, events = runSeed 0UL
    eq [ "b", ResistedApplication; "c", ImmuneApplication ] (outcomes events)
    eq (r 70, r 60, 1I) (failed.Units["b"].Gauge, failed.Units["c"].Gauge, failed.Random.DrawCount)
    let passed, events = runSeed 2UL
    eq [ "b", PassedApplication; "c", ImmuneApplication ] (outcomes events)
    eq (r 50) passed.Units["b"].Gauge

[<Test>]
let ``cooldown increase is guarded and augments the current value`` () =
    let applyIncrease = onChosen (normal CooldownIncrease) (Execute(RaiseCooldown("skill", number 2)))
    let spell = Sequence [ apply Chosen (AssignCooldown("skill", number 3)); applyIncrease ]
    let after, events = fresh 0UL [ "b", profile 100; "c", profile 100 ] |> run [] spell
    eq [ "b", ResistedApplication; "c", PassedApplication ] (outcomes events)
    eq (3, 5) (after.Units["b"].Cooldowns["skill"], after.Units["c"].Cooldowns["skill"])

[<Test>]
let ``unique weakness and per-skill target requirements are explicit`` () =
    let immune = { profile 0 with InnateImmunities = Set.singleton DebuffImmunity }
    let asWeakness = { normal (StatusEffect "mark") with DebuffImmunityApplies = Some true }
    let restricted =
        { asWeakness with
            Activation = Some(Divide(number 1, number 0))
            Requirement = Some(Compare(number 1, Equal, number 0)) }
    let spell =
        Sequence [ onChosen restricted (grantHere "mark")
                   onChosen asWeakness (grantHere "mark") ]
    let after, events = fresh 0UL [ "b", immune; "c", immune ] |> run [ mark ] spell
    eq [ "b", RestrictedApplication FailedRequirement; "c", RestrictedApplication FailedRequirement
         "b", ImmuneApplication; "c", ImmuneApplication ] (outcomes events)
    eq (0I, false) (after.Random.DrawCount, has "b" "mark" after)

[<Test>]
let ``an area attempt is per target but can share one result across several effects and resume independently`` () =
    let payload = TargetSequence [ grantHere "poison"; Execute(ChangeGauge(number -10)) ]
    let spell = ForEachTarget(Target.create Enemies, Attempt(normal (StatusEffect "poison"), payload))
    let decision = fresh 0UL [ "b", profile 100; "c", profile 100 ] |> beginTurn (rules spell) [ poison ] []
    let after, events = finish choices.Head decision
    let skipped, _ = finish choices[1] decision
    eq (after, events) (finish choices.Head decision)
    eq (after, events) (fresh 0UL [ "b", profile 100; "c", profile 100 ] |> run [ poison ] spell)
    eq [ "b", ResistedApplication; "c", PassedApplication ] (outcomes events)
    eq (false, true, r 70, r 50) (has "b" "poison" after, has "c" "poison" after, after.Units["b"].Gauge, after.Units["c"].Gauge)
    eq (0I, 0I, 2I) (decision.State.Random.DrawCount, skipped.Random.DrawCount, after.Random.DrawCount)

[<Test>]
let ``external Chance can supply activation and diagnostic rolls do not emit game events`` () =
    let spell = Chance(percent 50m, guarded "poison", Sequence [])
    let battleRules =
        { rules spell with
            OnEvent = fun _ _ event ->
                match event with
                | RandomDecision _ | EffectApplicationChecked _ -> failwith "Diagnostic event was dispatched"
                | _ -> [] }
    let after, events = fresh 2UL [] |> beginTurn battleRules [ poison ] [] |> finish choices.Head
    eq (true, 1I) (has "b" "poison" after, after.Random.DrawCount)
    eq [ false; false ] (reports events |> List.map _.ChecksActivation)
    eq [ 1I; 1I; 1I ] (rolls events |> List.map _.DrawsAfter)
    eq 2 (events |> List.choose (function StatusApplied _ -> Some () | _ -> None) |> List.length)

[<Test>]
let ``application check records trigger and its action without affecting direct grants`` () =
    let immune = { profile 0 with InnateImmunities = Set.singleton DebuffImmunity }
    let react =
        { Trigger.create "proc" OnSkillUsed (ForEachTarget(Target.create Enemies, Attempt(normal (StatusEffect "poison"), grantHere "poison"))) with
            Source = Owner }
    let spell = grant Chosen "poison"
    let after, events =
        fresh 0UL [ "b", immune; "c", immune ]
        |> beginTurn (rules spell) [ poison ] [ "a", react ] |> finish choices.Head
    eq (true, true) (has "b" "poison" after, has "c" "poison" after)
    eq [ "b", ImmuneApplication; "c", ImmuneApplication ] (outcomes events)
    for check in reports events do
        eq (Some "proc", "a", Some { TurnNumber = 1L; Ordinal = 2 }) (check.TriggerId, check.SourceId, check.Id.CauseAction)

[<Test>]
let ``status modifiers and temporary effectiveness are visible to checks and damage Value`` () =
    let focus =
        define { StatusPolicy.create "focus" with
                    Modifiers =
                        [ { Stat = EffectivenessStat; Amount = Flat(r 50); Condition = Always }
                          { Stat = EffectivenessStat; Amount = Rate(rd 0.5m); Condition = Always } ] }
    let suppress =
        define { StatusPolicy.create "suppress" with
                    Modifiers =
                        [ { Stat = ResilienceStat; Amount = Flat(r -30); Condition = Always }
                          { Stat = ResilienceStat; Amount = Rate(rd -0.2m); Condition = Always } ] }
    let policy = { normal (StatusEffect "poison") with ResistanceBonus = Some(number 25) }
    let damage =
        SkillDamage.create (ScaleValue(StatOf(ActionActor, Effectiveness), number 1, None)) (number 1) (ResolveHitAs NormalHit)
        |> DealScaledDamage
    let spell = Sequence [ grant Self "focus"; grant Chosen "suppress"; onChosen policy (grantHere "poison"); apply Chosen damage ]
    let after, events =
        fresh 0UL [ "a", { profile 0 with Effectiveness = r 50 }; "b", profile 280; "c", profile 280 ]
        |> run [ focus; suppress; poison ] spell
    eq [ Some(r 175), Some(r 200); Some(r 175), Some(r 200) ]
        (reports events |> List.map (fun x -> x.Effectiveness, x.Resilience))
    eq [ "b", 57; "c", 150 ] (events |> List.choose (function
        | DamageResolved row -> Some(row.Context.TargetId, row.Context.Requested)
        | _ -> None))
    eq (r 50) after.Units["a"].Application.Effectiveness

[<Test>]
let ``skill bonuses apply only to that damage and clamp combined penetration and critical rate`` () =
    let skill = SkillDamage.create UseAttack (number 1000) RollHit
    let bonuses =
        [ BonusPenetration(percent 100m); BonusCriticalRate(percent 100m)
          BonusCriticalDamage(percent 50m); BonusDamageIncrease(percent 10m); BonusFinalDamageIncrease(percent 20m) ]
    let spell = Sequence [ apply Chosen (DealScaledDamage { skill with Bonuses = bonuses }); apply Chosen (DealScaledDamage skill) ]
    let after, events = fresh 0UL [] |> run [] spell
    let rows = events |> List.choose (function DamageResolved row -> Some row.Context | _ -> None)
    eq [ "b", true, 2520; "c", true, 2520; "b", false, 384; "c", false, 1000 ]
        (rows |> List.map (fun row -> row.TargetId, row.Profile.IsCritical, row.Requested))
    eq (rd 0.2m, rd 0.2m, rd 1.5m) (after.Units["a"].DamageStats.Penetration, after.Units["a"].DamageStats.CriticalRate, after.Units["a"].DamageStats.CriticalDamage)
    let counts = rolls events |> List.choose (fun trace ->
        match trace.Outcome with ChanceDecided(ClipCriticalChance _, _) -> Some trace.DrawsAfter | _ -> None)
    eq [ 0I; 0I ] (List.take 2 counts)
    eq 4 counts.Length
    eq after.Random.DrawCount (List.last counts)

[<Test>]
let ``whole activation rolls once before individual resistance and keeps the checked targets`` () =
    let spell = Chance(percent 50m, guarded "poison", Sequence [])
    let original = fresh 6UL [ "b", profile 100; "c", profile 100 ]
    let after, events = original |> run [ poison ] spell
    let checks = reports events
    eq [ "b", ResistedApplication; "c", PassedApplication ] (outcomes events)
    eq (false, true, 3I) (has "b" "poison" after, has "c" "poison" after, after.Random.DrawCount)
    eq [ (None, EffectChance); (Some "b", ApplicationResistanceChance checks[0].Id); (Some "c", ApplicationResistanceChance checks[1].Id) ]
        (rolls events |> List.map (fun entry ->
            match entry.Outcome with
            | ChanceDecided(kind, _) -> entry.TargetId, kind
            | _ -> failwith "Expected chance"))

[<Test>]
let ``target operation may read another unit without writing to it`` () =
    let immune = { profile 450 with InnateImmunities = Set.singleton DebuffImmunity }
    let other = Single { Target.create Enemies with RankBy = Some(Resilience, Highest); Limit = Some 1 }
    let spell = onChosen (normal (StatusEffect "poison")) (Execute(ApplyDefined("poison", StatOf(other, Resilience))))
    let after, events = fresh 0UL [ "c", immune ] |> run [ poison ] spell
    eq [ "b", PassedApplication; "c", ImmuneApplication ] (outcomes events)
    eq (r 450, false, 0I) (after.Units["b"].Statuses["poison"].Head.Value, has "c" "poison" after, after.Random.DrawCount)

[<Test>]
let ``follow-up and invoked skills pick their targets and independently check application`` () =
    let first = { Target.create Chosen with Limit = Some 1 }
    let highestResilience = { Target.create Enemies with RankBy = Some(Resilience, Highest); Limit = Some 1 }
    let spell =
        ForEachTarget(first,
            Attempt(normal (StatusEffect "poison"),
                TargetSequence
                    [ grantHere "poison"
                      Execute(FollowUpSkill("follow", highestResilience))
                      Execute(InvokeSkill("invoke", Some highestResilience, ReactionEligibility.standard)) ]))
    let battleRules =
        { rules spell with
            Effects = fun action ->
                let effect = if action.Choice.SkillId = "cast" then spell else guarded "poison"
                EffectEvaluator.steps action effect }
    let immune = { profile 300 with InnateImmunities = Set.singleton DebuffImmunity }
    let after, events =
        fresh 0UL [ "c", immune ] |> beginTurn battleRules [ poison ] [] |> finish choices.Head
    let casts =
        events |> List.choose (function SkillUsed trace -> Some(trace.Id, trace.Action) | _ -> None)
    let checks = reports events
    eq [ Selected, "a", [ "b"; "c" ]; FollowUp, "b", [ "c" ]; Invoked, "b", [ "c" ] ]
        (casts |> List.map (fun (_, action) -> action.Kind, action.ActorId, action.Choice.Targets))
    eq [ "b", PassedApplication; "c", ImmuneApplication; "c", ImmuneApplication ] (outcomes events)
    eq (casts |> List.map (fst >> Some)) (checks |> List.map (fun check -> check.Id.CauseAction))
    eq (true, false, 0I) (has "b" "poison" after, has "c" "poison" after, after.Random.DrawCount)
