module BattleLab.Dsl.RemainingKitsuneOfEternityTamamoTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/kitsune-of-eternity-tamamo-no-mae.battle"
      "statuses/eternal-tamamo-ally-defense.battle"
      "statuses/eternal-tamamo-buff-lock.battle"
      "statuses/eternal-tamamo-curse.battle"
      "statuses/eternal-tamamo-gear.battle"
      "statuses/eternal-tamamo-growth-damage.battle"
      "statuses/eternal-tamamo-growth-effectiveness.battle"
      "statuses/eternal-tamamo-team-critical.battle"
      "statuses/outerplane-attack-down.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("kitsune-of-eternity-tamamo-no-mae-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let entryAndMaxBasicApplySeparateUndispellableCurseInstances () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a kitsune-of-eternity-tamamo-no-mae blue (gauge 100) (critical_rate 0%) (growth 3) (attack 100) (effectiveness 200) (levels (foxfire-in-bloom 5)))
      (fighter e foe red )
      (act a foxfire-in-bloom e))
    """
    let statuses = result.State.Units["e"].Statuses["eternal-tamamo-curse"]
    eq 2 statuses.Length
    eq true (statuses |> List.forall (fun s -> not s.Definition.Dispellable))

[<TestCase(false, 1000)>]
[<TestCase(true, 500)>]
let sixStarIncomingReductionRequiresAnotherLivingAlly hasAlly expected =
    let source = """
      (unit probe (element neutral) (stats (speed 100) (max_hp 2000) (attack 1000))
        (skill strike (input_targets enemies 1)
          (effect hit (targets chosen (integer_damage 1000 normal)))))
      (scenario (seed 17) (max_turns 1)
        (fighter e probe red (gauge 100))
        (fighter a kitsune-of-eternity-tamamo-no-mae blue (growth 6) (defense 0))
        ALLY (act e strike a))
    """
    let ally = if hasAlly then "(fighter b probe blue)" else ""
    let result = run (source.Replace("ALLY", ally))
    let hits =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = "a" -> Some row.HpLost
            | _ -> None)
    eq [expected] hits
