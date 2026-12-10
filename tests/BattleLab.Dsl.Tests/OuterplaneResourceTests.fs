module BattleLab.Dsl.OuterplaneResourceTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText path
let private statuses = lazy (Directory.EnumerateFiles(Path.Combine(pack, "statuses"), "*.battle") |> Seq.map read |> Seq.toList)
let private fixture = """
(unit resource-target (stats (speed 10) (max_hp 90000)) (element water)
 (skill wait (input_targets none)))
(unit resource-caller (stats (speed 200) (max_hp 90000))
 (skill call (input_targets enemies 1)
  (effect hit (targets chosen (attack_contact)))
  (effect wg (targets chosen (wg_damage 3)))
  (effect assist (targets other_allies (assist)))))
"""
let private run units battle =
    let definitions = units |> List.map (fun id -> Path.Combine(pack, "units", id + ".battle") |> read)
    BattleLab.Dsl.ChainPackFixtures.load (("resource-test.battle", fixture + battle) :: definitions @ statuses.Value)
    |> ok |> Scenario.run |> ok
let private cp team (result: ScenarioResult) =
    result.State.TeamChainPoints |> Map.tryFind team |> Option.defaultValue 0
let private wg (result: ScenarioResult) =
    result.Events |> List.choose (function
       | WeaknessGaugeChanged(id, before, after, origin) -> Some(id,before-after,origin)
       | _ -> None)
let private amounts result = wg result |> List.map (fun (id,n,_) -> id,n) |> List.sort

[<TestCase(1,0,1)>]
[<TestCase(2,0,2)>]
[<TestCase(5,2,2)>]
[<TestCase(1,3,3)>]
[<TestCase(5,3,4)>]
let dianneSettlesOneWgReductionPerTargetEvenWithTheBurstBonus (level:int) (burst:int) expected =
    let result = run ["dianne"] $"""
      (scenario (seed 19) (max_turns 1)
        (fighter a dianne blue (gauge 100) (growth 5) (ap 250) (levels (not-letting-you-go {level})))
        (fighter b resource-target red (weakness_gauge 15))
        (fighter c resource-target red (weakness_gauge 15))
        (fighter d resource-target red)
        (act a not-letting-you-go {if burst=0 then "" else $"(burst {burst})"}))"""
    eq ["b",expected; "c",expected] (amounts result)
    eq 1 (wg result |> List.map (fun (_,_,origin) -> origin.Value) |> List.distinct |> List.length)
    eq 0 (cp "blue" result)

[<TestCase(1,0,2,0)>]
[<TestCase(2,1,4,0)>]
[<TestCase(5,2,4,0)>]
[<TestCase(5,3,4,10)>]
let ameSupportSkillDealsNonContactWgAndOnlyB3GrantsExplicitCp (level:int) (burst:int) expectedWg expectedCp =
    let result = run ["mystic-sage-ame"] $"""
      (scenario (seed 33) (max_turns 1)
        (fighter a mystic-sage-ame blue (gauge 100) (growth 5) (ap 200) (levels (time-of-enlightenment {level})))
        (fighter b resource-target red (weakness_gauge 12))
        (fighter c resource-target red (weakness_gauge 12))
        (act a time-of-enlightenment {if burst=0 then "" else $"(burst {burst})"}))"""
    eq ["b",expectedWg; "c",expectedWg] (amounts result)
    eq expectedCp (cp "blue" result)
    eq (250-[|0;80;120;160|][burst]) result.State.Units["a"].ActionPoints
    eq 90000 result.State.Units["b"].Hp

[<TestCase(1,10)>]
[<TestCase(4,10)>]
[<TestCase(5,15)>]
let mysticAmeS3GrantsTeamCpOnceBeforeTheExtraTurn (level:int) expected =
    let result = run ["mystic-sage-ame"] $"""
      (scenario (seed 35) (max_turns 2)
        (fighter a mystic-sage-ame blue (gauge 100) (growth 3) (levels (sacred-paw {level})))
        (fighter b resource-target red (ap 150) (weakness_gauge 20))
        (fighter c resource-target red (ap 150) (weakness_gauge 20))
        (act a sacred-paw)
        (act a repent b))"""
    eq expected (cp "blue" result)
    eq 0 (cp "red" result)
    eq 0 result.State.Units["a"].ActionPoints
    eq ["sacred-paw";"repent"] (result.Events |> List.choose (function SkillUsed t -> Some t.Action.Choice.SkillId | _ -> None))

[<TestCase(4,0,0)>]
[<TestCase(5,50,20)>]
[<TestCase(6,50,20)>]
let gnosisNellaEntryTranscendenceDoesNotDoubleGrant (growth:int) expectedAp expectedCp =
    let result = run ["gnosis-nella"] $"""
       (scenario (seed 2) (max_turns 1)
         (fighter a gnosis-nella blue (growth {growth}) (ap 7))
         (fighter b resource-target red (ap 3) (gauge 100))
         (act b wait))"""
    eq (7+expectedAp) result.State.Units["a"].ActionPoints
    eq 3 result.State.Units["b"].ActionPoints
    eq expectedCp (cp "blue" result)
    eq 0 (cp "red" result)

[<TestCase(2,0)>]
[<TestCase(3,15)>]
[<TestCase(5,15)>]
let lunaAbraxasKeepsExistingExplicitApAndAddsOnlyTheVerifiedCp (level:int) expectedCp =
    let result = run ["demiurge-luna"] $"""
      (scenario (seed 13) (max_turns 1)
        (fighter a demiurge-luna blue (gauge 100) (growth 3) (ap 5) (levels (abraxas {level})))
        (fighter b resource-target red)
        (act a abraxas))"""
    eq expectedCp (cp "blue" result)
    eq (if level<3 then 5 else 30) result.State.Units["a"].ActionPoints

[<TestCase("tamamo-no-mae","eternal-enlightenment",3,10)>]
[<TestCase("tamamo-no-mae","eternal-enlightenment",4,15)>]
[<TestCase("kitsune-of-eternity-tamamo-no-mae","all-things-like-a-dream",1,15)>]
let tamamoGrantsCpOnceDespiteAreaTargets unitId skill (level:int) expected =
    let result = run [unitId] $"""
      (scenario (seed 13) (max_turns 1)
        (fighter a {unitId} blue (gauge 100) (growth 3) (levels ({skill} {level})))
        (fighter b resource-target red)
        (fighter c resource-target red)
        (act a {skill}))"""
    eq expected (cp "blue" result)

[<TestCase(81000,0)>]
[<TestCase(81001,5)>]
let standardAmeCpUsesPreAttackHpThreshold (hp:int) expected =
    let result = run ["ame"] $"""
      (scenario (seed 13) (max_turns 1)
        (fighter a ame blue (gauge 100) (growth 3))
        (fighter b resource-target red (hp {hp}))
        (act a flower-charm b))"""
    eq expected (cp "blue" result)

[<TestCase(1,3)>]
[<TestCase(2,4)>]
[<TestCase(5,5)>]
let lunaDedicatedAssistHasIndependentWg (level:int) expected =
    let result = run ["demiurge-luna"] $"""
      (scenario (seed 13) (max_turns 1)
        (fighter a resource-caller blue (gauge 100) (ap 2))
        (fighter l demiurge-luna blue (growth 3) (levels (cooperative-strike {level})))
        (fighter b resource-target red (weakness_gauge 12))
        (act a call b))"""
    eq 2 result.State.Units["a"].ActionPoints
    eq expected (wg result |> List.sumBy (fun (_,n,_) -> n))
    eq (if level=1 then 1 else 2) (wg result |> List.map (fun (_,_,a) -> a.Value) |> List.distinct |> List.length)

[<TestCase(false,24)>]
[<TestCase(true,19)>]
let reyOrdinaryAdvantageApDoesNotAlsoApplyToHisFallbackAssist assisted expected =
    let actors, cast =
        if assisted then "(fighter a resource-caller blue (gauge 100))", "(act a call b)"
        else "", "(act r blade-dance b)"
    let result = run ["rey"] $"""
      (scenario (seed 13) (max_turns 1)
        {actors}
        (fighter r rey blue (growth 3) (gauge {if assisted then 0 else 100}) (ap 4))
        (fighter b resource-target red (weakness_gauge 12))
        {cast})"""
    eq expected result.State.Units["r"].ActionPoints

[<TestCase("mene","shark-attack","",2)>]
[<TestCase("mene","shark-attack","mene-ee",2)>]
[<TestCase("mene","shark-attack","mene-ee mene-ee-plus10",3)>]
[<TestCase("kanon","raging-wind-kick","kanon-ee-plus10",3)>]
[<TestCase("shu","dropping-the-beat","shu-ee",3)>]
[<TestCase("shu","dropping-the-beat","shu-ee shu-ee-plus10",3)>]
let equipmentWgBonusCombinesWithTheRankInOneSettlement unitId skill ids expected =
    let equipment = if ids="" then "" else $"(equipment {ids})"
    let result = run [unitId] $"""
      (scenario (seed 13) (max_turns 1)
        (fighter a {unitId} blue (gauge 100) (growth 5) (ap 250) (levels ({skill} 2)) {equipment})
        (fighter b resource-target red (weakness_gauge 10))
        (act a {skill} (burst 1) b))"""
    eq ["b",expected] (amounts result)

[<Test>]
let sourceWgUsesExistingBreakStateTransition () =
    let result = run ["dianne"] """
      (scenario (seed 3) (max_turns 2)
        (fighter a dianne blue (gauge 100) (levels (not-letting-you-go 2)))
        (fighter b resource-target red (gauge 100) (weakness_gauge 2 1))
        (act a not-letting-you-go))"""
    eq ["b",1] (amounts result)
    eq ["b"] (result.Events |> List.choose (function BreakEntered id -> Some id | _ -> None))
    eq false (result.Events |> List.exists (function BreakRecovered _ -> true | _ -> false))
    eq true (result.Events |> List.exists (function ActionSkipped(turn,ActionBlocked) when turn.ActorId = "b" -> true | _ -> false))

[<Test>]
let registeredC1LedgerCapsOnlyThisScenarioAndKeepsExplicitGrantOrder () =
    let source = File.ReadAllText(Path.Combine(pack, "scenarios/resource-ledger-c1.battle"))
    let result = run ["mystic-sage-ame"; "gnosis-nella"] source
    eq 65 result.State.Units["a"].ActionPoints
    eq 50 result.State.Units["n"].ActionPoints
    eq 32 (cp "blue" result)
    eq 2 (cp "red" result)
    eq ["b",4; "c",4] (amounts result)
    let meaningful =
        result.Events |> List.choose (function
            | ChainPointsChanged("blue", before, after) -> Some("cp", before, after)
            | ActionPointsChanged("a", before, after) -> Some("ap", before, after)
            | SkillUsed trace when trace.Action.ActorId = "a" -> Some("skill", 0, 0)
            | _ -> None)
    eq [("ap",185,225); ("cp",7,27); ("ap",225,65); ("skill",0,0); ("cp",27,32)] meaningful

[<TestCase(1,0,"",1)>]
[<TestCase(2,0,"",2)>]
[<TestCase(5,0,"shu-ee",3)>]
[<TestCase(1,0,"shu-ee-plus10",2)>]
[<TestCase(2,0,"shu-ee shu-ee-plus10",3)>]
[<TestCase(5,3,"shu-ee-plus10",3)>]
let shuSelectedBasicAndBurstsUseOneWgSettlement level burst gear expected =
    let equip = if gear="" then "" else $"(equipment {gear})"
    let tier = if burst=0 then "" else $"(burst {burst})"
    let result = run ["shu"] $"""
      (scenario (seed 13) (max_turns 1)
        (fighter a shu blue (gauge 100) (growth 5) (ap 250) (levels (dropping-the-beat {level})) {equip})
        (fighter b resource-target red (weakness_gauge 10))
        (act a dropping-the-beat {tier} b))"""
    let chosen =
        result.Events |> List.pick (function
            | SkillUsed trace when trace.Action.ActorId="a" && trace.Action.Kind=Selected -> Some trace.Id
            | _ -> None)
    eq ["b",expected,Some chosen] (wg result)

[<Test>]
let shuFallbackAssistDoesNotInheritSelectedOrGearWg () =
    let result = run ["shu"] """
      (scenario (seed 13) (max_turns 1)
        (fighter a resource-caller blue (gauge 100))
        (fighter s shu blue (growth 5) (equipment shu-ee-plus10) (levels (dropping-the-beat 5)))
        (fighter b resource-target red (weakness_gauge 10))
        (act a call b))"""
    eq true (result.Events |> List.exists (function
        | SkillUsed trace when trace.Action.ActorId="s" && trace.Action.Kind=Assist -> true | _ -> false))
    eq ["b",3] (amounts result)

[<Test>]
let shuRankedTenReusesTheLegacyCooldownAndBaseWgWithoutAnotherProc () =
    let simulate seed gear =
        let result = run ["shu"] $"""
          (unit primer (stats (speed 100) (max_hp 90000))
            (skill prime (input_targets enemies 1)
              (effect set (targets chosen (set_cooldown (equipped_ultimate) 5)))))
          (scenario (seed {seed}) (max_turns 2)
            (fighter s shu blue (growth 3) (gauge 99) (levels (dropping-the-beat 5)) (equipment {gear}))
            (fighter e primer red (gauge 100) (weakness_gauge 10))
            (act e prime s)
            (act s dropping-the-beat e))"""
        result.State.Units["s"].Cooldowns["its-party-time"], amounts result, result.Events
    let ranks =
        [ for seed in 1..12 do
            let baseCt, baseWg, _ = simulate seed "(shu-ee (enhancement 9))"
            let legacyCt, legacyWg, legacyEvents = simulate seed "shu-ee-plus10"
            eq 4 baseCt
            eq ["e",3] baseWg
            eq baseWg legacyWg
            for gear in ["(shu-ee (enhancement 10))"; "(shu-ee (enhancement 10)) shu-ee-plus10"] do
                eq (legacyCt, legacyWg, legacyEvents) (simulate seed gear)
            yield legacyCt ]
    eq (set [3;4]) (set ranks)
