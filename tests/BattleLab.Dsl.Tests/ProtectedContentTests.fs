module BattleLab.Dsl.ProtectedContentTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private load path = path, File.ReadAllText path
let private statuses =
    lazy (Directory.EnumerateFiles(Path.Combine(root,"statuses"), "*.battle") |> Seq.map load |> Seq.toList)
let private foe = """
(unit observer (stats (speed 1) (max_hp 90000))
  (skill wait (input_targets none))
  (innate_immunity monad-iota-golden-curse)
  (passive (trigger area attack_hit enemy (per_action 1) (target owner) (when (event_area)) (targets self (ap 8))))
  (passive (trigger counter attack_hit enemy (per_action 1) (target owner) (kind counter) (targets self (ap 1))))
  (passive (trigger revenge attack_hit enemy (per_action 1) (target owner) (kind revenge) (targets self (ap 2))))
  (passive (trigger swift attack_hit enemy (per_action 1) (target owner) (kind swift_response) (targets self (ap 4)))))
"""
let private runWithSeed seed unitId skillId level config observers act =
    let input = sprintf "%s\n(scenario (seed %d) (max_turns 1)\n(fighter a %s blue (gauge 100) (levels (%s %d)) %s)\n%s %s)" foe seed unitId skillId level config observers act
    let unitPath = Path.Combine(root, "units", unitId + ".battle")
    BattleLab.Dsl.ChainPackFixtures.load (load unitPath :: ("probe.battle", input) :: statuses.Value) |> ok |> Scenario.run |> ok
let private runWithObservers = runWithSeed 17
let private run unitId skillId level config act =
    runWithObservers unitId skillId level config "(fighter b observer red)" act

let private verifyArea skillId expected (result: ScenarioResult) =
    let trace = result.Events |> List.pick (function SkillUsed t when t.Action.Choice.SkillId = skillId -> Some t | _ -> None)
    eq expected trace.IsArea
    let hits = result.Events |> List.choose (function
        | AttackHit h when h.Result.Context.Origin |> Option.exists (fun origin -> origin.Id = trace.Id) -> Some h.Result
        | _ -> None)
    Assert.That(hits, Is.Not.Empty)
    hits |> List.iter (fun h -> eq expected h.Context.Profile.Policy.IsArea)
    hits |> List.map _.Context.TargetId |> List.sort

let private hits (result: ScenarioResult) =
    result.Events |> List.choose (function AttackHit h -> Some h.Result.HpLost | _ -> None)

[<TestCase("akari","juzumaru-tsunetsugu",5,"","(act a juzumaru-tsunetsugu)",0,true)>]
[<TestCase("caren","refute-theory",5,"(growth 5) (ap 200)","(act a refute-theory (burst 3))",0,true)>]
[<TestCase("caren","refute-theory",5,"(growth 5) (ap 200)","(act a refute-theory (burst 2) b)",7,true)>]
[<TestCase("core-fusion-eternal","death-sentence",5,"(equipment core-fusion-eternal-ee-plus10)","(act a death-sentence b)",0,false)>]
[<TestCase("demiurge-lambda","cutting-laser",5,"(growth 5) (ap 200)","(act a cutting-laser (burst 3) b)",0,false)>]
[<TestCase("demiurge-lambda","cutting-laser",5,"(growth 4)","(act a cutting-laser b)",7,false)>]
[<TestCase("demiurge-luna","moonlight-heralding-dawn",5,"(equipment demiurge-luna-ee-plus10)","(act a moonlight-heralding-dawn b)",6,false)>]
[<TestCase("demiurge-saeran","carve-the-scar",5,"(growth 6)","(act a carve-the-scar b)",0,false)>]
[<TestCase("eliza","heart-seeker",5,"(equipment eliza-ee-plus10)","(act a heart-seeker b)",0,false)>]
[<TestCase("eliza","heart-seeker",5,"(equipment eliza-ee)","(act a heart-seeker b)",7,false)>]
[<TestCase("eris","brutal-performance-review",5,"(equipment eris-ee-plus10)","(act a brutal-performance-review b)",0,false)>]
[<TestCase("fran","dopamine-boost",5,"(equipment fran-ee)","(act a dopamine-boost b)",0,false)>]
[<TestCase("gnosis-beth","blood-punishment",5,"(equipment gnosis-beth-ee-plus10)","(act a blood-punishment)",0,true)>]
[<TestCase("gnosis-viella","cocoon-of-rebirth",5,"(growth 6)","(act a cocoon-of-rebirth)",0,true)>]
[<TestCase("kitsune-of-eternity-tamamo-no-mae","butterfly-bite",5,"(growth 5)","(act a butterfly-bite)",0,true)>]
[<TestCase("mystic-sage-ame","repent",5,"(growth 6)","(act a repent b)",0,false)>]
[<TestCase("mystic-sage-ame","sacred-paw",5,"(growth 6)","(act a sacred-paw)",0,true)>]
[<TestCase("monad-iota","code-ra",5,"(growth 6)","(act a code-ra)",0,true)>]
[<TestCase("monad-iota","code-ra",4,"(growth 6)","(act a code-ra)",7,true)>]
[<TestCase("resonance-eliza","heart-harvest",5,"(equipment resonance-eliza-ee-plus10)","(act a heart-harvest b)",0,false)>]
[<TestCase("resonance-hanbyul-lee","sparkling-spectrum",4,"","(act a sparkling-spectrum)",0,true)>]
let protectedContentKeepsDamageAndOnlyShieldsAuthoredResponses unitId skillId level config act expectedAp expectedArea =
    let result = run unitId skillId level config act
    Assert.That(hits result |> List.sum, Is.GreaterThan(0))
    eq ["b"] (verifyArea skillId expectedArea result)
    eq (expectedAp + if expectedArea then 8 else 0) result.State.Units["b"].ActionPoints

[<TestCase(1)>]
[<TestCase(2)>]
[<TestCase(3)>]
[<TestCase(4)>]
[<TestCase(5)>]
let akariRollsOncePerEnemyAcrossEveryHit level =
    let skill = "juzumaru-tsunetsugu"
    let result = runWithSeed 7 "akari" skill level "(critical_rate 0%)"
                     "(fighter b observer red) (fighter c observer red)" "(act a juzumaru-tsunetsugu)"
    let draws = result.Events |> List.choose (function
        | RandomDecision { Outcome = ChanceDecided(EffectChance, roll); TargetId = Some target } ->
            Some(target, roll.Probability, roll.Succeeded)
        | _ -> None)
    let rate = Rational.ofDecimal 0.8m
    eq (if level = 5 then [] else ["b",rate,false; "c",rate,true]) draws
    let mask = set [SuppressCounter; SuppressRevenge; SuppressSwiftResponse]
    for target in ["b"; "c"] do
        let blocked = level = 5 || target = "c"
        let policies = result.Events |> List.choose (function
            | AttackHit h when h.Result.Context.TargetId = target -> Some(h.ClipLandedHits, h.Result.Context.Profile.Policy.SuppressedResponses)
            | _ -> None)
        eq [Some 9L, (if blocked then mask else Set.empty)] policies
        eq (if blocked then 8 else 15) result.State.Units[target].ActionPoints

[<Test>]
let akariBasicDoesNotInheritUltimateSuppression () =
    let result = run "akari" "juzumaru-tsunetsugu" 5 "" "(act a saikashuu-gunnery b)"
    eq 7 result.State.Units["b"].ActionPoints

[<TestCase(1, "swift-link", " b", 7)>]
[<TestCase(2, "argo-vesta", "", 7)>]
[<TestCase(3, "swift-link", " b", 7)>]
[<TestCase(4, "argo-vesta", "", 7)>]
[<TestCase(5, "swift-link", " b", 0)>]
[<TestCase(5, "argo-vesta", "", 0)>]
let bellOnlyProtectsHisOwnAutomaticCheer level attack target cheerResponses =
    let observer = """
      (unit watcher (stats (speed 1) (max_hp 90000))
        (skill wait (input_targets none))
        (passive (trigger hit-counter attack_hit enemy (per_action 1) (target owner) (kind counter) (targets self (ap 8))))
        (passive (trigger hit-revenge attack_hit enemy (per_action 1) (target owner) (kind revenge) (targets self (ap 8))))
        (passive (trigger hit-swift attack_hit enemy (per_action 1) (target owner) (kind swift_response) (targets self (ap 8))))
        (passive (trigger counter action_finished enemy (per_action 1) (kind counter) (when (event_skill_class non_attack)) (targets self (ap 1))))
        (passive (trigger revenge action_finished enemy (per_action 1) (kind revenge) (when (event_skill_class non_attack)) (targets self (ap 2))))
        (passive (trigger swift action_finished enemy (per_action 1) (kind swift_response) (when (event_skill_class non_attack)) (targets self (ap 4))))
        (passive (trigger ordinary action_finished enemy (per_action 1) (when (event_skill hestias-cheer)) (targets self (ap 16)))))
      (unit support (stats (speed 2) (max_hp 1000))
        (skill wait (input_targets none) (skill_class non_attack)))
    """
    let scene = $"""
      {observer}
      (scenario (seed 17) (max_turns 2)
        (fighter a bell-cranel blue (gauge 100) (levels (hestias-cheer {level})))
        (fighter s support blue (gauge 99)) (fighter b watcher red)
        (act a {attack}{target}) (act s wait))"""
    let unitPath = Path.Combine(root, "units/bell-cranel.battle")
    let result = BattleLab.Dsl.ChainPackFixtures.load (load unitPath :: ("bell-reaction.battle", scene) :: statuses.Value) |> ok |> Scenario.run |> ok
    let parent, cheer =
        result.Events |> List.choose (function SkillUsed t when t.Action.ActorId = "a" -> Some t | _ -> None)
        |> function [parent; cheer] -> parent, cheer | traces -> failwithf "Unexpected Bell skills: %A" traces
    eq ("hestias-cheer", NonAttackSkill, Some parent.Id, level = 5)
        (cheer.Action.Choice.SkillId, cheer.SkillClassification.Value, cheer.ParentAction, cheer.PreventsEnemyResponses)
    let responses = result.Events |> List.choose (function
        | EffectActivated t when t.Action.ActorId = "b" -> Some(t.ParentAction, t.Action.Kind)
        | _ -> None)
    eq [Counter; Revenge; SwiftResponse]
        (responses |> List.choose (fun (origin, kind) -> if origin = Some parent.Id then Some kind else None) |> List.sort)
    let cheerKinds = responses |> List.choose (fun (origin, kind) -> if origin = Some cheer.Id then Some kind else None) |> List.sort
    eq (if level = 5 then [Reaction] else [Reaction; Counter; Revenge; SwiftResponse] |> List.sort) cheerKinds
    eq (24 + 16 + 7 + cheerResponses) result.State.Units["b"].ActionPoints

[<Test>]
let lambdaProtectionKeepsTheSameQuantifiedBurstClip () =
    let runAt growth = run "demiurge-lambda" "cutting-laser" 5 (sprintf "(growth %d) (ap 200)" growth) "(act a cutting-laser (burst 2) b)"
    // The defender has zero defense, so the 5★ penetration bonus cannot change the hit totals.
    let protectedResult, ordinaryResult = runAt 5, runAt 4
    eq (hits ordinaryResult) (hits protectedResult)
    eq 0 protectedResult.State.Units["b"].ActionPoints
    eq 7 ordinaryResult.State.Units["b"].ActionPoints


[<TestCase(5, 2, false, 7)>]
[<TestCase(6, 2, false, 0)>]
[<TestCase(5, 3, true, 15)>]
[<TestCase(6, 3, true, 8)>]
let gnosisViellaBurstAreaIsNotOverwrittenByGrowthProtection growth burst isArea expectedAp =
    let chosen = if isArea then "" else " b"
    let result =
        runWithObservers "gnosis-viella" "piercing-pleasure" 5 $"(growth {growth}) (ap 200)"
            "(fighter b observer red) (fighter c observer red)" $"(act a piercing-pleasure (burst {burst}){chosen})"
    eq (if isArea then ["b"; "c"] else ["b"]) (verifyArea "piercing-pleasure" isArea result)
    eq expectedAp result.State.Units["b"].ActionPoints
    // Source: B3 is area; 6★ independently suppresses the three named responses.
    eq (if isArea then expectedAp else 0) result.State.Units["c"].ActionPoints

[<TestCase(false, 7)>]
[<TestCase(true, 0)>]
let coreFusionEternalS3StillHitsExactlyTwoChosenEnemies geared expectedAp =
    let config = if geared then "(equipment core-fusion-eternal-ee-plus10)" else ""
    let result =
        runWithObservers "core-fusion-eternal" "death-sentence" 5 config
            "(fighter b observer red) (fighter c observer red) (fighter d observer red)"
            "(act a death-sentence b d)"
    // Fixed two selected targets is not evidence of game-side AoE classification.
    eq ["b"; "d"] (verifyArea "death-sentence" false result)
    eq expectedAp result.State.Units["b"].ActionPoints
    eq 0 result.State.Units["c"].ActionPoints
    eq expectedAp result.State.Units["d"].ActionPoints

[<TestCase("", 7)>]
[<TestCase("(equipment (gnosis-beth-ee (enhancement 9)))", 7)>]
[<TestCase("(equipment (gnosis-beth-ee (enhancement 10)))", 0)>]
[<TestCase("(equipment gnosis-beth-ee-plus10)", 0)>]
let gnosisBethRegisteredS3SuppressesAllThreeResponsesOnlyAtPlusTen equipment expectedResponseAp =
    use registration = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"registrations/gnosis-beth.json")))
    let entry = registration.RootElement.GetProperty("entries").EnumerateArray() |> Seq.find (fun row -> row.GetProperty("id").GetString() = "gnosis-beth")
    let files =
        [ yield entry.GetProperty("file").GetString()
          for dep in entry.GetProperty("dependencies").EnumerateArray() do
              yield "statuses/" + dep.GetString().Split('/')[1] + ".battle"
          // The generic observer fixture uses this immunity, not Beth's registration.
          yield "statuses/monad-iota-golden-curse.battle" ]
        |> List.distinct
        |> List.map (fun path -> load (Path.Combine(root,path)))
    let source = $"""
      {foe}
      (scenario (seed 17) (max_turns 1)
        (fighter a gnosis-beth blue (gauge 100) (levels (blood-punishment 5)) {equipment})
        (fighter b observer red)
        (act a blood-punishment))"""
    let result = Dsl.loadMany (files @ ["gnosis-beth-response-policy.battle",source]) |> ok |> Scenario.run |> ok
    eq ["b"] (verifyArea "blood-punishment" true result)
    eq true ((hits result |> List.sum) > 0)
    // The ordinary area observer contributes 8 AP, counter 1, revenge 2 and swift response 4.
    eq (8 + expectedResponseAp) result.State.Units["b"].ActionPoints
