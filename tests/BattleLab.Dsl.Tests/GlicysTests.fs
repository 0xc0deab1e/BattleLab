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

[<TestCase("glicys-13", "come-forth-guards", "first", false, false, 8, 0)>]
[<TestCase("glicys-13", "receive-your-blessings", "", false, false, 8, 8)>]
[<TestCase("glicys-13", "come-forth-guards", "first", true, false, 16, 8)>]
[<TestCase("glicys-13", "receive-your-blessings", "", true, true, 16, 16)>]
[<TestCase("control-single", "ordinary", "first", false, false, 15, 0)>]
[<TestCase("control-area", "ordinary", "", false, false, 15, 15)>]
let stage13SuppressesOnlyTheThreeEnemyResponseKinds definition skill chosen firstFrozen secondFrozen firstAp secondAp =
    let responder id frozen =
        let setup = if frozen then "(passive (trigger setup entered_battle owner 1 (targets self (apply outerplane-freeze))))" else ""
        $"""
(unit {id} (element earth) (stats (speed 1) (max_hp 100000) (resilience 0))
  (skill wait (input_targets none))
  {setup}
  (passive (trigger count-contact attack_contact enemy unlimited (target owner) (eligibility living false false)
    (targets self (ap 8))))
  (passive (trigger counter attack_contact enemy unlimited (target owner) (eligibility living false false) (kind counter)
    (targets self (ap 1))))
  (passive (trigger revenge attack_contact enemy unlimited (target owner) (eligibility living false false) (kind revenge)
    (targets self (ap 2))))
  (passive (trigger swift attack_contact enemy unlimited (target owner) (eligibility living false false) (kind swift_response)
    (targets self (ap 4)))))
"""
    let source = $"""
(unit control-single (stats (speed 200) (max_hp 1000) (attack 100))
  (skill ordinary (input_targets enemies 1)
    (effect attack (targets chosen (scaled_damage 1200 normal)))))
(unit control-area (stats (speed 200) (max_hp 1000) (attack 100))
  (skill ordinary (input_targets none) (damage_policy area allow_revival)
    (effect attack (targets enemies (scaled_damage 1800 normal)))))
(unit witness (stats (speed 1) (max_hp 1000))
  (skill wait (input_targets none))
  (passive (trigger ally-response attack_contact other_ally unlimited (target enemy) (kind swift_response)
    (targets self (ap 4)))))
{responder "first-responder" firstFrozen}
{responder "second-responder" secondFrozen}
(scenario (seed 12) (max_turns 1)
  (fighter source {definition} blue (gauge 100))
  (fighter ally witness blue)
  (fighter first first-responder red (gauge 80))
  (fighter second second-responder red (gauge 70))
  (act source {skill} {chosen}))
"""
    let result = Dsl.loadMany (("glicys-responses-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
    eq firstAp result.State.Units["first"].ActionPoints
    eq secondAp result.State.Units["second"].ActionPoints
    let contacts = result.Events |> List.sumBy (function AttackHit hit when hit.Result.Context.SourceId = "source" -> 1 | _ -> 0)
    eq (4 * contacts) result.State.Units["ally"].ActionPoints
    eq true (result.State.Units["first"].Hp > 0)
    eq true (result.State.Units["second"].Hp > 0)

[<TestCase("come-forth-guards", "first", false, false, 1)>]
[<TestCase("come-forth-guards", "first", false, true, 1)>]
[<TestCase("come-forth-guards", "first", true, false, 3)>]
[<TestCase("receive-your-blessings", "", false, false, 2)>]
[<TestCase("receive-your-blessings", "", true, false, 4)>]
[<TestCase("receive-your-blessings", "", false, true, 4)>]
[<TestCase("receive-your-blessings", "", true, true, 4)>]
let stage13QuantifiesActualRecipientsAndRunsBreakApartOnce skill chosen firstFrozen secondFrozen expectedHits =
    let probe id frozen =
        let setup = if frozen then "(passive (trigger setup entered_battle owner 1 (targets self (apply outerplane-freeze))))" else ""
        $"""(unit {id} (element earth) (stats (speed 1) (max_hp 100000) (defense 0) (resilience 0))
          {setup} (skill wait (input_targets none)))"""
    let source = $"""
{probe "probe-first" firstFrozen}
{probe "probe-second" secondFrozen}
(scenario (seed 12) (max_turns 1)
  (fighter boss glicys-13 blue (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%))
  (fighter first probe-first red (gauge 80) (weakness_gauge 50))
  (fighter second probe-second red (gauge 70) (weakness_gauge 50))
  (act boss {skill} {chosen}))
"""
    let result = Dsl.loadMany (("glicys-quantified-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
    let strikes =
        result.Events |> List.choose (function
            | DamageCalculated trace when trace.SourceId = "boss" -> Some trace
            | _ -> None)
    eq expectedHits strikes.Length
    let actions = result.Events |> List.choose (function SkillUsed trace when trace.Action.ActorId = "boss" -> Some trace | _ -> None)
    let expectedAuto = firstFrozen || (skill = "receive-your-blessings" && secondFrozen)
    eq (if expectedAuto then [skill; "break-apart"] else [skill]) (actions |> List.map (fun a -> a.Action.Choice.SkillId))
    eq Selected actions.Head.Action.Kind
    for a in actions do eq true a.PreventsEnemyResponses
    if expectedAuto then
        let follow = actions[1]
        eq Reaction follow.Action.Kind
        eq true follow.IsArea
        eq (Some actions.Head.Id) follow.ParentAction
        eq (Some "queen-break-apart") follow.TriggerId
        let turnEnd = result.Events |> List.findIndex (function TurnEnded turn when turn.ActorId = "boss" -> true | _ -> false)
        let autoStart = result.Events |> List.findIndex (function SkillUsed trace when trace.Id = follow.Id -> true | _ -> false)
        eq true (turnEnd < autoStart)
    for strike in strikes do
        let action = actions |> List.find (fun a -> strike.ActionId = Some a.Id)
        let factor = if action.Action.Choice.SkillId = "receive-your-blessings" then 1800I else 1200I
        let frozen = if strike.TargetId = "first" then firstFrozen else secondFrozen
        let rate = if frozen then 1500I else 1000I
        eq factor strike.ReferenceInput.SkillFactor
        eq rate strike.ReferenceInput.DamageRate
        // Water attacking earth uses existing 800‰ element multiplier.
        let expectedDamage = factor * rate * 800I / 1000000I
        eq expectedDamage strike.Clip.RequestedDamage
        eq [1] (strike.Clip.HitRuns |> List.map snd)
    for id, gauge in ["first",80; "second",70] do
        let unit = result.State.Units[id]
        let expected = if expectedAuto then gauge - 20 else gauge
        eq (Rational.ofInt expected) unit.Gauge
        eq 50 unit.WeaknessGauge.Value.Current
        if skill = "receive-your-blessings" then
            eq (Some 2) unit.Statuses["outerplane-speed-down"].Head.RemainingTurns
    if skill = "receive-your-blessings" then
        eq (Some 4) (Map.tryFind skill result.State.Units["boss"].Cooldowns)

[<TestCase("glicys-13", "receive-your-blessings", 8)>]
[<TestCase("control", "ordinary", 15)>]
let stage13SuppressesEnemyResponsesToItsAppliedSlow definition skill expectedAp =
    let source = $"""
(unit control (stats (speed 200) (max_hp 1000) (attack 100))
  (skill ordinary (input_targets none) (damage_policy area allow_revival)
    (effect attack (targets enemies (scaled_damage 1800 normal)))
    (effect weaken (each enemies (attempt outerplane-speed-down skip normal check (apply_for outerplane-speed-down 2))))))
(unit listener (element earth) (stats (speed 1) (max_hp 100000) (resilience 0))
  (skill wait (input_targets none))
  (passive (trigger count-slow debuff_applied enemy unlimited (target owner)
    (when (event_status outerplane-speed-down)) (targets self (ap 8))))
  (passive (trigger counter debuff_applied enemy unlimited (target owner) (kind counter)
    (when (event_status outerplane-speed-down)) (targets self (ap 1))))
  (passive (trigger revenge debuff_applied enemy unlimited (target owner) (kind revenge)
    (when (event_status outerplane-speed-down)) (targets self (ap 2))))
  (passive (trigger swift debuff_applied enemy unlimited (target owner) (kind swift_response)
    (when (event_status outerplane-speed-down)) (targets self (ap 4)))))
(scenario (seed 12) (max_turns 1)
  (fighter source {definition} blue (gauge 100))
  (fighter first listener red)
  (fighter second listener red)
  (act source {skill}))
"""
    let result = Dsl.loadMany (("glicys-slow-response-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
    for id in ["first";"second"] do
        eq expectedAp result.State.Units[id].ActionPoints
        eq (Some 2) result.State.Units[id].Statuses["outerplane-speed-down"].Head.RemainingTurns

[<Test>]
let stage13FrozenDefeatStillReservesOneFollowupForSurvivingEnemy () =
    let source = """
(unit frozen-probe (element earth) (stats (speed 1) (max_hp 1000))
  (passive (trigger setup entered_battle owner 1 (targets self (apply outerplane-freeze))))
  (skill wait (input_targets none)))
(unit survivor (element earth) (stats (speed 1) (max_hp 100000) (resilience 0)) (skill wait (input_targets none)))
(scenario (seed 12) (max_turns 1)
  (fighter boss glicys-13 blue (gauge 100) (attack 1000) (critical_rate 0%) (damage_increase 0%))
  (fighter first frozen-probe red)
  (fighter second survivor red (gauge 80))
  (act boss come-forth-guards first))
"""
    let result = Dsl.loadMany (("glicys-frozen-defeat-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
    let uses = result.Events |> List.choose (function SkillUsed trace when trace.Action.ActorId = "boss" -> Some trace.Action.Choice.SkillId | _ -> None)
    eq ["come-forth-guards";"break-apart"] uses
    eq true result.State.Units["first"].IsDead
    eq (Rational.ofInt 60) result.State.Units["second"].Gauge
    let hits = result.Events |> List.choose (function AttackHit hit when hit.Result.Context.SourceId = "boss" -> Some hit.TargetId | _ -> None)
    eq ["first"; "second"] hits
