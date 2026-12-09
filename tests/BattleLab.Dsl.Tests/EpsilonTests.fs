module BattleLab.Dsl.EpsilonTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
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
    BattleLab.Dsl.ChainPackFixtures.load (("epsilon-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/epsilon.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 80, 3)>]
[<TestCase(3, 70, 3)>]
[<TestCase(4, 70, 2)>]
[<TestCase(5, 60, 2)>]
let automatonDrainsAllExceptImmuneTargets (level:int) expected remaining =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e epsilon blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (effectiveness 999) (levels (automaton-of-rupture {level})))"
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
        $" (fighter e epsilon blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (gauge 100) (max_hp 1000) (hp 500) (ap {cost}) (effectiveness 999))"
        " (fighter a sample-buffed red (ap 100)) (fighter b sample-buffed red (ap 100))"
        $" (act e automaton-of-rupture (burst {burst})))" ]
    eq hp result.State.Units["e"].Hp
    eq 0 result.State.Units["e"].ActionPoints
    for id in ["a"; "b"] do
        eq buffs result.State.Units[id].Statuses.Count
        eq 80 result.State.Units[id].ActionPoints
        eq (1000 - (if burst = 3 then 282 else 123)) result.State.Units[id].Hp

[<TestCase(4, "", false, 100, 3)>]
[<TestCase(5, "(equipment epsilon-ee)", true, 100, 3)>]
[<TestCase(5, "(equipment epsilon-ee epsilon-ee-plus10)", true, 40, 3)>]
let ultimateGrantsApToCasterAndKeepsItsOtherEffects (level:int) (equipment:string) invulnerable ap remaining =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter e epsilon blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth 6) (gauge 100) (effectiveness 999) {equipment} (levels (the-world-is-ours {level})))"
        " (fighter a sample-buffed red (ap 100)) (fighter b sample-warded red (ap 100))"
        " (act e the-world-is-ours))" ]
    let e = result.State.Units["e"]
    eq invulnerable (Map.containsKey "outerplane-invincibility" e.Statuses)
    eq remaining e.Cooldowns["the-world-is-ours"]
    eq 95 e.ActionPoints
    eq ap result.State.Units["a"].ActionPoints
    eq 100 result.State.Units["b"].ActionPoints

[<TestCase(1,0,104)>]
[<TestCase(2,0,114)>]
[<TestCase(3,0,114)>]
[<TestCase(4,0,124)>]
[<TestCase(5,0,134)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor epsilon blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (killing-machine {level})))
      (fighter enemy coefficient-dummy red )
       (act actor killing-machine {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,95)>]
[<TestCase(2,0,105)>]
[<TestCase(3,0,105)>]
[<TestCase(4,0,105)>]
[<TestCase(5,0,125)>]
[<TestCase(1,1,123)>]
[<TestCase(5,1,162)>]
[<TestCase(1,2,123)>]
[<TestCase(5,2,162)>]
[<TestCase(1,3,282)>]
[<TestCase(5,3,348)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor epsilon blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (automaton-of-rupture {level})))
      (fighter enemy coefficient-dummy red )
       (act actor automaton-of-rupture {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,127)>]
[<TestCase(2,0,137)>]
[<TestCase(3,0,147)>]
[<TestCase(4,0,147)>]
[<TestCase(5,0,157)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor epsilon blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (the-world-is-ours {level})))
      (fighter enemy coefficient-dummy red )
       (act actor the-world-is-ours {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<Test>]
let liveShieldTriggers700PermilleBeforeAbsorption () =
    let result = runCoefficient """
    (status coefficient-shield (category buff) (duration permanent) (interceptor incoming 10 (shield)))
    (unit coefficient-dummy (stats (speed 1) (max_hp 1000)) (element dark)
      (skill wait (input_targets none))
      (passive (trigger init entered_battle owner 1 (targets self (apply coefficient-shield 100)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor epsilon blue (gauge 100) (attack 100) (critical_rate 0%) (damage_increase 0%))
      (fighter enemy coefficient-dummy red)
      (act actor killing-machine enemy))
    """
    eq (1000 - (176 - 100)) result.State.Units["enemy"].Hp

[<TestCase(1,1,35)>]
[<TestCase(1,2,70)>]
[<TestCase(5,1,35)>]
[<TestCase(5,3,105)>]
let ultimateCountIsPerDistinctHitTargetNotPerClip level count expected =
    let foes =
        [ for i in 1..count -> $"(fighter e{i} dummy red)" ]
    let result =
        [ yield "(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))"
          yield "(scenario (seed 17) (max_turns 1)"
          yield $"(fighter e epsilon blue (growth 3) (gauge 100) (ap 0) (attack 100) (critical_rate 0%%) (levels (the-world-is-ours {level})))"
          yield! foes
          yield "(act e the-world-is-ours))" ]
        |> String.concat "\n"
        |> runCoefficient
    eq expected result.State.Units["e"].ActionPoints

[<TestCase("", true, 0)>]
[<TestCase("(equipment epsilon-ee)", true, 50)>]
[<TestCase("(equipment epsilon-ee-plus10)", true, 50)>]
[<TestCase("(equipment epsilon-ee epsilon-ee-plus10)", true, 50)>]
[<TestCase("(equipment epsilon-ee)", false, 0)>]
let exclusiveAreaDamageGrantsGaugeOnlyOnceAndNeverOnSingleAttack gear area gauge =
    let policy = if area then "(damage_policy area allow_revival)" else ""
    let applyTo = if area then "enemies" else "chosen"
    let aim = if area then "(input_targets none)" else "(input_targets enemies 1)"
    let selection = if area then "" else " e"
    let result = runCoefficient $"""
    (unit attacker (stats (speed 100) (max_hp 1000))
      (skill strike {aim} {policy}
        (effect first (targets {applyTo} (integer_damage 1000 normal)))
        (effect second (targets {applyTo} (integer_damage 1000 normal)))))
    (scenario (seed 17) (max_turns 1)
      (fighter e epsilon blue (max_hp 1000) (defense 0) (damage_reduction 0%%) (gauge 0) {gear})
      (fighter x attacker red (gauge 100) (attack 10))
      (act x strike{selection}))
    """
    eq 980 result.State.Units["e"].Hp
    eq (Rational.ofInt gauge) result.State.Units["e"].Gauge
