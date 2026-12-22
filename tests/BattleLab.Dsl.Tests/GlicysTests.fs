module BattleLab.Dsl.GlicysTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private read file =
    file, File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane", file))

let private pack =
    [ read "units/glicys-13.battle"; read "units/glicys-13-ice-revenant.battle"
      for id in ["freeze"; "petrify"; "silence"; "speed-down"; "stun"] do
          read $"statuses/outerplane-{id}.battle" ]

// Outerpedia Stage 13, GV 1.11.802. The synthetic hits use the same 4 WG damage;
// only declared scope, contact representation or the initial underling setup differs.
[<TestCase("single", "(attack_contact)", "live", 54)>]
[<TestCase("single", "(profile_damage attack true false true 1)", "live", 54)>]
[<TestCase("area", "(attack_contact)", "live", 51)>]
[<TestCase("area", "(profile_damage attack true false true 1)", "live", 51)>]
[<TestCase("single", "(attack_contact)", "dead", 51)>]
[<TestCase("single", "(attack_contact)", "absent", 51)>]
[<TestCase("single", "(attack_contact)", "untagged", 51)>]
let stage13RecoveryUsesHitScopeAndLivingUnderling scope hit underling expected =
    let revenant =
        match underling with
        | "absent" -> ""
        | "untagged" -> "(fighter add probe red)"
        | _ -> "(fighter add glicys-13-ice-revenant red)"
    let defeat =
        if underling = "dead" then
            "(passive (trigger setup entered_battle owner unlimited (targets (where enemies (combat_tag target glicys_underling)) (defeat setup))))"
        else ""
    let source = $"""
(unit probe (element earth) (stats (speed 200) (max_hp 100))
  {defeat}
  (skill hit (input_targets enemies 1) (damage_policy {scope} allow_revival)
    (effect strike (each chosen {hit} (wg_damage 4)))))
(scenario (seed 12) (max_turns 1)
  (fighter probe probe blue (gauge 100))
  (fighter glicys glicys-13 red (weakness_gauge 60 55))
  {revenant}
  (act probe hit glicys))
"""
    let result = Dsl.loadMany (("glicys-wg-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
    eq expected result.State.Units["glicys"].WeaknessGauge.Value.Current
    let changes = result.Events |> List.choose (function
        | WeaknessGaugeChanged("glicys", before, after, _) -> Some(before, after)
        | _ -> None)
    eq (if expected = 54 then [55, 51; 51, 54] else [55, 51]) changes
