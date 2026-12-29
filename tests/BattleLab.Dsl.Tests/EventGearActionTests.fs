module BattleLab.Dsl.EventGearActionTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Outerplane
open NUnit.Framework

let private definitions = """
(unit caster (stats (speed 100) (max_hp 20000) (attack 1000) (defense 1000)
                    (critical_rate 0.1) (critical_damage 1.5) (effectiveness 10000))
 (skill single (slot 1) (input_targets enemies 1) (skill_class attack)
   (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000))))
   (burst 1 1 0) (burst 2 2 0) (burst 3 3 0))
 (skill repeated (input_targets enemies 1)
   (effect first (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000))))
   (effect second (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill auto (input_targets none) (skill_class attack)
   (effect hit (targets (highest enemies speed) (damage 10))))
 (skill area (input_targets enemies 1) (damage_policy area allow_revival)
   (effect first (targets enemies (damage 10)))
   (effect second (targets enemies (damage 10))))
 (skill wait (input_targets none) (skill_class non_attack)))
(unit dummy (stats (speed 1) (max_hp 20000) (attack 1000) (defense 1000))
 (skill wait (slot 1) (input_targets none))
 (skill kill (input_targets enemies 1) (effect defeat (targets chosen (defeat fixture)))))
"""

let private gear id tier = $"(equipment (outerplane-weapon-{id} (breakthrough {tier})))"
let private compile seed turns equipment extraFighters actors =
    definitions + $"""
    (scenario (seed {seed}) (max_turns {turns})
      (fighter a caster blue (gauge 100) (ap 10) {equipment})
      {extraFighters} {actors})"""
    |> Dsl.load "event-weapon.battle" |> ok

let private checks status (result: ScenarioResult) =
    result.Events |> List.choose (function EffectApplicationChecked a when a.Kind = StatusEffect status -> Some a | _ -> None)
let private has id status (state:BattleState) = state.Units[id].Statuses.ContainsKey status
let private status id key (state:BattleState) = state.Units[id].Statuses[key].Head
let private stat actor key (result:ScenarioResult) = EffectiveStats.value result.State result.State.Units[actor] key

let private exact compiled skill burst targets metric =
    let policies = [{Scope=PolicyScope.Actor "a";Policy=ActionPolicy.Fixed {SkillId=skill;BurstLevel=burst;Targets=targets}}]
    let req =
        { Settings={SearchSettings.Default with Policies=policies}
          Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices)
          Limits={MaxDepth=1;MaxNodes=None};Budget={MaxAttempts=None;MaxSplits=None}
          Goal={Scope=EvaluationScope.Final;InWindow=(fun _ -> true);Predicate=(fun v -> metric v.State > 0m)}
          Constraints=[];Metric=(fun v -> metric v.State);RetainLeaves=false }
    (ExactAnalysis.run req compiled |> ok).Summary.Value

[<TestCase(630,"outerplane-critical-up")>]
[<TestCase(643,"outerplane-critical-up")>]
[<TestCase(634,"outerplane-critical-damage-up")>]
[<TestCase(636,"outerplane-attack-down")>]
[<TestCase(642,"outerplane-defense-down")>]
[<TestCase(631,"outerplane-bleed")>]
[<TestCase(632,"core-fusion-notia-poison")>]
[<TestCase(640,"sigma-shock")>]
let everyEventWeaponTierHasExactSourceProbabilityAndValidSlot id key =
    let self = List.contains id [630;643;634]
    let tiers =
        match id with
        | 634 -> [200;250;300;350;400]
        | 631 | 632 -> [350;437;525;612;700]
        | 640 -> [500;625;750;875;1000]
        | _ -> [150;187;225;262;300]
    let skill,burst,targets =
        if id = 630 || id = 643 then "wait",0,[]
        else "single",(if id=634 then 1 else 0),["b"]
    for tier, amount in List.indexed tiers do
        eq true (NormalEquipmentPassives.Supports("weapon",id,System.Nullable tier))
        eq false (NormalEquipmentPassives.Supports("accessory",id,System.Nullable tier))
        let compiled = compile 7 1 (gear id tier) "(fighter b dummy red)" ""
        let target = if self then "a" else "b"
        let metric state = if has target key state then 1m else 0m
        let summary = exact compiled skill burst targets metric
        eq (Rational.ofDecimal(decimal amount / 1000m)) summary.Success
        eq (Rational.ofInt 1) summary.Total
        let bare = compile 7 1 "" "(fighter b dummy red)" ""
        eq (Rational.ofInt 0) (exact bare skill burst targets metric).Success

[<TestCase(630,"outerplane-critical-up",0)>]
[<TestCase(643,"outerplane-critical-up",0)>]
[<TestCase(634,"outerplane-critical-damage-up",1)>]
[<TestCase(634,"outerplane-critical-damage-up",2)>]
[<TestCase(634,"outerplane-critical-damage-up",3)>]
let selfBuffIsAfterActionAndNotRetroactive id key burst =
    let action = if burst=0 then "(act a repeated b)" else $"(act a single (burst {burst}) b)"
    let run seed = compile seed 1 (gear id 4) "(fighter b dummy red)" action |> Scenario.run |> ok
    let result = [0..50] |> Seq.map run |> Seq.find(fun r -> has "a" key r.State)
    let proc = result.Events |> List.findIndex(function StatusApplied("a",name,_) when name=key -> true | _ -> false)
    let contacts = result.Events |> List.indexed |> List.choose(function i,DamageResolved _ -> Some i | _ -> None)
    eq true (proc > List.last contacts)
    eq (Some 1) (status "a" key result.State).RemainingTurns
    eq (if id=634 then Rational.ofInt 2 else Rational.ofDecimal 0.6m)
       (stat "a" (if id=634 then CriticalDamageStat else CriticalRateStat) result)
    if id=634 then
        let wrong = compile 7 1 (gear id 4) "(fighter b dummy red)" "(act a single b)" |> Scenario.run |> ok
        eq false (has "a" key wrong.State)

[<TestCase(636,"outerplane-attack-down",true)>]
[<TestCase(642,"outerplane-defense-down",false)>]
let attackDebuffsResolveAtBoundaryPerActualRecipient id key before =
    let fields = "(fighter b dummy red) (fighter c dummy red (immunity debuff)) (fighter d dummy red)"
    let run seed = compile seed 1 (gear id 4) fields "(act a area b)" |> Scenario.run |> ok
    let result = [0..60] |> Seq.map run |> Seq.find(fun r -> has "b" key r.State && has "d" key r.State)
    eq ["b";"c";"d"] (checks key result |> List.map _.TargetId)
    eq ImmuneApplication ((checks key result |> List.item 1).Result)
    eq false (has "c" key result.State)
    eq (Some 1) (status "b" key result.State).RemainingTurns
    eq (Rational.ofInt(if before then 700 else 500)) (stat "b" (if before then AttackStat else DefenseStat) result)
    let indices = result.Events |> List.indexed
    let hitIndices = indices |> List.choose(function i,DamageResolved _ -> Some i | _ -> None)
    let applies = indices |> List.choose(function i,EffectApplicationChecked row when row.Kind=StatusEffect key -> Some i | _ -> None)
    eq true (if before then List.max applies < List.min hitIndices else List.min applies > List.max hitIndices)
    let auto = compile 7 1 (gear id 4) fields "(act a auto)" |> Scenario.run |> ok
    eq ["b"] (checks key auto |> List.map _.TargetId)
    let support = compile 7 1 (gear id 4) fields "(act a wait)" |> Scenario.run |> ok
    eq [] (checks key support)
    let compiled = compile 7 1 (gear id 4) "(fighter b dummy red) (fighter c dummy red)" ""
    let n state = ["b";"c"] |> List.filter(fun u -> has u key state) |> List.length |> decimal
    eq [(0m,Rational.ofDecimal 0.49m);(1m,Rational.ofDecimal 0.42m);(2m,Rational.ofDecimal 0.09m)]
       (exact compiled "area" 0 ["b"] n).Distribution

[<TestCase(631,"outerplane-bleed")>]
[<TestCase(632,"core-fusion-notia-poison")>]
let randomDotSelectsOneLivingEnemyNotOnePerClipAndIncludesNonAttackedEnemy id key =
    let fields = "(fighter b dummy red) (fighter c dummy red)"
    let runs = [0..30] |> List.map(fun seed -> compile seed 1 (gear id 4) fields "(act a repeated b)" |> Scenario.run |> ok)
    for result in runs do
        eq 1 (checks key result).Length
        let index = result.Events |> List.findIndex(function EffectApplicationChecked row when row.Kind=StatusEffect key -> true | _ -> false)
        let lastHit = result.Events |> List.findIndexBack(function DamageResolved _ -> true | _ -> false)
        eq true (index > lastHit)
    eq (set ["b";"c"]) (runs |> List.collect(checks key) |> List.map _.TargetId |> set)
    let compiled = compile 7 1 (gear id 4) fields ""
    let metric state = ["b";"c"] |> List.filter(fun u -> has u key state) |> List.length |> decimal
    eq [(0m,Rational.ofDecimal 0.3m);(1m,Rational.ofDecimal 0.7m)] (exact compiled "area" 0 ["b"] metric).Distribution
    let immune = compile 7 1 (gear id 4) "(fighter b dummy red (immunity debuff))" "(act a repeated b)" |> Scenario.run |> ok
    eq [ImmuneApplication] (checks key immune |> List.map _.Result)
    let support = compile 7 1 (gear id 4) fields "(act a wait)" |> Scenario.run |> ok
    eq [] (checks key support)

[<Test>]
let lightningUsesActualSingleEnemyAndDoesNotStunOrAcceptArea () =
    let fields = "(fighter b dummy red) (fighter c dummy red)"
    let result = compile 7 1 (gear 640 4) fields "(act a repeated b)" |> Scenario.run |> ok
    eq ["b"] (checks "sigma-shock" result |> List.map _.TargetId)
    let instance = status "b" "sigma-shock" result.State
    eq "a" instance.SourceId
    eq (Some 2) instance.RemainingTurns
    eq false (has "b" "outerplane-stun" result.State)
    let auto = compile 7 1 (gear 640 4) fields "(act a auto)" |> Scenario.run |> ok
    eq ["b"] (checks "sigma-shock" auto |> List.map _.TargetId)
    let oneSurvivor = compile 7 1 (gear 640 4) "(fighter b dummy red)" "(act a area b)" |> Scenario.run |> ok
    eq [] (checks "sigma-shock" oneSurvivor)
    let immune = compile 7 1 (gear 640 4) "(fighter b dummy red (immunity debuff))" "(act a single b)" |> Scenario.run |> ok
    eq [ImmuneApplication] (checks "sigma-shock" immune |> List.map _.Result)
    let resisted = compile 7 1 (gear 640 4) "(fighter b dummy red (resilience 1000000))" "(act a single b)" |> Scenario.run |> ok
    eq false (has "b" "sigma-shock" resisted.State)

[<TestCase(631,"outerplane-bleed","bleed",725,1)>]
[<TestCase(632,"core-fusion-notia-poison","poison",755,1)>]
[<TestCase(640,"sigma-shock","lightning",685,2)>]
let dotTicksFromCasterAttackExpiresAndClearsOnSourceDeath id key family damage turns =
    let fields = "(fighter ally dummy blue) (fighter b dummy red (gauge 100) (speed 99))"
    let find actions limit =
        [0..40] |> Seq.map(fun seed -> compile seed limit (gear id 4) fields actions |> Scenario.run |> ok)
        |> Seq.find(fun r -> checks key r |> List.exists(fun c -> c.Result=PassedApplication))
    let result = find "(act a single b) (act b wait)" 2
    let ticks = result.Events |> List.choose(function DamageResolved row when row.Context.Profile.DotFamily=Some family -> Some row | _ -> None)
    eq 1 ticks.Length
    eq "a" ticks.Head.Context.SourceId
    eq "b" ticks.Head.Context.TargetId
    eq damage ticks.Head.HpLost
    if turns=1 then eq false (has "b" key result.State)
    else eq (Some 1) (status "b" key result.State).RemainingTurns
    // Pure ordinary poison has no additional AG stat modifier.
    if id=632 then eq (Rational.ofInt 1) (stat "b" GaugeGainRateStat result)
    let killed = find "(act a single b) (act b kill a)" 2
    eq true killed.State.Units["a"].IsDead
    eq false (has "b" key killed.State)

[<TestCase(636,"outerplane-attack-down","chain","ChainMember")>]
[<TestCase(642,"outerplane-defense-down","chain","ChainMember")>]
[<TestCase(636,"outerplane-attack-down","dual","Assist")>]
[<TestCase(642,"outerplane-defense-down","dual","Assist")>]
let targetDebuffWeaponsExcludeChainAndDualCalls id key skill kind =
    let equipment = gear id 4
    let source = $"""
      (unit attacker (stats (speed 100) (max_hp 2000))
       (skill chain (input_targets enemies 1) (chain_cost 10)
        (effect hit (targets chosen (damage 10)))
        (effect join (targets other_allies (chain_member joined))))
       (skill dual (input_targets enemies 1)
        (effect hit (targets chosen (damage 10)))
        (effect join (targets other_allies (assist)))))
      (unit partner (stats (speed 1) (max_hp 2000))
       (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 10))))
       (skill joined (selectable false) (input_targets enemies 1) (effect hit (targets chosen (damage 10)))))
      (unit dummy (stats (max_hp 2000) (speed 1)) (skill wait))
      (scenario (seed 7) (max_turns 1) (team_cp blue 10)
       (fighter a attacker blue (gauge 100) (effectiveness 500) {equipment})
       (fighter p partner blue (effectiveness 500) {equipment})
       (fighter b dummy red) (act a {skill} b))"""
    let result = Dsl.load "event-automatic.battle" source |> ok |> Scenario.run |> ok
    eq true (result.Events |> List.exists(function SkillUsed trace -> trace.Action.ActorId="p" && string trace.Action.Kind=kind | _ -> false))
    eq (if skill="chain" then 0 else 1) (checks key result).Length

[<TestCase(631,"outerplane-bleed")>]
[<TestCase(632,"core-fusion-notia-poison")>]
[<TestCase(640,"sigma-shock")>]
let ordinaryDotFallbackMatchesRegisteredContentAndExplicitDefinitionWins id key =
    let equipment = gear id 4
    let source = definitions + $"""
      (scenario (seed 7) (max_turns 1)
        (fighter a caster blue (gauge 100) {equipment})
        (fighter b dummy red) (act a repeated b))"""
    let path = System.IO.Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane/statuses",key+".battle")
    let explicit = System.IO.File.ReadAllText path
    let fallback = Dsl.load "fallback.battle" source |> ok
    let authored = Dsl.loadMany [path,explicit;"fallback.battle",source] |> ok
    let definitionsFor (compiled:Scenario) = compiled.Statuses |> List.filter(fun item->item.Policy.Id=key)
    eq 1 (definitionsFor fallback).Length
    eq (definitionsFor fallback) (definitionsFor authored)
    eq (Scenario.run fallback |> ok).Events (Scenario.run authored |> ok).Events
    let replaced = Dsl.loadMany ["custom.battle",$"(status {key} (category debuff) (duration owner_turn_end 4))";"fallback.battle",source] |> ok
    eq 1 (definitionsFor replaced).Length
    eq false ((definitionsFor fallback) = (definitionsFor replaced))
