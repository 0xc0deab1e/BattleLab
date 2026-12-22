module BattleLab.Dsl.OuterplaneDotAndTransferTests

open System.IO
open System.Text.Json
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")

let private definitionFiles id =
    use registration = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"registrations",id + ".json")))
    let entry = registration.RootElement.GetProperty("entries").EnumerateArray() |> Seq.find (fun row -> row.GetProperty("id").GetString() = id)
    [ yield entry.GetProperty("file").GetString()
      for dep in entry.GetProperty("dependencies").EnumerateArray() do
          yield "statuses/" + dep.GetString().Split('/')[1] + ".battle" ]
    |> List.map (fun path -> path, File.ReadAllText(Path.Combine(root,path)))

let private run id source =
    BattleLab.Dsl.ChainPackFixtures.load (("outerplane-dot-transfer-fixture.battle", source)::definitionFiles id) |> ok |> Scenario.run |> ok

let private supported =
    [ "caren"; "core-fusion-epsilon"; "core-fusion-notia"; "demiurge-lambda"; "eliza"; "ember"; "francesca"
      "guizam"; "kitsune-of-eternity-tamamo-no-mae"; "parti"; "pesketh"; "resonance-eliza"; "resonance-hanbyul-lee" ]

[<Test>]
let updatedDefinitionsLoadUsingTheirRegisteredDependencies () =
    for id in supported do
        definitionFiles id |> Dsl.loadCatalog |> ok |> ignore

let private transferFixture = """
(status copy-a (category buff) (duration owner_turn_end 3) (dispellable true))
(status copy-b (category buff) (duration owner_turn_end 2) (dispellable true))
(status locked (category buff) (duration owner_turn_end 3) (dispellable false))
(unit ally (stats (speed 200) (max_hp 1000) (attack 1))
  (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
    (effect poke (targets enemies (integer_damage 1000 normal)))))
(unit dummy (stats (speed 1) (max_hp 20000) (resilience 9999))
  (passive (trigger start entered_battle owner 1
    (each self (apply copy-a) (apply copy-b) (apply locked))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1)
  (fighter a ally blue (gauge 100))
  (fighter c caren blue (levels (disassembly-analysis LEVEL)))
  (fighter e dummy red)
  (act a area))
"""

[<TestCase(3,1)>]
[<TestCase(4,2)>]
let carenStealsBeforeTheReactiveHitIgnoringResilience level count =
    let result = run "caren" (transferFixture.Replace("LEVEL",string level))
    let moved =
        result.Events |> List.indexed |> List.choose (function
        | i, StatusRemoved("e",key,instance,Transferred) -> Some(i,key,instance)
        | _ -> None)
    let attack =
        result.Events |> List.findIndex (function
        | DamageResolved row when row.Context.SourceId = "c" && row.Context.TargetId = "e" -> true
        | _ -> false)
    eq count moved.Length
    eq true (result.State.Units["e"].Statuses.ContainsKey "locked")
    for i,key,buff in moved do
        eq true (i < attack)
        let receiver = result.State.Units["c"].Statuses[key].Head
        eq buff.InstanceId receiver.InstanceId
        eq "e" receiver.SourceId
        eq buff.RemainingTurns receiver.RemainingTurns
        eq false (result.State.Units["e"].Statuses.ContainsKey key)

let private familyFixture = """
(status test-bleed (category debuff) (duration owner_turn_end 2)
 (periodic_damage bleed owner_turn_start source_attack 1000 dynamic once))
(status test-poison (category debuff) (duration owner_turn_end 2)
 (periodic_damage poison owner_turn_start source_attack 1000 dynamic once))
(unit other-author (stats (speed 1) (max_hp 5000) (attack 10))
 (passive (trigger apply-dots entered_battle owner 1
   (each enemies (apply test-bleed) (apply test-poison))))
 (skill wait (input_targets none)))
(unit receiver (stats (speed 10) (max_hp 5000) (attack 10))
 (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1)
 (fighter h HERO blue HERO_OPTIONS)
 (fighter a other-author blue) (fighter f receiver red (gauge 100))
 (act f wait))
"""

let private periodicDamage hero opts =
    let result = run hero (familyFixture.Replace("HERO_OPTIONS",opts).Replace("HERO",hero))
    result.Events |> List.choose (function
        | DamageResolved row when row.Context.SourceId = "a" && row.Context.TargetId = "f" ->
            row.Context.Profile.DotFamily |> Option.map (fun family -> family, row.HpLost)
        | _ -> None)
    |> Map.ofList

[<TestCase(3,10)>]
[<TestCase(4,20)>]
let resonanceElizaAmplifiesAnotherAlliesBleedButNotPoison growth expected =
    let damage = periodicDamage "resonance-eliza" $"(growth {growth})"
    eq expected damage["bleed"]
    eq 10 damage["poison"]

[<TestCase(false,false,10)>]
[<TestCase(false,true,10)>]
[<TestCase(true,false,15)>]
[<TestCase(true,true,15)>]
let fusionNotiaPoisonAuraOnlyAppliesWithPlusTenAndIsNotDoubleCounted plusTen assembled expected =
    let equipment = if plusTen then "(equipment core-fusion-notia-ee-plus10)" else "(equipment core-fusion-notia-ee)"
    let stats = if assembled then
                   "(stat_source assembled) (speed 50) (max_hp 5000) (attack 100) (defense 0) (effectiveness 0) (resilience 0) (critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
                else ""
    let damage = periodicDamage "core-fusion-notia" (equipment + " " + stats)
    eq expected damage["poison"]
    eq 10 damage["bleed"]

[<TestCase("burn",true)>]
[<TestCase("poison",false)>]
let partiAdditionalAttackRecognizesAnotherAlliesBurn family expected =
    let source = $"""
(status foreign-dot (category debuff) (duration owner_turn_end 2)
 (periodic_damage {family} owner_turn_start source_attack 1000 dynamic once))
(unit other-author (stats (speed 1) (max_hp 5000) (attack 10))
 (passive (trigger apply-dot entered_battle owner 1 (targets enemies (apply foreign-dot))))
 (skill wait (input_targets none)))
(unit dummy (stats (speed 1) (max_hp 10000))
 (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1)
 (fighter p parti blue (gauge 100) (attack 10))
 (fighter a other-author blue) (fighter e dummy red)
 (act p high-heat-stir-fry e))
"""
    let result = run "parti" source
    eq expected (result.Events |> List.exists (function
        | SkillUsed row -> row.Action.Choice.SkillId.StartsWith("parti-stir-fry-follow-")
        | _ -> false))

let private selectedTransferFixture = """
(status copy-a (category buff) (duration owner_turn_end 3) (dispellable true))
(status copy-b (category buff) (duration owner_turn_end 2) (dispellable true))
(unit dummy (stats (speed 1) (max_hp 20000) (resilience 0))
  (passive (trigger start entered_battle owner 1 (each self (apply copy-a) (apply copy-b))))
  (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1)
  (fighter h HERO blue (growth 5) (gauge 100) (ap 200) (attack 10) (defense 10) (effectiveness 900) CONFIG)
  (fighter e dummy red)
  (act h ACTION))
"""

let private runSelection hero config action =
    let result = run hero (selectedTransferFixture.Replace("HERO",hero).Replace("CONFIG",config).Replace("ACTION",action))
    result.Events |> List.sumBy (function StatusRemoved("e",_,_,Transferred) -> 1 | _ -> 0)

[<TestCase(2,0)>]
[<TestCase(3,1)>]
[<TestCase(5,2)>]
let peskethUltimateUsesSourceRankedTransferCounts level expected =
    eq expected (runSelection "pesketh" $"(levels (grieving-orpheus {level}))" "grieving-orpheus e")

[<TestCase("",0)>]
[<TestCase("(equipment pesketh-ee)",1)>]
[<TestCase("(equipment pesketh-ee-plus10)",2)>]
[<TestCase("(equipment (pesketh-ee (enhancement 9)))",1)>]
[<TestCase("(equipment (pesketh-ee (enhancement 10)))",2)>]
[<TestCase("(equipment (pesketh-ee (enhancement 10)) pesketh-ee-plus10)",2)>]
let peskethSecondUsesTheEquippedTransferCount equipment expected =
    eq expected (runSelection "pesketh" equipment "wire-blitz e")

[<TestCase(3,"",1)>]
[<TestCase(4,"",2)>]
[<TestCase(4,"(burst 2)",1)>]
[<TestCase(5,"(burst 3)",2)>]
let fusionEpsilonDoesNotInheritNormalTransferRanksInBurst level burst expected =
    eq expected (runSelection "core-fusion-epsilon" $"(levels (victory-spell {level}))" $"victory-spell {burst}")

[<TestCase("e")>]
[<TestCase("m")>]
let peskethRankedTargetDamageUsesActualChosenRecipientOnce (chosen:string) =
    let simulate gear element =
        run "pesketh" $"""
        (unit dummy (element {element}) (stats (speed 1) (max_hp 20000) (defense 0))
          (skill wait (input_targets none)))
        (unit marked-foe (element {element}) (stats (speed 1) (max_hp 20000) (defense 0))
          (passive (trigger mark entered_battle owner 1 (targets self (apply outerplane-chain-marked))))
          (skill wait (input_targets none)))
        (scenario (seed 17) (max_turns 1)
          (fighter h pesketh blue (growth 2) (gauge 100) (attack 1000) (critical_rate 0%%) (equipment {gear}))
          (fighter e dummy red (weakness_gauge 10))
          (fighter m marked-foe red (weakness_gauge 10))
          (act h wire-bind {chosen}))"""
    let outcome (r: ScenarioResult) =
        let other = if chosen = "e" then "m" else "e"
        r.State.Units[other].Hp, r.State.Units[chosen].Hp,
        (r.Events |> List.choose (function WeaknessGaugeChanged(id,before,after,_) -> Some(id,before-after) | _ -> None))
    for element in ["water";"earth"] do
        let low = simulate "(pesketh-ee (enhancement 9))" element |> outcome
        let alias = simulate "pesketh-ee-plus10" element |> outcome
        let ranked = simulate "(pesketh-ee (enhancement 10))" element |> outcome
        let both = simulate "(pesketh-ee (enhancement 10)) pesketh-ee-plus10" element |> outcome
        let skippedHp, chosenHp, losses = ranked
        let _, baselineHp, _ = low
        eq alias ranked
        eq alias both
        eq 20000 skippedHp
        eq [chosen,1] losses
        if element = "water" then Assert.That(chosenHp, Is.LessThan(baselineHp))
        else eq baselineHp chosenHp
