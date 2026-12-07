module BattleLab.Dsl.KateTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")

let private run seed skill fighterSettings actionArgs enemySettings =
    let scenario =
        String.concat "\n"
            [ "(unit kate-test-target (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"
              $"(scenario (seed {seed}) (max_turns 1)"
              $"  (fighter k kate blue (gauge 100) (max_hp 1000) (hp 500) (effectiveness 999) {fighterSettings})"
              "  (fighter a kate-test-target blue (gauge 10))"
              $"  (fighter e kate-test-target red (gauge 70) {enemySettings})"
              $"  (act k {skill} {actionArgs}))" ]
    let documents =
        [ for name in [ "units/kate.battle"; "statuses/kate-effectiveness-short.battle"; "statuses/kate-resistance-short.battle"
                        "statuses/outerplane-effectiveness-up.battle"; "statuses/outerplane-effect-resistance.battle"; "statuses/outerplane-stun.battle" ] do
              yield name, File.ReadAllText(Path.Combine(root, name))
          yield "fixture.battle", scenario ]
    Dsl.loadMany documents |> ok |> Scenario.run |> ok

[<TestCase(1, false)>]
[<TestCase(5, true)>]
let highRankAccuracyCanCrossTheSeededThreshold level applied =
    let result = run 1 "hiya" $"(levels (hiya {level}))" "e" ""
    for ally in [ "k"; "a" ] do
        eq applied (Map.containsKey "kate-effectiveness-short" result.State.Units[ally].Statuses)
    eq false (Map.containsKey "kate-effectiveness-short" result.State.Units["e"].Statuses)

[<TestCase(1, "", 500, 3, false)>]
[<TestCase(2, "(equipment kate-ee)", 600, 2, false)>]
[<TestCase(4, "(equipment kate-ee-plus10)", 700, 1, false)>]
[<TestCase(5, "", 500, 1, true)>]
let forgingLevelAndEquipmentBoundaries level gear hp cooldown givesResistance =
    let result = run 17 "let-the-forging-begin" $"(levels (let-the-forging-begin {level})) {gear}" "" ""
    eq hp result.State.Units["k"].Hp
    eq cooldown result.State.Units["k"].Cooldowns["let-the-forging-begin"]
    let ally = result.State.Units["a"]
    let duration = Map.tryFind "kate-resistance-short" ally.Statuses |> Option.bind (fun entries -> entries.Head.RemainingTurns)
    eq (if givesResistance then Some 1 else None) duration

[<TestCase(1, 80, 1, 4, 1, "")>]
[<TestCase(2, 120, 3, 3, 1, "")>]
[<TestCase(3, 160, 5, 2, 2, "")>]
[<TestCase(3, 160, 5, 2, 0, "(immunity outerplane-stun)")>]
let grandSlamBurstKeepsNormalImmunity tier cost level cooldown duration enemySettings =
    let result = run 17 "walk-off-grand-slam" $"(ap {cost}) (growth 5) (levels (walk-off-grand-slam {level}))" $"(burst {tier}) e" enemySettings
    eq 0 result.State.Units["k"].ActionPoints
    eq cooldown result.State.Units["k"].Cooldowns["walk-off-grand-slam"]
    let enemy = result.State.Units["e"]
    let actual = Map.tryFind "outerplane-stun" enemy.Statuses |> Option.bind (fun entries -> entries.Head.RemainingTurns)
    eq (if duration = 0 then None else Some duration) actual

[<Test>]
let sixthStarAddsEntryAp () =
    let result = run 17 "let-the-forging-begin" "(growth 6)" "" ""
    eq 25 result.State.Units["k"].ActionPoints
