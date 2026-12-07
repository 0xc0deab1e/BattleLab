module BattleLab.Dsl.EpsilonTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ "units/epsilon.battle"; "statuses/epsilon-defense-short.battle"
      "statuses/epsilon-growth-defense.battle"; "statuses/outerplane-invincibility.battle" ]
    |> List.map (fun file -> file, File.ReadAllText(Path.Combine(root, file)))

let private fixtures = [
    "(status sample-a (category buff))"
    "(status sample-b (category buff))"
    "(status sample-ap-ward (category unique) (immunity ap_reduction))"
    "(unit sample-buffed (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))"
    " (passive (trigger setup entered_battle owner 1 (each self (apply sample-a) (apply sample-b)))))"
    "(unit sample-warded (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))"
    " (passive (trigger ward entered_battle owner 1 (targets self (apply sample-ap-ward)))))" ]

let private run lines =
    let source = String.concat "\n" (fixtures @ lines)
    Dsl.loadMany (("epsilon-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

[<TestCase(1, 80, 3)>]
[<TestCase(3, 70, 3)>]
[<TestCase(4, 70, 2)>]
[<TestCase(5, 60, 2)>]
let automatonDrainsAllExceptImmuneTargets (level:int) expected remaining =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e epsilon blue (gauge 100) (effectiveness 999) (levels (automaton-of-rupture {level})))"
        " (fighter a sample-buffed red (ap 100)) (fighter b sample-buffed red (ap 10))"
        " (fighter c sample-warded red (ap 100)) (act e automaton-of-rupture))" ]
    eq expected result.State.Units["a"].ActionPoints
    eq 0 result.State.Units["b"].ActionPoints
    eq 100 result.State.Units["c"].ActionPoints
    eq remaining result.State.Units["e"].Cooldowns["automaton-of-rupture"]

[<TestCase(1, 3, 90, 1, 500)>]
[<TestCase(2, 3, 130, 0, 500)>]
[<TestCase(3, 5, 180, 0, 700)>]
let burstRemovesBuffsCumulativelyAndHealsOnlyAtTierThree (burst:int) (growth:int) (cost:int) buffs hp =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e epsilon blue (growth {growth}) (gauge 100) (max_hp 1000) (hp 500) (ap {cost}) (effectiveness 999))"
        " (fighter a sample-buffed red (ap 100)) (fighter b sample-buffed red (ap 100))"
        $" (act e automaton-of-rupture (burst {burst})))" ]
    eq hp result.State.Units["e"].Hp
    eq 0 result.State.Units["e"].ActionPoints
    for id in ["a"; "b"] do
        eq buffs result.State.Units[id].Statuses.Count
        eq 80 result.State.Units[id].ActionPoints
        eq 1000 result.State.Units[id].Hp

[<TestCase(4, "", false, 100, 3)>]
[<TestCase(5, "(equipment epsilon-ee)", true, 100, 3)>]
[<TestCase(5, "(equipment epsilon-ee epsilon-ee-plus10)", true, 40, 3)>]
let ultimateDoesNotTreatContactAsDamage (level:int) (equipment:string) invulnerable ap remaining =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e epsilon blue (growth 6) (gauge 100) (effectiveness 999) {equipment} (levels (the-world-is-ours {level})))"
        " (fighter a sample-buffed red (ap 100)) (fighter b sample-warded red (ap 100))"
        " (act e the-world-is-ours))" ]
    let e = result.State.Units["e"]
    eq invulnerable (Map.containsKey "outerplane-invincibility" e.Statuses)
    eq remaining e.Cooldowns["the-world-is-ours"]
    eq 25 e.ActionPoints
    eq ap result.State.Units["a"].ActionPoints
    eq 100 result.State.Units["b"].ActionPoints
