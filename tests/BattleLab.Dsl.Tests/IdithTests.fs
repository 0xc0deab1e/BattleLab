module BattleLab.Dsl.IdithTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/idith.battle"
      read "statuses/idith-defense-up-short.battle"
      read "statuses/outerplane-defense-up.battle" ]
let private run source =
    Dsl.loadMany (("idith-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private counterUses events =
    events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "antipathy" -> Some trace.Action
        | _ -> None)

[<TestCase(1, 1, "", true, 2)>]
[<TestCase(2, 1, "(equipment idith-ee)", true, 1)>]
[<TestCase(3, 1, "(equipment idith-ee)", false, 2)>]
[<TestCase(4, 2, "(equipment idith-ee idith-ee-plus10)", true, 0)>]
[<TestCase(5, 2, "(equipment idith-ee-plus10)", true, 0)>]
[<TestCase(5, 17, "(equipment idith-ee-plus10)", false, 2)>]
let counterUsesAntipathyWithSkillLevelAndGear level seed equipment triggered remaining =
    let original = read "scenarios/idith-antipathy.battle" |> snd
    let result = original.Replace("seed 1", $"seed {seed}")
                         .Replace("antipathy 5", $"antipathy {level}")
                         .Replace("(equipment idith-ee-plus10)", equipment) |> run
    let uses = counterUses result.Events
    eq (if triggered then 1 else 0) uses.Length
    for action in uses do
        eq Counter action.Kind
        eq "i" action.ActorId
        eq [ "d" ] action.Choice.Targets
    eq remaining result.State.Units["i"].Statuses.Count
    eq 1000 result.State.Units["d"].Hp

[<Test>]
let preventionBlocksCounterAndItsGear () =
    let original = read "scenarios/idith-antipathy.battle" |> snd
    let result = original.Replace("(attack_contact)", "(attack_contact prevent_counter)") |> run
    eq 0 (counterUses result.Events).Length
    eq 2 result.State.Units["i"].Statuses.Count

let private helper =
    "(unit idith-test-helper (stats (speed 1) (max_hp 1000)) (skill poke (input_targets enemies 1) (effect attack (targets chosen (attack_contact)))))"

[<TestCase(1, "idith-defense-up-short", 1, 3)>]
[<TestCase(3, "outerplane-defense-up", 2, 3)>]
[<TestCase(5, "outerplane-defense-up", 2, 2)>]
let swordcraftUsesPublishedDurationAndCooldown level status duration cooldown =
    let result = run $"""
    {helper}
    (scenario (seed 1) (max_turns 1)
      (fighter i idith blue (gauge 100) (growth 6) (levels (noble-swordcraft {level})))
      (fighter d idith-test-helper red)
      (act i noble-swordcraft d))
    """
    let idith = result.State.Units["i"]
    eq (Some duration) idith.Statuses[status].Head.RemainingTurns
    eq cooldown idith.Cooldowns["noble-swordcraft"]
    eq 25 idith.ActionPoints

[<TestCase(1, 2, 80)>]
[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let burstCallsSingleEligibleAllyOnOriginalTarget burst growth ap =
    let result = run $"""
    {helper}
    (scenario (seed 1) (max_turns 1)
      (fighter i idith blue (gauge 100) (growth {growth}) (ap {ap}))
      (fighter a idith-test-helper blue)
      (fighter d idith-test-helper red)
      (act i triple-slash (burst {burst}) d))
    """
    let actions =
        result.Events |> List.choose (function
            | SkillUsed trace -> Some (trace.Action.Kind, trace.Action.ActorId, trace.Action.Choice.Targets)
            | _ -> None)
    eq [ (Selected, "i", ["d"]); (Assist, "a", ["d"]) ] actions
    eq 0 result.State.Units["i"].ActionPoints
