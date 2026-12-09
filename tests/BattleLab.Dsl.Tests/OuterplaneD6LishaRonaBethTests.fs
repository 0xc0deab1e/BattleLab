module BattleLab.Dsl.OuterplaneD6LishaRonaBethTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText path
let private statuses =
    lazy (Directory.GetFiles(Path.Combine(pack, "statuses"), "*.battle") |> Array.sort |> Array.map read |> Array.toList)

let private starterScenario starter starts repeats =
    let order = if starts then "s p a q" else "p s a q"
    let startingCp, turns, followups =
        if repeats then 100, 3, $"(act a probe) (act a outerplane-pve-chain-open {order})"
        else 50, 1, ""
    let fixture = $"""
(unit observer
 (stats (speed 1000) (max_hp 10000) (attack 1000)) (element earth)
 (skill probe (input_targets none) (skill_class attack)
   (damage_policy area allow_revival)
   (effect strike (targets enemies (integer_damage 1000 normal))))
 (skill chain-strike (selectable false) (input_targets none) (skill_class attack)
   (damage_policy area allow_revival)
   (effect contact (targets enemies (attack_contact))))
 (passive (trigger entry entered_battle owner 1 (targets allies (apply ordinary))))
 (passive (trigger complete chain_finished owner 1
    (when (and (event_chain_opener) (= (target_count (where chain_participants (has_status target ordinary))) 4)))
    (targets self (ap 1)))))
(status ordinary (category buff) (duration owner_turn_end 3))
(unit dummy
 (stats (speed 1) (max_hp 10000) (defense 1000)) (element earth)
 (skill wait (input_targets none)))
(scenario (seed 11) (max_turns {turns})
 (team_cp blue {startingCp})
 (fighter a observer blue (gauge 100))
 (fighter s {starter} blue (growth 3))
 (fighter p rey blue (growth 3) (attack 1000) (damage_increase 0%%) (penetration 0%%))
 (fighter q maxwell blue (growth 3))
 (fighter x dummy red (weakness_gauge 30))
 (fighter y dummy red (weakness_gauge 30))
 (enable_chain outerplane-pve-chain-open (openers a) (members a s p q))
 (act a outerplane-pve-chain-open {order}) {followups})
"""
    let units = [starter; "rey"; "maxwell"] |> List.map (fun id -> read (Path.Combine(pack, "units", id + ".battle")))
    let opener = read (Path.Combine(pack, "rules/outerplane-pve-chain-open.battle"))
    Dsl.loadMany (("d6-starter.battle", fixture) :: opener :: (units @ statuses.Value))
    |> ok |> Scenario.run |> ok

// Rey's LV1 clip totals 1000‰. Same-element and 1000 target DEF give
// 500 from 1000 ATK; +30% ATK/damage gives 650, and +30%p penetration
// reduces effective DEF to 700, giving floor(1000 / 1.7) = 588.
[<TestCase("lisha", "lisha-chain-starter-attack", true, 650)>]
[<TestCase("rhona", "rhona-chain-starter-damage", true, 650)>]
[<TestCase("beth", "beth-chain-starter-penetration", true, 588)>]
[<TestCase("bryn", "beth-chain-starter-penetration", true, 588)>]
[<TestCase("lisha", "lisha-chain-starter-attack", false, 500)>]
[<TestCase("rhona", "rhona-chain-starter-damage", false, 500)>]
[<TestCase("beth", "beth-chain-starter-penetration", false, 500)>]
[<TestCase("bryn", "beth-chain-starter-penetration", false, 500)>]
let actualStarterChangesLaterReyDamageAndOnlyLivesThroughChain starter statusId starts damage =
    let result = starterScenario starter starts false
    let index = result.Events |> List.indexed
    let used =
        index |> List.choose (function
        | (i, SkillUsed t) when t.Action.Kind = ChainMember -> Some(i,t.Action.ActorId)
        | _ -> None)
    let first = used |> List.head |> snd
    eq (if starts then "s" else "p") first
    let starterContact = index |> List.findIndex (function
        | _, UnquantifiedAttackHit(t, _, _) when t.Action.ActorId = "s" -> true
        | _, AttackHit hit when hit.Result.Context.SourceId = "s" -> true
        | _ -> false)
    let reyHits =
        index |> List.choose (function
        | i, AttackHit hit when hit.Result.Context.SourceId = "p" -> Some(i, hit.TargetId, hit.HpLost)
        | _ -> None)
    eq [("x",damage); ("y",damage)] (reyHits |> List.map (fun (_,id,lost) -> id,lost) |> List.sort)
    let applies = index |> List.choose (function i, StatusApplied(id, key, _) when key = statusId -> Some(i,id) | _ -> None)
    let clears = index |> List.choose (function i, StatusRemoved(id, key, _, EndCondition) when key = statusId -> Some(i,id) | _ -> None)
    let roster = if starts then ["a";"p";"q";"s"] else []
    eq roster (applies |> List.map snd |> List.sort)
    eq roster (clears |> List.map snd |> List.sort)
    eq true (applies |> List.forall (fun (i,_) -> i < starterContact))
    let completion = index |> List.findIndex (function _, ChainFinished _ -> true | _ -> false)
    eq true (clears |> List.forall (fun (i,_) -> i > fst (List.last used) && i < completion
                                                         && (reyHits |> List.forall (fun (j,_,_) -> i > j))))
    for id in ["a";"p";"q";"s"] do
        eq (false,true) (result.State.Units[id].Statuses.ContainsKey statusId, result.State.Units[id].Statuses.ContainsKey "ordinary")
    for id in ["x";"y"] do
        let starterDamage = result.Events |> List.sumBy (function
            | AttackHit hit when hit.Result.Context.SourceId = "s" && hit.TargetId=id -> hit.HpLost
            | _ -> 0)
        eq (starter="bryn") (starterDamage>0)
        eq (10000 - damage - starterDamage, 21) (result.State.Units[id].Hp, result.State.Units[id].WeaknessGauge.Value.Current)
    eq [(50,0)] (result.Events |> List.choose (function ChainPointsChanged("blue", before, after) -> Some(before,after) | _ -> None))
    eq (1,1L) (result.State.Units["a"].ActionPoints, result.State.TurnsConsumed)

[<Test>]
let lishaTemporaryAttackDoesNotLeakAndNewChainReappliesIt () =
    let result = starterScenario "lisha" true true
    eq [4;4] (result.Events |> List.choose (function
        | ChainFinished chain -> Some(chain.Participants |> List.filter _.Executed |> List.length)
        | _ -> None))
    let damageFrom actor =
        result.Events |> List.choose (function
        | AttackHit hit when hit.Result.Context.SourceId = actor && hit.TargetId = "x" -> Some hit.HpLost
        | _ -> None)
    eq [650;650] (damageFrom "p")
    eq [500] (damageFrom "a")
    let applies =
        result.Events |> List.choose (function
        | StatusApplied("p", "lisha-chain-starter-attack", status) -> Some status.InstanceId
        | _ -> None)
    let clears =
        result.Events |> List.choose (function
        | StatusRemoved("p", "lisha-chain-starter-attack", status, EndCondition) -> Some status.InstanceId
        | _ -> None)
    eq 2 applies.Length
    eq 2 (applies |> List.distinct |> List.length)
    eq applies clears
    eq [(100,50);(50,0)] (result.Events |> List.choose (function ChainPointsChanged("blue",before,after) -> Some(before,after) | _ -> None))
    eq 3L result.State.TurnsConsumed
