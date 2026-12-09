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
    BattleLab.Dsl.ChainPackFixtures.load (("idith-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private counterUses events =
    events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "antipathy" -> Some trace.Action
        | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/idith.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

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
    let damage = [| 160; 175; 175; 190; 190 |]
    eq (1000 - (if triggered then damage[level - 1] else 0)) result.State.Units["d"].Hp

[<Test>]
let preventionBlocksCounterAndItsGear () =
    let original = read "scenarios/idith-antipathy.battle" |> snd
    let result = original.Replace("(attack_contact)", "(attack_contact prevent_counter)") |> run
    eq 0 (counterUses result.Events).Length
    eq 2 result.State.Units["i"].Statuses.Count

let private helper =
    "(unit idith-test-helper (stats (speed 1) (max_hp 1000)) (skill poke (input_targets enemies 1) (effect attack (targets chosen (attack_contact)))))"

[<TestCase(1, "outerplane-defense-up", 1, 3)>]
[<TestCase(3, "outerplane-defense-up", 2, 3)>]
[<TestCase(5, "outerplane-defense-up", 2, 2)>]
let swordcraftUsesPublishedDurationAndCooldown level status duration cooldown =
    let result = run $"""
    {helper}
    (scenario (seed 1) (max_turns 1)
      (fighter i idith blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (growth 6) (levels (noble-swordcraft {level})))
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
      (fighter i idith blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (growth {growth}) (ap {ap}))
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

[<TestCase(1,0,143)>]
[<TestCase(2,0,149)>]
[<TestCase(3,0,155)>]
[<TestCase(4,0,166)>]
[<TestCase(5,0,189)>]
[<TestCase(1,1,143)>]
[<TestCase(5,1,189)>]
[<TestCase(1,2,206)>]
[<TestCase(5,2,272)>]
[<TestCase(1,3,231)>]
[<TestCase(5,3,305)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor idith blue (gauge 100) (growth 5) (ap 300) (attack 100) (defense 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (triple-slash {level})))
      (fighter enemy coefficient-dummy red )
       (act actor triple-slash {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,213)>]
[<TestCase(2,0,223)>]
[<TestCase(3,0,223)>]
[<TestCase(4,0,233)>]
[<TestCase(5,0,243)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor idith blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (noble-swordcraft {level})))
      (fighter enemy coefficient-dummy red )
       (act actor noble-swordcraft {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp


[<Test>]
let antipathyQuantifiesDamageAndOnlySuppressesCounter () =
    let result = run """
    (unit reaction-dummy (element earth) (stats (speed 80) (max_hp 1000))
      (passive (trigger c attack_hit enemy unlimited (target owner) (kind counter) (targets self (ap 1))))
      (passive (trigger r attack_hit enemy unlimited (target owner) (kind revenge) (targets self (ap 2))))
      (passive (trigger s attack_hit enemy unlimited (target owner) (kind swift_response) (targets self (ap 4))))
      (skill poke (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
    (scenario (seed 1) (max_turns 1)
      (fighter d reaction-dummy red (gauge 100))
      (fighter i idith blue (attack 100) (critical_rate 0%) (damage_increase 0%) (levels (antipathy 5)))
      (act d poke i))
    """
    let hits = result.Events |> List.choose (function AttackHit hit -> Some(hit.Result.Context.SourceId, hit.Result.HpLost, hit.Result.Context.Profile.Policy.SuppressedResponses) | _ -> None)
    eq [ "i", 190, Set.singleton SuppressCounter ] hits
    eq 6 result.State.Units["d"].ActionPoints
