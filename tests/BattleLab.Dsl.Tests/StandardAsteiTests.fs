module BattleLab.Dsl.StandardAsteiTests

open System
open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read name = name, File.ReadAllText(Path.Combine(root, name))
let private pack =
    [ read "units/astei.battle"
      read "statuses/outerplane-debuff-immunity.battle"
      read "statuses/outerplane-critical-down.battle" ]

let private fixture =
    String.concat "\n"
      [ "(status fixture-buff (category buff))"
        "(unit support (stats (speed 1) (max_hp 1100)) (skill wait (input_targets none))"
        " (passive (trigger gift entered_battle owner 1 (targets allies (apply fixture-buff)))))"
        "(unit foe (stats (speed 1) (max_hp 1000) (resilience 9999)) (skill wait (input_targets none)))"
        "(unit immune-foe (stats (speed 1) (max_hp 1000)) (innate_immunity outerplane-critical-down) (skill wait (input_targets none)))" ]

let private run scenario =
    BattleLab.Dsl.ChainPackFixtures.load (("standard-astei-test.battle", fixture + "\n" + scenario) :: pack) |> ok |> Scenario.run |> ok

let private turns id (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind id |> Option.bind (fun rows -> rows.Head.RemainingTurns)

[<TestCase(1, 350, 0)>]
[<TestCase(2, 400, 0)>]
[<TestCase(3, 450, 0)>]
[<TestCase(4, 550, 0)>]
[<TestCase(5, 550, 10)>]
let flowersHealsOtherAlliesUsingCasterHpAndLevel (level: int) allyHp allyGauge =
    let scenario =
        String.concat "\n"
          [ "(scenario (seed 58) (max_turns 1)"
            $" (fighter a astei blue (speed 1000) (max_hp 1000) (hp 200) (gauge 100) (levels (the-flowers-on-earth {level})))"
            " (fighter h support blue (hp 200)) (fighter e foe red)"
            " (act a the-flowers-on-earth))" ]
    let result = run scenario
    let a, h = result.State.Units["a"], result.State.Units["h"]
    eq 200 a.Hp
    eq 0 a.ActionPoints
    eq 2 a.Cooldowns["the-flowers-on-earth"]
    eq allyHp h.Hp
    eq 25 h.ActionPoints
    eq (Rational.ofInt allyGauge) h.Gauge

[<TestCase(1, 80, 200, false)>]
[<TestCase(2, 120, 550, false)>]
[<TestCase(3, 160, 550, true)>]
let flowerBurstKeepsPointRecipientsAndChangesHealingTarget (stage: int) (cost: int) selfHp immune =
    let scenario =
        String.concat "\n"
          [ "(scenario (seed 58) (max_turns 1)"
            $" (fighter a astei blue (speed 1000) (max_hp 1000) (hp 200) (gauge 100) (growth 5) (ap {cost}) (levels (the-flowers-on-earth 5)))"
            " (fighter h support blue (hp 200)) (fighter e foe red)"
            $" (act a the-flowers-on-earth (burst {stage})))" ]
    let result = run scenario
    let a, h = result.State.Units["a"], result.State.Units["h"]
    eq selfHp a.Hp
    eq 550 h.Hp
    eq 0 a.ActionPoints
    eq 50 h.ActionPoints
    eq (Rational.ofInt 10) h.Gauge
    let expected = if immune then Some 2 else None
    eq expected (turns "outerplane-debuff-immunity" a)
    eq expected (turns "outerplane-debuff-immunity" h)

[<Test>]
let starsCanTriggerLevelledFlowersDuringCooldownWithoutReset () =
    let scenario =
        String.concat "\n"
          [ "(scenario (seed 58) (max_turns 2)"
            " (fighter a astei blue (speed 1000) (max_hp 1000) (hp 200) (gauge 100) (levels (the-stars-in-heaven 5) (the-flowers-on-earth 4)))"
            " (fighter h support blue (hp 200)) (fighter e foe red)"
            " (act a the-flowers-on-earth) (act a the-stars-in-heaven e))" ]
    let result = run scenario
    eq 900 result.State.Units["h"].Hp
    eq 50 result.State.Units["h"].ActionPoints
    eq 1 result.State.Units["a"].Cooldowns["the-flowers-on-earth"]
    let actions = result.Events |> List.choose (function SkillUsed trace -> Some(trace.Action.Kind, trace.Action.Choice.SkillId) | _ -> None)
    eq [ Selected, "the-flowers-on-earth"; Selected, "the-stars-in-heaven"; Reaction, "the-flowers-on-earth" ] actions

[<Test>]
let assistingStarsDoesNotScheduleFlowers () =
    let scenario =
        String.concat "\n"
          [ "(unit caller (stats (speed 1000) (max_hp 1100))"
            " (passive (trigger gift entered_battle owner 1 (targets allies (apply fixture-buff))))"
            " (skill lead (input_targets enemies 1) (effect invite (targets other_allies (assist)))))"
            "(scenario (seed 58) (max_turns 1)"
            " (fighter a astei blue (speed 1) (max_hp 1000) (levels (the-stars-in-heaven 5)))"
            " (fighter h caller blue (gauge 100) (hp 200)) (fighter e foe red)"
            " (act h lead e))" ]
    let result = run scenario
    eq 200 result.State.Units["h"].Hp
    eq 0 result.State.Units["h"].ActionPoints
    let actions = result.Events |> List.choose (function SkillUsed trace -> Some trace.Action.Choice.SkillId | _ -> None)
    eq [ "lead"; "the-stars-in-heaven" ] actions

[<TestCase(1, 400, 4, 2)>]
[<TestCase(2, 500, 4, 2)>]
[<TestCase(3, 500, 3, 2)>]
[<TestCase(4, 600, 3, 2)>]
[<TestCase(5, 600, 3, 3)>]
let loveHealsAndIgnoresResilienceButNotImmunity (level: int) expectedHp cd duration =
    let scenario =
        String.concat "\n"
          [ "(scenario (seed 58) (max_turns 1)"
            $" (fighter a astei blue (speed 1000) (max_hp 1000) (hp 200) (gauge 100) (growth 6) (levels (the-love-in-our-hearts {level})))"
            " (fighter h support blue (hp 200)) (fighter e foe red) (fighter i immune-foe red)"
            " (act a the-love-in-our-hearts))" ]
    let result = run scenario
    let a, h = result.State.Units["a"], result.State.Units["h"]
    eq expectedHp a.Hp
    eq expectedHp h.Hp
    eq 25 a.ActionPoints
    eq cd a.Cooldowns["the-love-in-our-hearts"]
    eq (Some duration) (turns "outerplane-debuff-immunity" a)
    eq (Some duration) (turns "outerplane-debuff-immunity" h)
    eq (Some duration) (turns "outerplane-critical-down" result.State.Units["e"])
    eq None (turns "outerplane-critical-down" result.State.Units["i"])

[<TestCase(1,139)>]
[<TestCase(2,149)>]
[<TestCase(3,149)>]
[<TestCase(4,159)>]
[<TestCase(5,159)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a astei blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (the-stars-in-heaven {level})))
      (fighter d coefficient-dummy red) (act a the-stars-in-heaven d))"""
    eq (10000-damage) result.State.Units["d"].Hp
