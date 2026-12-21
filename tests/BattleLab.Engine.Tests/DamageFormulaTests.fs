module BattleLab.Engine.Tests.DamageFormulaTests

open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let private eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let private ok = function Ok value -> value | Error error -> failwithf "Expected success: %A" error
let private r = Rational.ofDecimal

let private integerInput =
    { AttackStat = 5000I; SkillFactor = 3600I; HitFactor = 1000I; Defense = 2000I
      PiercePowerRate = 300I; FlatPiercePower = 0I; DamageRate = 2500I; ElementRate = 1000I
      FinalReductions = []; Marked = false; Outcome = CriticalHit }

[<Test>]
let ``integer formula applies each layer in client order`` () =
    let normal = { integerInput with DamageRate = 1000I; Outcome = NormalHit }
    for parameters, expected in
        [ integerInput, 18750I
          normal, 7500I
          { integerInput with FlatPiercePower = 400I }, 22500I
          { integerInput with ElementRate = 1200I }, 22500I
          { integerInput with ElementRate = 800I }, 15000I
          { integerInput with Marked = true }, 21562I
          { integerInput with FinalReductions = [200I; 300I] }, 13125I
          { integerInput with DamageRate = 0I }, 0I
          { integerInput with HitFactor = 0I }, 0I
          { normal with Outcome = MissedHit }, 3750I ] do
        eq expected (QuantifiedDamage.calculate parameters)

[<Test>]
let ``integer damage clamps defense and applies minimum after truncation`` () =
    let tiny = { integerInput with AttackStat = 1I; SkillFactor = 1000I; DamageRate = 1000I; Outcome = NormalHit }
    eq 1I (QuantifiedDamage.calculate tiny)
    eq 1000I (QuantifiedDamage.calculate { tiny with PiercePowerRate = 1500I; FlatPiercePower = 2000I })
    eq 300I (QuantifiedDamage.damageRate false CriticalHit 1500I 700I [] [600I])
    eq 0I (QuantifiedDamage.damageRate true NormalHit 1500I 0I [2000I] [])
    eq 1900I (QuantifiedDamage.damageRate false CriticalHit 1500I 100I [600I] [100I])
    eq 4000I (QuantifiedDamage.replaceAttackStat true 20001I 200I)
    eq 20101I (QuantifiedDamage.replaceAttackStat false 20001I 100I)

let private input =
    { ScalingStat = r 1000m; SkillMultiplier = r 1m; BaseBonus = r 0m; Defense = r 0m
      Penetration = r 0m; CriticalDamage = r 1.5m; DamageIncrease = r 0m; DamageReduction = r 0m
      CriticalDamageReduction = r 0m; AttackerElement = Neutral; DefenderElement = Neutral
      FinalDamageIncrease = r 0m; FinalDamageReduction = r 0m }

[<TestCase(0, 100)>]
[<TestCase(1000, 50)>]
[<TestCase(3000, 25)>]
let ``defense multiplier follows the model constant`` defense expected =
    let row = DamageFormula.calculate false { input with Defense = Rational.ofInt defense } |> ok
    eq (r (decimal expected / 100m)) row.DefenseMultiplier

[<TestCase(-5, 2000)>]
[<TestCase(20, 1600)>]
[<TestCase(100, 0)>]
[<TestCase(150, 0)>]
let ``penetration is clamped before effective defense`` percent effectiveDefense =
    let row = DamageFormula.calculate false { input with Defense = r 2000m; Penetration = r (decimal percent / 100m) } |> ok
    eq (Rational.ofInt effectiveDefense) row.EffectiveDefense

[<Test>]
let ``normal and critical increases and reductions share the additive layer`` () =
    let normal = DamageFormula.calculate false { input with DamageIncrease = r 0.5m; DamageReduction = r 0.3m } |> ok
    let critical =
        DamageFormula.calculate true
            { input with CriticalDamage = r 3m; DamageIncrease = r 0.3m
                         DamageReduction = r 0.2m; CriticalDamageReduction = r 1.5m }
        |> ok
    eq (r 1.2m) normal.DamageMultiplier
    eq (r 1.6m) critical.DamageMultiplier

[<Test>]
let ``additive floor does not constrain the defense and final layers`` () =
    let parameters = { input with DamageReduction = r 0.9m; Defense = r 1000m; FinalDamageReduction = r 0.5m }
    let row = DamageFormula.calculate false parameters |> ok
    eq (r 0.1m, r 0.3m, true, r 0.5m, r 0.5m, 75)
        (row.DamageMultiplierBeforeFloor, row.DamageMultiplier, row.FloorApplied,
         row.DefenseMultiplier, row.FinalMultiplier, row.RequestedDamage)
    let zero = DamageFormula.calculate false { parameters with FinalDamageReduction = r 1.1m } |> ok
    eq 0 zero.RequestedDamage

[<Test>]
let ``element relations cover both triangles and neutral units`` () =
    for attacker, defender, expected in
        [ Fire, Earth, 1.2m; Earth, Water, 1.2m; Water, Fire, 1.2m
          Earth, Fire, 0.8m; Water, Earth, 0.8m; Fire, Water, 0.8m
          Light, Dark, 1.2m; Dark, Light, 1.2m; Fire, Fire, 1m
          Fire, Neutral, 1m; Neutral, Water, 1m; Light, Water, 1m ] do
        let row = DamageFormula.calculate false { input with AttackerElement = attacker; DefenderElement = defender } |> ok
        eq (r expected) row.ElementMultiplier

[<Test>]
let ``damage uses exact arithmetic through integer truncation`` () =
    let row =
        DamageFormula.calculate true
            { input with ScalingStat = r 5000m; SkillMultiplier = r 1.5m; Defense = r 2000m
                         Penetration = r 0.3m; CriticalDamage = r 2.5m; DamageIncrease = r 0.2m
                         DamageReduction = r 0.3m; CriticalDamageReduction = r 0.5m }
        |> ok
    eq (r 1400m, r 1.9m, r 5937.5m, 5937)
        (row.EffectiveDefense, row.DamageMultiplier, row.ExactDamage, row.RequestedDamage)
    eq 0 ((DamageFormula.calculate false { input with ScalingStat = r 0.9m } |> ok).RequestedDamage)

[<Test>]
let ``invalid formula inputs and out-of-range amounts return errors`` () =
    eq (Error(NegativeFormulaInput("skill multiplier", r -1m)))
        (DamageFormula.calculate false { input with SkillMultiplier = r -1m })
    eq (Error(DamageRequestOutOfRange(r 3000000000m)))
        (DamageFormula.calculate false { input with ScalingStat = r 3000000000m })

let private participant id team gauge hp =
    { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }; Team = team; MaxHp = hp; BattleType = None}

let private start seed damage defenses =
    Battle.initializeWithDamageStats seed (Map.ofList [ "a", 1000 ]) (Map.ofList defenses) (Map.ofList damage)
        [ participant "a" "red" 100m 1000; participant "b" "blue" 0m 1000
          participant "c" "blue" 0m 1000; participant "guard" "blue" 0m 100 ]
    |> ok

let private rules effect =
    { Choices = fun _ _ -> [ { SkillId = "test"; BurstLevel = 0; Targets = [ "b" ] } ]
      Effects = fun action -> EffectEvaluator.steps action effect
      ResolveTargets = fun _ action -> Some action.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

let private awaitChoice rules triggers state =
    match Battle.advanceWithTriggers rules triggers state |> ok with
    | AwaitAction decision -> decision
    | other -> failwithf "Expected decision: %A" other

let private finish (decision: ActionDecision) =
    match Battle.resume decision.Choices.Head decision |> ok with
    | TurnCompleted(state, events, _) -> state, events
    | other -> failwithf "Expected completed turn: %A" other

let private apply source operation = ForTargets(Target.create source, operation)
let private attack source decision = apply source (DealScaledDamage(SkillDamage.create UseAttack (number 1000) decision))
let private resolved events = events |> List.choose (function DamageResolved result -> Some result | _ -> None)

[<Test>]
let ``integer damage requests use the existing pipeline and preserve the random stream`` () =
    let state = start 0UL ["b", { DamageStats.defaults with FinalDamageReduction = r 0.2m }] [ "b", 1000 ]
    let guard =
        { Policy =
            { StatusPolicy.create "guard" with
                Modifiers = [{ Stat = FinalDamageReductionStat; Amount = Flat(r 0.3m); Condition = Always }] }
          Triggers = []; DamageRateModifiers = [] }
    let skill =
        { AttackBasis = ReplaceAttack(StatOf(ActionActor, MaxHp), true, number 500)
          Factor = number 1000; FlatPierce = number 0; PierceRateBonus = number 0; DefenseBypass = KeepDefense; Decision = ResolveHitAs MissedHit; EvadeChance = number 0
          Marked = false; Bonuses = []; RateBonuses = []; Hits = [] }
    let spell = Sequence [apply Chosen (ApplyDefined("guard", number 0)); apply Chosen (DealScaledDamage skill)]
    let after, events =
        state |> awaitChoice (rules spell) (TriggerEvaluator.compileWithStatuses [guard] []) |> finish
    eq [ StatFormula, 87, 87 ]
        (resolved events |> List.map (fun row -> row.Context.Basis, row.Context.Requested, row.HpLost))
    eq state.Random after.Random

[<Test>]
let ``clip correction recovers truncation and preserves nonnormalized totals`` () =
    let clip input groups =
        groups
        |> List.map (fun (factor, count) -> { input with HitFactor = factor }, count)
        |> QuantifiedDamage.calculateClip input
    let luna = clip integerInput [50I, 6; 200I, 1; 50I, 10]
    eq (1000I, 18750I, 18750I, [937I, 6; 3750I, 1; 937I, 10], 8I)
        (luna.TotalFactor, luna.ReferenceDamage, luna.RequestedDamage, luna.HitRuns, luna.LastHitCorrection)
    eq 945I (fst (List.last luna.HitRuns) + luna.LastHitCorrection)
    eq luna (clip integerInput [50I, 6; 200I, 0; 50I, 10])
    let normal =
        { integerInput with SkillFactor = 1500I; Defense = 0I; DamageRate = 1000I; Outcome = NormalHit }
    for factor, count, sum, expected in [143I, 7, 1001I, 7507I; 333I, 3, 999I, 7492I] do
        let result = clip normal [factor, count]
        eq (sum, expected) (result.TotalFactor, result.RequestedDamage)
    let tiny = { normal with AttackStat = 1I; SkillFactor = 1000I }
    let excess = clip tiny [100I, 2]
    eq (1I, 2I, 0I) (excess.ReferenceDamage, excess.RequestedDamage, excess.LastHitCorrection)

[<Test>]
let ``each target settles one request and one reaction event for a multi-hit clip`` () =
    let state = start 0UL [] ["c", 1000]
    let skill =
        { AttackBasis = UseAttack; Factor = number 1000; FlatPierce = number 0; PierceRateBonus = number 0; DefenseBypass = KeepDefense
          Decision = ResolveHitAs NormalHit; EvadeChance = number 0
          Marked = false; Bonuses = []; RateBonuses = []
          Hits = [200, 1, Some(ResolveHitAs CriticalHit); 100, 3, None; 500, 0, Some(ResolveHitAs MissedHit)] }
    let selector = { Target.create Enemies with Limit = Some 2 }
    let decision = state |> awaitChoice (rules (ForTargets(selector, DealScaledDamage skill))) (TriggerEvaluator.compile [])
    let after, events = finish decision
    eq (after, events) (finish decision)
    // The first hit is critical, so the 1000‰ clip reference uses 1500‰ damage rate.
    eq [ "b", 1500; "c", 750 ]
        (resolved events |> List.map (fun row -> row.Context.TargetId, row.Context.Requested))
    eq ["b", true; "c", true]
        (events |> List.choose (function
            | AttackHit hit ->
                match hit.Source with
                | AttackDamage(_, critical) -> Some(hit.TargetId, critical)
                | _ -> None
            | _ -> None))
    eq state.Random after.Random

[<Test>]
let ``clip rolls evade before critical and reuses the outcome for repeats`` () =
    let skill =
        { AttackBasis = UseAttack; Factor = number 1000; FlatPierce = number 0; PierceRateBonus = number 0; DefenseBypass = KeepDefense; Decision = RollHit
          EvadeChance = number 0; Marked = false; Bonuses = []; RateBonuses = []
          Hits = [250, 1, None; 250, 3, None] }
    let state = start 2UL ["a", { DamageStats.defaults with CriticalRate = r 0.5m }] []
    let execute cast = state |> awaitChoice (rules (apply Chosen (DealScaledDamage cast))) (TriggerEvaluator.compile []) |> finish
    let after, events = execute skill
    eq 1I after.Random.DrawCount
    eq [false; true]
        (events |> List.choose (function
            | RandomDecision trace ->
                match trace.Outcome with
                | ChanceDecided(ClipEvadeChance(_, 0), _) -> Some false
                | ChanceDecided(ClipCriticalChance(_, 0), _) -> Some true
                | _ -> None
            | _ -> None))
    let evaded, events = execute { skill with EvadeChance = number 1 }
    eq 0I evaded.Random.DrawCount
    eq [500] (resolved events |> List.map (fun row -> row.Context.Requested))

[<Test>]
let ``unconditional invulnerability makes the clip a zero request without rolling`` () =
    let block =
        { Policy = { StatusPolicy.create "block" with Interceptors = [DamageInterceptor.incoming BlockDamage] }
          Triggers = []; DamageRateModifiers = [] }
    let skill =
        { AttackBasis = UseAttack; Factor = number 1000; FlatPierce = number 0; PierceRateBonus = number 0; DefenseBypass = KeepDefense; Decision = RollHit
          EvadeChance = percent 50m; Marked = false; Bonuses = []; RateBonuses = []; Hits = [] }
    let spell = Sequence [apply Chosen (ApplyDefined("block", number 0)); apply Chosen (DealScaledDamage skill)]
    let state = start 2UL ["a", { DamageStats.defaults with CriticalRate = r 0.5m }] []
    let after, events = state |> awaitChoice (rules spell) (TriggerEvaluator.compileWithStatuses [block] []) |> finish
    eq state.Random after.Random
    eq [0, 0] (resolved events |> List.map (fun row -> row.Context.Requested, row.HpLost))

[<Test>]
let ``each stat bonus has its own cap and target shortage uses the supplied count`` () =
    eq 600I (QuantifiedDamage.statDamageRate 20000I 30I)
    eq 1000I (QuantifiedDamage.statDamageRate 50000I 30I)
    for count, expected in [4I, 0I; 3I, 200I; 2I, 400I; 1I, 600I] do
        eq (Some expected) (QuantifiedDamage.missingTargetDamageRate count 200I)
    eq None (QuantifiedDamage.missingTargetDamageRate 5I 200I)
    eq None (QuantifiedDamage.missingTargetDamageRate 0I 200I)

[<Test>]
let ``periodic formula has its own reduction cap and can truncate to zero`` () =
    let dot =
        { StatValue = 20000I; AttackRate = 30I; Defense = 1000I; PiercePowerRate = 0I
          FlatPiercePower = 0I; DamageReduction = 200I }
    eq 240I (QuantifiedDamage.calculateDot dot)
    eq 30I (QuantifiedDamage.calculateDot { dot with DamageReduction = 1000I })
    eq 0I (QuantifiedDamage.calculateDot { dot with StatValue = 1I })
    eq 480I (QuantifiedDamage.calculateDot { dot with PiercePowerRate = 500I; FlatPiercePower = 500I })

[<Test>]
let ``damage rate bonuses and periodic requests use separate pipeline profiles`` () =
    let skill =
        { AttackBasis = UseAttack; Factor = number 100; FlatPierce = number 0; PierceRateBonus = number 0; DefenseBypass = KeepDefense; Decision = ResolveHitAs CriticalHit
          EvadeChance = number 0; Marked = false; Hits = []
          Bonuses = []; RateBonuses = [AddStatDamageRate(number 20000, number 30); AddMissingTargetsDamageRate(number 3, number 200)] }
    let spell =
        Sequence [apply Chosen (DealScaledDamage skill); apply Chosen (DealDotDamage(number 20000, number 30, number 0))]
    let state = start 2UL [] []
    let after, events = state |> awaitChoice (rules spell) (TriggerEvaluator.compile []) |> finish
    eq [AttackDamageKind, 230, true; PeriodicDamage, 600, false]
        (resolved events |> List.map (fun row -> row.Context.Profile.Kind, row.Context.Requested, row.Context.Profile.IsAttackHit))
    eq 170 after.Units["b"].Hp
    eq state.Random after.Random

let private criticalRolls events =
    events |> List.choose (function
        | RandomDecision trace ->
            match trace.Outcome with
            | ChanceDecided(ClipCriticalChance(id, 0), result) -> Some(id, trace, result)
            | _ -> None
        | _ -> None)

[<Test>]
let ``forced and prohibited crits and clamped endpoint rates leave the stream untouched`` () =
    for policy, rate, expected in
        [ ResolveHitAs CriticalHit, 0m, true; ResolveHitAs NormalHit, 1m, false
          RollHit, -0.1m, false; RollHit, 1.5m, true ] do
        let state = start 2UL [ "a", { DamageStats.defaults with CriticalRate = r rate } ] []
        let after, events = state |> awaitChoice (rules (attack Chosen policy)) (TriggerEvaluator.compile []) |> finish
        eq state.Random after.Random
        let hit = List.exactlyOne (resolved events)
        let rolls = if policy = RollHit then [hit.Context.Id, None, expected, 0I, 0I] else []
        eq rolls (criticalRolls events |> List.map (fun (id, trace, roll) -> id, roll.Sample, roll.Succeeded, trace.DrawsBefore, trace.DrawsAfter))
        eq expected hit.Context.Profile.IsCritical

[<Test>]
let ``area attacks roll separately for each target and replay the same decision`` () =
    let state = start 0UL [ "a", { DamageStats.defaults with CriticalRate = r 0.5m } ] []
    let skill = SkillDamage.create UseAttack (number 1000) RollHit
    let spell = ForTargets({ Target.create Enemies with Limit = Some 2 }, DealScaledDamage skill)
    let decision = state |> awaitChoice (rules spell) (TriggerEvaluator.compile [])
    let after, events = finish decision
    eq (after, events) (finish decision)
    eq 0I decision.State.Random.DrawCount
    eq 2I after.Random.DrawCount
    eq [ "b", false; "c", true ] (resolved events |> List.map (fun row -> row.Context.TargetId, row.Context.Profile.IsCritical))
    eq (resolved events |> List.map (fun row -> row.Context.Id)) (criticalRolls events |> List.map (fun (id, _, _) -> id))

[<Test>]
let ``hp defense and a composite value can supply separate skill scaling inputs`` () =
    let state = start 0UL [] [ "a", 200 ]
    let cast scaling multiplier baseBonus =
        SkillDamage.create (ScaleValue(scaling, multiplier, baseBonus)) (number 1) (ResolveHitAs NormalHit)
        |> DealScaledDamage |> apply Chosen
    let spell =
        Sequence
            [ cast (StatOf(ActionActor, MaxHp)) (percent 20m) None
              cast (StatOf(ActionActor, Defense)) (percent 50m) None
              cast (Add(StatOf(ActionActor, Defense), number 100)) (percent 50m)
                  (Some(Multiply(StatOf(ActionActor, MaxHp), percent 10m))) ]
    let _, events = state |> awaitChoice (rules spell) (TriggerEvaluator.compile []) |> finish
    eq [ 200; 100; 250 ] (resolved events |> List.map (fun row -> row.Context.Requested))

let private define id interceptors =
    { Policy = { StatusPolicy.create id with Interceptors = interceptors }; Triggers = []; DamageRateModifiers = [] }

[<Test>]
let ``status changes affect later attacks and fixed-only modifiers avoid double application`` () =
    let reduction = define "guarded" [ { DamageInterceptor.incoming (ScaleDamage(r 0.5m)) with Condition = DamageBasisIs FixedAmount } ]
    let reduction =
        { reduction with
            Policy =
                { reduction.Policy with
                    Modifiers = [ { Stat = DamageReductionStat; Amount = Flat(r 0.5m); Condition = Always } ]
                    ElementOverride = Some Earth } }
    let scoring = { DamageStats.defaults with Element = Fire }
    let spell =
        Sequence
            [ apply Chosen (DealScaledDamage(SkillDamage.create UseAttack (number 100) (ResolveHitAs NormalHit)))
              apply Chosen (ApplyDefined("guarded", number 0))
              apply Chosen (DealScaledDamage(SkillDamage.create UseAttack (number 100) (ResolveHitAs NormalHit)))
              apply Chosen (DealCriticalDamage(number 100)) ]
    let _, events =
        start 0UL [ "a", scoring ] []
        |> awaitChoice (rules spell) (TriggerEvaluator.compileWithStatuses [ reduction ] []) |> finish
    eq [ StatFormula, 100, 100; StatFormula, 60, 60; FixedAmount, 100, 50 ]
        (resolved events |> List.map (fun row -> row.Context.Basis, row.Context.Requested, row.Modified))
    eq [ false; false; true ] (resolved events |> List.map (fun row -> row.Context.Profile.IsCritical))

[<Test>]
let ``shield share and hp floor process the formula output once`` () =
    let shield = define "shield" [ DamageInterceptor.incoming AbsorbWithStatusValue ]
    let guard = define "share" [ { DamageInterceptor.incoming (ShareDamage(r 0.5m)) with Scope = OtherAllyIncoming } ]
    let immortal = define "immortal" [ DamageInterceptor.incoming (RetainHp 10) ]
    let triggers = TriggerEvaluator.compileWithStatuses [ shield; guard; immortal ] []
    let baseRules = rules (attack Chosen RollHit)
    let battleRules =
        { baseRules with
            Effects = fun action ->
                (fun _ _ ->
                    [ ApplyDefinedStatus("b", "shield", "b", r 100m)
                      ApplyDefinedStatus("guard", "share", "guard", r 0m)
                      ApplyDefinedStatus("guard", "immortal", "guard", r 0m) ])
                :: baseRules.Effects action
            OnEvent = fun _ _ event ->
                match event with
                | DamageCalculated _ | RandomDecision _ -> failwith "Diagnostic event was dispatched"
                | _ -> [] }
    let after, events =
        start 0UL [] [ "b", 1000; "guard", 100000 ] |> awaitChoice battleRules triggers |> finish
    let rows = resolved events
    eq 1 (criticalRolls events).Length
    eq [ StatFormula, 500, 150; SharedAllocation, 250, 90 ]
        (rows |> List.map (fun row -> row.Context.Basis, row.Context.Requested, row.HpLost))
    eq (850, 10) (after.Units["b"].Hp, after.Units["guard"].Hp)
    eq (Some rows[0].Context.Id) (rows[1].Context.Transfer |> Option.map _.ParentId)
