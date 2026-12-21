module BattleLab.PropertyTests

open System
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Content
open BattleLab.Dsl
open FsCheck
open FsCheck.FSharp
open NUnit.Framework

let private ok = function Ok x -> x | Error error -> failwithf "%A" error
let private r = Rational.ofInt
let private normalize n d = Rational.tryCreate n d |> Option.get
let private samples =
    match Environment.GetEnvironmentVariable("BATTLELAB_FS_CHECK_SAMPLES") |> Int32.TryParse with
    | true, n when n > 0 -> n
    | _ -> 100

let private check generator shrink property =
    let config = Config.QuickThrowOnFailure.WithMaxTest(samples)
    let config =
        match Environment.GetEnvironmentVariable("BATTLELAB_FS_CHECK_REPLAY") with
        | null | "" -> config
        | replay ->
            let parts = replay.Split(',')
            let size = if parts.Length = 3 then Some(Int32.Parse parts[2]) else None
            if parts.Length < 2 || parts.Length > 3 then invalidArg "BATTLELAB_FS_CHECK_REPLAY" "Expected seed,gamma[,size]"
            config.WithReplay(Some { Rnd = Rnd(UInt64.Parse parts[0], UInt64.Parse parts[1]); Size = size })
    Check.One(config, Prop.forAll (Arb.fromGenShrink(generator, shrink)) property)

let private shrinkInt low n = seq { if n > low then yield low; if n > low + 1 then yield low + (n-low)/2 }
let private positive max = Gen.choose(1,max)
let private bounded max = Gen.choose(0,max)

let private rational =
    gen {
        let! n = Gen.choose(-200,200)
        let! d = positive 100
        let! sign = Gen.elements [-1;1]
        return n, d*sign
    }

let private shrinkRational (n,d) =
    seq {
        if n <> 0 then yield 0,d; yield n/2,d
        if abs d > 1 then yield n,sign d
    }

[<Test>]
let ``rational normalization and exact algebra`` () =
    let generator = gen { let! a = rational in let! b = rational in let! c = rational in return a,b,c }
    let shrink (a,b,c) = seq {
        for x in shrinkRational a do yield x,b,c
        for x in shrinkRational b do yield a,x,c
        for x in shrinkRational c do yield a,b,x }
    check generator shrink (fun ((n,d),b,c) ->
        let asR (n:int,d:int) = normalize (bigint n) (bigint d)
        let a,b,c = asR (n,d),asR b,asR c
        let plus = Rational.add
        let times = Rational.multiply
        let cmp = Rational.compare
        a.Denominator > 0I && a = asR (n*3,d*3)
        && plus a b = plus b a && times a b = times b a
        && plus (plus a b) c = plus a (plus b c)
        && times (times a b) c = times a (times b c)
        && times a (plus b c) = plus (times a b) (times a c)
        && (if b.Numerator = 0I then Rational.tryDivide a b = None
            else Rational.tryDivide (times a b) b = Some a)
        && sign (cmp a b) = -(sign (cmp b a))
        && (cmp a b > 0 || cmp b c > 0 || cmp a c <= 0)
        && Rational.tryCreate (bigint n) 0I = None)

let private combatant id speed gauge = { Id = id; Name = id; Speed = decimal speed; InitialGauge = decimal gauge }
let private unit id team = { Combatant = combatant id 100 0; Team = team; MaxHp = 100; BattleType = None}

[<Test>]
let ``scheduler preserves time and nonnegative gauge for 2 to 8 units`` () =
    let generator =
        gen {
            let! size = Gen.choose(2,8)
            return! Gen.listOfLength size (Gen.zip (positive 240) (bounded 240))
        }
    let shrink rows = seq {
        if List.length rows > 2 then yield List.take 2 rows
        for index in 0..List.length rows-1 do
            let speed,gauge = rows[index]
            for s in shrinkInt 1 speed do yield List.updateAt index (s,gauge) rows
            for g in shrinkInt 0 gauge do yield List.updateAt index (speed,g) rows }
    check generator shrink (fun rows ->
        let fighters = List.mapi (fun i (speed,gauge) -> combatant (string i) speed gauge) rows
        let turns = TurnSimulator.simulate 12 fighters |> ok
        turns = (TurnSimulator.simulate 12 fighters |> ok)
        && (turns |> List.pairwise |> List.forall (fun (a,b) -> Rational.compare a.Time b.Time <= 0))
        && (turns |> List.forall (fun turn ->
            turn.Before |> List.exists (fun entry -> entry.CombatantId = turn.ActorId && Rational.compare entry.Gauge (r 100) >= 0)))
        && (turns |> List.collect _.After |> List.forall (fun entry -> entry.Gauge.Numerator >= 0I)))

let private rules =
    { Choices = fun _ _ -> [{ SkillId = "wait"; BurstLevel = 0; Targets = [] }]
      Effects = fun _ -> []
      ResolveTargets = fun _ choice -> Some choice.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

[<Test>]
let ``extra turns do not advance time or other gauges and dead actors are skipped`` () =
    check (Gen.zip (bounded 240) (bounded 240)) (fun (a,b) -> seq { for n in shrinkInt 0 a do yield n,b }) (fun (a,b) ->
        let state = Battle.initialize [unit "a" "red";unit "b" "blue";unit "dead" "red"] |> ok
        let units =
            state.Units |> Map.map (fun id item ->
                if id = "dead" then { item with Gauge = r 999; Hp = 0; IsDead = true }
                else { item with Gauge = r (if id = "a" then a else b) })
        let original = { state with Units = units }
        match Battle.advance rules { original with ExtraTurn = Some "a" } |> ok, Battle.advance rules original |> ok with
        | AwaitAction extra, AwaitAction regular ->
            extra.Turn.Source = Extra && extra.Turn.ActorId = "a"
            && extra.State.Time = state.Time && extra.State.Units["b"].Gauge = r b
            && regular.Turn.Source = Normal && regular.Turn.ActorId <> "dead"
        | _ -> false)

let private damageInput =
    gen {
        let! hp = positive 100
        let! damage = bounded 300
        let! shield = bounded 100
        let! floor = bounded 100
        let! guardHp = positive 20
        return hp,damage,shield,floor,guardHp
    }

[<Test>]
let ``damage accounting holds per hit with shield sharing and HP floor`` () =
    let shrink (hp,damage,shield,floor,guardHp) = seq {
        for n in shrinkInt 1 hp do yield n,damage,shield,floor,guardHp
        for n in shrinkInt 0 damage do yield hp,n,shield,floor,guardHp
        for n in shrinkInt 0 shield do yield hp,damage,n,floor,guardHp
        for n in shrinkInt 0 floor do yield hp,damage,shield,n,guardHp
        for n in shrinkInt 1 guardHp do yield hp,damage,shield,floor,n }
    check damageInput shrink (fun (hp,amount,shield,floor,guardHp) ->
        let state = Battle.initialize [unit "a" "red";unit "b" "blue";unit "g" "blue"] |> ok
        let status id holder index amount (rule: DamageInterceptor) =
            let definition = { StatusPolicy.create id with Interceptors = [rule] }
            id, [StatusInstance.create index holder holder definition (r amount)]
        let targetStatuses =
            Map [ status "shield" "b" 0L shield (DamageInterceptor.incoming AbsorbWithStatusValue)
                  status "floor" "b" 1L 0 (DamageInterceptor.incoming (RetainHp floor)) ]
        let sharing = { DamageInterceptor.incoming (ShareDamage(normalize 1I 4I)) with Scope = OtherAllyIncoming }
        let target = { state.Units["b"] with Hp = hp; Statuses = targetStatuses }
        let guard = { state.Units["g"] with Hp = guardHp; Statuses = Map [status "share" "g" 2L 0 sharing] }
        let state = { state with Units = state.Units |> Map.add "b" target |> Map.add "g" guard }
        let context =
            { Id = { TurnNumber = 1L; Index = 1L }; SourceId = "a"; TargetId = "b"; Origin = None
              Profile = DamageProfile.attack true; Basis = FixedAmount; ResolvedElementMultiplier = None; Requested = amount; CurrentAmount = amount; Transfer = None }
        let result = Damage.resolve Map.empty state context
        let allocation = amount / 4
        let absorbed = min shield (amount - allocation)
        let attempted = amount - allocation - absorbed
        let lost = min attempted (max 0 (hp - floor))
        let rootExpected (row: DamageResolution) =
            let root = row.Result
            (root.Shared, root.Absorbed, root.HpAttempted, root.HpLost, root.HpAfter) =
                (allocation, absorbed, attempted, lost, hp - lost)
        let consistent (row: DamageResolution) =
            let x = row.Result
            x.Modified = x.Blocked+x.Shared+x.Absorbed+x.HpAttempted
            && x.HpAttempted = x.Limited+x.HpLost+x.Overkill
            && x.HpBefore-x.HpAfter = x.HpLost && x.HpAfter >= 0 && x.HpAfter <= x.HpBefore
            && x.Shared >= 0 && x.HpAttempted >= 0 && x.Absorbed >= 0
        result = Damage.resolve Map.empty state context && List.forall consistent result
        && (match result with
            | [root] -> rootExpected root && allocation = 0
            | [root;child] ->
                rootExpected root && allocation > 0 && root.Result.Shared = child.Result.Context.Requested
                && child.Result.Shared = 0 && not child.Result.Context.Profile.IsCritical
                && not child.Result.Context.Profile.CanKill && child.Result.HpFloor = 1
                && child.Result.HpAfter = max 1 (guardHp - child.Result.Context.Requested)
                && (child.Result.Context.Transfer |> Option.exists (fun transfer -> transfer.ParentId = context.Id))
            | _ -> false))

[<Test>]
let integerClipCountsZeroRepeatOnceWithoutLosingTruncationRemainder () =
    let generator = gen {
        let! attack = positive 2000
        let! first = positive 1000
        let! second = positive 1000
        let! repeat = positive 12
        return attack, first, second, repeat
    }
    check generator (fun _ -> Seq.empty) (fun (attack, first, second, repeat) ->
        let input =
            { AttackStat = bigint attack; SkillFactor = 1000I; HitFactor = bigint first; Defense = 0I
              PiercePowerRate = 0I; FlatPiercePower = 0I; DamageRate = 1000I; ElementRate = 1000I
              FinalReductions = []; Marked = false; Outcome = NormalHit }
        let expected factor = bigint (max 1 (attack * factor / 1000))
        let totalFactor = first + second * repeat
        let separateHits = expected first + expected second * bigint repeat
        let reference = expected totalFactor
        let actual = QuantifiedDamage.calculateClip input [input, 0; { input with HitFactor = bigint second }, repeat]
        actual.TotalFactor = bigint totalFactor
        && actual.HitRuns = [expected first, 1; expected second, repeat]
        && actual.ReferenceDamage = reference
        && actual.LastHitCorrection = max 0I (reference - separateHits)
        && actual.RequestedDamage = max separateHits reference)

[<Test>]
let ``bounded RNG is reproducible and edge decisions do not consume entropy`` () =
    check (Gen.zip (bounded 1000000) (positive 10000)) (fun (seed,bound) -> seq { for s in shrinkInt 0 seed do yield s,bound }) (fun (seed,bound) ->
        let state = BattleRandom.initialize(uint64 seed)
        let zero,next0 = BattleRandom.roll (r 0) state |> ok
        let one,next1 = BattleRandom.roll (r 1) state |> ok
        let draw,updated = BattleRandom.nextBelow (bigint bound) state |> ok
        draw >= 0I && draw < bigint bound && (draw,updated) = (BattleRandom.nextBelow (bigint bound) state |> ok)
        && next0 = state && next1 = state && not zero.Succeeded && one.Succeeded)

let private battleSource seed amount =
    $"(unit item (stats (speed 100) (max_hp 100)) (skill hit (input_targets (where enemies (< (stat target hp) 100)) 1) (effect raze (chance 50%% (targets chosen (damage {amount})) (targets chosen (heal {amount})))))) (scenario (seed {seed}) (max_turns 1) (fighter a item red (gauge 100)) (fighter b item blue (hp 65)) (fighter c item blue (hp 60)) (act a hit b))"

[<Test>]
let ``prepared choices reject malformed input and branches agree with batch replay`` () =
    check (Gen.zip (bounded 1000000) (bounded 50)) (fun (seed,amount) -> seq { for a in shrinkInt 0 amount do yield seed,a }) (fun (seed,amount) ->
        let scenario = Dsl.load "generated" (battleSource seed amount) |> ok
        let start = Scenario.prepare scenario |> ok
        match Scenario.advance start |> ok with
        | InputRequired decision ->
            let option = decision.Options |> List.head
            let pick id = { SkillId = option.SkillId; BurstLevel = 0; Targets = [id] }
            let a,b = pick option.EligibleTargets[0], pick option.EligibleTargets[1]
            let run choice =
                match Scenario.submit choice decision |> ok with
                | TurnAdvanced(state,events) -> state.State,events
                | _ -> failwith "Expected a completed turn"
            let firstA,firstB = run a,run b
            let rejects =
                [ {a with Targets = []}; {a with Targets = a.Targets @ a.Targets}; pick "missing"; {a with SkillId = "missing"} ]
                |> List.forall (fun choice -> match Scenario.submit choice decision with Error _ -> true | Ok _ -> false)
            let batch = Scenario.run { scenario with Actions = ["a",a] } |> ok
            rejects && firstB = run b && firstA = run a && (fst firstA, start.InitialEvents @ snd firstA) = (batch.State,batch.Events)
            && decision.Action.State.Random.DrawCount = 0I
        | _ -> false)


[<Test>]
let ``status policies allocate distinct IDs and preserve captured predicates`` () =
    check (Gen.zip (Gen.choose(1,6)) (Gen.elements [false;true])) (fun (n,flag) -> seq { for x in shrinkInt 1 n do yield x,flag }) (fun (n,recheck) ->
        let grants =
            [ for _ in 1..(n+2) -> "(targets self (apply pile)) (targets self (apply independent)) (targets self (apply unique))" ]
            |> String.concat " "
        let policy = if recheck then "recheck_application_conditions" else "keep_application_conditions"
        let source = $"(status aura (duration owner_turn_end 3) (stacking refresh_duration) (modifier_refresh {policy}) (modifier speed flat 3 living_other_ally on_application)) (status pile (stacking add_stacks {n})) (status independent (stacking independent)) (status unique) (unit unit (stats (speed 100) (max_hp 100)) (skill start (effect setup (sequence (targets self (apply aura)) {grants} (targets other_allies (damage 100)) (targets self (extra_turn))))) (skill finish (effect refresh (sequence (targets self (extend_status aura 1)) (targets self (apply aura)))))) (scenario (seed 0) (max_turns 2) (fighter a unit red (gauge 100)) (fighter b unit red) (fighter c unit blue) (act a start) (act a finish))"
        let result = Dsl.load "generated" source |> ok |> Scenario.run |> ok
        let actor = result.State.Units["a"]
        let instances = StatusInstance.all actor.Statuses |> Seq.toList
        let ids = instances |> List.map _.InstanceId
        let extensions =
            result.Events |> List.choose (function StatusDurationExtended(_, "aura", previous, next) -> Some(previous,next) | _ -> None)
        let allocated =
            result.Events |> List.choose (function
                | StatusApplied(_,_,item) | StatusReplaced(_,_,_,item) -> Some item.InstanceId
                | _ -> None)
        Set.count(Set.ofList ids) = List.length ids
        && (allocated |> List.pairwise |> List.forall (fun (a,b) -> a < b))
        && List.length actor.Statuses["independent"] = n+2
        && actor.Statuses["pile"].Head.Stacks = n
        && actor.Statuses["aura"].Head.InstanceId = 0L
        && EffectiveStats.value result.State actor SpeedStat = r (if recheck then 100 else 103)
        && (match extensions with
            | [previous,next] ->
                previous.InstanceId = next.InstanceId && not previous.ActiveApplicationModifiers.IsEmpty
                && previous.ActiveApplicationModifiers = next.ActiveApplicationModifiers
                && previous.Activations = next.Activations
            | _ -> false))

[<Test>]
let ``immune or restricted targets consume no application RNG and linked trace IDs exist`` () =
    check (Gen.zip (bounded 1000000) (Gen.elements [false;true])) (fun (seed,flag) -> seq { for s in shrinkInt 0 seed do yield s,flag }) (fun (seed,restricted) ->
        let protect = if restricted then "(restriction mark)" else "(immunity debuff)"
        let source = $"(status mark (category debuff)) (unit unit (stats (speed 100) (max_hp 100) (attack 10)) (skill cast (effect attack (sequence (each enemies (attempt mark 50%% normal check (apply mark))) (targets (random enemies 2) (scaled_damage 1000 roll (evade_rate 25%%))))))) (scenario (seed {seed}) (max_turns 1) (fighter a unit red (gauge 100) (critical_rate 50%%)) (fighter b unit blue (resilience 100) {protect}) (fighter c unit blue (resilience 100)) (fighter d unit blue (resilience 100)) (act a cast))"
        let result = Dsl.load "generated" source |> ok |> Scenario.run |> ok
        let applications = result.Events |> List.choose (function EffectApplicationChecked t -> Some t | _ -> None)
        let hits = result.Events |> List.choose (function DamageResolved row -> Some row.Context | _ -> None)
        let traces = result.Events |> List.choose (function RandomDecision t -> Some t | _ -> None)
        let protectedTrace = applications |> List.find (fun trace -> trace.TargetId = "b")
        let known (trace: RandomTrace) =
            match trace.Outcome with
            | ChanceDecided(ApplicationActivationChance id,_) | ChanceDecided(ApplicationResistanceChance id,_) ->
                id <> protectedTrace.Id && List.exists (fun (row: ApplicationTrace) -> row.Id = id) applications
            | ChanceDecided(ClipEvadeChance(id, _), _) | ChanceDecided(ClipCriticalChance(id, _), _) ->
                hits |> List.exists (fun hit -> hit.Id = id && Some hit.TargetId = trace.TargetId)
            | _ -> true
        let hasClipDecisions (hit: DamageContext) =
            let rolls =
                traces |> List.choose (fun trace ->
                    match trace.Outcome with
                    | ChanceDecided(ClipEvadeChance(id, group), roll) when id = hit.Id -> Some(group, "evade", roll.Succeeded)
                    | ChanceDecided(ClipCriticalChance(id, group), roll) when id = hit.Id -> Some(group, "critical", roll.Succeeded)
                    | _ -> None)
            match rolls with
            | [0, "evade", true] -> not hit.Profile.IsCritical
            | [0, "evade", false; 0, "critical", critical] -> hit.Profile.IsCritical = critical
            | _ -> false
        let targets = hits |> List.map _.TargetId
        (if restricted then protectedTrace.Result = RestrictedApplication TargetRestriction else protectedTrace.Result = ImmuneApplication)
        && List.forall known traces && List.forall hasClipDecisions hits && List.length targets = 2 && List.distinct targets = targets
        && (applications |> List.forall (fun trace ->
            Map.containsKey "mark" result.State.Units[trace.TargetId].Statuses = (trace.Result = PassedApplication))))

[<Test>]
let ``exact DSL inputs and document order agree with a directly constructed effect`` () =
    check (Gen.zip (bounded 90) (positive 10)) (fun (n,d) -> seq { for x in shrinkInt 0 n do yield x,d }) (fun (n,d) ->
        let content = $"(unit unit (stats (speed 100) (max_hp 100)) (skill hit (effect hit (targets chosen (damage (+ {n}/{d} 0.1))))))"
        let scenarioText = "(scenario (seed 0) (max_turns 1) (fighter a unit red (gauge 100)) (fighter b unit blue) (act a hit b))"
        let inputs = ["content",content;"scenario",scenarioText]
        let compiled = Dsl.loadMany inputs |> ok
        let expected = Rational.add (normalize (bigint n) (bigint d)) (normalize 1I 10I)
        let effect = ForTargets(Target.create Chosen, DealDamage(Number expected))
        let units = compiled.Units |> List.map (fun unit ->
            let skill = { unit.Skills["hit"] with Effects = ["hit",effect] }
            { unit with Skills = Map.add "hit" skill unit.Skills })
        let result = Scenario.run compiled |> ok
        compiled = (Dsl.loadMany (List.rev inputs) |> ok)
        && result = (Scenario.run { compiled with Units = units } |> ok)
        && result.State.Units["b"].Hp = 100 - int (expected.Numerator / expected.Denominator))


[<Test>]
let ``generated blocked turns consume exactly one turn and tick the status`` () =
    check (Gen.choose(2,5)) (shrinkInt 2) (fun n ->
        let source = $"(status stun (duration owner_turn_end {n}) (blocks_action true)) (unit unit (stats (speed 100) (max_hp 100)) (skill cast (effect stun (sequence (targets self (apply stun)) (targets self (gauge 100)) (targets self (extra_turn)))))) (scenario (seed 0) (max_turns 2) (fighter a unit red (gauge 100)) (fighter b unit blue) (act a cast))"
        let scenario = Dsl.load "generated" source |> ok
        let result = Scenario.run scenario |> ok
        let remaining = result.State.Units["a"].Statuses |> Map.tryFind "stun" |> Option.bind (List.head >> _.RemainingTurns)
        result.State.TurnsConsumed = 2L && result.State.Units["a"].TurnsConsumed = 2L
        && remaining = (if n > 2 then Some(n-2) else None)
        && (result.Events |> List.exists (function ActionSkipped(_,ActionBlocked) -> true | _ -> false)))

[<Test>]
let ``generated growth and equipment patches apply in declaration order per instance`` () =
    check (Gen.zip (bounded 20) (bounded 20)) (fun (a,b) -> seq { for n in shrinkInt 0 a do yield n,b }) (fun (a,b) ->
        let content = $"(unit unit (stats (speed 100) (max_hp 100)) (skill hit (effect hit (targets chosen (damage 1))) (level 2 (effect hit (targets chosen (damage 2))))) (unlock (growth 1) hit (effect hit (targets chosen (damage {a})))) (unlock (equipment badge) hit (effect hit (targets chosen (damage {b})))))"
        let source = "(scenario (seed 0) (max_turns 2) (fighter x unit red (gauge 100) (growth 1) (equipment badge) (levels (hit 2))) (fighter y unit blue (gauge 99) (growth 1)) (act x hit y) (act y hit x))"
        let result = Dsl.loadMany ["scenario",source;"unit",content] |> ok |> Scenario.run |> ok
        result.State.Units["x"].Hp = 100-a && result.State.Units["y"].Hp = 100-b)

[<Test>]
let ``generated invalid bounds and probabilities produce errors`` () =
    check (Gen.choose(-100,-1)) (fun n -> seq { if n <> -1 then yield -1; if n < -2 then yield n/2 }) (fun n ->
        let state = BattleRandom.initialize 7UL
        BattleRandom.nextBelow (bigint n) state = Error(InvalidRandomBound(bigint n))
        && BattleRandom.roll (r n) state = Error(InvalidProbability(r n))
        && BattleRandom.roll (r (1-n)) state = Error(InvalidProbability(r (1-n))))
[<Test>]
let probabilityReplayValidatesRequestAndNeverConsumesSeedWords () =
    let site =
        { Kind = "target"; SourceId = "a"; TargetId = None; Action = Some(1L, 1)
          TriggerId = None; StatusInstanceId = None }
    let request = ProbabilityRequest.ChooseTarget(site, ["b"; "c"])
    let answer = { Request = request; Outcome = ProbabilityOutcome.Target "c" }
    let seeded = BattleRandom.initialize 42UL
    let cursor = ReplayCursor([answer], None)
    let state = BattleRandom.attach cursor seeded
    let mismatch =
        try
            BattleRandom.chooseAt site ["c"; "b"] state |> ignore
            false
        with ProbabilityReplayMismatch _ -> true
    Assert.That(mismatch, Is.True)
    let index, after = BattleRandom.chooseAt site ["b"; "c"] state |> ok
    Assert.That(index, Is.EqualTo 1)
    Assert.That(cursor.IsConsumed, Is.True)
    Assert.That(BattleRandom.detach after, Is.EqualTo seeded)
    let suspended =
        try
            BattleRandom.chooseAt site ["b"; "c"] after |> ignore
            false
        with ProbabilityRequired actual -> actual = request
    Assert.That(suspended, Is.True)
