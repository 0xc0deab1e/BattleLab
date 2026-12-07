module BattleLab.Dsl.SummerEmberTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ "units/summer-knights-dream-ember.battle"; "statuses/summer-ember-azure-will.battle"
      "statuses/summer-ember-team-cover.battle"; "statuses/summer-ember-growth-guard.battle"
      "statuses/summer-ember-defense-short.battle"; "statuses/summer-ember-penetration-short.battle"
      "statuses/outerplane-defense-up.battle"; "statuses/outerplane-penetration-up.battle" ]
    |> List.map (fun file -> file, File.ReadAllText(Path.Combine(root, file)))
let private run source = Dsl.loadMany (("ember-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit dummy (stats (speed 50) (max_hp 1000)) (skill wait (input_targets none)))"
let private stacks (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind "summer-ember-azure-will" |> Option.map (fun xs -> xs.Head.Stacks) |> Option.defaultValue 0

[<TestCase(1, 950, 10)>]
[<TestCase(2, 950, 10)>]
[<TestCase(3, 900, 10)>]
[<TestCase(4, 850, 10)>]
[<TestCase(5, 850, 20)>]
let normalUltimateUsesLevelValues level hp gauge =
    let result =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter ember summer-knights-dream-ember blue (growth 3) (gauge 100) (max_hp 1000) (levels (sudden-strike %d)))" level
          " (fighter target dummy red) (act ember sudden-strike))" ]
        |> String.concat "\n" |> run
    let owner = result.State.Units["ember"]
    eq hp result.State.Units["target"].Hp
    eq (Rational.ofInt gauge) owner.Gauge
    eq 4 owner.Cooldowns["sudden-strike"]
    let fixedIndex = result.Events |> List.findIndex (function DamageApplied _ -> true | _ -> false)
    let attackIndex = result.Events |> List.findIndex (function UnquantifiedAttackHit _ -> true | _ -> false)
    eq true (fixedIndex < attackIndex)

[<TestCase(1, 3, 1, "summer-ember-defense-short", "summer-ember-penetration-short")>]
[<TestCase(3, 2, 1, "summer-ember-defense-short", "summer-ember-penetration-short")>]
[<TestCase(4, 2, 2, "outerplane-defense-up", "outerplane-penetration-up")>]
let supportUsesLevelDuration level cd duration defense penetration =
    let result =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter ember summer-knights-dream-ember blue (growth 3) (gauge 100) (levels (master-spike %d)))" level
          " (fighter ally dummy blue) (fighter target dummy red) (act ember master-spike))" ]
        |> String.concat "\n" |> run
    let owner = result.State.Units["ember"]
    let ally = result.State.Units["ally"]
    eq cd owner.Cooldowns["master-spike"]
    eq (Rational.ofInt 20) owner.Gauge
    for target in [owner; ally] do
        eq (Some duration) target.Statuses[defense].Head.RemainingTurns
        eq (Some duration) target.Statuses[penetration].Head.RemainingTurns

[<Test>]
let fullResourceDoublesAndIsConsumed () =
    let result =
        [ dummy; "(scenario (seed 17) (max_turns 3)"
          " (fighter ember summer-knights-dream-ember blue (growth 5) (gauge 100) (ap 70) (speed 100)"
          "  (max_hp 1000) (levels (dolphin-charge 5) (sudden-strike 5)))"
          " (fighter target dummy red (gauge 90))"
          " (act ember dolphin-charge (burst 3)) (act target wait) (act ember sudden-strike))" ]
        |> String.concat "\n" |> run
    eq 600 result.State.Units["target"].Hp
    eq (Rational.ofInt 40) result.State.Units["ember"].Gauge
    eq 0 (stacks result.State.Units["ember"])
    eq 0 result.State.Units["ember"].ActionPoints
    eq true (result.Events |> List.exists (function
        | StatusStacksChanged(_, "summer-ember-azure-will", _, next) -> next.Stacks = 5
        | _ -> false))

[<TestCase("", 0)>]
[<TestCase("(equipment summer-ember-ee-plus10)", 2)>]
let equipmentCountsRepeatedContactsOnceThisTurn equipment expected =
    let result =
        [ dummy
          "(unit source-unit (stats (speed 50) (max_hp 1000)) (skill splash (input_targets none) (effect contact (targets enemies (attack_contact)))))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter ember summer-knights-dream-ember blue (growth 3) %s)" equipment
          " (fighter ally dummy blue) (fighter target source-unit red (gauge 100))"
          " (act target splash))" ]
        |> String.concat "\n" |> run
    eq expected (stacks result.State.Units["ember"])
