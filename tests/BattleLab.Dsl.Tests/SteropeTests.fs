module BattleLab.Dsl.SteropeTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/sterope.battle"
      read "statuses/sterope-shatter-pending.battle"
      read "statuses/sterope-divine-retribution.battle"
      read "statuses/sterope-growth-guard.battle"
      read "statuses/outerplane-defense-up.battle"
      read "statuses/outerplane-effectiveness-up.battle"
      read "statuses/outerplane-heal-block.battle"
      read "statuses/outerplane-speed-up.battle" ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("sterope-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/sterope.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 3, 4, 2)>]
[<TestCase(2, 2, 4, 2)>]
[<TestCase(3, 2, 3, 2)>]
[<TestCase(4, 2, 3, 3)>]
[<TestCase(5, 1, 3, 3)>]
let teamSupportDoesNotReduceCastersCooldown (level: int) allyCooldown ownCooldown duration =
    let source =
        String.concat "\n" [
            "(unit probe (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none) (cooldown 4)))"
            "(scenario (seed 17) (max_turns 2)"
            $" (fighter s sterope blue (gauge 100) (effectiveness 500) (levels (fight-ferociously {level})))"
            " (fighter a probe blue (gauge 105))"
            " (fighter f probe red (gauge 99))"
            " (act a wait) (act s fight-ferociously))"
        ]
    let result = run source
    eq ownCooldown result.State.Units["s"].Cooldowns["fight-ferociously"]
    eq allyCooldown result.State.Units["a"].Cooldowns["wait"]
    eq (Some duration) result.State.Units["a"].Statuses["outerplane-defense-up"].Head.RemainingTurns
    eq (Some duration) result.State.Units["a"].Statuses["outerplane-effectiveness-up"].Head.RemainingTurns
    eq (Some duration) result.State.Units["f"].Statuses["outerplane-heal-block"].Head.RemainingTurns

[<TestCase(0, 0, false, 0, false)>]
[<TestCase(0, 0, true, 1, true)>]
[<TestCase(2, 80, false, 0, false)>]
[<TestCase(3, 120, false, 5, false)>]
[<TestCase(3, 120, true, 5, true)>]
[<TestCase(1, 60, true, 1, true)>]
[<TestCase(2, 80, true, 1, true)>]
let shatterTestsBuffBeforeBurstSpeedAndPreservesTarget burst (cost: int) preBuff stacks echo =
    let first = if preBuff then " (act s fight-ferociously)" else ""
    let maxTurns = if preBuff then 3 else 1
    let enemiesGauge = if preBuff then 99 else 80
    let foeWait = if preBuff then " (act f wait)" else ""
    let choice = if burst = 0 then " (act s shatter f))" else $" (act s shatter (burst {burst}) f))"
    let source =
        String.concat "\n" [
            "(unit probe (stats (speed 50) (max_hp 1000)) (skill wait (input_targets none)))"
            $"(scenario (seed 17) (max_turns {maxTurns})"
            $" (fighter s sterope blue (growth 5) (gauge 105) (speed 1500) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (ap {cost}) (effectiveness 500))"
            " (fighter a probe blue)"
            $" (fighter f probe red (gauge {enemiesGauge}) (weakness_gauge 10))"
            " (fighter other probe red)"
            first; foeWait; choice
        ]
    let result = run source
    let stackCount id =
        Map.tryFind "sterope-divine-retribution" result.State.Units[id].Statuses
        |> Option.map (List.sumBy (fun instance -> instance.Stacks))
        |> Option.defaultValue 0
    eq stacks (stackCount "s")
    eq stacks (stackCount "a")
    eq 0 (stackCount "f")
    let echoes =
        result.Events |> List.choose (function
            | UnquantifiedAttackHit(trace, target, _) when trace.Action.Choice.SkillId = "shatter-echo" -> Some target
            | _ -> None)
    eq (if echo then ["f"] else []) echoes
    let actions =
        result.Events |> List.choose (function
            | SkillUsed trace when trace.Action.ActorId = "s" -> Some trace
            | _ -> None)
    let parent = actions |> List.find (fun trace -> trace.Action.Choice.SkillId = "shatter")
    eq (Selected, burst, None) (parent.Action.Kind, parent.Action.Choice.BurstLevel, parent.ParentAction)
    let child = actions |> List.tryFind (fun trace -> trace.Action.Choice.SkillId = "shatter-echo")
    match child with
    | Some trace -> eq (FollowUp, 0, Some parent.Id) (trace.Action.Kind, trace.Action.Choice.BurstLevel, trace.ParentAction)
    | None -> eq false echo
    let expectedWg =
        [ "f", 1, Some parent.Id
          if echo && burst > 0 then "f", 1, Some child.Value.Id ]
    eq expectedWg (result.Events |> List.choose (function
        | WeaknessGaugeChanged(id, before, after, action) -> Some (id, before - after, action)
        | _ -> None))
    eq (if cost > 0 then [cost, 0] else []) (result.Events |> List.choose (function
        | ActionPointsChanged("s", before, after) -> Some (before, after)
        | _ -> None))
    eq 0 result.State.Units["s"].ActionPoints

[<TestCase(1,0,130)>]
[<TestCase(2,0,135)>]
[<TestCase(3,0,145)>]
[<TestCase(4,0,160)>]
[<TestCase(5,0,160)>]
[<TestCase(1,1,149)>]
[<TestCase(5,1,184)>]
[<TestCase(1,2,149)>]
[<TestCase(5,2,184)>]
[<TestCase(1,3,201)>]
[<TestCase(5,3,236)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor sterope blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (shatter {level})))
      (fighter enemy coefficient-dummy red )
       (act actor shatter {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp
