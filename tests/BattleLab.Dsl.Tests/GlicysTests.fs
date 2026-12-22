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
      for id in ["freeze"; "petrify"; "silence"; "speed-down"; "stun"; "defense-down"] do
          read $"statuses/outerplane-{id}.battle"
      for id in ["monad-iota-golden-curse"; "core-fusion-notia-poison"; "laine-poison"; "gnosis-viella-acid-poison"] do
          read $"statuses/{id}.battle" ]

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

[<Test>]
let stage13ImmunitiesAreSpecificToTheListedStates () =
    let immune =
        [ "outerplane-stun"; "outerplane-freeze"; "outerplane-petrify"; "outerplane-silence"
          "monad-iota-golden-curse"; "core-fusion-notia-poison"; "laine-poison"; "gnosis-viella-acid-poison" ]
    let unaffected = "outerplane-defense-down"
    let grants =
        immune @ [unaffected]
        |> List.mapi (fun index status ->
            $"(effect probe-{index} (each enemies (attempt {status} skip ignore check (apply {status}))))")
        |> String.concat "\n"
    let source = $"""
(unit probe (element earth) (stats (speed 200) (max_hp 100000))
  (skill apply-effects (input_targets none) {grants}))
(unit control (stats (speed 1) (max_hp 100000)) (skill wait (input_targets none)))
(scenario (seed 12) (max_turns 1)
  (fighter probe probe blue (gauge 100))
  (fighter glicys glicys-13 red)
  (fighter control control red)
  (act probe apply-effects))
"""
    let result = Dsl.loadMany (("glicys-immunity-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
    let applied target =
        result.Events
        |> List.choose (function
            | StatusApplied(holder, id, _) when holder = target -> Some id
            | _ -> None)
        |> Set.ofList
    eq (Set.singleton unaffected) (applied "glicys")
    eq (Set.ofList (immune @ [unaffected])) (applied "control")

[<TestCase("glicys-13", "come-forth-guards", "first", 8, 0)>]
[<TestCase("glicys-13", "receive-your-blessings", "", 8, 8)>]
[<TestCase("control-single", "ordinary", "first", 15, 0)>]
[<TestCase("control-area", "ordinary", "", 15, 15)>]
let stage13SuppressesOnlyTheThreeEnemyResponseKinds definition skill chosen firstAp secondAp =
    let source = $"""
(unit control-single (stats (speed 200) (max_hp 1000))
  (skill ordinary (input_targets enemies 1)
    (effect attack (targets chosen (attack_contact)))))
(unit control-area (stats (speed 200) (max_hp 1000))
  (skill ordinary (input_targets none) (damage_policy area allow_revival)
    (effect attack (targets enemies (attack_contact)))))
(unit responder (element earth) (stats (speed 1) (max_hp 1000))
  (skill wait (input_targets none))
  (passive (trigger count-contact attack_contact enemy unlimited (target owner)
    (targets self (ap 8))))
  (passive (trigger counter attack_contact enemy unlimited (target owner) (kind counter)
    (targets self (ap 1))))
  (passive (trigger revenge attack_contact enemy unlimited (target owner) (kind revenge)
    (targets self (ap 2))))
  (passive (trigger swift attack_contact enemy unlimited (target owner) (kind swift_response)
    (targets self (ap 4)))))
(scenario (seed 12) (max_turns 1)
  (fighter source {definition} blue (gauge 100))
  (fighter first responder red)
  (fighter second responder red)
  (act source {skill} {chosen}))
"""
    let result = Dsl.loadMany (("glicys-responses-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
    eq firstAp result.State.Units["first"].ActionPoints
    eq secondAp result.State.Units["second"].ActionPoints
