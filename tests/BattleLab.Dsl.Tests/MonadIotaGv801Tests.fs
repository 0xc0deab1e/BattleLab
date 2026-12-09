module BattleLab.Dsl.MonadIotaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/monad-iota.battle"; "statuses/monad-iota-black-sun.battle"; "statuses/monad-iota-code-ra-power.battle"; "statuses/monad-iota-dark-entry-speed.battle"; "statuses/monad-iota-gear-crit.battle"; "statuses/monad-iota-golden-curse.battle"; "statuses/monad-iota-second-assist.battle"; "statuses/outerplane-attack-up.battle"; "statuses/outerplane-critical-damage-up.battle"; "statuses/outerplane-defense-down.battle"; "statuses/outerplane-penetration-up.battle"; "statuses/outerplane-speed-up.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let codeRaUsesEntrySunsAndAppliesGoldenCurse () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u monad-iota blue (gauge 100) (growth 6) (effectiveness 9999))
      (fighter e dummy red)
      (act u code-ra))
    
    """
    eq false (Map.containsKey "monad-iota-black-sun" result.State.Units["u"].Statuses)
    eq 1 result.State.Units["u"].Statuses["monad-iota-code-ra-power"].Head.Stacks
    eq (Some 1) result.State.Units["e"].Statuses["monad-iota-golden-curse"].Head.RemainingTurns
    eq 50 result.State.Units["u"].ActionPoints

[<TestCase(true, 2, 3)>]
[<TestCase(true, 0, 0)>]
[<TestCase(false, 2, 2)>]
let darkAssistWgBonusStaysWithItsIotaRequest isIota baseWg expectedWg =
    let gauge id = if id = "u" && isIota || id = "caller" && not isIota then "(gauge 100)" else ""
    let iotaGauge = gauge "u"
    let otherGauge = gauge "caller"
    let action = if isIota then "(act u eradicate-creation x)" else "(act caller call x)"
    let result = run $"""
(unit dark-helper (element dark) (stats (speed 1) (attack 2000) (max_hp 10000))
  (skill basic (slot 1) (input_targets enemies 1)
    (effect attack (targets chosen (attack_contact)))
    (effect wg (targets (contacts action) (wg_damage {baseWg})))))
(unit fire-helper (element fire) (stats (speed 1) (attack 1500) (max_hp 10000))
  (skill basic (slot 1) (input_targets enemies 1)
    (effect attack (targets chosen (attack_contact)))
    (effect wg (targets (contacts action) (wg_damage 2)))))
(unit other-caller (element fire) (stats (speed 1) (attack 1) (max_hp 10000))
  (skill call (input_targets enemies 1)
    (effect call (targets (highest other_allies attack 1) (assist)))))
(unit enemy (element dark) (stats (speed 1) (attack 3000) (max_hp 90000)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1)
  (fighter u monad-iota blue (growth 5) (attack 100) (levels (eradicate-creation 5)) {iotaGauge})
  (fighter caller other-caller blue {otherGauge})
  (fighter dark dark-helper blue (weakness_gauge 20))
  (fighter fire fire-helper blue)
  (fighter x enemy red (weakness_gauge 20))
  (fighter y enemy red (weakness_gauge 20))
  {action})
"""
    let assists = result.Events |> List.choose (function SkillUsed t when t.Action.Kind=Assist -> Some t | _ -> None)
    let initiator = result.Events |> List.choose (function SkillUsed t when t.Action.Kind=Selected -> Some t | _ -> None) |> List.exactlyOne
    eq (if isIota then ["dark";"fire"] else ["dark"]) (assists |> List.map (fun t -> t.Action.ActorId))
    eq true (assists |> List.forall (fun t -> t.ParentAction=Some initiator.Id))
    let byId = assists |> List.map (fun t -> t.Id,t.Action.ActorId) |> Map.ofList
    let actual = result.Events |> List.choose (function
        | WeaknessGaugeChanged(id,before,after,Some actionId) ->
            byId |> Map.tryFind actionId |> Option.map (fun actor -> actor,id,before-after)
        | _ -> None)
    let expected =
        [ if expectedWg>0 then yield "dark","x",expectedWg
          if isIota then yield "fire","x",2 ]
    eq expected actual
    eq 20 result.State.Units["y"].WeaknessGauge.Value.Current
    eq 20 result.State.Units["dark"].WeaknessGauge.Value.Current
