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
let private run source = Dsl.loadMany (("sterope-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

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
            $" (fighter s sterope blue (growth 5) (gauge 105) (speed 1500) (ap {cost}) (effectiveness 500))"
            " (fighter a probe blue)"
            $" (fighter f probe red (gauge {enemiesGauge}))"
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
    eq 0 result.State.Units["s"].ActionPoints
