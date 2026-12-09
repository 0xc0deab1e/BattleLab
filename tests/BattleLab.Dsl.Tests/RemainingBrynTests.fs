module BattleLab.Dsl.RemainingBrynTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/bryn.battle"
      "statuses/bryn-barrier.battle"
      "statuses/bryn-charisma.battle"
      "statuses/bryn-showmanship.battle"
      "statuses/bryn-team-growth.battle"
      "statuses/outerplane-attack-up.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("bryn-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let lovelyChoreographyUsesCasterAttackForTeamShield () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (unit ally (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a bryn blue (gauge 100) (critical_rate 0%) (attack 100) (levels (lovely-solo 5)))
      (fighter e foe red )
      (fighter side ally blue)
      (act a lovely-solo))
    """
    eq (Rational.ofInt 50) result.State.Units["a"].Statuses["bryn-barrier"].Head.Value
    eq (Rational.ofInt 50) result.State.Units["side"].Statuses["bryn-barrier"].Head.Value
    eq true (result.State.Units["e"].Statuses.ContainsKey "bryn-charisma")

[<Test>]
let showmanshipAccumulatesOnSelectedBasicsAndIsConsumedByUltimate () =
    let result = run """
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 4)
      (fighter a bryn blue (gauge 100) (attack 100) (critical_rate 0%) (levels (fan-service-time 3)))
      (fighter e foe red)
      (act a fan-service-time e)
      (act a fan-service-time e)
      (act a fan-service-time e)
      (act a dream-stage))
    """
    eq false (result.State.Units["a"].Statuses.ContainsKey "bryn-showmanship")
    let skills = result.Events |> List.choose (function SkillUsed used -> Some used.Action.Choice.SkillId | _ -> None)
    eq ["fan-service-time"; "fan-service-time"; "fan-service-time"; "dream-stage"] skills
