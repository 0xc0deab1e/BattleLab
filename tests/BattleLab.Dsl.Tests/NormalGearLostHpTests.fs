module BattleLab.Dsl.NormalGearLostHpTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

// GV802 #676. Synthetic base stats separate percentage points from relative rates.
let private scenario gear effects next =
    let turns = if next = "" then 1 else 2
    $"""
    (status haste (modifier speed rate 40%% always dynamic))
    (unit driver (stats (speed 1) (max_hp 1000))
      (passive (trigger bonus entered_battle owner 1 (targets other_allies (apply haste))))
      (skill exercise (input_targets allies 1) (effect change (each chosen {effects}))))
    (unit holder (stats (speed 100) (max_hp 1000) (critical_damage 1.5) (effectiveness 80))
      (skill wait (input_targets none)))
    (unit rival (stats (speed 150) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns {turns})
      (fighter d driver blue (gauge 100))
      (fighter h holder blue (gauge 40) {gear})
      (fighter e rival red (gauge 40))
      (act d exercise h) {next})
    """

let private accessory id tier = $"(equipment (outerplane-accessory-{id} (breakthrough {tier})))"
let private play gear effects next =
    Dsl.load "lost-hp.battle" (scenario gear effects next) |> ok |> Scenario.run |> ok
let private check (result: ScenarioResult) crit speed effectiveness =
    let holder = result.State.Units["h"]
    let stat = EffectiveStats.value result.State holder
    eq (Rational.ofDecimal crit) (stat CriticalDamageStat)
    eq (Rational.ofDecimal speed) (stat SpeedStat)
    eq (Rational.ofDecimal effectiveness) (stat EffectivenessStat)

[<Test>]
let currentLossControlsEachIndependentBonus () =
    for effects, loss in [ "(damage 250) (heal 250)", 0m; "(damage 250)", 0.25m
                           "(damage 500)", 0.5m; "(damage 750)", 0.75m
                           "(damage 750) (heal 250)", 0.5m; "(damage 1000)", 1m ] do
        let run id = play (accessory id 4) effects ""
        check (run 1770) (1.5m + loss * 0.5m) 140m 80m
        check (run 1653) 1.5m 140m (80m + loss * 40m)
        let speed = run 1801
        check speed 1.5m (140m + loss * 50m) 80m
        if loss < 1m then eq (Rational.ofInt 40) speed.State.Units["h"].Gauge
        else eq true speed.State.Units["h"].IsDead

[<Test>]
let allAliasesAndTiersUseOneActiveValue () =
    for tier, maximum in List.indexed [0.25m; 0.312m; 0.375m; 0.437m; 0.5m] do
        let run id = play (accessory id tier) "(damage 500)" ""
        for id in [1020;1170;1320;1470;1620;1770;93101;93102;93103;93421;93422;93423] do
            check (run id) (1.5m + maximum / 2m) 140m 80m
        for id in [1801;93331;93332;93333;9921801;9931801;9941801;9951801;9961801;9971801] do
            check (run id) 1.5m (140m + maximum * 50m) 80m
        check (run 1653) 1.5m 140m (80m + maximum * 40m)

[<Test>]
let futureOrderAndPreparedEquipmentFollowCurrentInput () =
    let gear = accessory 1801 4
    for effects, actor in ["(damage 500)", "h"; "(damage 500) (heal 500)", "e"] do
        let result = play gear effects $"(act {actor} wait)"
        eq ["d"; actor] (result.Events |> List.choose (function TurnAcquired turn -> Some turn.ActorId | _ -> None))
    let baseline, replace = Dsl.prepareParty ["gear.battle", scenario gear "(damage 500)" ""] |> ok
    check (Scenario.run baseline |> ok) 1.5m 165m 80m
    let change equipment =
        replace ["h", "blue", "holder", $"(fighter h holder blue (gauge 40) {equipment})"] |> ok |> Scenario.run |> ok
    check (change "") 1.5m 140m 80m
    check (change (gear + " (swiftness_set_tier 2)")) 1.5m 265m 80m
