module BattleLab.Dsl.KappaTests

open System.IO
open NUnit.Framework
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in [ "units/kappa.battle"; "statuses/outerplane-defense-up.battle"
                    "statuses/kappa-defense-up-short.battle"; "statuses/kappa-growth-reduction.battle" ] do
          yield file, File.ReadAllText(Path.Combine(root, file)) ]

let private fixtures =
    [ "(status fixture-buff (category buff))"
      "(status fixture-debuff (category debuff))"
      "(unit water-dummy (element water) (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"
      "(unit fire-dummy (element fire) (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))"
      "(unit ward-dummy (element water) (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none))"
      " (passive (trigger start entered_battle owner 1 (each self (apply fixture-buff) (apply fixture-debuff)))))" ]
    |> String.concat "\n"

let private run (caster: string) (target: string) (action: string) =
    let scenario =
        [ fixtures
          "(scenario (seed 17) (max_turns 1)"
          $" (fighter k kappa blue (gauge 100) (defense 100) {caster})"
          $" (fighter w {target} red)"
          " (fighter f fire-dummy red)"
          $" (act k {action}))" ]
        |> String.concat "\n"
    Dsl.loadMany (("kappa-fixture.battle", scenario) :: pack) |> ok |> Scenario.run |> ok

let private used (result: ScenarioResult) =
    result.Events |> List.choose (function SkillUsed t -> Some t.Action.Choice.SkillId | _ -> None)

[<TestCase(1, "kappa-defense-up-short", 1)>]
[<TestCase(3, "outerplane-defense-up", 2)>]
let desertWrathWaterRoutesExileAfterBuff (level: int) buff turns =
    let result = run $"(levels (exile {level}) (desert-wrath 5))" "water-dummy" "desert-wrath w"
    eq [ "desert-wrath"; "exile" ] (used result)
    eq 850 result.State.Units["w"].Hp
    eq 1000 result.State.Units["f"].Hp
    eq (Some turns) result.State.Units["k"].Statuses[buff].Head.RemainingTurns
    eq 3 result.State.Units["k"].Cooldowns["desert-wrath"]

[<Test>]
let nonWaterContactDoesNotPretendItKilled () =
    let result = run "" "water-dummy" "desert-wrath f"
    eq [ "desert-wrath" ] (used result)
    eq 1000 result.State.Units["w"].Hp

[<TestCase(1, 80, false)>]
[<TestCase(2, 120, true)>]
[<TestCase(3, 160, true)>]
let onlySecondAndThirdBasicBurstsQueueOneExile (tier: int) (cost: int) exile =
    let result = run $"(growth 5) (ap {cost})" "water-dummy" $"merciless-assault (burst {tier}) f"
    eq (if exile then [ "merciless-assault"; "exile" ] else [ "merciless-assault" ]) (used result)
    eq (if exile then 850 else 1000) result.State.Units["w"].Hp
    eq 0 result.State.Units["k"].ActionPoints

[<TestCase(false, 820)>]
[<TestCase(true, 850)>]
let equipmentDefenseDoesNotDoubleCountAssembly assembled waterHp =
    let statSource = if assembled then "(stat_source assembled) (speed 111) (max_hp 9406) (attack 2033) (effectiveness 80) (resilience 209) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)" else ""
    let result = run $"(equipment kappa-ee-plus10) {statSource}" "water-dummy" "desert-wrath w"
    eq waterHp result.State.Units["w"].Hp

[<Test>]
let levelThreePurgesBothDispelClasses () =
    let result = run "(levels (desert-wrath 3))" "ward-dummy" "desert-wrath w"
    eq false (result.State.Units["w"].Statuses.ContainsKey "fixture-buff")
    eq false (result.State.Units["w"].Statuses.ContainsKey "fixture-debuff")
