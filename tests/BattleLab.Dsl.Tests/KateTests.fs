module BattleLab.Dsl.KateTests

open System.IO
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")

let private run seed skill fighterSettings actionArgs enemySettings =
    let scenario =
        String.concat "\n"
            [ "(unit kate-test-target (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"
              $"(scenario (seed {seed}) (max_turns 1)"
              $"  (fighter k kate blue (gauge 100) (max_hp 1000) (hp 500) (attack 100) (critical_rate 0%%) (effectiveness 999) {fighterSettings})"
              "  (fighter a kate-test-target blue (gauge 10))"
              $"  (fighter e kate-test-target red (gauge 70) {enemySettings})"
              $"  (act k {skill} {actionArgs}))" ]
    let documents =
        [ for name in [ "units/kate.battle"; "statuses/kate-effectiveness-short.battle"; "statuses/kate-resistance-short.battle"; "statuses/kate-s2-shield.battle"
                        "statuses/outerplane-effectiveness-up.battle"; "statuses/outerplane-effect-resistance.battle"; "statuses/outerplane-stun.battle" ] do
              yield name, File.ReadAllText(Path.Combine(root, name))
          yield "fixture.battle", scenario ]
    BattleLab.Dsl.ChainPackFixtures.load documents |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/kate.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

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

[<TestCase(1,0,96)>]
[<TestCase(2,0,101)>]
[<TestCase(3,0,106)>]
[<TestCase(4,0,116)>]
[<TestCase(5,0,126)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor kate blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (hiya {level})))
      (fighter enemy coefficient-dummy red )
      (act actor hiya {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,209)>]
[<TestCase(2,0,219)>]
[<TestCase(3,0,219)>]
[<TestCase(4,0,234)>]
[<TestCase(5,0,249)>]
[<TestCase(1,1,209)>]
[<TestCase(5,1,249)>]
[<TestCase(1,2,313)>]
[<TestCase(5,2,373)>]
[<TestCase(1,3,313)>]
[<TestCase(5,3,373)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor kate blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (walk-off-grand-slam {level})))
      (fighter enemy coefficient-dummy red )
      (act actor walk-off-grand-slam {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,5,0,100,0)>]
[<TestCase(2,5,0,150,0)>]
[<TestCase(3,5,0,200,0)>]
[<TestCase(4,5,0,250,0)>]
[<TestCase(5,5,0,300,0)>]
let auditShieldUsesPinnedStatAndTargets level growth cost amount tier =
    let burst = if tier=0 then "" else $"(burst {tier})"
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000) (attack 500)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter s kate blue (gauge 100) (growth {growth}) (ap {cost})
        (max_hp 1000) (attack 100) (critical_rate 0%%) (levels (let-the-forging-begin {level})))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act s let-the-forging-begin {burst}))
    """
    for id in ["s";"a";"e"] do
        let barrier = result.State.Units[id].Statuses |> Map.tryFind "kate-s2-shield"
        eq (amount > 0 && List.contains id ["s";"a"]) (Option.isSome barrier)
        barrier |> Option.iter (fun xs ->
            eq (Rational.ofInt amount) xs.Head.Value
            eq (Some 2) xs.Head.RemainingTurns)
