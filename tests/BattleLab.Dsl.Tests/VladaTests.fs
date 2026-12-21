module BattleLab.Dsl.VladaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")

let private docs =
    ["units"; "statuses"]
    |> List.collect (fun name -> Directory.GetFiles(Path.Combine(root, name), "*.battle") |> Array.sort |> Array.toList)
    |> List.map (fun path -> path, File.ReadAllText path)

let private ok = function Ok value -> value | Error error -> failwithf "Expected success, got %A" error
let private load source = BattleLab.Dsl.ChainPackFixtures.load (docs @ ["vlada-test.battle", source]) |> ok
let private batch source = load source |> Scenario.run |> ok
let private skillIds events = events |> List.choose (function SkillUsed trace -> Some trace.Action.Choice.SkillId | _ -> None)
let private contacts events =
    events |> List.choose (function
        | UnquantifiedAttackHit(trace, target, suppressed) -> Some(trace.Action.Choice.SkillId, target, suppressed)
        | PolicyAttackContact(trace, target, _, _, policy) ->
            let suppressed = policy.SuppressedResponses = Set.ofList [ SuppressCounter; SuppressRevenge; SuppressSwiftResponse ]
            Some(trace.Action.Choice.SkillId, target, suppressed)
        | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind ->
            let suppressed = row.Context.Profile.Policy.SuppressedResponses = Set.ofList [ SuppressCounter; SuppressRevenge; SuppressSwiftResponse ]
            row.Context.Origin |> Option.map (fun trace -> trace.Action.Choice.SkillId, row.Context.TargetId, suppressed)
        | _ -> None)

let private applications kind events =
    events |> List.choose (function EffectApplicationChecked check when check.Kind = kind -> Some check | _ -> None)

let private punishment = "demiurge-vlada-destroyers-punishment"

let private defender = """
 (unit defender (stats (speed 1) (max_hp 1000)) (element light) (ultimate ultimate)
   (skill ultimate (input_targets none))
   (skill other (input_targets none))
   (passive (trigger prep entered_battle owner 1
     (each self (set_cooldown ultimate 2) (set_cooldown other 2)))))
 """


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/demiurge-vlada.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(0, 1, 50, 2)>]
[<TestCase(2, 1, 50, 3)>]
[<TestCase(2, 2, 50, 3)>]
[<TestCase(0, 3, 75, 2)>]
[<TestCase(2, 3, 75, 3)>]
[<TestCase(2, 4, 75, 3)>]
[<TestCase(0, 5, 100, 3)>]
let singleCannonChangesOnlyTheDeclaredUltimate seed level (probability: int) expected =
    let result = batch (defender + $"""
      (scenario (seed {seed}) (max_turns 1)
        (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%%) (gauge 100) (levels (twin-mega-cannon {level})))
        (fighter enemy defender red)
        (act vlada twin-mega-cannon enemy))
      """)
    eq [ "twin-mega-cannon", "enemy", false ] (contacts result.Events)
    eq [Some(Rational.ofDecimal (decimal probability / 100m))]
       (applications CooldownIncrease result.Events |> List.map _.ActivationRate)
    eq (Map ["ultimate", expected; "other", 2]) result.State.Units["enemy"].Cooldowns

[<TestCase(1, 50, 0)>]
[<TestCase(2, 75, 20)>]
[<TestCase(3, 100, 20)>]
let burstConsumesSelectedCostAndOnlyTierThreeQueuesAnAreaFollowUp stage cost gauge =
    let targets = if stage = 3 then "" else "enemy"
    let result = batch (defender + $"""
      (scenario (seed 1) (max_turns 1)
        (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%%) (gauge 100) (ap 100) (growth 5)
          (levels (twin-mega-cannon 5)))
        (fighter enemy defender red)
        (act vlada twin-mega-cannon (burst {stage}) {targets}))
      """)
    let vlada = result.State.Units["vlada"]
    eq (150 - cost) vlada.ActionPoints
    eq (Rational.ofInt gauge) vlada.Gauge
    eq (Some 2) (result.State.Units["enemy"].Statuses["outerplane-defense-down"].Head.RemainingTurns)
    eq (if stage = 3 then ["twin-mega-cannon"; "crush-gear"] else ["twin-mega-cannon"]) (skillIds result.Events)

let private buffedOpponent = """
 (status locked-buff (category buff) (dispellable false))
 (unit defender (stats (speed 1) (max_hp 1000))
   (skill wait (input_targets none))
   (passive (trigger prep entered_battle owner 1
     (each self (apply outerplane-immortality) (apply outerplane-invincibility)
                (apply outerplane-ether-boost) (apply outerplane-defense-down) (apply locked-buff))))
   (passive (trigger retaliate attack_contact enemy unlimited (target owner) (kind counter)
     (when (event_skill crush-gear)) (targets self (ap 1))))
   (passive (trigger avenge attack_contact enemy unlimited (kind revenge)
     (when (event_skill crush-gear)) (targets self (ap 2))))
   (passive (trigger respond attack_contact enemy unlimited (kind swift_response)
     (when (event_skill crush-gear)) (targets self (ap 4))))
   (passive (trigger unrelated attack_contact enemy unlimited
     (when (event_skill crush-gear)) (targets self (ap 8)))))
 """

[<TestCase(false)>]
[<TestCase(true)>]
let destructionDispelControlsRaptorAndRunsBeforeContact resists =
    let resilience = if resists then 100000 else 0
    let result = batch (buffedOpponent + $"""
      (scenario (seed 0) (max_turns 1)
        (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%%) (gauge 100)
          (levels (destruction-blade 5) (crush-gear 5)))
        (fighter enemy defender red (resilience {resilience}))
        (act vlada destruction-blade))
      """)
    let vlada = result.State.Units["vlada"]
    let enemy = result.State.Units["enemy"]
    eq (not resists) (vlada.Statuses.ContainsKey punishment)
    if not resists then eq (Some 2) vlada.Statuses[punishment].Head.RemainingTurns
    eq [ "destruction-blade", "enemy", false; "crush-gear", "enemy", not resists ] (contacts result.Events)
    eq (if resists then 3 else 2) vlada.Cooldowns["destruction-blade"]
    eq (if resists then 15 else 8) enemy.ActionPoints
    eq true (enemy.Statuses.ContainsKey "outerplane-ether-boost")
    eq true (enemy.Statuses.ContainsKey "outerplane-defense-down")
    eq true (enemy.Statuses.ContainsKey "locked-buff")
    let beforeContact = result.Events |> List.takeWhile (function DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> false | _ -> true)
    for id in ["outerplane-immortality"; "outerplane-invincibility"] do
        let removed = beforeContact |> List.exists (function StatusRemoved("enemy", status, _, Dispelled) -> status = id | _ -> false)
        eq (not resists) removed
        eq resists (enemy.Statuses.ContainsKey id)
    eq (if resists then ResistedApplication else PassedApplication) (applications BuffDispel result.Events).Head.Result
    if not resists then
        let index predicate = result.Events |> List.findIndex predicate
        let blade = index (function DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> row.Context.Origin |> Option.exists (fun trace -> trace.Action.Choice.SkillId = "destruction-blade") | _ -> false)
        let healBlock = index (function StatusApplied("enemy", "outerplane-heal-block", _) -> true | _ -> false)
        let raptor = index (function SkillUsed trace -> trace.Action.Choice.SkillId = "crush-gear" | _ -> false)
        eq true (blade < healBlock && healBlock < raptor)

[<TestCase(1, 70, 4)>]
[<TestCase(2, 70, 4)>]
[<TestCase(3, 80, 3)>]
[<TestCase(4, 80, 3)>]
[<TestCase(5, 100, 3)>]
let destructionChecksBothProbabilitiesButEmptyDispelGrantsNothing level probability cooldown =
    let result = batch (defender + $"""
      (scenario (seed 2) (max_turns 1)
        (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%%) (gauge 100) (levels (destruction-blade {level})))
        (fighter enemy defender red)
        (act vlada destruction-blade))
      """)
    let vlada = result.State.Units["vlada"]
    eq false (vlada.Statuses.ContainsKey punishment)
    eq cooldown vlada.Cooldowns["destruction-blade"]
    eq ["destruction-blade"; "crush-gear"] (skillIds result.Events)
    for kind in [BuffDispel; StatusEffect "outerplane-heal-block"] do
        eq (Some(Rational.ofDecimal (decimal probability / 100m)))
           (applications kind result.Events).Head.ActivationRate

[<TestCase(1, 1)>]
[<TestCase(4, 2)>]
[<TestCase(5, 3)>]
let raptorCooldownIsSharedAcrossOriginsAndRaptorIsNotSelectable level expected =
    let scenario = load (defender + $"""
      (scenario (seed 0) (max_turns 3)
        (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%%) (gauge 100) (ap 200) (growth 5) (levels (crush-gear {level})))
        (fighter enemy defender red)
        (act vlada destruction-blade)
        (act vlada twin-mega-cannon (burst 3))
        (act vlada twin-mega-cannon (burst 3)))
      """)
    let simulation = Scenario.prepare scenario |> ok
    match Scenario.advance simulation |> ok with
    | InputRequired decision -> eq false (decision.Action.SkillIds |> List.contains "crush-gear")
    | other -> failwithf "Expected an input decision, got %A" other
    let result = Scenario.run scenario |> ok
    eq expected (skillIds result.Events |> List.filter ((=) "crush-gear") |> List.length)
    eq 3L result.State.Units["vlada"].TurnsConsumed

[<Test>]
let punishmentProtectsRaptorThroughTwoSubsequentHolderTurns () =
    let result = batch (buffedOpponent + """
      (scenario (seed 0) (max_turns 4)
        (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%) (gauge 100) (ap 250) (growth 5)
          (levels (destruction-blade 5) (crush-gear 5)))
        (fighter enemy defender red (max_hp 10000))
        (act vlada destruction-blade)
        (act vlada twin-mega-cannon (burst 3))
        (act vlada twin-mega-cannon (burst 3))
        (act vlada twin-mega-cannon (burst 3)))
      """)
    eq [true; true; true; false]
       (contacts result.Events |> List.choose (function "crush-gear", _, suppressed -> Some suppressed | _ -> None))
    eq false (result.State.Units["vlada"].Statuses.ContainsKey punishment)

[<TestCase(1, 75, 82, 0)>]
[<TestCase(2, 85, 93, 1)>]
[<TestCase(3, 95, 104, 1)>]
[<TestCase(4, 95, 104, 1)>]
[<TestCase(5, 110, 121, 1)>]
let raptorDealsPublishedDamageWithAndWithoutPunishment level normalDamage protectedDamage wg =
    for active, expected in [false, normalDamage; true, protectedDamage] do
        let grant =
            if active then
                "(passive (trigger prep entered_battle owner 1 (targets enemies (apply demiurge-vlada-destroyers-punishment))))"
            else ""
        let result = batch $"""
          (unit target (stats (speed 1) (max_hp 10000)) (element dark) (skill wait (input_targets none)) {grant})
          (scenario (seed 89) (max_turns 1)
            (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100)
              (levels (destruction-blade 1) (crush-gear {level})))
            (fighter e1 target red (weakness_gauge 10))
            (fighter e2 target red (weakness_gauge 10))
            (act vlada destruction-blade))
          """
        let damage skill =
            result.Events |> List.choose (function
                | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun origin -> origin.Action.Choice.SkillId = skill) -> Some hit
                | _ -> None)
        let hits = damage "crush-gear"
        eq ["e1"; "e2"] (hits |> List.map (fun hit -> hit.TargetId) |> List.sort)
        for hit in hits do
            let context = hit.Result.Context
            let mask = if active then Set.ofList [ SuppressCounter; SuppressRevenge; SuppressSwiftResponse ] else Set.empty
            eq expected context.Requested
            eq expected hit.HpLost
            eq (Some 10L) hit.ClipLandedHits
            eq mask context.Profile.Policy.SuppressedResponses
            eq true context.Profile.Policy.IsArea
            let s3 = damage "destruction-blade" |> List.find (fun s3Hit -> s3Hit.TargetId = hit.TargetId)
            eq (10000 - s3.HpLost - expected) result.State.Units[hit.TargetId].Hp
        let raptorAction = result.Events |> List.pick (function
            | SkillUsed trace when trace.Action.Choice.SkillId = "crush-gear" -> Some trace.Id
            | _ -> None)
        let wgEvents =
            result.Events |> List.choose (function
                | WeaknessGaugeChanged(id, before, after, Some action) when action = raptorAction -> Some(id, before - after)
                | _ -> None)
        eq (if wg = 0 then [] else ["e1", wg; "e2", wg]) (List.sort wgEvents)

[<TestCase(4, 220, 100)>]
[<TestCase(6, 240, 130)>]
let entryKeepsDisplayedAttackAndAppliesGrowthToOtherAllies growth attack speed =
    let result = batch (defender + $"""
      (scenario (seed 1) (max_turns 0)
        (fighter vlada demiurge-vlada blue (growth {growth}) (speed 100))
        (fighter ally defender blue (attack 200))
        (fighter enemy defender red))
      """)
    let stat id key = EffectiveStats.value result.State result.State.Units[id] key
    eq 50 result.State.Units["vlada"].ActionPoints
    eq (Rational.ofInt 2518) (stat "vlada" AttackStat)
    eq (Rational.ofInt attack) (stat "ally" AttackStat)
    eq (Rational.ofInt speed) (stat "vlada" SpeedStat)

[<TestCase("light", 0, 220, 220)>]
[<TestCase("light", 1, 315, 220)>]
[<TestCase("dark", 1, 285, 190)>]
let plusTenEffectivenessIsScopedToBurstApplicationChecks (element: string) (burst: int) effectiveness nextEffectiveness =
    let tier = if burst = 0 then "" else "(burst 1)"
    let result = batch (defender + $"""
      (scenario (seed 0) (max_turns 2)
        (fighter vlada demiurge-vlada blue (attack 100) (critical_rate 0%%) (gauge 100) (ap 50) (growth 3)
          (equipment demiurge-vlada-ee-plus10) (levels (twin-mega-cannon 5)))
        (fighter enemy defender red (element {element}))
        (act vlada twin-mega-cannon {tier} enemy)
        (act vlada twin-mega-cannon enemy))
      """)
    eq [Some(Rational.ofInt effectiveness); Some(Rational.ofInt nextEffectiveness)]
       (applications CooldownIncrease result.Events |> List.map _.Effectiveness)
    eq (Rational.ofInt 190) (EffectiveStats.value result.State result.State.Units["vlada"] EffectivenessStat)

[<Test>]
let healBlockStopsDeltasHealingButKeepsItsGaugeEffect () =
    let result = batch """
      (scenario (seed 0) (max_turns 2)
        (fighter vlada demiurge-vlada blue (growth 5) (attack 100) (critical_rate 0%) (gauge 101) (levels (destruction-blade 5)))
        (fighter delta demiurge-delta red (growth 3) (gauge 100) (hp 1000) (resilience 0)
           (levels (code-purifier 5)))
        (act vlada destruction-blade)
        (act delta code-purifier vlada))
      """
    let delta = result.State.Units["delta"]
    let incoming = result.Events |> List.sumBy (function DamageResolved row when row.Context.TargetId = "delta" -> row.HpLost | _ -> 0)
    eq true (incoming > 0)
    eq (1000 - incoming) delta.Hp
    eq (Rational.ofInt 10) delta.Gauge
    eq (Some 1) delta.Statuses["outerplane-heal-block"].Head.RemainingTurns

[<TestCase("demiurge-luna", "(act enemy heavens-fall vlada)", "enemy", 10)>]
[<TestCase("demiurge-delta", "(act enemy code-icarus ally)", "ally", 20)>]
[<TestCase("mystic-sage-ame", "(act enemy time-of-enlightenment)", "ally", 5)>]
let enemyGaugeGainEffectsAreHalved (unitId: string) (action: string) target (gain: int) =
    let result = batch (defender + $"""
      (scenario (seed 1) (max_turns 1)
        (fighter vlada demiurge-vlada blue (growth 5))
        (fighter enemy {unitId} red (growth 3) (gauge 100))
        (fighter ally defender red (gauge 27))
        {action})
      """)
    let initial = if target = "enemy" then 0m else 27m
    eq (Rational.ofDecimal (initial + decimal gain)) result.State.Units[target].Gauge

[<TestCase(4, false)>]
[<TestCase(5, true)>]
let etherBoostChangesCostButPreservesVladaGrowthUnlocks growth hasTierThree =
    let scenario = load (defender + $"""
      (scenario (seed 0) (max_turns 2)
        (fighter delta demiurge-delta blue (growth 3) (gauge 101))
        (fighter vlada demiurge-vlada blue (growth {growth}) (gauge 100))
        (fighter enemy defender red))
      """)
    let decision simulation =
        match Scenario.advance simulation |> ok with
        | InputRequired current -> current
        | other -> failwithf "Expected an input decision, got %A" other
    let delta = Scenario.prepare scenario |> ok |> decision
    match Scenario.submit { SkillId = "code-reverse"; BurstLevel = 0; Targets = [] } delta |> ok with
    | TurnAdvanced(next, _) ->
        let current = decision next
        let options = current.Options |> List.filter (fun skill -> skill.SkillId = "twin-mega-cannon" && skill.Available)
        eq (if hasTierThree then [0; 1; 2; 3] else [0; 1; 2]) (options |> List.map _.BurstLevel)
        eq true (options |> List.forall (fun option -> option.ApCost = 0))
    | other -> failwithf "Expected a finished turn, got %A" other

[<Test>]
let registeredFourUnitScenarioExercisesEtherBurstAndProtectedRaptor () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/vlada-delta-ame-luna.battle")) |> batch
    eq ["code-reverse"; "twin-mega-cannon"; "crush-gear"; "destruction-blade"; "crush-gear"] (skillIds result.Events)
    eq 50 result.State.Units["vlada"].ActionPoints
    eq ["luna"; "ame"] (contacts result.Events |> List.choose (function "crush-gear", target, true -> Some target | _ -> None))
    eq (Rational.ofDecimal 0.8m) result.State.Units["luna"].Gauge
    eq ["twin-mega-cannon", 32; "crush-gear", 21; "destruction-blade", 36; "crush-gear", 23]
        (result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = "luna" && row.Context.Basis = StatFormula ->
                Some(row.Context.Origin.Value.Action.Choice.SkillId, row.HpLost)
            | _ -> None))
    eq 7485 result.State.Units["luna"].Hp

[<TestCase(1,0,100)>]
[<TestCase(2,0,110)>]
[<TestCase(3,0,110)>]
[<TestCase(4,0,110)>]
[<TestCase(5,0,120)>]
[<TestCase(1,1,130)>]
[<TestCase(5,1,156)>]
[<TestCase(1,2,150)>]
[<TestCase(5,2,180)>]
[<TestCase(1,3,202)>]
[<TestCase(5,3,232)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (true && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-vlada blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (twin-mega-cannon {level})))
      (fighter enemy coefficient-dummy red )
       (act actor twin-mega-cannon {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "twin-mega-cannon")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,75)>]
[<TestCase(2,0,85)>]
[<TestCase(3,0,95)>]
[<TestCase(4,0,95)>]
[<TestCase(5,0,110)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-vlada blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (crush-gear {level})))
      (fighter enemy coefficient-dummy red )
       (act actor destruction-blade))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "crush-gear")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,152)>]
[<TestCase(2,0,168)>]
[<TestCase(3,0,168)>]
[<TestCase(4,0,184)>]
[<TestCase(5,0,216)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-vlada blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (destruction-blade {level})))
      (fighter enemy coefficient-dummy red )
       (act actor destruction-blade {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "destruction-blade")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase("", false, 100)>]
[<TestCase("", true, 150)>]
[<TestCase("(equipment demiurge-vlada-ee)", false, 120)>]
[<TestCase("(equipment demiurge-vlada-ee-plus10)", true, 170)>]
[<TestCase("(equipment demiurge-vlada-ee demiurge-vlada-ee-plus10)", true, 170)>]
let bossAndEquipmentHpDamageAreIndependent equipment boss expected =
    let tags = if boss then "(combat_tags boss)" else ""
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (element dark) {tags} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v demiurge-vlada blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) {equipment})
      (fighter e foe red)
      (act v twin-mega-cannon e))
    """
    eq expected (10000-result.State.Units["e"].Hp)

[<Test>]
let destructionDispelBypassesImmunityButHealBlockDoesNot () =
    let result = runCoefficient """
    (status boon (category buff))
    (status purge-guard (category buff) (dispellable false) (immunity buff_dispel))
    (unit foe (stats (speed 1) (max_hp 10000)) (element dark)
      (skill wait (input_targets none))
      (passive (trigger start entered_battle owner 1 (each self (apply boon) (apply purge-guard)))))
    (scenario (seed 17) (max_turns 1)
      (fighter v demiurge-vlada blue (effectiveness 9999) (attack 100) (gauge 100) (levels (destruction-blade 5)))
      (fighter e foe red (immunity outerplane-heal-block))
      (act v destruction-blade))
    """
    eq false (Map.containsKey "boon" result.State.Units["e"].Statuses)
    eq false (Map.containsKey "outerplane-heal-block" result.State.Units["e"].Statuses)

[<TestCase(1)>]
[<TestCase(2)>]
[<TestCase(3)>]
[<TestCase(4)>]
[<TestCase(5)>]
let fiveStarBossPenetrationIsS3Only (level: int) =
    let run growth penetration statSource action =
        let stats =
            if statSource = "assembled" then
                "(stat_source assembled) (speed 162) (max_hp 6526) (defense 1382) (effectiveness 190) (resilience 144) (critical_damage 180%) (damage_reduction 2.4%) (critical_damage_reduction 0%)"
            else ""
        runCoefficient $"""
    (unit ordinary (stats (speed 1) (max_hp 10000) (defense 1000)) (element dark) (skill wait (input_targets none)))
    (unit tagged (stats (speed 1) (max_hp 10000) (defense 1000)) (element dark) (combat_tags boss) (skill wait (input_targets none)))
    (scenario (seed 31) (max_turns 1)
      (fighter v demiurge-vlada blue (attack 1000) (growth {growth}) (penetration {penetration}%%)
        (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (ap 200) {stats}
        (levels (destruction-blade {level})))
      (fighter e tagged red)
      (fighter n ordinary red)
      (act v {action}))
    """
    let losses skill result =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind
                && (row.Context.Origin |> Option.exists (fun trace -> trace.Action.Choice.SkillId = skill)) ->
                Some(row.Context.TargetId, row.HpLost)
            | _ -> None) |> Map.ofList
    let below = run 4 0 "manual" "destruction-blade"
    let control = run 4 30 "manual" "destruction-blade"
    let expectedBoss = (losses "destruction-blade" control)["e"]
    let before = losses "destruction-blade" below
    Assert.That(expectedBoss, Is.GreaterThan(before["e"]))
    for growth, source in [5, "manual"; 6, "manual"; 5, "assembled"] do
        let after = run growth 0 source "destruction-blade"
        eq (before |> Map.add "e" expectedBoss) (losses "destruction-blade" after)
        eq (losses "crush-gear" below) (losses "crush-gear" after)
        eq false (after.State.Units["v"].Statuses |> Map.containsKey "demiurge-vlada-growth-boss-pierce")
    let burstLosses penetration =
        run 5 penetration "manual" "twin-mega-cannon (burst 3)" |> losses "twin-mega-cannon"
    // Native formula: dark vs dark, no crit, 1000 ATK, 1000 DEF,
    // 1350‰ × [50‰ × 6, 200‰ × 1, 100‰ × 5], additive rate 2000‰ vs boss.
    // With 0% penetration the formula halves the defense-adjusted value;
    // the clip-wide correction restores the 3 HP lost to individual hit rounding.
    eq 1350 (burstLosses 0).["e"]
    Assert.That((burstLosses 30).["e"], Is.GreaterThan((burstLosses 0).["e"]))

[<TestCase(1, 0)>]
[<TestCase(2, 1)>]
[<TestCase(4, 2)>]
[<TestCase(5, 3)>]
let existingPunishmentAmplifiesSelectedS1 (level: int) (burst: int) =
    let run active damageIncrease =
        let setup =
            if active then "(passive (trigger prepare entered_battle owner 1 (targets enemies (apply demiurge-vlada-destroyers-punishment))))"
            else ""
        let action = if burst = 0 then "e" elif burst = 3 then "(burst 3)" else $"(burst {burst}) e"
        runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (element dark) {setup} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v demiurge-vlada blue (attack 1000) (growth 5) (critical_rate 0%%) (damage_increase {damageIncrease}%%)
        (gauge 100) (ap 200) (levels (twin-mega-cannon {level})))
      (fighter e foe red)
      (act v twin-mega-cannon {action}))
    """
        |> fun result ->
            result.Events |> List.choose (function
                | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind
                    && (row.Context.Origin |> Option.exists (fun trace -> trace.Action.Choice.SkillId = "twin-mega-cannon")) ->
                    Some row.HpLost
                | _ -> None) |> List.sum
    let baseline = run false 0
    let reference = run false 10
    Assert.That(reference, Is.GreaterThan(baseline))
    eq reference (run true 0)
