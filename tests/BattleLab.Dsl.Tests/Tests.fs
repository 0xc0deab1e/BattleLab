module BattleLab.Dsl.Tests

open BattleLab.Content
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Dsl
open NUnit.Framework

let eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let ok = function Ok x -> x | Error e -> failwithf "%A" e
let load input = Dsl.load "test.battle" input
let sample = """(status field (category debuff) (duration owner_turn_end 2) (stacking refresh_duration)
 (modifier_refresh recheck_application_conditions)
 (modifier speed rate -90% living_other_ally on_application)
 (modifier defense flat 2 living_other_ally dynamic)
 (trigger elapsed status_duration_extended owner 1 (targets self (gauge 25%p))))
(status ordinary (stacking refresh_duration))
(unit tester (stats (speed 100) (max_hp 100))
 (skill cast (effect field (sequence (targets self (apply field)) (targets self (extend_status field 1))))))
(scenario (seed 0) (max_turns 1)
 (fighter a tester red (gauge 100))
 (fighter b tester blue (speed 80))
 (fighter c tester red (speed 60))
 (act a cast))"""

[<Test>]
let ``modifier policy and timing lower to exact engine types`` () =
    let scenario = load sample |> ok
    let field = scenario.Statuses |> List.find (fun s -> s.Policy.Id = "field")
    let ordinary = scenario.Statuses |> List.find (fun s -> s.Policy.Id = "ordinary")
    eq RecheckApplicationConditions field.Policy.ModifierRefresh
    eq KeepApplicationConditions ordinary.Policy.ModifierRefresh
    eq [ OnApplication HasLivingOtherAlly; HasLivingOtherAlly ] (field.Policy.Modifiers |> List.map _.Condition)
    eq [ OnStatusDurationExtended ] (field.Triggers |> List.map _.Event)

[<Test>]
let ``extension publishes a trigger and agrees with an equivalent direct AST`` () =
    let scenario = load sample |> ok
    let direct =
        Sequence [ ForTargets(Target.create Self, ApplyDefined("field",number 0))
                   ForTargets(Target.create Self, ExtendDefinedStatus("field",number 1)) ]
    let units =
        scenario.Units |> List.map (fun unit ->
            let skill = { unit.Skills["cast"] with Effects = ["field",direct] }
            { unit with Skills = Map.add "cast" skill unit.Skills })
    let a = Scenario.run scenario |> ok
    eq a (Scenario.run { scenario with Units = units } |> ok)
    eq a (Scenario.run scenario |> ok)
    eq (Rational.ofInt 25) a.State.Units["a"].Gauge
    eq (Set.singleton 0) a.State.Units["a"].Statuses["field"].Head.ActiveApplicationModifiers
    eq Map.empty a.State.Units["b"].Statuses
    eq 1 (a.Events |> List.filter (function StatusDurationExtended _ -> true | _ -> false) |> List.length)

[<TestCase("(unit bad", "syntax")>]
[<TestCase("(status field)", "semantic")>]
[<TestCase("(unsupported)", "semantic")>]
let ``invalid inputs have positioned diagnostics`` extra stage =
    match load (sample + "\n" + extra) with
    | Error e -> eq stage e.Stage; Assert.That(e.Line, Is.GreaterThan(1L))
    | Ok _ -> Assert.Fail "Invalid input loaded"

[<TestCase("(stacking refresh_duration)", "(stacking add_stacks 3)")>]
[<TestCase("(apply field)", "(apply missing)")>]
[<TestCase("(targets self (apply field))", "(each self (targets self (apply field)))")>]
[<TestCase("(targets self (apply field))", "(chance 101% (sequence) (sequence))")>]
[<TestCase("(gauge 100)", "(gauge -1)")>]
[<TestCase("(act a cast)", "(act a cast missing)")>]
let ``semantic validation rejects bad references ranges and scopes`` (source: string) (replacement: string) =
    match load (sample.Replace(source,replacement)) with
    | Error e -> eq "semantic" e.Stage
    | Ok _ -> Assert.Fail "Invalid input loaded"

[<Test>]
let ``different configured units can select independent immutable status definitions`` () =
    let input = """(status fast (modifier speed rate 25% always dynamic))
(status frozen (modifier speed rate -50% always on_application))
(unit agent (stats (speed 80) (max_hp 100))
 (skill cast (effect status (targets self (apply fast)))
             (level 2 (effect status (targets self (apply frozen))))))
(scenario (seed 0) (max_turns 2)
 (fighter a agent red (gauge 100))
 (fighter b agent blue (gauge 100) (levels (cast 2)))
 (act a cast) (act b cast))"""
    let result = load input |> ok |> Scenario.run |> ok
    eq ["fast"] (result.State.Units["a"].Statuses |> Map.keys |> List.ofSeq)
    eq ["frozen"] (result.State.Units["b"].Statuses |> Map.keys |> List.ofSeq)
    eq (Set.singleton 0) result.State.Units["b"].Statuses["frozen"].Head.ActiveApplicationModifiers

[<TestCase("basic-battle",70,76)>]
[<TestCase("skill-levels",75,80)>]
[<TestCase("reaction",60,85)>]
let ``published examples have expected effects`` name hpA hpB =
    let path = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"../../examples/scenarios",name + ".battle")
    let scenario = System.IO.File.ReadAllText path |> load |> ok
    let result = Scenario.run scenario |> ok
    eq (hpA,hpB) (result.State.Units["a"].Hp,result.State.Units["b"].Hp)
    if name = "skill-levels" then eq (Some 1) (Map.tryFind "cast" result.State.Units["a"].Cooldowns)

[<Test>]
let ``compiled probability and application replay from the same action decision`` () =
    let path = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"../../examples/scenarios/resistance.battle")
    let scenario = System.IO.File.ReadAllText path |> load |> ok
    let inputs = scenario.Units |> List.map _.Input
    let profiles = inputs |> List.map (fun input -> input.Participant.Combatant.Id,input.Application) |> Map.ofList
    let state =
        Battle.initializeWithApplicationStats scenario.Seed Map.empty Map.empty Map.empty profiles (List.map _.Participant inputs)
        |> ok
    let _,choice = scenario.Actions.Head
    let branch = { SkillId = "hold"; Targets = [] }
    let effect = scenario.Units.Head.Skills["cast"].Effects |> List.map snd |> Sequence
    let rules =
        { Choices = fun _ _ -> [choice;branch]
          Effects = fun action -> if action.Choice.SkillId = "cast" then EffectEvaluator.steps action effect else []
          ResolveTargets = fun _ action -> Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }
    let triggers = TriggerEvaluator.compileWithStatuses scenario.Statuses []
    match Battle.advanceWithTriggers rules triggers state |> ok with
    | AwaitAction decision ->
        let first = Battle.resume choice decision |> ok
        Battle.resume branch decision |> ok |> ignore
        let replay = Battle.resume choice decision |> ok
        eq 0I decision.State.Random.DrawCount
        match first, replay with
        | TurnCompleted(state,events,outcome), TurnCompleted(next,history,result) ->
            eq (state,events,outcome) (next,history,result)
            let reports = events |> List.choose (function EffectApplicationChecked check -> Some check.Result | _ -> None)
            eq 2 reports.Length
            Assert.That(reports, Does.Contain ImmuneApplication)
        | _ -> Assert.Fail "Expected a finished turn"
    | _ -> Assert.Fail "Expected a decision"


[<Test>]
let ``action plans do not manufacture or suppress skill availability`` () =
    let source = """(unit agent (stats (speed 100) (max_hp 100))
 (skill attack (cooldown 3) (input_targets enemies 1)
   (effect hit (targets chosen (damage 10))))
 (skill idle))
(scenario (seed 0) (max_turns 1)
 (fighter a agent red (gauge 100))
 (fighter b agent blue (gauge 20)))"""
    let scenario = load source |> ok
    let initial, rules, triggers, validate = Scenario.prepare scenario |> ok
    let choices state =
        match Battle.advanceWithTriggers rules triggers state |> ok with
        | AwaitAction decision -> decision
        | _ -> failwith "Expected a decision"
    let decision = choices initial
    eq ["attack";"idle"] (decision.Choices |> List.map _.SkillId)
    let attack = { SkillId = "attack"; Targets = ["b"] }
    let idle = { SkillId = "idle"; Targets = [] }
    let hp choice =
        match Battle.resumeWithTargets validate choice decision |> ok with
        | TurnCompleted(state,_,_) -> state.Units["b"].Hp
        | _ -> failwith "Expected a completed turn"
    eq (90,100) (hp attack,hp idle)
    let cooled =
        { initial with Units = Map.add "a" { initial.Units["a"] with Cooldowns = Map ["attack",2] } initial.Units }
    eq ["idle"] ((choices cooled).Choices |> List.map _.SkillId)
    let check actions message =
        match Scenario.run { scenario with Actions = actions } with
        | Error error -> Assert.That(error, Does.Contain message)
        | Ok _ -> Assert.Fail "Expected an action policy error"
    check [] "Missing action"
    check ["b",idle] "Action order mismatch"
    check ["a",{ attack with Targets = ["a"] }] "Invalid targets"

[<TestCase("30%p",30)>]
[<TestCase("(+ 10 30%p)",40)>]
[<TestCase("(* 40%p 50%)",20)>]
[<TestCase("(* 30%p 1/3)",10)>]
let ``gauge uses exact percentage point arithmetic`` expression expected =
    let source = sample.Replace("25%p",expression)
    let result = load source |> ok |> Scenario.run |> ok
    eq (Rational.ofInt expected) result.State.Units["a"].Gauge

[<TestCase("30%")>]
[<TestCase("(+ 10 30%)")>]
[<TestCase("(/ 30%p (- 2 2))")>]
let ``invalid nested gauge expressions fail semantic validation`` expression =
    match load (sample.Replace("25%p",expression)) with
    | Error error -> eq "semantic" error.Stage
    | Ok _ -> Assert.Fail "Expected an invalid unit or denominator"

[<Test>]
let ``documents share definitions and diagnostics retain the declaring file`` () =
    let status = "(status field (duration owner_turn_end 2) (duration_tick skip_holder_grant_turn))"
    let unit = "(unit tester (stats (speed 100) (max_hp 100)) (skill cast (effect field (targets self (apply field)))))"
    let scenario = "(scenario (seed 0) (max_turns 1) (fighter a tester red (gauge 100)) (fighter b tester blue) (act a cast))"
    let files = ["status.battle", status; "unit.battle", unit; "battle.battle",scenario]
    let run docs = Dsl.loadMany docs |> ok |> Scenario.run |> ok
    let first = run files
    eq first (run (List.rev files))
    eq (Some 2) first.State.Units["a"].Statuses["field"].Head.RemainingTurns
    match Dsl.loadMany ["status.battle",status; "broken.battle","\n" + unit.Replace("apply field","apply missing"); "battle.battle",scenario] with
    | Error error -> eq ("broken.battle",2L) (error.File,error.Line)
    | Ok _ -> Assert.Fail "Expected unresolved state"


[<Test>]
let ``expanded fixture uses the same rules as a hand-written shield and reaction`` () =
    let path file = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"../../examples",file)
    let inputs =
        ["content/guard.battle";"scenarios/guard.battle"]
        |> List.map (fun file -> file, System.IO.File.ReadAllText(path file))
    let scenario = Dsl.loadMany inputs |> ok
    let status =
        { StatusPolicy.create "barrier" with Category = Buff; Duration = OwnerTurnEnd 2
                                             DurationTick = SkipHolderGrantTurn
                                             Interceptors = [ { DamageInterceptor.incoming AbsorbWithStatusValue with Priority = 10 } ] }
    let selected = { Target.create Enemies with RankBy = Some(Attack,Highest); Limit = Some 1 }
    let reaction =
        { Trigger.useSkill "riposte" OnAttackHit "counter" KeepCooldown with
            Source = Enemy; Target = Owner; Targets = Some selected
            Condition = Some(HasStatus(EffectOwner,"barrier")); Limit = PerTurns(OwnerTurns,1,1) }
    let statuses = scenario.Statuses |> List.map (fun row ->
        if row.Policy.Id = "barrier" then { row with Policy = status } else row)
    let units = scenario.Units |> List.map (fun unit ->
        if unit.DefinitionId = "sentinel" then { unit with Triggers = [reaction] } else unit)
    let result = Scenario.run scenario |> ok
    eq (100,80) (result.State.Units["sent"].Hp,result.State.Units["raider"].Hp)
    eq false (Map.containsKey "exposed" result.State.Units["sent"].Statuses)
    eq result (Scenario.run { scenario with Statuses = statuses; Units = units } |> ok)

[<Test>]
let ``used skill cooldown is a choice error despite another available skill`` () =
    let source = """(unit agent (stats (speed 100) (max_hp 100))
 (skill cast (cooldown 3) (effect again (targets self (gauge 100))))
 (skill idle))
(scenario (seed 0) (max_turns 2)
 (fighter a agent red (gauge 100))
 (fighter b agent blue)
 (act a cast)
 (act a cast))"""
    match load source |> ok |> Scenario.run with
    | Error error -> Assert.That(error, Does.Contain "Unavailable skill a/cast")
    | Ok _ -> Assert.Fail "Expected a cooldown error"

[<Test>]
let ``missing skill on a dynamic performer is an explicit error`` () =
    let source = """(unit caster (stats (speed 100) (max_hp 100))
 (skill cast (effect relay (targets other_allies (invoke missing enemies)))))
(unit helper (stats (speed 80) (max_hp 100)) (skill idle))
(scenario (seed 0) (max_turns 1)
 (fighter a caster red (gauge 100))
 (fighter b helper red)
 (fighter c helper blue)
 (act a cast))"""
    match load source |> ok |> Scenario.run with
    | Error error -> Assert.That(error, Does.Contain "Unknown runtime skill b/missing")
    | Ok _ -> Assert.Fail "Expected an unknown skill error"


[<Test>]
let ``shield sharing and HP floor compile to the same damage pipeline`` () =
    let source = """(status shield (interceptor incoming 10 (shield)))
(status protection (interceptor incoming 0 (retain_hp 1)))
(status bodyguard (interceptor other_ally_incoming 3 (share 1/4)))
(unit member (stats (speed 100) (max_hp 100))
 (skill brace (effect prepare (sequence (targets self (apply shield 10))
     (targets self (apply protection)) (targets other_allies (apply bodyguard))))))
(unit attacker (stats (speed 90) (max_hp 100))
 (skill hit (effect strike (targets chosen (damage 500)))))
(scenario (seed 0) (max_turns 2)
 (fighter a member red (gauge 100)) (fighter g member red)
 (fighter b attacker blue (gauge 90))
 (act a brace) (act b hit a))"""
    let scenario = load source |> ok
    let rules =
        Map ["shield",DamageInterceptor.incoming AbsorbWithStatusValue |> fun item -> { item with Priority = 10 }
             "protection",DamageInterceptor.incoming (RetainHp 1)
             "bodyguard",{ DamageInterceptor.incoming (ShareDamage(Rational.tryCreate 1I 4I |> Option.get)) with
                               Scope = OtherAllyIncoming; Priority = 3 }]
    let direct = scenario.Statuses |> List.map (fun row -> { row with Policy = { row.Policy with Interceptors = [rules[row.Policy.Id]] } })
    let result = Scenario.run scenario |> ok
    eq 1 result.State.Units["a"].Hp
    Assert.That(result.Events |> List.exists (function DamageShared _ -> true | _ -> false), Is.True)
    Assert.That(result.Events |> List.exists (function ShieldAbsorbed _ -> true | _ -> false), Is.True)
    eq result (Scenario.run { scenario with Statuses = direct } |> ok)

[<Test>]
let ``blocked turns retain the existing engine skip event`` () =
    let source = """(status lock (blocks_action true))
(unit agent (stats (speed 100) (max_hp 100))
 (skill cast (effect hold (sequence (targets self (apply lock)) (targets self (gauge 100))))))
(scenario (seed 0) (max_turns 2)
 (fighter a agent red (gauge 100)) (fighter b agent blue)
 (act a cast))"""
    let result = load source |> ok |> Scenario.run |> ok
    Assert.That(result.Events |> List.exists (function ActionSkipped(_,ActionBlocked) -> true | _ -> false), Is.True)
