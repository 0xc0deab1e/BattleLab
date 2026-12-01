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
