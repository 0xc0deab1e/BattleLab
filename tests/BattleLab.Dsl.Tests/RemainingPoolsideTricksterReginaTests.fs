module BattleLab.Dsl.RemainingPoolsideTricksterReginaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private files =
    [ "units/poolside-trickster-regina.battle"
      "statuses/outerplane-penetration-up.battle"
      "statuses/poolside-regina-fire-pierce.battle"
      "statuses/poolside-regina-gear.battle"
      "statuses/poolside-regina-gear-critical.battle"
      "statuses/poolside-regina-growth-critical.battle"
      "statuses/poolside-regina-growth-damage.battle"
      "statuses/poolside-regina-team-water-attack.battle" ]
    |> List.map (fun name -> name, File.ReadAllText(Path.Combine(root, name)))
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("poolside-trickster-regina-case.battle", source) :: files) |> ok |> Scenario.run |> ok

[<Test>]
let normalSandCastleGrantsTwentyPriorityAgainstAnEnemy () =
    let result = run """
(unit foe (element neutral) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))

    (scenario (seed 17) (max_turns 1)
      (fighter a poolside-trickster-regina blue (gauge 100) (critical_rate 0%) (attack 100) (growth 3))
      (fighter e foe red )
      (act a surprise-sand-castle e))
    """
    eq (Rational.ofInt 20) result.State.Units["a"].Gauge
    eq 9630 result.State.Units["e"].Hp

let private reginaTransferBattle level resilient buffed boss immune =
    let res = if resilient then 9999 else 0
    let ownBuffs =
        [ if buffed then yield "(apply first-boon) (apply second-boon)"
          if immune then yield "(apply anti-theft)" ] |> String.concat " "
    let entry =
        if ownBuffs = "" then ""
        else $"(passive (trigger setup entered_battle owner 1 (each self {ownBuffs})))"
    let tag = if boss then "(combat_tags boss)" else ""
    run $"""
      (status first-boon (category buff) (duration owner_turn_end 3))
      (status second-boon (category buff) (duration owner_turn_end 4))
      (status anti-theft (category unique) (immunity buff_steal))
      (unit opponent (stats (speed 1) (max_hp 100000) (resilience {res})) {tag}
        {entry} (skill wait))
      (scenario (seed 7) (max_turns 1)
        (fighter a poolside-trickster-regina blue (gauge 100) (attack 500) (critical_rate 0%%) (effectiveness 0)
          (levels (surprise-sand-castle {level})))
        (fighter e opponent red)
        (act a surprise-sand-castle e))"""

let private movedBoons (result: ScenarioResult) =
    result.Events |> List.indexed |> List.choose (function
    | i, StatusRemoved("e", id, _, Transferred) -> Some (i, id)
    | _ -> None)

[<TestCase(1, false, true)>]
[<TestCase(4, false, true)>]
[<TestCase(4, true, false)>]
[<TestCase(5, true, true)>]
let surpriseSandCastleResolvesTheftAtTheAuthoredBoundary level resilient expected =
    let result = reginaTransferBattle level resilient true false false
    let moved = movedBoons result
    eq (if expected then ["first-boon"; "second-boon"] else []) (List.map snd moved)
    let hit = result.Events |> List.findIndex (function
        | DamageResolved row when row.Context.SourceId = "a" -> true
        | _ -> false)
    eq true (moved |> List.forall (fun (i, _) -> if level = 5 then i < hit else i > hit))

[<Test>]
let surpriseSandCastleMaximumLevelDoesNotBypassTheftImmunity () =
    let result = reginaTransferBattle 5 true true false true
    eq [] (movedBoons result)
    eq true (result.State.Units["e"].Statuses.ContainsKey "first-boon")

[<Test>]
let surpriseSandCastlePreservesTheExistingPreCastClipBoundary () =
    let loss level buffed boss =
        let result = reginaTransferBattle level false buffed boss false
        100000 - result.State.Units["e"].Hp
    let stripped = loss 5 true false
    eq (loss 4 true false) stripped
    eq true (loss 5 false false > stripped)
    eq true (loss 5 true true > stripped)
