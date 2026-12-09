module BattleLab.Dsl.IrisTests

open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(root, path))
let private pack =
    read "units/iris.battle" ::
    (["iris-burn"; "iris-growth-effectiveness-3"; "iris-growth-effectiveness-6"
      "outerplane-attack-up"; "outerplane-defense-up"; "eternal-burn-marker"; "maxie-burn"]
     |> List.map (fun id -> read ("statuses/" + id + ".battle")))
let private run scenario = BattleLab.Dsl.ChainPackFixtures.load (("iris-test.battle", scenario) :: pack) |> ok |> Scenario.run |> ok
let private units = """
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (element fire) (skill wait (input_targets none)))
(unit marker (stats (speed 1) (max_hp 6000) (attack 1000)) (element fire)
 (skill mark (input_targets enemies 1) (effect mark (targets chosen (apply eternal-burn-marker))))
 (skill dot (input_targets enemies 1) (effect burn (targets chosen (apply iris-burn))))
 (skill maxie-dot (input_targets enemies 1) (effect burn (targets chosen (apply maxie-burn))))
 (skill kill (input_targets enemies 1) (effect damage (targets chosen (damage 20000)))))
"""
let private rates result =
    result.Events |> List.choose (function
        | EffectApplicationChecked report when report.Kind = StatusEffect "iris-burn" -> report.ActivationRate |> Option.map (fun p -> int (100I * p.Numerator / p.Denominator))
        | _ -> None)
let private has id key result = Map.containsKey key result.State.Units[id].Statuses

[<TestCase(1, 50)>]
[<TestCase(3, 60)>]
[<TestCase(5, 70)>]
let basicHasOneApplicationAtItsMasteryRate (level: int) (chance: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter i iris blue (growth 2) (gauge 100) (levels (twin-fireball {level})))
 (fighter d dummy red) (act i twin-fireball d))""")
    eq [chance] (rates r)

[<TestCase(0, 0, 1, 35)>]
[<TestCase(1, 100, 5, 50)>]
[<TestCase(2, 150, 3, 50)>]
[<TestCase(3, 200, 5, 60)>]
let flameBlastAttemptsTwoBurnsPerTarget (tier: int) (ap: int) (level: int) (chance: int) =
    let burst = if tier = 0 then "" else $"(burst {tier})"
    let next = if tier = 0 then "(act d wait)" else "(act i elemental-burst)"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter i iris blue (growth 5) (gauge 110) (ap {ap}) (levels (flame-blast {level})))
 (fighter d dummy red (gauge 100)) (fighter e dummy red)
 (act i flame-blast {burst}) {next})""")
    eq (List.replicate 4 chance) (rates r)
    eq 0 r.State.Units["i"].ActionPoints
    let actions = r.Events |> List.choose (function SkillUsed evt -> Some evt.Action.Choice.SkillId | _ -> None)
    eq ["flame-blast"; if tier = 0 then "wait" else "elemental-burst"] actions

[<TestCase("mark", "elemental-burst", 0, 2132, 1640)>]
[<TestCase("dot", "elemental-burst", 0, 2132, 1640)>]
[<TestCase("maxie-dot", "elemental-burst", 0, 2132, 1640)>]
[<TestCase("mark", "flame-blast (burst 3)", 200, 2340, 1170)>]
let amplificationAppliesOnlyToAlreadyBurningTargets (mark: string) (skill: string) (ap: int) (first: int) (other: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 2)
 (fighter i iris blue (growth 5) (gauge 100) (ap {ap}) (attack 1000) (critical_rate 0%%)
    (levels (flame-blast 5) (elemental-burst 5)))
 (fighter a marker blue (gauge 110))
 (fighter d dummy red) (fighter e dummy red)
 (act a {mark} d) (act i {skill}))""")
    eq (10000 - first) r.State.Units["d"].Hp
    eq (10000 - other) r.State.Units["e"].Hp

[<Test>]
let burnIgnoresDefenseAndClearsOnSourceDeath () =
    let r = run (units + """
(scenario (seed 89) (max_turns 2)
 (fighter i iris blue) (fighter a marker blue (gauge 110))
 (fighter d marker red (gauge 100) (max_hp 10000) (defense 5000))
 (act a dot d) (act d kill a))""")
    eq 9500 r.State.Units["d"].Hp
    eq false (has "d" "iris-burn" r)

[<Test>]
let gearRequiresBurnAndItsUpgradeIncreasesBothSeparateProcRates () =
    let counts gear mark =
        [1..64] |> List.map (fun seed ->
            let r = run (units + $"""
(scenario (seed {seed}) (max_turns 2)
 (fighter i iris blue (growth 2) (gauge 100) (equipment {gear}))
 (fighter a marker blue (gauge 110)) (fighter d dummy red) (fighter e dummy red)
 (act a {mark} d) (act i elemental-burst))""")
            (if has "i" "outerplane-attack-up" r then 1 else 0),
            (if has "i" "outerplane-defense-up" r then 1 else 0))
    let baseGear = counts "iris-ee" "mark"
    let reinforced = counts "iris-ee iris-ee-plus10" "maxie-dot"
    let control = counts "iris-ee iris-ee-plus10" "kill"
    eq 0 (control |> List.sumBy fst)
    eq 0 (control |> List.sumBy snd)
    eq true ((reinforced |> List.sumBy fst) > (baseGear |> List.sumBy fst))
    eq true ((reinforced |> List.sumBy snd) > (baseGear |> List.sumBy snd))
    eq true (baseGear |> List.exists (fun (a,b) -> a <> b))

[<TestCase(4, "iris-growth-effectiveness-3", 0)>]
[<TestCase(6, "iris-growth-effectiveness-6", 25)>]
let growthUsesOnlyOneEffectivenessTier (growth: int) (status: string) (ap: int) =
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter i iris blue (growth {growth}) (gauge 100))
 (fighter d dummy red) (act i twin-fireball d))""")
    eq [status] (r.State.Units["i"].Statuses |> Map.keys |> List.ofSeq)
    eq ap r.State.Units["i"].ActionPoints

[<Test>]
let assembledIrisKeepsEntryApWithoutDuplicatingGrowthEffectiveness () =
    let stats = "(stat_source assembled) (speed 133) (max_hp 6624) (attack 1622) (defense 1171) (effectiveness 190) (resilience 130) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
    let r = run (units + $"""
(scenario (seed 89) (max_turns 1)
 (fighter i iris blue (growth 6) (gauge 100) {stats})
 (fighter d dummy red) (act i twin-fireball d))""")
    eq false (has "i" "iris-growth-effectiveness-3" r)
    eq false (has "i" "iris-growth-effectiveness-6" r)
    eq 25 r.State.Units["i"].ActionPoints
