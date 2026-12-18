module BattleLab.Dsl.GnosisNellaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText path
let private statuses = lazy (Directory.EnumerateFiles(Path.Combine(pack, "statuses"), "*.battle") |> Seq.sort |> Seq.map read |> Seq.toList)
let private brand = "gnosis-nella-last-brand"
let private revival = "outerplane-revival"

// Production units and statuses from GV 1.11.801 with deterministic test damage.
let private probe = """
(unit attacker (stats (speed 200) (max_hp 3000))
  (passive (trigger opening entered_battle owner 1
    (each self (apply outerplane-attack-up) (apply outerplane-speed-up))))
  (skill hit (input_targets enemies 1) (effect damage (targets chosen (damage 2000))))
  (skill block (input_targets enemies 1) (damage_policy single block_revival)
    (effect damage (targets chosen (damage 2000))))
  (skill strip (input_targets enemies 1) (effect dispel (targets chosen (clear_buffs all))))
  (skill wave (input_targets none) (damage_policy area allow_revival)
    (effect damage (targets enemies (damage 2000)))))
"""

let private run units scenario =
    let definitions = "gnosis-nella" :: units |> List.map (fun id -> read (Path.Combine(pack, "units", id + ".battle")))
    BattleLab.Dsl.ChainPackFixtures.load (("final-brand.battle", probe + scenario) :: definitions @ statuses.Value)
    |> ok |> Scenario.run |> ok

let private activations events =
    events |> List.choose (function
        | EffectActivated trace when trace.Action.Choice.SkillId = "final-brand" -> Some trace.Action.ActorId
        | _ -> None)

let private grants holder events =
    events |> List.choose (function
        | StatusApplied(id, effect, instance) when id = holder && effect = brand -> Some instance.InstanceId
        | _ -> None)

let private endings holder events =
    events |> List.choose (function
        | StatusRemoved(id, effect, instance, EndCondition) when id = holder && effect = brand -> Some instance.InstanceId
        | _ -> None)

[<Test>]
let confirmedDeathTriggersFinalBrandAndARealRevivalGrantsANewOne () =
    let result = run [ "nella" ] """
    (scenario (seed 17) (max_turns 3)
      (fighter marked gnosis-nella blue (max_hp 1000) (effectiveness 1000))
      (fighter medic nella blue (gauge 200))
      (fighter first attacker red (gauge 300)) (fighter second attacker red (gauge 100))
      (act first hit marked) (act medic coronation) (act second hit marked))
    """
    eq [ "death"; "brand"; "revival"; "death"; "brand" ]
        (result.Events |> List.choose (function
            | Died "marked" -> Some "death"
            | Revived "marked" -> Some "revival"
            | EffectActivated trace when trace.Action.Choice.SkillId = "final-brand" && trace.Action.ActorId = "marked" -> Some "brand"
            | _ -> None))
    let instances = grants "marked" result.Events
    eq 2 (instances |> List.distinct |> List.length)
    eq instances (endings "marked" result.Events)
    let effects =
        result.Events |> List.choose (function
            | StatusApplied(id, status, instance) when status = "outerplane-silence" || status = "outerplane-speed-down" ->
                Some(id, status, instance.RemainingTurns)
            | _ -> None)
    eq (set [ "first", "outerplane-silence", Some 2; "second", "outerplane-silence", Some 2
              "first", "outerplane-speed-down", Some 2; "second", "outerplane-speed-down", Some 2 ]) (Set.ofList effects)
    for id in [ "first"; "second" ] do
        eq (set [ "outerplane-attack-up"; "outerplane-speed-up" ])
            (result.Events |> List.choose (function StatusRemoved(holder, status, _, Dispelled) when holder = id -> Some status | _ -> None) |> Set.ofList)

[<TestCase("hit", 0, 300)>]
[<TestCase("block", 1, 0)>]
let codeReverseReplacesDeathUnlessBlocked skill expectedDeaths expectedHp =
    let result = run [ "demiurge-delta" ] $"""
    (scenario (seed 17) (max_turns 2)
      (fighter delta demiurge-delta blue (gauge 200) (levels (code-reverse 1)))
      (fighter marked gnosis-nella blue (max_hp 1000)) (fighter foe attacker red (gauge 100))
      (act delta code-reverse) (act foe {skill} marked))
    """
    let holder = result.State.Units["marked"]
    eq (int64 expectedDeaths, expectedHp) (holder.DeathCount, holder.Hp)
    eq (List.replicate expectedDeaths "marked") (activations result.Events)
    eq false (List.contains (Revived "marked") result.Events)
    eq (expectedDeaths = 0) (Map.containsKey brand holder.Statuses)
    eq (expectedDeaths = 1) (Map.containsKey revival holder.Statuses)
    eq (1 - expectedDeaths)
        (result.Events |> List.sumBy (function StatusRemoved("marked", effect, _, Depleted) when effect = revival -> 1 | _ -> 0))

[<Test>]
let oneAreaHitRecoversTheProtectedNellaAndTriggersOnlyTheOtherBrand () =
    let result = run [ "demiurge-delta" ] """
    (scenario (seed 17) (max_turns 3)
      (fighter delta demiurge-delta blue (gauge 300) (levels (code-reverse 1)))
      (fighter protected gnosis-nella blue (max_hp 1000)) (fighter exposed gnosis-nella blue (max_hp 1000))
      (fighter stripper attacker red (gauge 200)) (fighter sweeper attacker red (gauge 100))
      (act delta code-reverse) (act stripper strip exposed) (act sweeper wave))
    """
    let lethalTargets = result.Events |> List.choose (function
        | DamageResolved row when row.Context.Profile.Policy.IsArea && row.HpAfter = 0 -> Some row.Context.TargetId
        | _ -> None)
    eq (set [ "protected"; "exposed" ]) (Set.ofList lethalTargets)
    eq [ "exposed" ] (activations result.Events)
    eq [ Died "exposed" ] (result.Events |> List.filter (function Died _ | Revived _ -> true | _ -> false))
    let protectedHolder = result.State.Units["protected"]
    eq (0L, 300, true) (protectedHolder.DeathCount, protectedHolder.Hp, Map.containsKey brand protectedHolder.Statuses)
    eq (grants "exposed" result.Events) (endings "exposed" result.Events)

[<TestCase("legacy-only")>]
[<TestCase("delta-then-legacy")>]
[<TestCase("legacy-then-delta")>]
let unverifiedSaeranRecoveryKeepsItsPriorSettlementWithoutFiringBrand mode =
    let deltaGauge, saeranGauge, turns, actions =
        match mode with
        | "delta-then-legacy" -> 300, 200, 3, "(act delta code-reverse) (act saeran gaze-upon-us (burst 3))"
        | "legacy-then-delta" -> 200, 300, 3, "(act saeran gaze-upon-us (burst 3)) (act delta code-reverse)"
        | _ -> 0, 200, 2, "(act saeran gaze-upon-us (burst 3))"
    let result = run [ "demiurge-delta"; "saeran" ] $"""
    (scenario (seed 17) (max_turns {turns})
      (fighter delta demiurge-delta blue (gauge {deltaGauge}) (levels (code-reverse 1)))
      (fighter saeran saeran blue (gauge {saeranGauge}) (growth 5) (ap 160) (max_ap 160))
      (fighter marked gnosis-nella blue (max_hp 1000)) (fighter foe attacker red (gauge 100))
      {actions} (act foe hit marked))
    """
    eq [] (activations result.Events)
    eq [ Died "marked"; Revived "marked" ]
        (result.Events |> List.filter (function Died _ | Revived _ -> true | _ -> false))
    let holder = result.State.Units["marked"]
    eq (holder.MaxHp * 3 / 10, false) (holder.Hp, Map.containsKey revival holder.Statuses)
    eq 2 (grants "marked" result.Events |> List.distinct |> List.length)
