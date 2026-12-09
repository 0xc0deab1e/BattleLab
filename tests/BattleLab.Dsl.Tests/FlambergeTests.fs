module BattleLab.Dsl.FlambergeTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private run source =
    let documents =
        [ for file in ["units/flamberge.battle"; "statuses/outerplane-speed-up.battle"] do
              yield file, File.ReadAllText(Path.Combine(root, file))
          yield "fixture.battle", source ]
    BattleLab.Dsl.ChainPackFixtures.load documents |> ok |> Scenario.run |> ok

let private fixture = """
(unit flamberge-ally (stats (speed 80) (max_hp 1000)) (skill idle (input_targets none)))
(unit flamberge-foe (stats (speed 80) (max_hp 1000))
  (skill normal (input_targets enemies 1) (effect hit (targets chosen (profile_damage attack true false true 100))))
  (skill critical (input_targets enemies 1) (effect hit (targets chosen (profile_damage attack true true true 100)))))
"""

[<TestCase(1, 400)>]
[<TestCase(2, 430)>]
[<TestCase(3, 460)>]
[<TestCase(4, 500)>]
[<TestCase(5, 550)>]
let nobleMountainHealsBothAlliesFromCastersMaxHp level expected =
    let result = run (String.concat "\n" [
        fixture
        "(scenario (seed 51) (max_turns 1)"
        $"  (fighter f flamberge blue (gauge 100) (max_hp 1000) (hp 200) (levels (like-a-noble-mountain {level})))"
        "  (fighter a flamberge-ally blue (hp 200))"
        "  (fighter e flamberge-foe red)"
        "  (act f like-a-noble-mountain))"
    ])
    eq expected result.State.Units["f"].Hp
    eq expected result.State.Units["a"].Hp
    eq 1000 result.State.Units["e"].Hp

[<TestCase("", "critical", 450, 2, 0)>]
[<TestCase("(equipment flamberge-ee)", "critical", 650, 2, 0)>]
[<TestCase("(equipment flamberge-ee-plus10)", "critical", 650, 2, 20)>]
[<TestCase("(equipment flamberge-ee-plus10)", "normal", 450, 3, 0)>]
let onlyCriticalDamageEnablesForestAndEquipment equipment strike hp cooldown ap =
    let result = run (String.concat "\n" [
        fixture
        "(scenario (seed 51) (max_turns 2)"
        "  (fighter f flamberge blue (gauge 100) (max_hp 1000) (hp 200) (damage_reduction 0%)"
        $"    {equipment} (levels (like-a-peaceful-forest 5) (like-a-noble-mountain 5)))"
        "  (fighter a flamberge-ally blue (hp 200))"
        "  (fighter e flamberge-foe red (gauge 99))"
        "  (act f like-a-noble-mountain)"
        $"  (act e {strike} f))"
    ])
    let subject = result.State.Units["f"]
    eq hp subject.Hp
    eq cooldown subject.Cooldowns["like-a-noble-mountain"]
    eq ap subject.ActionPoints

[<TestCase(1, 80, 0, 0)>]
[<TestCase(2, 120, 2, 0)>]
[<TestCase(3, 160, 2, 50)>]
let burstUsesSingleSpeedTargetWithoutNarrowingTeamHealOrB3Ap tier cost speed ap =
    let result = run (String.concat "\n" [
        fixture
        "(scenario (seed 51) (max_turns 1)"
        $"  (fighter f flamberge blue (growth 5) (gauge 100) (ap {cost}) (max_hp 1000) (hp 200))"
        "  (fighter a flamberge-ally blue (hp 200))"
        "  (fighter b flamberge-ally blue (hp 200) (ap 9) (max_ap 40))"
        "  (fighter e flamberge-foe red (ap 11))"
        $"  (act f like-a-noble-mountain (burst {tier}) a))"
    ])
    let caster = result.State.Units["f"]
    let ally = result.State.Units["a"]
    eq 400 caster.Hp
    eq 400 ally.Hp
    eq ap caster.ActionPoints
    eq (min 40 (9 + ap)) result.State.Units["b"].ActionPoints
    eq 11 result.State.Units["e"].ActionPoints
    eq false (result.State.Units["b"].Statuses.ContainsKey "outerplane-speed-up")
    eq ap ally.ActionPoints
    let status = Map.tryFind "outerplane-speed-up" ally.Statuses
    eq (if speed = 0 then None else Some speed) (status |> Option.bind (fun entries -> entries.Head.RemainingTurns))

[<TestCase(1,130)>]
[<TestCase(2,140)>]
[<TestCase(3,140)>]
[<TestCase(4,150)>]
[<TestCase(5,150)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a flamberge blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (like-a-fierce-whirlwind {level})))
      (fighter d coefficient-dummy red) (act a like-a-fierce-whirlwind d))"""
    eq (10000-damage) result.State.Units["d"].Hp
