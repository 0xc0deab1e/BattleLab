module BattleLab.Dsl.OuterplaneD6RoleTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private doc path = path, File.ReadAllText path
let private definitions =
    lazy (
        (Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") |> Array.sort |> Array.map doc |> Array.toList)
        @ (["akari";"valentine";"vera";"kate"] |> List.map (fun id -> doc (Path.Combine(root, "units", id + ".battle")))))

let private battle order =
    let fixture = $"""
(chain_opener d6-role-fixture (chain_cost 50) (member_count 4)
  (member_skill chain-strike) (normal_turn_only true))
(unit d6-role-target (stats (speed 1) (max_hp 10000) (defense 0))
  (skill wait (input_targets none)))
(scenario (seed 23) (max_turns 1) (team_cp blue 50)
 (enable_chain d6-role-fixture (openers k) (members a v r k))
 (fighter a akari blue (speed 10) (growth 3) (attack 100))
 (fighter v valentine blue (speed 10) (growth 3) (attack 100) (critical_damage 150%%))
 (fighter r vera blue (speed 10) (growth 2) (attack 100))
 (fighter k kate blue (gauge 100) (growth 2))
 (fighter x d6-role-target red)
 (act k d6-role-fixture {order}))
"""
    ("d6-role-fixture.battle",fixture) :: definitions.Value |> Dsl.loadMany |> ok |> Scenario.run |> ok

let private status (r: ScenarioResult) actor id =
    r.State.Units[actor].Statuses |> Map.tryFind id |> Option.bind (fun v -> v.Head.RemainingTurns)

[<Test>]
let ordinaryStarterAndFinisherBuffsStillWorkAtTheirOwnBoundaries () =
    let qualifying = battle "a r k v"
    let notQualifying = battle "r a v k"
    let attack = "outerplane-attack-up"
    let critical = "outerplane-critical-damage-up"
    let damageBy (r: ScenarioResult) actor =
        r.Events |> List.sumBy (function AttackHit info when info.Result.Context.SourceId = actor -> info.HpLost | _ -> 0)
    let index (r: ScenarioResult) rule = r.Events |> List.findIndex rule
    let applied id event = match event with StatusApplied(_,key,_) when key = id -> true | _ -> false
    let attackContact by event =
        match event with
        | AttackHit hit when hit.Result.Context.SourceId=by -> true
        | UnquantifiedAttackHit(trace,_,_) when trace.Action.ActorId=by -> true
        | _ -> false
    let veraBase,veraBuffed = damageBy notQualifying "r", damageBy qualifying "r"
    Assert.That(veraBase, Is.GreaterThan(0))
    Assert.That(veraBuffed, Is.GreaterThan(veraBase))
    Assert.That(index qualifying (applied attack), Is.LessThan(index qualifying (attackContact "a")))
    Assert.That(index qualifying (applied critical), Is.GreaterThan(index qualifying (attackContact "v")))
    Assert.That(index qualifying (applied critical), Is.LessThan(index qualifying (function ChainFinished _ -> true | _ -> false)))
    for id in ["a";"v";"r";"k"] do
        eq (Some 2) (status qualifying id attack)
        eq (Some 2) (status qualifying id critical)
        eq None (status notQualifying id attack)
        eq None (status notQualifying id critical)
    eq (Rational.ofInt 2) (EffectiveStats.value qualifying.State qualifying.State.Units["v"] CriticalDamageStat)
    eq (Rational.ofDecimal 1.5m) (EffectiveStats.value notQualifying.State notQualifying.State.Units["v"] CriticalDamageStat)
