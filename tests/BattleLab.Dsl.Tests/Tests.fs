module BattleLab.Dsl.Tests

open BattleLab.Content
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Dsl
open NUnit.Framework

let eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let ok = function Ok x -> x | Error e -> failwithf "%A" e
let load input = Dsl.load "test.battle" input

[<Test>]
let integerDamageRejectsRemovedAttackOwnedFinalReduction () =
    let source = """
      (unit probe (stats (speed 100) (max_hp 1000))
        (skill strike (input_targets enemies 1)
          (effect hit (targets chosen (integer_damage 1000 normal OPTION)))))
      (unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter a probe blue (gauge 100)) (fighter b dummy red)
        (act a strike b))
    """
    load (source.Replace("OPTION", "")) |> ok |> ignore
    match load (source.Replace("OPTION", "(final_reduction 750)")) with
    | Error error -> Assert.That(sprintf "%A" error, Does.Contain("Unsupported scaled damage option"))
    | Ok _ -> Assert.Fail("Removed integer damage option was accepted")

[<TestCase(false, 250)>]
[<TestCase(true, 200)>]
let scaledDamageIncludesActiveRelativeFinalReductionCandidates hasAlly expected =
    let source = """
      (status relative (modifier final_damage_reduction rate 300% living_other_ally on_application))
      (status flat (modifier final_damage_reduction flat 3/4 always dynamic))
      (unit probe (stats (speed 100) (attack 1000) (max_hp 2000))
        (skill strike (input_targets enemies 1)
          (effect hit (targets chosen (scaled_damage 1000 normal)))))
      (unit target (stats (speed 1) (max_hp 2000)) (skill wait (input_targets none))
        (passive (trigger entry entered_battle owner 1 (each self (apply relative) (apply flat)))))
      (scenario (seed 17) (max_turns 1)
        (fighter a probe blue (gauge 100))
        (fighter b target red (final_damage_reduction 20%)) ALLY
        (act a strike b))
    """
    let ally = if hasAlly then "(fighter c probe red)" else ""
    let result = source.Replace("ALLY", ally) |> load |> ok |> Scenario.run |> ok
    eq [expected] (result.Events |> List.choose (function DamageResolved row -> Some row.Context.Requested | _ -> None))

[<Test>]
let activeBreakReadFollowsEntryAndRecoveryWithoutTreatingRageOrZeroAsEntry () =
    let result = System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c7-break.battle")) |> load |> ok |> Scenario.run |> ok
    let hits = result.Events |> List.choose (function AttackHit info -> Some(info.TargetId, info.HpLost) | _ -> None)
    eq [1; 3; 1] (hits |> List.choose (fun (id, hp) -> if id = "b" then Some hp else None))
    eq [1; 1; 1] (hits |> List.choose (fun (id, hp) -> if id = "r" then Some hp else None))
    eq true (Map.containsKey "rage" result.State.Units["r"].Statuses)
    eq 3 result.State.Units["b"].ActionPoints
    eq 5 result.State.Units["b"].WeaknessGauge.Value.Current
    let zero = { result.State.Units["b"] with WeaknessGauge = Some { Current = 0; Maximum = 5 } }
    let seeded = { result.State with Units = Map.add "b" zero result.State.Units }
    let action = PendingAction.create "b" Selected { SkillId = "wait"; Targets = []; BurstLevel = 0 } ExecuteEffect
    eq false (EffectEvaluator.matchesInput seeded action (IsBreakActive Actor) |> ok)

[<Test>]
let activeBreakSurvivesAResumedDecisionAndRevivalUntilGaugeRecovery () =
    let scenario =
        System.IO.File.ReadAllText(System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c84-break-boundaries.battle"))
        |> load |> ok
    let decision simulation =
        match Scenario.advance simulation |> ok with
        | InputRequired input -> input
        | _ -> failwith "Expected a decision"
    let completed = function
        | TurnAdvanced(simulation, events) -> simulation, events
        | _ -> failwith "Expected a completed turn"
    let start = Scenario.prepare scenario |> ok
    let broken, _ = Scenario.submit (snd scenario.Actions[0]) (decision start) |> ok |> completed
    let restored = decision broken
    let observesBreak state =
        let action = PendingAction.create "b" Selected { SkillId = "wait"; Targets = []; BurstLevel = 0 } ExecuteEffect
        EffectEvaluator.matchesInput state action (IsBreakActive Actor) |> ok
    eq true (observesBreak restored.Action.State)
    let observed = ResizeArray<_>()
    let observe event (state: BattleState) =
        match event with
        | Died "b" | Revived "b" | BreakRecovered "b" ->
            observed.Add(state.Units["b"].WeaknessGauge.Value.Current, observesBreak state)
        | _ -> ()
    let dead, _ = Scenario.submitObserved (Some observe) (snd scenario.Actions[1]) restored |> ok |> completed
    let duringDeath = decision dead
    let choice = snd scenario.Actions[2]
    let finished, events = Scenario.submitObserved (Some observe) choice duringDeath |> ok |> completed
    eq [0, false; 0, true; 5, false] (List.ofSeq observed)
    eq ["b"] (events |> List.choose (function BreakRecovered id -> Some id | _ -> None))
    eq [("b", 0, 5); ("z", 2, 5)]
        (events |> List.choose (function WeaknessGaugeChanged(id, before, after, _) -> Some(id, before, after) | _ -> None))
    eq (50, 1) (finished.State.Units["b"].Hp, finished.State.Units["b"].ActionPoints)
    let replay, replayEvents = Scenario.submit choice duringDeath |> ok |> completed
    eq (finished.State, events) (replay.State, replayEvents)
    eq finished.State (Scenario.run scenario |> ok).State

let weaknessGaugeFixture = """
(unit attacker (stats (speed 150) (max_hp 100))
 (skill clip (input_targets enemies 2)
  (effect contact (sequence (targets chosen (damage 1)) (targets chosen (damage 1))))
  (effect gauge (targets (contacts action) (wg_damage 4)))
  (effect duplicate (targets chosen (wg_damage 1))) RESTORE))
(unit target (stats (speed 80) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns LIMIT) (fighter a attacker blue (gauge 100) (ap 9))
 (fighter b target red (gauge 100) (weakness_gauge 5 3)) (fighter c target red (weakness_gauge 8))
 (act a clip b c))
"""

[<TestCase(false)>]
[<TestCase(true)>]
let weaknessGaugeSettlesOncePerActionTargetAndRecoversExplicitly restored =
    let source = weaknessGaugeFixture.Replace("LIMIT", if restored then "1" else "2")
                                    .Replace("RESTORE", if restored then "(effect refill (targets chosen (restore_wg)))" else "")
    let result = source |> load |> ok |> Scenario.run |> ok
    let transitions = result.Events |> List.choose (function
        | WeaknessGaugeChanged(id,before,after,_) -> Some(id,before,after)
        | _ -> None)
    eq (if restored then ["b",3,0; "c",8,4; "b",0,5; "c",4,8] else ["b",3,0; "c",8,4]) transitions
    eq (if restored then [] else ["b"]) (result.Events |> List.choose (function BreakEntered id -> Some id | _ -> None))
    eq [] (result.Events |> List.choose (function BreakRecovered id -> Some id | _ -> None))
    eq (not restored) (result.Events |> List.exists (function ActionSkipped(turn,ActionBlocked) -> turn.ActorId = "b" | _ -> false))
    eq 9 result.State.Units["a"].ActionPoints
    eq 98 result.State.Units["b"].Hp
    eq 0I result.State.Random.DrawCount

[<Test>]
let weaknessGaugeAllowsASeparateAssistAndIgnoresTargetsWithoutGauge () =
    let source = """
(unit lead (stats (speed 150) (max_hp 100))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect contact (targets chosen (attack_contact)))
  (effect gauge (targets chosen (wg_damage 3)))
  (effect assist (targets other_allies (assist)))))
(unit helper (stats (speed 50) (max_hp 100))
 (skill help (slot 1) (input_targets enemies 1)
  (effect contact (targets chosen (attack_contact)))
  (effect gauge (targets chosen (wg_damage 2)))))
(unit target (stats (speed 80) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1) (fighter a lead blue (gauge 100))
 (fighter h helper blue) (fighter b target red GAUGE) (act a hit b))
"""
    let run gauge = source.Replace("GAUGE", gauge) |> load |> ok |> Scenario.run |> ok
    let changes (result: ScenarioResult) =
        result.Events |> List.choose (function WeaknessGaugeChanged(_,before,after,action) -> Some(before,after,action) | _ -> None)
    let withGauge = changes (run "(weakness_gauge 12)")
    eq [12,9; 9,7] (withGauge |> List.map (fun (before,after,_) -> before,after))
    eq 2 (withGauge |> List.map (fun (_,_,action) -> action.Value) |> List.distinct |> List.length)
    eq [] (changes (run ""))

let dedicatedAssistFixture = """
(unit lead (stats (speed 150) (max_hp 100))
 (skill call (input_targets enemies 1) (effect join (targets other_allies (assist)))))
(unit dedicated (stats (speed 70) (max_hp 100)) (assist_skill clip)
 (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 2))))
 (skill clip (selectable false) (input_targets enemies 1)
  (effect hit (targets chosen (integer_damage 1000 normal (hit 500 2 reuse))))
  (effect help (targets self (ap 4)))))
(unit fallback (stats (speed 50) (max_hp 100))
 (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 3)))))
(unit enemy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 2) (max_turns 1) (fighter a lead blue (gauge 100))
 (fighter h dedicated blue (attack 10)) (fighter f fallback blue) (fighter b enemy red)
 (act a call b))
"""

[<TestCase(false, 87)>]
[<TestCase(true, 82)>]
let dedicatedAssistPreservesOriginalTargetAndRunsItsOwnClip modified expectedHp =
    let source =
        if modified then
            dedicatedAssistFixture.Replace("(assist)", "(assist (damage_rate (if (element_is target dark) 500 0)))")
                .Replace("(fighter h dedicated blue (attack 10))", "(fighter h dedicated blue (attack 10) (element dark))")
        else dedicatedAssistFixture
    let scenario = source |> load |> ok
    let result = Scenario.run scenario |> ok
    let assists = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = Assist ->
            Some(trace.Action.ActorId,trace.Action.Choice.SkillId,trace.Action.Choice.Targets)
        | _ -> None)
    eq ["h","clip",["b"]; "f","basic",["b"]] assists
    eq (expectedHp,4,1L,0L) (result.State.Units["b"].Hp,result.State.Units["h"].ActionPoints,
                      result.State.TurnsConsumed,result.State.Units["h"].TurnsConsumed)

[<TestCase(false,false,100)>]
[<TestCase(true,false,120)>]
[<TestCase(true,true,100)>]
let targetScopedPierceAndGearApplyOnlyOnTheDeclaredStatSource equipped assembled fireDamage =
    let source = """
(unit caster (stats (speed 150) (max_hp 100) (attack 100))
 (skill area (input_targets none) (damage_policy area allow_revival)
  (effect hit (targets enemies (integer_damage 1000 normal
   (pierce_rate (if (element_is target fire) 1000 0))))))
 (unlock (equipment primary manual) area
  (effect hit (targets enemies (integer_damage 1000 normal
   (pierce_rate (if (element_is target fire) 1000 0))
   (damage_rate (if (element_is target fire) 200 0)))))))
(unit dummy (stats (speed 1) (max_hp 200) (defense 1000)) (skill wait (input_targets none)))
(scenario (seed 5) (max_turns 1) (fighter a caster blue (gauge 100) OPTIONS)
 (fighter f dummy red (element fire)) (fighter w dummy red (element water)) (act a area))
"""
    let options =
        [ if equipped then "(equipment primary)"
          if assembled then
              "(stat_source assembled) (speed 150) (max_hp 100) (attack 100) (defense 0) (effectiveness 0) (resilience 0) (critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)" ]
        |> String.concat " "
    let result = source.Replace("OPTIONS",options) |> load |> ok |> Scenario.run |> ok
    eq (200-fireDamage,150) (result.State.Units["f"].Hp,result.State.Units["w"].Hp)
    eq 0I result.State.Random.DrawCount

let chainFixture = """
(unit lead (stats (speed 150) (max_hp 100))
 (passive (trigger start entered_battle owner 1 (targets self (cp INITIAL))))
 (skill wait (input_targets none))
 (skill chain (chain_cost 10) (input_targets enemies 1)
  (effect turns (sequence
   (targets (highest other_allies attack 1) (chain_member join))
   (targets (lowest other_allies attack 1) (chain_member join))
   (targets (highest other_allies attack 1) (chain_member join))))))
(unit helper (stats (speed 50) (max_hp 100))
 (skill join (selectable false) (input_targets enemies 1)
  (effect hit (targets chosen (damage (stat actor attack))))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1) (fighter a lead blue (gauge 100) (ap 17))
 (fighter l helper blue (attack 2)) (fighter h helper blue (attack 5)) (fighter b dummy red)
 (act a chain b))
"""

[<TestCase(9,false)>]
[<TestCase(12,true)>]
let chainCostAndMemberOrderUseTheDecisionContract initial allowed =
    let scenario = chainFixture.Replace("INITIAL",string initial) |> load |> ok
    let prepared = Scenario.prepare scenario |> ok
    match Scenario.advance prepared |> ok with
    | InputRequired decision ->
        eq allowed (Battle.enumerateChoices decision.Action |> Seq.exists (fun choice -> choice.SkillId = "chain"))
    | fixture -> Assert.Fail(sprintf "Expected a decision: %A" fixture)
    match Scenario.runDetailed scenario with
    | Ok result when allowed ->
        eq [("blue",0,12); ("blue",12,2)] (result.Events |> List.choose (function
            | ChainPointsChanged(team,before,after) -> Some(team,before,after)
            | _ -> None))
        eq ["h";"l"] (result.Events |> List.choose (function
            | SkillUsed trace when trace.Action.Kind = ChainMember -> Some trace.Action.ActorId
            | _ -> None))
        eq (17,93,1L) (result.State.Units["a"].ActionPoints,result.State.Units["b"].Hp,result.State.TurnsConsumed)
        eq 2 result.State.TeamChainPoints["blue"]
    | Error(ScenarioRunError.Engine(UnavailableSkill("a", "chain"))) when not allowed -> ()
    | fixture -> Assert.Fail(sprintf "Unexpected chain result: %A" fixture)

let quantifiedResponseFixture = """
(unit caster (stats (speed 150) (max_hp 100) (attack 10))
 (passive (trigger reward attack_hit owner unlimited (targets self (ap 9))))
 (skill strike (input_targets enemies 1)
  (effect hit (targets chosen (integer_damage 1000 critical)))
  (level 2 (damage_policy single allow_revival (suppress_responses counter swift_response)))))
(unit defender (stats (speed 5) (max_hp 100))
 (skill wait (input_targets none))
 (passive (trigger counter attack_hit enemy unlimited (target owner) (kind counter) (targets self (ap 1))))
 (passive (trigger revenge attack_hit enemy unlimited (target owner) (kind revenge) (targets self (ap 2))))
 (passive (trigger swift attack_hit enemy unlimited (target owner) (kind swift_response) (targets self (ap 4)))))
(scenario (seed 5) (max_turns 1) (fighter a caster blue (gauge 100) (levels (strike LEVEL)))
 (fighter b defender red) (act a strike b))
"""

[<TestCase(1,7)>]
[<TestCase(2,2)>]
let quantifiedResponsePolicyFiltersOnlyTheSpecifiedEnemyResponses level expected =
    let result = quantifiedResponseFixture.Replace("LEVEL",string level) |> load |> ok |> Scenario.run |> ok
    let hits = result.Events |> List.choose (function AttackHit hit -> Some(hit.Result.HpLost,hit.Result.Context.Profile.IsCritical) | _ -> None)
    eq [15,true] hits
    eq 9 result.State.Units["a"].ActionPoints
    eq expected result.State.Units["b"].ActionPoints
    eq 85 result.State.Units["b"].Hp
    eq 0I result.State.Random.DrawCount

[<TestCase("all", 120, 120, 120, 120)>]
[<TestCase("light dark", 80, 100, 120, 120)>]
let attackAdvantageIsResolvedPerTargetAcrossBothFormulas elements water fire light dark =
    let source = $"""
(status edge (category buff) (attack_element_advantage {elements}))
(unit caster (element fire) (stats (speed 100) (max_hp 1000) (attack 100))
  (skill cast (input_targets none)
    (effect baseline (targets enemies (integer_damage 1000 normal)))
    (effect grant (targets self (apply edge)))
    (effect relationship (each enemies
      (when (and (element_is actor fire) (element_advantage actor target)) (ap 1))))
    (effect old (targets enemies (scaled_damage (stat actor attack) 1 (critical never))))
    (effect new (targets enemies (integer_damage 1000 normal)))
    (effect remove (targets self (clear_buffs 1)))
    (effect restored (targets enemies (integer_damage 1000 normal)))))
(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100))
  (fighter w dummy blue (element water)) (fighter e dummy blue (element earth))
  (fighter f dummy blue (element fire)) (fighter l dummy blue (element light))
  (fighter d dummy blue (element dark)) (fighter n dummy blue)
  (act a cast))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    for id, baseline, overrideDamage in
        ["w", 80, water; "e", 120, 120; "f", 100, fire; "l", 100, light; "d", 100, dark; "n", 100, 100] do
        let requests = result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = id -> Some row.Context.Requested
            | _ -> None)
        eq [baseline; overrideDamage; overrideDamage; baseline] requests
        eq (if overrideDamage = 120 then 1 else 0) result.State.Units[id].ActionPoints
    eq Fire (EffectiveStats.element result.State.Units["a"])
    eq 0I result.State.Random.DrawCount

[<TestCase(4, 100)>]
[<TestCase(5, 120)>]
[<TestCase(6, 120)>]
let attackAdvantageUsesTheActualPerformerAndGrowthUnlock growth assistDamage =
    let source = $"""
(status all-edge (attack_element_advantage all))
(status light-edge (attack_element_advantage light dark))
(status retaliate (trigger answer attack_hit enemy 1 (counter_basic)))
(unit lead (element fire) (stats (speed 100) (max_hp 1000) (attack 100))
  (skill cast (input_targets enemies 1)
    (effect hit (targets chosen (integer_damage 1000 normal)))
    (effect edge (targets self (apply all-edge)))
    (effect ally (targets other_allies (assist)))
    (effect again (targets self (follow_up extra enemies))))
  (skill extra (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
(unit partner (element fire) (growth_range 3 6) (stats (speed 2) (max_hp 1000) (attack 100))
  (skill jab (slot 1) (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal))))
  (unlock (growth 5) jab (trigger growth-edge entered_battle owner 1 (targets self (apply light-edge)))))
(unit defender (element dark) (stats (speed 1) (max_hp 1000) (attack 100))
  (passive (trigger setup entered_battle owner 1 (each self (apply all-edge) (apply retaliate))))
  (skill jab (slot 1) (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
(scenario (seed 0) (max_turns 1) (fighter a lead red (gauge 100)) (fighter p partner red (growth {growth}))
  (fighter d defender blue) (act a cast d))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let requested kind source target =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.SourceId = source && row.Context.TargetId = target ->
                match row.Context.Origin with
                | Some trace when trace.Action.Kind = kind -> Some row.Context.Requested
                | _ -> None
            | _ -> None)
    eq [100] (requested Selected "a" "d")
    eq [120] (requested FollowUp "a" "d")
    eq [assistDamage] (requested Assist "p" "d")
    eq [120] (requested Counter "d" "a")
    eq 0I result.State.Random.DrawCount

[<TestCase(15, true)>]
[<TestCase(100, false)>]
let hpCostNeverConsumesShieldsOrPublishesAttackEvents cost affordable =
    let source = $"""
(status shield (category buff) (interceptor incoming 0 (shield)))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets none)
    (effect shield (targets self (apply shield 20)))
    (effect pay (targets self (spend_hp {cost})))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast))
"""
    match source |> load |> ok |> Scenario.run with
    | Ok result when affordable ->
        let actor = result.State.Units["a"]
        eq 85 actor.Hp
        eq (Rational.ofInt 20) actor.Statuses["shield"].Head.Value
        eq [100, 85] (result.Events |> List.choose (function HpCostPaid row -> Some(row.Before, row.After) | _ -> None))
        eq false (result.Events |> List.exists (function DamageResolved _ | AttackHit _ -> true | _ -> false))
        eq 0I result.State.Random.DrawCount
    | Error reason when not affordable -> Assert.That(sprintf "%A" reason, Does.Contain("InsufficientHpForCost"))
    | result -> failwithf "Unexpected payment outcome %A" result

[<TestCase("status_removed", "dispelled", "(clear_buffs 1)")>]
[<TestCase("status_replaced", "replaced", "(apply mark 3)")>]
let stateEndingEffectsReadThePriorInstance event ending operation =
    let source = $"""
(status mark (category buff) (duration owner_turn_end 3))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (effect grant (targets chosen (apply mark 7)))
    (effect end (targets chosen {operation}))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none))
  (passive (trigger watch {event} any 1 (target owner) (when (event_status_end {ending}))
    (targets self (ap (+ ended_status_value ended_status_turns))))))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast b))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq 10 result.State.Units["b"].ActionPoints

[<Test>]
let combatTagsBranchPerTargetInMixedBattles () =
    let source = """
(unit caster (stats (speed 100) (max_hp 100) (attack 100))
 (skill cast (input_targets none)
  (effect damage (each enemies
   (when (combat_tag target boss) (integer_damage 200 normal (flat_pierce 999) (ignore_defense)))
   (when (not (combat_tag target boss)) (integer_damage 200 normal))))))
(unit special (battle_type defender) (combat_tags boss irregular)
 (stats (speed 1) (max_hp 100) (defense 1000)) (skill wait (input_targets none)))
(unit normal (battle_type defender)
 (stats (speed 1) (max_hp 100) (defense 1000)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100))
 (fighter b special blue) (fighter c normal blue) (act a cast))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq (80, 90) (result.State.Units["b"].Hp, result.State.Units["c"].Hp)
    eq (Set.ofList [Boss; Irregular]) result.State.Units["b"].CombatTags
    eq Set.empty result.State.Units["c"].CombatTags

[<TestCase(false, true, true)>]
[<TestCase(true, true, false)>]
[<TestCase(false, false, false)>]
let buffInversionIsAtomicAcrossApplicationChecks immune dispellable inverted =
    let immunity = if immune then "(immunity debuff)" else ""
    let dispelRule = if dispellable then "true" else "false"
    let source = $"""
(status boost (category buff) (dispellable {dispelRule}))
(status slow (category debuff))
(status guard {immunity})
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (effect buff (targets chosen (apply boost)))
    (effect guard (targets chosen (apply guard)))
    (effect invert (each chosen (attempt (status slow) skip ignore check (invert_buff boost slow 6))))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none))
  (passive (trigger observe status_removed any 1 (target owner)
    (when (has_status owner slow)) (targets self (ap 1)))))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast b))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let target = result.State.Units["b"]
    eq (not inverted) (Map.containsKey "boost" target.Statuses)
    eq inverted (Map.containsKey "slow" target.Statuses)
    eq (if inverted then 1 else 0) target.ActionPoints
    eq (if inverted then [Inverted] else [])
        (result.Events |> List.choose (function StatusRemoved("b", "boost", _, reason) -> Some reason | _ -> None))
    eq 0I result.State.Random.DrawCount

[<TestCase("area", "attack", "(targets enemies (attack_contact))", 5)>]
[<TestCase("single", "attack", "(targets enemies (attack_contact))", 1)>]
[<TestCase("single", "non_attack", "(targets self (heal 1))", 2)>]
let attackClassificationDoesNotDependOnTargetCountOrDamage scope kind effect expectedAp =
    let source = $"""
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets none) (damage_policy {scope} allow_revival) (skill_class {kind})
    (effect main {effect}))
  (passive (trigger attack-kind skill_used owner 1 (when (event_skill_class attack)) (targets self (ap 1))))
  (passive (trigger support-kind skill_used owner 1 (when (event_skill_class non_attack)) (targets self (ap 2))))
  (passive (trigger area-kind attack_contact owner 1 (when (event_area)) (targets self (ap 4)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq expectedAp result.State.Units["a"].ActionPoints
    eq 100 result.State.Units["b"].Hp
    eq 0I result.State.Random.DrawCount

[<Test>]
let readsShieldAndActualDamageFromTheirOwnSources () =
    let source = """
(status shell (category buff) (interceptor incoming 0 (shield)))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (effect shelter (targets chosen (apply shell 10)))
    (effect inspect (each chosen (when (has_shield target) (ap (shield_remaining target)))))
    (effect hit (targets chosen (damage 17))))
  (passive (trigger measure attack_hit owner 1 (targets self (ap (* event_absorbed_damage event_hp_lost))))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast b))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq 70 result.State.Units["a"].ActionPoints
    eq (10, 93) (result.State.Units["b"].ActionPoints, result.State.Units["b"].Hp)
    eq false (Map.containsKey "shell" result.State.Units["b"].Statuses)

[<TestCase("configured", false, 4, true)>]
[<TestCase("active", false, 4, false)>]
[<TestCase("configured", true, 2, false)>]
let teamCooldownIncreaseUsesOneApplication scope immune expectedActive expectedReady =
    let immunity = if immune then "(immunity cooldown_increase)" else ""
    let source = $"""
(status guarded {immunity})
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (effect delay (each chosen (attempt cooldown_increase skip ignore check (raise_all_cooldowns {scope} 2))))))
(unit target (stats (speed 120) (max_hp 100))
  (skill basic (slot 1) (cooldown 3) (input_targets none))
  (skill warm (cooldown 3) (input_targets none) (effect protect (targets self (apply guarded))))
  (skill ready (cooldown 3) (input_targets none))
  (skill free (input_targets none)))
(scenario (seed 0) (max_turns 2) (fighter a caster red (gauge 100)) (fighter b target blue (gauge 100))
  (act b warm) (act a cast b))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let cooldowns = result.State.Units["b"].Cooldowns
    eq expectedActive cooldowns["warm"]
    eq (if expectedReady then Some 2 else None) (Map.tryFind "ready" cooldowns)
    eq false (Map.containsKey "basic" cooldowns || Map.containsKey "free" cooldowns)
    eq [if immune then ImmuneApplication else PassedApplication]
        (result.Events |> List.choose (function
            | EffectApplicationChecked trace when trace.Kind = CooldownIncrease -> Some trace.Result
            | _ -> None))
    eq 0I result.State.Random.DrawCount

[<TestCase("", 2)>]
[<TestCase("prevent_counter", 0)>]
let statusCounterUsesEachHoldersBasicSkill protection expected =
    let source = $"""
(status retaliate (duration owner_turn_end 2)
  (trigger return-hit attack_contact enemy unlimited (counter_basic)))
(unit attacker (stats (speed 100) (max_hp 100))
  (skill assault (input_targets none)
    (effect mark-self (targets self (apply retaliate)))
    (effect mark (targets enemies (apply retaliate)))
    (effect hit (targets enemies (attack_contact {protection})))))
(unit one (stats (speed 2) (max_hp 100))
  (skill alpha (slot 1) (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
(unit two (stats (speed 1) (max_hp 100))
  (skill beta (slot 1) (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
(scenario (seed 0) (max_turns 1)
  (fighter a attacker red (gauge 100)) (fighter b one blue) (fighter c two blue)
  (act a assault))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let counters =
        result.Events |> List.choose (function
            | SkillUsed trace when trace.Action.Kind = Counter ->
                Some(trace.Action.ActorId, trace.Action.Choice.SkillId, trace.Action.Choice.Targets)
            | _ -> None)
    eq (List.take expected ["b", "alpha", ["a"]; "c", "beta", ["a"]]) counters
    eq 0I result.State.Random.DrawCount

[<TestCase("source_death")>]
[<TestCase("expires")>]
[<TestCase("dispel")>]
[<TestCase("replacement")>]
[<TestCase("legacy")>]
let finiteStatusLifetimePreservesReasonAndSnapshot mode =
    let expiry = if mode = "expires" then "1" else "2"
    let flag = if mode = "legacy" then "" else "(ends_on_source_death true)"
    let effect =
        match mode with
        | "source_death" | "legacy" -> "(targets enemies (damage 100))"
        | "dispel" -> "(targets self (clear_debuffs 1))"
        | "replacement" -> "(targets self (apply mark))"
        | _ -> "(targets self (ap 1))"
    let source = $"""
(status mark (category debuff) (duration owner_turn_end {expiry}) (stacking replace) {flag})
(unit caster (stats (speed 120) (max_hp 100))
 (skill cast (input_targets enemies 1) (effect mark (targets chosen (apply mark)))))
(unit holder (stats (speed 100) (max_hp 100))
 (skill react (input_targets none) (effect result {effect})))
(scenario (seed 0) (max_turns 2)
 (fighter caster caster blue (gauge 100))
 (fighter holder holder red (gauge 100))
 (act caster cast holder) (act holder react))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let removals = result.Events |> List.choose (function StatusRemoved("holder", "mark", instance, reason) -> Some (instance, reason) | _ -> None)
    let expected =
        match mode with
        | "source_death" -> [SourceDeath]
        | "expires" -> [Expired]
        | "dispel" -> [Dispelled]
        | _ -> []
    eq expected (removals |> List.map snd)
    removals |> List.iter (fun (instance, _) ->
        eq "caster" instance.SourceId
        eq "holder" instance.HolderId)
    if mode = "source_death" then
        let death = result.Events |> List.findIndex (function Died "caster" -> true | _ -> false)
        let removal = result.Events |> List.findIndex (function StatusRemoved("holder", "mark", _, SourceDeath) -> true | _ -> false)
        Assert.That(removal, Is.GreaterThan death)
    if mode = "replacement" then
        let previous, current = result.Events |> List.pick (function StatusReplaced("holder", "mark", previous, current) -> Some (previous, current) | _ -> None)
        eq "caster" previous.SourceId
        eq "holder" current.SourceId
        eq "holder" current.HolderId

[<TestCase(0, false)>]
[<TestCase(4, false)>]
[<TestCase(5, true)>]
let stateDependentSelectionUsesTheSameCandidatesForSearchAndSubmission stacks allowed =
    let template = """
(status resource (stacking independent))
(unit tester (stats (speed 150) (max_hp 100))
 (passive (trigger init entered_battle owner 1 (each self REPEAT)))
 (skill wait (input_targets none))
 (skill gated (input_targets none)
   (select_when (>= (status_stacks actor resource) 5))))
(scenario (seed 0) (max_turns 1) (fighter a tester blue (gauge 100))
 (fighter b tester red) (act a gated))
"""
    let applications = if stacks = 0 then "(ap 0)" else String.replicate stacks "(apply resource) "
    let scenario = template.Replace("REPEAT", applications) |> load |> ok
    let simulation = Scenario.prepare scenario |> ok
    match Scenario.advanceUntilInput simulation |> ok |> fst with
    | InputRequired decision ->
        eq allowed (Battle.enumerateChoices decision.Action |> Seq.exists (fun choice -> choice.SkillId = "gated"))
        eq allowed (match Battle.resume { SkillId = "gated"; BurstLevel = 0; Targets = [] } decision.Action with Ok _ -> true | Error _ -> false)
    | _ -> Assert.Fail("Expected a choice")
    eq allowed (match Scenario.runDetailed scenario with Ok _ -> true | Error _ -> false)

[<Test>]
let selectionConditionDoesNotRestrictTriggeredUse () =
    let source = """
(unit tester (stats (speed 150) (max_hp 100))
 (passive (trigger init entered_battle owner 1 (use_skill gated keep)))
 (skill wait (input_targets none))
 (skill gated (input_targets none) (select_when (= 0 1))
   (effect automatic (targets self (ap 7)))))
(scenario (seed 0) (max_turns 1) (fighter a tester blue) (fighter b tester red))
"""
    let prepared = source |> load |> ok |> Scenario.prepare |> ok
    eq 7 prepared.State.Units["a"].ActionPoints

[<TestCase(false)>]
[<TestCase(true)>]
let silenceLimitsChoiceUntilExpiredOrDispelled dispelled =
    let source = """
(status silence (category debuff) (duration owner_turn_end DURATION) (basic_skill_only true))
(unit enemy (stats (speed 1) (max_hp 100))
 (skill wait (input_targets none))
 (passive (trigger open entered_battle owner 1 (targets enemies (apply silence)))))
(unit test (stats (speed 150) (max_hp 100))
 (skill special (slot 2) (input_targets none))
 (skill basic (slot 1) (input_targets none) OPTIONAL))
(scenario (seed 0) (max_turns 2)
 (fighter a test blue (gauge 100)) (fighter b enemy red)
 (act a basic) (act a special))
"""
    let scenario =
        source.Replace("DURATION", if dispelled then "3" else "1")
            .Replace("OPTIONAL", if dispelled then "(effect dispel (targets self (remove silence)))" else "")
        |> load |> ok
    match scenario |> Scenario.prepare |> ok |> Scenario.advanceUntilInput |> ok |> fst with
    | InputRequired decision ->
        eq ["basic"] (Battle.enumerateChoices decision.Action |> Seq.map _.SkillId |> Seq.toList)
        eq (Some "condition") ((decision.Presentation |> List.find (fun row -> row.Option.SkillId = "special")).Unavailable)
    | _ -> Assert.Fail("Expected the basic skill choice")
    let result = Scenario.run scenario |> ok
    eq ["basic"; "special"] (result.Events |> List.choose (function SkillUsed row -> Some row.Action.Choice.SkillId | _ -> None))

[<Test>]
let silenceDoesNotSubstituteForAnUnavailableBasicSkill () =
    let source = """
(status silence (category debuff) (duration owner_turn_end 2) (basic_skill_only true))
(unit enemy (stats (speed 1) (max_hp 100))
 (skill wait (input_targets none))
 (passive (trigger open entered_battle owner 1 (targets enemies (apply silence)))))
(unit test (stats (speed 150) (max_hp 100))
 (skill basic (slot 1) (selectable false) (input_targets none))
 (skill special (slot 2) (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a test blue (gauge 100)) (fighter b enemy red))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq true (result.Events |> List.exists (function ActionSkipped(turn,NoAvailableSkill) -> turn.ActorId = "a" | _ -> false))

let criticalContactFixture = """
(unit tester (stats (speed 150) (max_hp 100) (critical_rate RATE))
 (passive (trigger gain attack_contact owner unlimited
   (when (and (event_skill strike) (event_critical))) (targets self (ap 11))))
 (passive (trigger chain attack_contact owner unlimited
   (when (and (event_skill strike) (event_critical))) (targets self (follow_up follow (role event_target)))))
 (skill strike (input_targets enemies 1) (effect contact (targets chosen (attack_contact OPTIONS))))
 (skill follow (selectable false) (input_targets enemies 1) (effect energy (targets self (ap 7)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed SEED) (max_turns 1) (fighter a tester blue (gauge 100))
 (fighter b dummy red) (act a strike b))
"""

[<TestCase("0%", "roll_critical", 0, false, 0)>]
[<TestCase("100%", "roll_critical", 0, true, 0)>]
[<TestCase("50%", "roll_critical", 0, false, 1)>]
[<TestCase("50%", "roll_critical", 2, true, 1)>]
[<TestCase("25%", "roll_critical (critical_rate 25%)", 2, true, 1)>]
[<TestCase("75%", "roll_critical (critical_rate 50%)", 0, true, 0)>]
[<TestCase("100%", "prevent_responses", 0, false, 0)>]
let criticalContactIsSharedAndPreservesTheDamagePipeline (rate: string) (options: string) (seed: int) succeeds (draws: int) =
    let source = criticalContactFixture.Replace("RATE", rate).Replace("OPTIONS", options).Replace("SEED", string seed)
    let scenario = source |> load |> ok
    let result = Scenario.run scenario |> ok
    eq result (Scenario.run scenario |> ok)
    eq (bigint draws) result.State.Random.DrawCount
    let contact =
        result.Events |> List.pick (function
            | UnquantifiedAttackHit(_,_,_) -> Some None
            | CriticalAttackContact(_,_,_,critical) -> Some (Some critical)
            | _ -> None)
    eq (if options.StartsWith("roll_critical") then Some succeeds else None) contact
    eq (if succeeds then 18 else 0) result.State.Units["a"].ActionPoints
    eq succeeds (result.Events |> List.exists (function SkillUsed row -> row.Action.Kind = FollowUp | _ -> false))
    eq 100 result.State.Units["b"].Hp
    eq false (result.Events |> List.exists (function AttackHit _ | DamageApplied _ | DamageCalculated _ | HpChanged _ -> true | _ -> false))

[<Test>]
let statusCountCountsInstancesPerTargetThroughRemovalAndExpiry () =
    let source = """
(status stack (category debuff) (stacking add_stacks 3))
(status copies (category debuff) (duration owner_turn_end 1) (stacking independent))
(status ward (category buff))
(status marker (category unique))
(unit tally
 (stats (speed 100) (max_hp 100))
 (skill sample (input_targets none)
   (effect test (each enemies (apply stack) (apply stack) (apply ward) (apply marker)))
   (effect many (each (highest enemies attack) (apply copies) (apply copies)))
   (effect award (targets enemies (ap (+ (status_count target debuff) (+ (* 10 (status_count target buff)) (* 100 (status_count target unique)))))))
   (effect clear (each enemies (remove stack) (ap (status_count target debuff)))))
 (skill check (input_targets none) (effect count (targets self (ap (status_count target debuff))))))
(scenario (seed 0) (max_turns 3)
 (fighter a tally blue (gauge 100))
 (fighter b tally red (gauge 100) (attack 1))
 (fighter c tally red (gauge 100))
 (act a sample) (act b check) (act c check))
"""
    let result = load source |> ok |> Scenario.run |> ok
    eq 117 result.State.Units["b"].ActionPoints
    eq 111 result.State.Units["c"].ActionPoints
    eq false (Map.containsKey "copies" result.State.Units["b"].Statuses)

[<Test>]
let unknownStatusCountCategoryIsRejected () =
    match Dsl.loadCatalog ["invalid.battle", "(unit u (skill s (effect count (targets self (ap (status_count target unknown))))))"] with
    | Error error -> eq "Expected buff, debuff or unique" error.Message
    | Ok _ -> Assert.Fail("Expected a category diagnostic")

[<TestCase("expiry")>]
[<TestCase("dispel")>]
[<TestCase("source-death")>]
[<TestCase("extra")>]
let provocationForcesBasicAndSourceThroughTheExistingChoiceContract ending =
    let template = """
(status provoke (category debuff) (duration owner_turn_end DURATION) (provoke_to_source true))
(unit provoke-source (stats (speed 1) (max_hp 100))
 (skill dummy (input_targets none))
 (passive (trigger open entered_battle owner 1 (sequence (targets enemies (apply provoke)) DEATH))))
(unit test (stats (speed 150) (max_hp 100))
 (skill special (slot 2) (input_targets none))
 (skill basic (slot 1) (input_targets unrestricted) OPTIONAL))
(scenario (seed 0) (max_turns 2)
 (fighter a test blue (gauge 100)) (fighter b provoke-source red) (fighter c test red (speed 1))
 (act a basic TARGET) (act a special))
"""
    let extra = ending = "extra"
    let dead = ending = "source-death"
    let expiry = ending = "expiry"
    let source =
        template.Replace("DURATION", if expiry then "1" else "3")
            .Replace("DEATH", if dead then "(targets self (defeat fixture))" else "")
            .Replace("OPTIONAL", if ending = "dispel" then "(effect clear (targets self (remove provoke)))"
                                 elif extra then "(effect extra (targets self (extra_turn)))" else "")
            .Replace("TARGET", if dead then "c" else "b")
    let scenario = source |> load |> ok
    match scenario |> Scenario.prepare |> ok |> Scenario.advanceUntilInput |> ok |> fst with
    | InputRequired decision when not dead ->
        eq [{ SkillId = "basic"; BurstLevel = 0; Targets = ["b"] }] (Battle.enumerateChoices decision.Action |> Seq.toList)
        eq (Some(Some 1,["b"])) (decision.Action.TargetCandidates("basic",0))
        match Battle.resume { SkillId = "basic"; BurstLevel = 0; Targets = ["c"] } decision.Action with
        | Error(InvalidActionTargets _) -> ()
        | _ -> Assert.Fail("Expected rejection of an alternate target")
    | InputRequired decision -> eq true (decision.Action.SkillIds |> List.contains "special")
    | _ -> Assert.Fail("Expected input")
    let result = Scenario.run scenario |> ok
    eq 2L result.State.TurnsConsumed

[<TestCase(false)>]
[<TestCase(true)>]
let provocationReportsUnsupportedTargetingWithoutChoosingAnAlternate ambiguous =
    let targetPolicy = if ambiguous then "enemies 1" else "none"
    let secondDefinition = if ambiguous then "provoker" else "idle"
    let fixture = $"""
(status provoke (category debuff) (duration owner_turn_end 2)
 (stacking independent) (provoke_to_source true))
(unit provoker (stats (speed 1) (max_hp 100))
 (passive (trigger open entered_battle owner 1 (targets enemies (apply provoke))))
 (skill wait (input_targets none)))
(unit idle (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(unit actor (stats (speed 150) (max_hp 100))
 (skill basic (slot 1) (input_targets {targetPolicy})))
(scenario (seed 0) (max_turns 1) (fighter a actor blue (gauge 100))
 (fighter b provoker red) (fighter c {secondDefinition} red))
"""
    let setup = fixture |> load |> ok |> Scenario.prepare |> ok
    match Scenario.advanceUntilInput setup with
    | Error(UnsupportedProvocation("a", sources)) -> eq (if ambiguous then set ["b";"c"] else set ["b"]) (Set.ofList sources)
    | result -> Assert.Fail(sprintf "Expected unsupported provocation, got %A" result)

[<TestCase(false, 70)>]
[<TestCase(true, 50)>]
let healingRespectsActiveStatus blocked expectedHp =
    let source = """
(status seal (category debuff) (duration owner_turn_end 2) (blocks_healing true))
(unit support (stats (speed 100) (max_hp 100))
 (skill restore (input_targets allies 1)
  (effect restore (each chosen (apply seal) REMOVE (heal 20)))))
(scenario (seed 0) (max_turns 1)
 (fighter a support blue (gauge 100))
 (fighter b support blue (hp 50))
 (fighter c support red)
 (act a restore b))
"""
    let result = load (source.Replace("REMOVE", if blocked then "" else "(remove seal)")) |> ok |> Scenario.run |> ok
    eq expectedHp result.State.Units["b"].Hp
    eq (not blocked) (result.Events |> List.exists (function Healed _ -> true | _ -> false))

let sample = """(status field (category debuff) (duration owner_turn_end 2) (stacking refresh_duration)
 (modifier_refresh recheck_application_conditions)
 (modifier speed rate -90% living_other_ally on_application)
 (modifier defense flat 2 living_other_ally dynamic)
 (trigger elapsed status_duration_extended owner 1 (targets self (gauge 25%p))))
(status ordinary (stacking refresh_duration))
(unit tester (stats (speed 100) (max_hp 100))
 (skill cast (effect field (sequence (targets self (apply field)) (targets self (extend_status field 1))))))
(scenario (seed 0) (max_turns 1)
 (fighter a tester red (gauge 100))
 (fighter b tester blue (speed 80))
 (fighter c tester red (speed 60))
 (act a cast))"""

[<Test>]
let ``modifier policy and timing lower to exact engine types`` () =
    let scenario = load sample |> ok
    let field = scenario.Statuses |> List.find (fun s -> s.Policy.Id = "field")
    let ordinary = scenario.Statuses |> List.find (fun s -> s.Policy.Id = "ordinary")
    eq RecheckApplicationConditions field.Policy.ModifierRefresh
    eq KeepApplicationConditions ordinary.Policy.ModifierRefresh
    eq [ OnApplication HasLivingOtherAlly; HasLivingOtherAlly ] (field.Policy.Modifiers |> List.map _.Condition)
    eq [ OnStatusDurationExtended ] (field.Triggers |> List.map _.Event)

[<Test>]
let ``extension publishes a trigger and agrees with an equivalent direct AST`` () =
    let scenario = load sample |> ok
    let direct =
        Sequence [ ForTargets(Target.create Self, ApplyDefined("field",number 0))
                   ForTargets(Target.create Self, ExtendDefinedStatus("field",number 1)) ]
    let units =
        scenario.Units |> List.map (fun unit ->
            let skill = { unit.Skills["cast"] with Effects = ["field",direct] }
            { unit with Skills = Map.add "cast" skill unit.Skills })
    let a = Scenario.run scenario |> ok
    eq a (Scenario.run { scenario with Units = units } |> ok)
    eq a (Scenario.run scenario |> ok)
    eq (Rational.ofInt 25) a.State.Units["a"].Gauge
    eq (Set.singleton 0) a.State.Units["a"].Statuses["field"].Head.ActiveApplicationModifiers
    eq Map.empty a.State.Units["b"].Statuses
    eq 1 (a.Events |> List.filter (function StatusDurationExtended _ -> true | _ -> false) |> List.length)

[<TestCase("(unit bad", "syntax")>]
[<TestCase("(status field)", "semantic")>]
[<TestCase("(unsupported)", "semantic")>]
let ``invalid inputs have positioned diagnostics`` extra stage =
    match load (sample + "\n" + extra) with
    | Error e -> eq stage e.Stage; Assert.That(e.Line, Is.GreaterThan(1L))
    | Ok _ -> Assert.Fail "Invalid input loaded"

[<TestCase("(stacking refresh_duration)", "(stacking add_stacks 3)")>]
[<TestCase("(apply field)", "(apply missing)")>]
[<TestCase("(targets self (apply field))", "(each self (targets self (apply field)))")>]
[<TestCase("(targets self (apply field))", "(chance 101% (sequence) (sequence))")>]
[<TestCase("(gauge 100)", "(gauge -1)")>]
[<TestCase("(act a cast)", "(act a cast missing)")>]
let ``semantic validation rejects bad references ranges and scopes`` (source: string) (replacement: string) =
    match load (sample.Replace(source,replacement)) with
    | Error e -> eq "semantic" e.Stage
    | Ok _ -> Assert.Fail "Invalid input loaded"

[<Test>]
let ``different configured units can select independent immutable status definitions`` () =
    let input = """(status fast (modifier speed rate 25% always dynamic))
(status frozen (modifier speed rate -50% always on_application))
(unit agent (stats (speed 80) (max_hp 100))
 (skill cast (effect status (targets self (apply fast)))
             (level 2 (effect status (targets self (apply frozen))))))
(scenario (seed 0) (max_turns 2)
 (fighter a agent red (gauge 100))
 (fighter b agent blue (gauge 100) (levels (cast 2)))
 (act a cast) (act b cast))"""
    let result = load input |> ok |> Scenario.run |> ok
    eq ["fast"] (result.State.Units["a"].Statuses |> Map.keys |> List.ofSeq)
    eq ["frozen"] (result.State.Units["b"].Statuses |> Map.keys |> List.ofSeq)
    eq (Set.singleton 0) result.State.Units["b"].Statuses["frozen"].Head.ActiveApplicationModifiers

[<TestCase("basic-battle",70,76)>]
[<TestCase("skill-levels",75,80)>]
[<TestCase("reaction",60,85)>]
let ``published examples have expected effects`` name hpA hpB =
    let path = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"../../examples/scenarios",name + ".battle")
    let scenario = System.IO.File.ReadAllText path |> load |> ok
    let result = Scenario.run scenario |> ok
    eq (hpA,hpB) (result.State.Units["a"].Hp,result.State.Units["b"].Hp)
    if name = "skill-levels" then eq (Some 1) (Map.tryFind "cast" result.State.Units["a"].Cooldowns)

[<Test>]
let ``compiled probability and application replay from the same action decision`` () =
    let path = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"../../examples/scenarios/resistance.battle")
    let scenario = System.IO.File.ReadAllText path |> load |> ok
    let inputs = scenario.Units |> List.map _.Input
    let profiles = inputs |> List.map (fun input -> input.Participant.Combatant.Id,input.Application) |> Map.ofList
    let state =
        Battle.initializeWithApplicationStats scenario.Seed Map.empty Map.empty Map.empty profiles (List.map _.Participant inputs)
        |> ok
    let _,choice = scenario.Actions.Head
    let branch = { SkillId = "hold"; BurstLevel = 0; Targets = [] }
    let effect = scenario.Units.Head.Skills["cast"].Effects |> List.map snd |> Sequence
    let rules =
        { Choices = fun _ _ -> [choice;branch]
          Effects = fun action -> if action.Choice.SkillId = "cast" then EffectEvaluator.steps action effect else []
          ResolveTargets = fun _ action -> Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }
    let triggers = TriggerEvaluator.compileWithStatuses scenario.Statuses []
    match Battle.advanceWithTriggers rules triggers state |> ok with
    | AwaitAction decision ->
        let first = Battle.resume choice decision |> ok
        Battle.resume branch decision |> ok |> ignore
        let replay = Battle.resume choice decision |> ok
        eq 0I decision.State.Random.DrawCount
        match first, replay with
        | TurnCompleted(state,events,outcome), TurnCompleted(next,history,result) ->
            eq (state,events,outcome) (next,history,result)
            let reports = events |> List.choose (function EffectApplicationChecked check -> Some check.Result | _ -> None)
            eq 2 reports.Length
            Assert.That(reports, Does.Contain ImmuneApplication)
        | _ -> Assert.Fail "Expected a finished turn"
    | _ -> Assert.Fail "Expected a decision"


[<Test>]
let ``action plans do not manufacture or suppress skill availability`` () =
    let source = """(unit agent (stats (speed 100) (max_hp 100))
 (skill attack (cooldown 3) (input_targets enemies 1)
   (effect hit (targets chosen (damage 10))))
 (skill idle))
(scenario (seed 0) (max_turns 1)
 (fighter a agent red (gauge 100))
 (fighter b agent blue (gauge 20)))"""
    let scenario = load source |> ok
    let simulation = Scenario.prepare scenario |> ok
    let decision =
        match Scenario.advance simulation |> ok with
        | InputRequired decision -> decision
        | _ -> failwith "Expected a decision"
    eq ["attack";"idle"] (decision.Options |> List.map _.SkillId)
    let attack = { SkillId = "attack"; BurstLevel = 0; Targets = ["b"] }
    let idle = { SkillId = "idle"; BurstLevel = 0; Targets = [] }
    let hp choice =
        match Scenario.submit choice decision |> ok with
        | TurnAdvanced(simulation,_) -> simulation.State.Units["b"].Hp
        | _ -> failwith "Expected a completed turn"
    eq (90,100) (hp attack,hp idle)
    for targets in [ []; ["a"]; ["missing"]; ["b";"b"] ] do
        let invalid = { attack with Targets = targets }
        let expected = Error(InvalidActionTargets("a",invalid))
        match Battle.resume invalid decision.Action, Scenario.submit invalid decision with
        | Error direct, Error wrapped ->
            eq expected (Error direct)
            eq direct wrapped
        | _ -> Assert.Fail "Expected rejection before execution"
    eq (90,100) (hp attack,hp idle)
    let check actions message =
        match Scenario.run { scenario with Actions = actions } with
        | Error error -> Assert.That(error, Does.Contain message)
        | Ok _ -> Assert.Fail "Expected an action policy error"
    check [] "Missing action"
    check ["b",idle] "Action order mismatch"
    check ["a",{ attack with Targets = ["a"] }] "Invalid targets"

[<TestCase("30%p",30)>]
[<TestCase("(+ 10 30%p)",40)>]
[<TestCase("(* 40%p 50%)",20)>]
[<TestCase("(* 30%p 1/3)",10)>]
let ``gauge uses exact percentage point arithmetic`` expression expected =
    let source = sample.Replace("25%p",expression)
    let result = load source |> ok |> Scenario.run |> ok
    eq (Rational.ofInt expected) result.State.Units["a"].Gauge

[<TestCase("30%")>]
[<TestCase("(+ 10 30%)")>]
[<TestCase("(/ 30%p (- 2 2))")>]
let ``invalid nested gauge expressions fail semantic validation`` expression =
    match load (sample.Replace("25%p",expression)) with
    | Error error -> eq "semantic" error.Stage
    | Ok _ -> Assert.Fail "Expected an invalid unit or denominator"

[<Test>]
let ``documents share definitions and diagnostics retain the declaring file`` () =
    let status = "(status field (duration owner_turn_end 2) (duration_tick skip_holder_grant_turn))"
    let unit = "(unit tester (stats (speed 100) (max_hp 100)) (skill cast (effect field (targets self (apply field)))))"
    let scenario = "(scenario (seed 0) (max_turns 1) (fighter a tester red (gauge 100)) (fighter b tester blue) (act a cast))"
    let files = ["status.battle", status; "unit.battle", unit; "battle.battle",scenario]
    let run docs = Dsl.loadMany docs |> ok |> Scenario.run |> ok
    let first = run files
    eq first (run (List.rev files))
    eq (Some 2) first.State.Units["a"].Statuses["field"].Head.RemainingTurns
    match Dsl.loadMany ["status.battle",status; "broken.battle","\n" + unit.Replace("apply field","apply missing"); "battle.battle",scenario] with
    | Error error -> eq ("broken.battle",2L) (error.File,error.Line)
    | Ok _ -> Assert.Fail "Expected unresolved state"


[<Test>]
let ``expanded fixture uses the same rules as a hand-written shield and reaction`` () =
    let path file = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"../../examples",file)
    let inputs =
        ["content/guard.battle";"scenarios/guard.battle"]
        |> List.map (fun file -> file, System.IO.File.ReadAllText(path file))
    let scenario = Dsl.loadMany inputs |> ok
    let status =
        { StatusPolicy.create "barrier" with Category = Buff; Duration = OwnerTurnEnd 2
                                             DurationTick = SkipHolderGrantTurn
                                             Interceptors = [ { DamageInterceptor.incoming AbsorbWithStatusValue with Priority = 10 } ] }
    let selected = { Target.create Enemies with RankBy = Some(Attack,Highest); Limit = Some 1 }
    let reaction =
        { Trigger.useSkill "riposte" OnAttackHit "counter" KeepCooldown with
            Source = Enemy; Target = Owner; Targets = Some selected
            Condition = Some(HasStatus(EffectOwner,"barrier")); Limit = PerTurns(OwnerTurns,1,1) }
    let statuses = scenario.Statuses |> List.map (fun row ->
        if row.Policy.Id = "barrier" then { row with Policy = status } else row)
    let units = scenario.Units |> List.map (fun unit ->
        if unit.DefinitionId = "sentinel" then { unit with Triggers = [reaction] } else unit)
    let result = Scenario.run scenario |> ok
    eq (100,80) (result.State.Units["sent"].Hp,result.State.Units["raider"].Hp)
    eq false (Map.containsKey "exposed" result.State.Units["sent"].Statuses)
    eq result (Scenario.run { scenario with Statuses = statuses; Units = units } |> ok)

[<Test>]
let ``used skill cooldown is a choice error despite another available skill`` () =
    let source = """(unit agent (stats (speed 100) (max_hp 100))
 (skill cast (cooldown 3) (effect again (targets self (gauge 100))))
 (skill idle))
(scenario (seed 0) (max_turns 2)
 (fighter a agent red (gauge 100))
 (fighter b agent blue)
 (act a cast)
 (act a cast))"""
    match load source |> ok |> Scenario.run with
    | Error error -> Assert.That(error, Does.Contain "Unavailable skill a/cast")
    | Ok _ -> Assert.Fail "Expected a cooldown error"

[<Test>]
let ``missing skill on a dynamic performer is an explicit error`` () =
    let source = """(unit caster (stats (speed 100) (max_hp 100))
 (skill cast (effect relay (targets other_allies (invoke missing enemies)))))
(unit helper (stats (speed 80) (max_hp 100)) (skill idle))
(scenario (seed 0) (max_turns 1)
 (fighter a caster red (gauge 100))
 (fighter b helper red)
 (fighter c helper blue)
 (act a cast))"""
    match load source |> ok |> Scenario.run with
    | Error error -> Assert.That(error, Does.Contain "Unknown runtime skill b/missing")
    | Ok _ -> Assert.Fail "Expected an unknown skill error"


[<Test>]
let ``shield sharing and HP floor compile to the same damage pipeline`` () =
    let source = """(status shield (interceptor incoming 10 (shield)))
(status protection (interceptor incoming 0 (retain_hp 1)))
(status bodyguard (interceptor other_ally_incoming 3 (share 1/4)))
(unit member (stats (speed 100) (max_hp 100))
 (skill brace (effect prepare (sequence (targets self (apply shield 10))
     (targets self (apply protection)) (targets other_allies (apply bodyguard))))))
(unit attacker (stats (speed 90) (max_hp 100))
 (skill hit (effect strike (targets chosen (damage 500)))))
(scenario (seed 0) (max_turns 2)
 (fighter a member red (gauge 100)) (fighter g member red)
 (fighter b attacker blue (gauge 90))
 (act a brace) (act b hit a))"""
    let scenario = load source |> ok
    let rules =
        Map ["shield",DamageInterceptor.incoming AbsorbWithStatusValue |> fun item -> { item with Priority = 10 }
             "protection",DamageInterceptor.incoming (RetainHp 1)
             "bodyguard",{ DamageInterceptor.incoming (ShareDamage(Rational.tryCreate 1I 4I |> Option.get)) with
                               Scope = OtherAllyIncoming; Priority = 3 }]
    let direct = scenario.Statuses |> List.map (fun row ->
        match Map.tryFind row.Policy.Id rules with
        | Some interceptor -> { row with Policy = { row.Policy with Interceptors = [interceptor] } }
        | None -> row)
    let result = Scenario.run scenario |> ok
    eq 1 result.State.Units["a"].Hp
    Assert.That(result.Events |> List.exists (function DamageShared _ -> true | _ -> false), Is.True)
    Assert.That(result.Events |> List.exists (function ShieldAbsorbed _ -> true | _ -> false), Is.True)
    eq result (Scenario.run { scenario with Statuses = direct } |> ok)

[<Test>]
let ``blocked turns retain the existing engine skip event`` () =
    let source = """(status lock (blocks_action true))
(unit agent (stats (speed 100) (max_hp 100))
 (skill cast (effect hold (sequence (targets self (apply lock)) (targets self (gauge 100))))))
(scenario (seed 0) (max_turns 2)
 (fighter a agent red (gauge 100)) (fighter b agent blue)
 (act a cast))"""
    let result = load source |> ok |> Scenario.run |> ok
    Assert.That(result.Events |> List.exists (function ActionSkipped(_,ActionBlocked) -> true | _ -> false), Is.True)


[<TestCase("", false)>]
[<TestCase(" replace_contract", true)>]
let ``reserved target selection preserves the input contract unless explicitly replaced`` mode replaced =
    let source = """(unit caster (stats (speed 100) (max_hp 100))
 (skill cast (input_targets none)
  (effect fire (targets self (invoke shot (limit other_allies 1)MODE))))
 (skill shot (input_targets enemies 1) (effect hit (targets chosen (damage 5)))))
(unit helper (stats (speed 80) (max_hp 100)) (skill wait))
(scenario (seed 0) (max_turns 1)
 (fighter a caster red (gauge 100))
 (fighter b helper red)
 (fighter c helper blue)
 (act a cast))"""
    let scenario = load (source.Replace("MODE",mode)) |> ok
    let result = Scenario.run scenario |> ok
    eq (if replaced then 95 else 100) result.State.Units["b"].Hp
    eq replaced (result.Events |> List.exists (function SkillUsed row -> row.Action.Choice.SkillId = "shot" | _ -> false))
    eq (not replaced) (result.Events |> List.exists (function ActionCancelled action -> action.Choice.SkillId = "shot" | _ -> false))

[<Test>]
let ``reserved no-input skill runs while an empty explicit selector cancels`` () =
    let source = """(unit caster (stats (speed 100) (max_hp 100))
 (skill cast (input_targets none)
  (effect call (sequence (targets self (invoke heal))
                         (targets self (invoke empty (life enemies dead))))))
 (skill heal (input_targets none) (effect heal (targets self (heal 5))))
 (skill empty (input_targets none) (effect unsafe (targets self (heal 95)))))
(scenario (seed 0) (max_turns 1)
 (fighter a caster red (hp 40) (gauge 100))
 (fighter b caster blue)
 (act a cast))"""
    let result = load source |> ok |> Scenario.run |> ok
    eq 45 result.State.Units["a"].Hp
    eq ["cast";"heal"] (result.Events |> List.choose (function SkillUsed row -> Some row.Action.Choice.SkillId | _ -> None))
    eq ["empty"] (result.Events |> List.choose (function ActionCancelled action -> Some action.Choice.SkillId | _ -> None))

[<Test>]
let ``missing reserved skill is rejected when a prepared decision is submitted`` () =
    let source = """(unit caster (stats (speed 100) (max_hp 100))
 (skill cast (input_targets none) (effect call (targets other_allies (invoke missing enemies))))
 (skill hold (input_targets none)))
(scenario (seed 0) (max_turns 1)
 (fighter a caster red (gauge 100)) (fighter b caster red) (fighter c caster blue)
 (act a cast))"""
    let scenario = load source |> ok
    let initial = Scenario.prepare scenario |> ok
    match Scenario.advance initial |> ok with
    | InputRequired decision ->
        let before = decision.Action.State
        match Scenario.submit (snd scenario.Actions.Head) decision with
        | Error e -> eq (UnknownSkill("b","missing")) e
        | Ok _ -> Assert.Fail "Expected reserved-skill error"
        eq before decision.Action.State
        let hold = { SkillId = "hold"; BurstLevel = 0; Targets = [] }
        match Scenario.submit hold decision |> ok with
        | TurnAdvanced(_,events) ->
            eq ["hold"] (events |> List.choose (function SkillUsed row -> Some row.Action.Choice.SkillId | _ -> None))
        | _ -> Assert.Fail "Expected an independent completed turn"
    | _ -> Assert.Fail "Expected an input wait"

[<Test>]
let ``relay fixture agrees across batch and step execution and branches independently`` () =
    let path file = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"../../examples",file)
    let scenario =
        ["content/relay.battle";"scenarios/relay.battle"]
        |> List.map (fun file -> file,System.IO.File.ReadAllText(path file))
        |> Dsl.loadMany |> ok
    let decision simulation =
        match Scenario.advance simulation |> ok with
        | InputRequired pending -> pending
        | _ -> failwith "Expected input"
    let submit choice pending =
        match Scenario.submit choice pending |> ok with
        | TurnAdvanced(next,events) -> next,events
        | _ -> failwith "Expected completed turn"
    let initial = Scenario.prepare scenario |> ok
    let first,e1 = initial |> decision |> submit (snd scenario.Actions[0])
    let second,e2 = first |> decision |> submit (snd scenario.Actions[1])
    let branch = decision second
    let reset,e3 = branch |> submit (snd scenario.Actions[2])
    let hold,_ = branch |> submit { SkillId = "hold"; BurstLevel = 0; Targets = [] }
    let replayed,history = branch |> submit (snd scenario.Actions[2])
    eq reset.State replayed.State
    eq e3 history
    eq (Some 2) (Map.tryFind "blitz" branch.Action.State.Units["c"].Cooldowns)
    eq (None,Some 1) (Map.tryFind "blitz" reset.State.Units["c"].Cooldowns,Map.tryFind "blitz" hold.State.Units["c"].Cooldowns)
    eq reset.State.Random hold.State.Random
    let fourth,e4 = reset |> decision |> submit (snd scenario.Actions[3])
    let final,e5 = fourth |> decision |> submit (snd scenario.Actions[4])
    let batch = Scenario.run scenario |> ok
    eq (batch.State,batch.Events) (final.State,initial.InitialEvents@e1@e2@e3@e4@e5)
    eq (1,30) (final.State.Units["c"].Hp,final.State.Units["d"].Hp)
    Assert.That(batch.Events |> List.exists (function Died "d" -> true | _ -> false), Is.True)
    Assert.That(batch.Events |> List.exists (function Revived "d" -> true | _ -> false), Is.True)
    match Scenario.advance final |> ok, Scenario.prepare { scenario with Units = [scenario.Units.Head]; MaxTurns = 0 } |> ok |> Scenario.advance |> ok with
    | TurnLimitReached _, SimulationEnded(_,Victory "blue") -> ()
    | _ -> Assert.Fail "Expected different limit and battle outcomes"


[<Test>]
let ``advance until input collects automatic skips before the next decision`` () =
    let source = """(status lock (blocks_action true))
(unit agent (stats (speed 100) (max_hp 100))
 (skill cast (input_targets none)
  (effect hold (sequence (targets self (apply lock)) (targets self (gauge 100))))))
(scenario (seed 0) (max_turns 3)
 (fighter a agent red (gauge 100)) (fighter b agent blue (gauge 90))
 (act a cast))"""
    let simulation = load source |> ok |> Scenario.prepare |> ok
    match Scenario.advance simulation |> ok with
    | InputRequired first ->
        match Scenario.submit { SkillId = "cast"; BurstLevel = 0; Targets = [] } first |> ok with
        | TurnAdvanced(next,_) ->
            match Scenario.advanceUntilInput next |> ok with
            | InputRequired later,events ->
                eq "b" later.Action.Turn.ActorId
                Assert.That(events |> List.exists (function ActionSkipped(_,ActionBlocked) -> true | _ -> false), Is.True)
            | _ -> Assert.Fail "Expected input after a skipped turn"
        | _ -> Assert.Fail "Expected turn completion"
    | _ -> Assert.Fail "Expected a decision"


[<TestCase("(where enemies (> (/ 1 (- (stat target hp) 100)) 0))", false)>]
[<TestCase("(where enemies (> (stat target hp) 100))", true)>]
let ``input target evaluation distinguishes an empty result from a failed predicate`` selector empty =
    let source = """(unit unit (stats (speed 100) (max_hp 100)) (skill cast (input_targets SELECTOR 1)))
(scenario (seed 0) (max_turns 1) (fighter a unit red (gauge 100)) (fighter b unit blue))"""
    let prepared = load (source.Replace("SELECTOR",selector)) |> ok |> Scenario.prepare |> ok
    match Scenario.advance prepared, empty with
    | Error(InputTargetEvaluationFailed("a","cast",DivisionByZero)), false -> ()
    | Ok(TurnAdvanced(_,events)), true ->
        Assert.That(events |> List.exists (function ActionSkipped(_,NoAvailableSkill) -> true | _ -> false), Is.True)
    | _ -> Assert.Fail "Unexpected target policy result"

[<TestCase("(where enemies (> (target_count chosen) 0))")>]
[<TestCase("(where enemies (> (stat event_source attack) 0))")>]
[<TestCase("(where enemies (empty (random enemies 1)))")>]
[<TestCase("(where enemies (> (if (event_critical) 1 0) 0))")>]
let ``nested input selectors reject missing execution context and user dependent expressions`` selector =
    let source = """(unit unit (stats (speed 100) (max_hp 100)) (skill cast (input_targets SELECTOR 1)))
(scenario (seed 0) (max_turns 1) (fighter a unit red) (fighter b unit blue))"""
    match load (source.Replace("SELECTOR",selector)) with
    | Error e -> eq "semantic" e.Stage
    | _ -> Assert.Fail "Expected a pre-action selector error"

[<Test>]
let ``catalog resolves multi-file definitions and keeps their source positions`` () =
    let status = ";\n(status mark (duration until holder_died))"
    let unit = "(scenario (seed 1) (max_turns 1))\n(unit actor (stats (speed 10.5) (max_hp 100)) (skill hit (effect mark (targets self (apply mark))) (level 2 (cooldown 1))))\n"
    let catalog = Dsl.loadCatalog ["status.battle", status; "unit.battle", unit] |> ok
    let definition, location = catalog.Units |> List.exactlyOne
    eq "actor" definition.Id
    eq "unit.battle" location.StreamName
    eq 2L location.Line
    eq 1 definition.Skills["hit"].Levels.Length
    eq (UntilEvent HolderDied) (catalog.Statuses |> List.exactlyOne |> fst |> _.Policy.Duration)
    let scenario = "(scenario (seed 42) (max_turns 1) (fighter a actor blue) (fighter b actor red) (act a hit))"
    let result = Dsl.loadMany (catalog.Documents @ ["generated.battle", scenario]) |> ok |> Scenario.run |> ok
    eq 1L result.State.TurnsConsumed

[<Test>]
let ``catalog rejects missing references and duplicate definitions`` () =
    let unit = "(unit actor (skill hit (effect mark (targets self (apply mark)))))"
    let requireError code result =
        match result with
        | Ok _ -> Assert.Fail("Expected catalog error")
        | Error (error: Diagnostic) -> eq code error.Code
    Dsl.loadCatalog ["actor.battle",unit] |> requireError "dsl_semantic"
    Dsl.loadCatalog ["status.battle","(status mark)"; "one.battle",unit; "two.battle",unit]
    |> requireError "dsl_semantic"

[<TestCase("confirmed", 1, 0, false, 0)>]
[<TestCase("replacement", 0, 0, true, 30)>]
[<TestCase("blocked", 1, 0, false, 0)>]
[<TestCase("revived", 2, 1, false, 0)>]
[<TestCase("spent", 1, 0, false, 0)>]
let deathMarkFollowsConfirmedDeathAcrossLethalRecoveryAndRevival scenario deaths revivals keepsMark hp =
    // Synthetic #387 fixture using the GV 1.11.801 mark lifetime and 30% recovery rate.
    // A gauge change stands in for the mark's unresolved effects.
    let recovery =
        if List.contains scenario [ "replacement"; "blocked"; "spent" ] then "(apply recovery)"
        else ""
    let recoveryPolicy = if recovery = "" then "" else "(lethal_recovery 30%)"
    let actions =
        match scenario with
        | "revived" -> "(act a hit b) (act a raise) (act a hit b)"
        | "blocked" -> "(act a block b)"
        | "spent" -> "(act a hit b) (act a hit b)"
        | _ -> "(act a hit b)"
    let turns = if scenario = "revived" then 3 elif scenario = "spent" then 2 else 1
    let source = $"""
(status mark (category unique) (duration permanent) (dispellable false)
  (stacking refresh_duration) (ends_on_holder_death true)
  (trigger mark-fired death any unlimited (target owner)
    (owner_life any) (eligibility any false false) (requires_status false)
    (targets enemies (gauge 1))))
(status recovery (category buff) {recoveryPolicy})
(unit marked (stats (speed 1) (max_hp 103))
  (skill wait (input_targets none))
  (passive (trigger opening entered_battle owner 1 (each self (apply mark) {recovery})))
  (passive (trigger reapply revival any unlimited (target owner) (targets self (apply mark)))))
(unit reserve (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(unit attacker (stats (speed 1000) (max_hp 100))
  (skill hit (input_targets enemies 1)
    (effect first (targets chosen (damage 150)))
    (effect overkill (targets chosen (damage 150))))
  (skill block (input_targets enemies 1) (damage_policy single block_revival)
    (effect hit (targets chosen (damage 150))))
  (skill raise (input_targets none) (effect raise (targets (life enemies dead) (revive 50)))))
(scenario (seed 0) (max_turns {turns})
  (fighter a attacker red (gauge 100)) (fighter b marked blue) (fighter c reserve blue)
  {actions})
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    let holder = result.State.Units["b"]
    let count predicate = result.Events |> List.filter predicate |> List.length
    eq deaths (count (function Died "b" -> true | _ -> false))
    eq revivals (count (function Revived "b" -> true | _ -> false))
    eq deaths (count (function EffectActivated trace -> trace.Action.Choice.SkillId = "mark-fired" | _ -> false))
    eq (int64 deaths, hp, hp = 0) (holder.DeathCount, holder.Hp, holder.IsDead)
    eq keepsMark (Map.containsKey "mark" holder.Statuses)
    eq (scenario = "blocked") (Map.containsKey "recovery" holder.Statuses)
    eq (if scenario = "replacement" || scenario = "spent" then 1 else 0)
        (count (function StatusRemoved("b", "recovery", _, Depleted) -> true | _ -> false))
    let recoveries =
        match scenario with
        | "replacement" | "spent" -> [30]
        | "revived" -> [50]
        | _ -> []
    eq recoveries
        (result.Events |> List.choose (function HpChanged { TargetId = "b"; Before = 0; After = after } -> Some after | _ -> None))
    let marks eventSelector = result.Events |> List.choose eventSelector |> List.map _.InstanceId
    let granted = marks (function StatusApplied("b", "mark", instance) -> Some instance | _ -> None)
    let ended = marks (function StatusRemoved("b", "mark", instance, EndCondition) -> Some instance | _ -> None)
    eq (revivals + 1) granted.Length
    eq (granted |> List.take deaths) ended

[<TestCase("0%")>]
[<TestCase("-1%")>]
[<TestCase("101%")>]
let lethalRecoveryRequiresAPositiveFractionOfMaxHp fraction =
    match Dsl.loadCatalog [ "status.battle", $"(status recovery (lethal_recovery {fraction}))" ] with
    | Error error -> eq "dsl_semantic" error.Code
    | Ok _ -> Assert.Fail "Expected out-of-range recovery to be rejected"

[<TestCase("keep", 2)>]
[<TestCase("consume", 0)>]
let detonatesOnlySelectedInstancesAfterDurationReduction consumption remaining =
    let source = $"""
(status burn (category debuff) (stacking independent) (duration owner_turn_end 3)
  (periodic_damage fire owner_turn_end remaining_turns 10000 dynamic once))
(status poison (category debuff) (duration owner_turn_end 3)
  (periodic_damage poison owner_turn_end (fixed 7) 1000 dynamic once))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (effect burn-one (targets chosen (apply burn)))
    (effect burn-two (targets chosen (apply burn)))
    (effect poison (targets chosen (apply poison)))
    (effect blast (targets chosen (explode_dot (family fire) 1500 {consumption} 1)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast b))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq 40 result.State.Units["b"].Hp
    let statuses = result.State.Units["b"].Statuses
    eq (Some 3) statuses["poison"].Head.RemainingTurns
    eq (List.replicate remaining (Some 2)) (Map.tryFind "burn" statuses |> Option.defaultValue [] |> List.map _.RemainingTurns)
    eq [ "a", 30; "a", 30 ]
        (result.Events |> List.choose (function
            | DamageResolved row when row.Context.Profile.Kind = PeriodicDamage -> Some(row.Context.SourceId, row.HpLost)
            | _ -> None))
    eq (2 - remaining) (result.Events |> List.sumBy (function StatusRemoved(_, "burn", _, Detonated) -> 1 | _ -> 0))
    eq 0I result.State.Random.DrawCount


[<Test>]
let allBuffTransferUsesEachTargetsEligibleInstancesWithoutRandomSelection () =
    let path = System.IO.Path.Combine(__SOURCE_DIRECTORY__, "fixtures", "c-buff-all.battle")
    let result = System.IO.File.ReadAllText path |> load |> ok |> Scenario.run |> ok
    let transfers =
        result.Events |> List.choose (function StatusRemoved(_, _, status, Transferred) -> Some status | _ -> None)
    eq [ "b", "first", "b", 2, Some 3; "b", "second", "b", 1, Some 4; "c", "third", "c", 1, None ]
        (transfers |> List.map (fun s -> s.HolderId, s.Definition.Id, s.SourceId, s.Stacks, s.RemainingTurns))
    for status in transfers do
        let removed =
            result.Events |> List.findIndex (function StatusRemoved(_, _, s, Transferred) when s = status -> true | _ -> false)
        eq (StatusApplied("a", status.Definition.Id, { status with HolderId = "a" })) result.Events[removed + 1]
    let units = result.State.Units
    eq ["locked"; "second"; "special"] (units["b"].Statuses |> Map.keys |> Seq.toList)
    eq (Rational.ofInt 4) transfers[1].Value
    eq (Rational.ofInt 9) units["b"].Statuses["second"].Head.Value
    eq ["first"] (units["c"].Statuses |> Map.keys |> Seq.toList)
    eq ["blocked"] (units["d"].Statuses |> Map.keys |> Seq.toList)
    eq [StatusEffect "blocked"]
        (result.Events |> List.choose (function
            | EffectApplicationChecked { Kind = kind; Result = RestrictedApplication(BuffApplicationBlocked NewBuff) } -> Some kind
            | _ -> None))
    eq 0I result.State.Random.DrawCount

let randomBuffTransferFixture = """
(status first (category buff) (duration owner_turn_end 3) (stacking add_stacks 3))
(status second (category buff) (duration owner_turn_end 4))
(status locked (category buff) (dispellable false))
(status special (category unique))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1)
    (effect give (each chosen (apply first 7) (apply first 7) (apply second 4) (apply locked) (apply special)))
    (effect take (targets chosen (steal_random_buffs 2)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 13) (max_turns 1) (fighter a caster red (gauge 100)) (fighter b dummy blue) (act a cast b))
"""

[<Test>]
let randomBuffTransferPreservesInstancesAndExcludesLockedAndUnique () =
    let run () = randomBuffTransferFixture |> load |> ok |> Scenario.run |> ok
    let result = run ()
    eq result (run ())
    let transfers = result.Events |> List.choose (function
        | StatusRemoved("b", id, status, Transferred) -> Some(id, status)
        | _ -> None)
    eq (set ["first"; "second"]) (transfers |> List.map fst |> Set.ofList)
    for id, previous in transfers do
        let applied =
            result.Events |> List.pick (function StatusApplied("a", actual, status) when actual = id -> Some status | _ -> None)
        eq { previous with HolderId = "a" } applied
    eq 2 (result.State.Units["a"].Statuses["first"].Head.Stacks)
    eq (set ["locked"; "special"]) (result.State.Units["b"].Statuses |> Map.keys |> Set.ofSeq)
    eq 1I result.State.Random.DrawCount


[<Test>]
let equipmentPassiveUsesEffectiveSourceAndTargetElements () =
    let source = """
(status fire-form (category unique) (element fire))
(status ward (category unique)
  (interceptor incoming 0 (scale 70%) (source_element fire) (target_element light)))
(unit caster (element water) (stats (speed 100) (max_hp 1000))
  (skill area (input_targets none)
    (effect change (targets self (apply fire-form)))
    (effect attack (targets enemies (damage 100)))))
(unit dummy (stats (speed 10) (max_hp 1000))
  (passive (equipment ward-gear manual) (trigger gear entered_battle owner 1 (targets self (apply ward))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1) (fighter a caster blue (gauge 100))
  (fighter manual dummy red (element light) (equipment ward-gear))
  (fighter assembled dummy red (element light) (equipment ward-gear) (stat_source assembled)
    (speed 10) (max_hp 1000) (attack 0) (defense 0) (effectiveness 0) (resilience 0)
    (critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%)
    (damage_reduction 0%) (critical_damage_reduction 0%))
  (fighter other dummy red (element dark) (equipment ward-gear))
  (fighter unequipped dummy red (element light)) (act a area))
"""
    let result = source |> load |> ok |> Scenario.run |> ok
    eq [930; 900; 900; 900]
        (["manual"; "assembled"; "other"; "unequipped"] |> List.map (fun id -> result.State.Units[id].Hp))


[<TestCase(false, 10)>]
[<TestCase(true, 15)>]
let dotFamilyAndSourceComposeForTicksAndDetonation aura otherBurn =
    let source = """
(status burn (category debuff) (stacking independent) (duration owner_turn_end 3)
  (periodic_damage fire owner_turn_end (fixed 10) 1000 dynamic once))
(status poison (category debuff) (duration owner_turn_end 3)
  (periodic_damage poison owner_turn_end (fixed 7) 1000 dynamic once))
(status amplify (category debuff)
  (interceptor incoming 0 (scale 150%) (dot_family fire) (source status_source)))
(unit caster (stats (speed 100) (max_hp 100))
  (skill cast (input_targets enemies 1) (effect burn (targets chosen (apply burn))))
  (skill blast (input_targets enemies 1)
    (effect grant (each chosen (apply burn) (apply poison) (apply amplify)))
    (effect count (each chosen (ap (dot_count target fire)) (ap (dot_count target fire actor))))
    (effect blast (targets chosen (explode_dot (family fire from actor) 1000 keep)))))
(unit dummy (stats (speed 80) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 2) (max_turns 3) (fighter a caster red (gauge 100)) (fighter c caster red (gauge 90))
  (fighter b dummy blue (gauge 80)) (act a cast b) (act c blast b) (act b wait))
"""
    let fixture =
        if aura then
            source.Replace("incoming 0", "enemy_incoming 0").Replace("source status_source", "source ally_of_holder")
                .Replace("(apply poison) (apply amplify)", "(apply poison)))(effect aura (targets self (apply amplify)")
        else source
    let result = fixture |> load |> ok |> Scenario.run |> ok
    eq (63 - otherBurn) result.State.Units["b"].Hp
    eq 3 result.State.Units["b"].ActionPoints
    let damage = result.Events |> List.choose (function
        | DamageResolved row -> Some(row.Context.SourceId, row.Context.Profile.DotFamily, row.HpLost)
        | _ -> None)
    eq ["c", Some "fire", 15; "a", Some "fire", otherBurn; "c", Some "fire", 15; "c", Some "poison", 7] damage

