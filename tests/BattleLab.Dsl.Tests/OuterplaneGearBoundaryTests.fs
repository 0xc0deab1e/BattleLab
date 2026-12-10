module BattleLab.Dsl.OuterplaneGearBoundaryTests

open System.IO
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private entries =
    lazy (
        Directory.EnumerateFiles(Path.Combine(root,"registrations"), "*.json")
        |> Seq.collect (fun p ->
            match (JsonNode.Parse(File.ReadAllText(p)))["entries"] with
            | :? JsonArray as rows -> rows :> seq<JsonNode>
            | _ -> Seq.empty)
        |> Seq.map (fun r ->
            let deps =
                match r["dependencies"] with
                | :? JsonArray as rows -> rows |> Seq.map (fun d -> d.GetValue<string>().Split('/')[1]) |> Seq.toList
                | _ -> []
            r["id"].GetValue<string>(), (r["file"].GetValue<string>(),deps))
        |> Map.ofSeq)
let private definitions slug =
    let rec visit loaded = function
        | [] -> loaded
        | id::tail when Map.containsKey id loaded -> visit loaded tail
        | id::tail ->
            let file,deps = entries.Value[id]
            visit (Map.add id (file,File.ReadAllText(Path.Combine(root,file))) loaded) (deps@tail)
    visit Map.empty [slug] |> Map.values |> Seq.toList
let private run slug change source =
    let definitions = definitions slug |> List.map (fun (p,text) -> p, (if p.StartsWith("units/") then change text else text))
    BattleLab.Dsl.ChainPackFixtures.load (("gear-case.battle",source)::definitions) |> ok |> Scenario.run |> ok

[<TestCase("christina", "christina-ee christina-ee-plus10", 100, 200, 100, 100, 100, 1000, 1350)>]
[<TestCase("akari", "akari-ee akari-ee-plus10", 100, 200, 100, 100, 100, 1000, 1000)>]
[<TestCase("gnosis-nella", "gnosis-nella-ee gnosis-nella-ee-plus10", 100, 200, 100, 100, 100, 1000, 1000)>]
[<TestCase("ember", "ember-ee ember-ee-plus10", 100, 200, 100, 100, 100, 1000, 1000)>]
[<TestCase("resonance-eliza", "resonance-eliza-ee resonance-eliza-ee-plus10", 100, 200, 100, 100, 100, 1000, 1000)>]
[<TestCase("demiurge-saeran", "demiurge-saeran-ee demiurge-saeran-ee-plus10", 100, 100, 100, 130, 100, 1000, 1000)>]
[<TestCase("omega-nadja", "omega-nadja-ee omega-nadja-ee-plus10", 120, 240, 100, 100, 100, 1000, 1350)>]
[<TestCase("anarky", "anarky-ee anarky-ee-plus10", 100, 100, 100, 100, 120, 1000, 1000)>]
[<TestCase("iota", "iota-ee iota-ee-plus10", 100, 200, 100, 100, 100, 1000, 1000)>]
[<TestCase("kuro", "kuro-ee kuro-ee-plus10", 100, 200, 100, 100, 100, 1000, 1000)>]
[<TestCase("vlada", "vlada-ee vlada-ee-plus10", 100, 100, 100, 120, 100, 1000, 1000)>]
[<TestCase("edelweiss", "edelweiss-ee edelweiss-ee-plus10", 100, 100, 100, 100, 100, 1000, 1350)>]
let staticEquipmentMatchesAssembledAndDoesNotReapply (slug:string) (equipment:string) baseEff equipEff baseAtk equipAtk equipDef baseHp equipHp =
    let measure gear assembled eff atk def hp =
        let source = $"""
(unit dummy (stats (speed 600) (max_hp 10000)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1)
 (fighter lead dummy blue (gauge 100))
 (fighter h {slug} blue (speed 100) (max_hp {hp}) (attack {atk}) (defense {def}) (effectiveness {eff}) (resilience 100)
  (critical_rate 0%%) (critical_damage 150%%) (penetration 0%%) (damage_increase 0%%) (damage_reduction 0%%)
  (critical_damage_reduction 0%%) (stat_source {assembled}) {gear})
 (fighter e dummy red) (act lead wait))
"""
        let r = run slug id source
        let h = r.State.Units["h"]
        let stat k = EffectiveStats.value r.State h k
        stat EffectivenessStat, stat AttackStat, stat DefenseStat, h.MaxHp
    let gear = $"(equipment {equipment})"
    let expected eff atk def hp = Rational.ofInt eff, Rational.ofInt atk, Rational.ofInt def, hp
    eq (expected baseEff baseAtk 100 baseHp) (measure "" "manual" baseEff baseAtk 100 baseHp)
    eq (expected equipEff equipAtk equipDef equipHp) (measure gear "manual" baseEff baseAtk 100 baseHp)
    eq (expected equipEff equipAtk equipDef equipHp) (measure gear "assembled" equipEff equipAtk equipDef equipHp)

// Expectations are the GV 1.11.801 self-stat rates applied to synthetic input.
[<TestCase("omega-nadja", 35, 35, 0)>]
[<TestCase("gnosis-domine", 0, 0, 25)>]
[<TestCase("christina", 0, 35, 0)>]
[<TestCase("monad-eva", 0, 0, 20)>]
[<TestCase("demiurge-drakhan", 0, 35, 0)>]
[<TestCase("caren", 0, 0, 20)>]
let d13StaticEquipmentRanksAreEquivalentAndDoNotReassemble slug baseHpRate rankedHpRate rankedDefenseRate =
    let gear = slug + "-ee"
    let alias = gear + "-plus10"
    let forms =
        [ "", 0, 0
          $"(equipment {gear})", baseHpRate, 0
          $"(equipment ({gear} (enhancement 0)))", baseHpRate, 0
          $"(equipment ({gear} (enhancement 9)))", baseHpRate, 0
          $"(equipment ({gear} (enhancement 10)))", rankedHpRate, rankedDefenseRate
          $"(equipment {alias})", rankedHpRate, rankedDefenseRate
          $"(equipment ({gear} (enhancement 10)) {alias})", rankedHpRate, rankedDefenseRate
          $"(equipment ({gear} (enhancement 9)) {alias})", rankedHpRate, rankedDefenseRate ]
    let measure equipment source hp maximum defense =
        let text = $"""
(unit dummy (stats (speed 600) (max_hp 10000)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1)
 (fighter lead dummy blue (gauge 100))
 (fighter h {slug} blue (growth 3) (speed 100) (max_hp {maximum}) (hp {hp})
  (attack 100) (defense {defense}) (effectiveness 100) (resilience 100)
  (critical_rate 0%%) (critical_damage 150%%) (penetration 0%%) (damage_increase 0%%) (damage_reduction 0%%)
  (critical_damage_reduction 0%%) (stat_source {source}) {equipment})
 (fighter e dummy red) (act lead wait))
"""
        let result = run slug id text
        let unit = result.State.Units["h"]
        unit.MaxHp, unit.Hp, unit.Defense
    for equipment, hpRate, defenseRate in forms do
        let maxHp = 1000 * (100 + hpRate) / 100
        let hp = 513 * (100 + hpRate) / 100
        let defense = 100 + defenseRate
        let expected = (maxHp, hp, defense)
        Assert.That(measure equipment "manual" 513 1000 100, Is.EqualTo expected, $"manual: {equipment}")
        Assert.That(measure equipment "assembled" hp maxHp defense, Is.EqualTo expected, $"assembled: {equipment}")

[<TestCase("rhona", "tidal-wave", "(pierce_rate (if (combat_tag target boss) 300 0))", "(pierce_rate 0)")>]
[<TestCase("gnosis-nella", "edict-of-salvation", "(pierce_rate (if (combat_tag target boss) 300 0))", "(pierce_rate 0)")>]
let aoePierceIsTargetSpecific (slug:string) (skill:string) (pierce:string) (control:string) =
    let src = $"""
(unit dummy (stats (speed 1) (max_hp 10000) (defense 1000)) (skill wait (input_targets none)))
(unit boss-dummy (combat_tags boss) (stats (speed 1) (max_hp 10000) (defense 1000)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 1) (fighter a {slug} blue (gauge 100) (growth 3) (critical_rate 0%%))
  (fighter b boss-dummy red) (fighter n dummy red) (act a {skill}))
"""
    let requests (r:ScenarioResult) =
        r.Events |> List.choose (function DamageResolved row when row.Context.Profile.IsAttackHit -> Some(row.Context.TargetId,row.Context.Requested) | _ -> None)
    let current = run slug id src |> requests
    let plain = run slug (fun s -> s.Replace(pierce,control)) src |> requests
    eq ["b";"n"] (List.map fst current)
    eq ["b";"n"] (List.map fst plain)
    let x,y = Map.ofList current,Map.ofList plain
    eq y["n"] x["n"]
    Assert.That(x["b"], Is.GreaterThan(y["b"]))

[<TestCase("manual", "", 889)>]
[<TestCase("manual", "(equipment guizam-ee)", 889)>]
[<TestCase("manual", "(equipment guizam-ee guizam-ee-plus10)", 1093)>]
[<TestCase("assembled", "(equipment guizam-ee guizam-ee-plus10)", 1093)>]
let plus10ElementalDamageRemainsActiveForAssembledStats statSource gear earth =
    let src = $"""
(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
(scenario (seed 1) (max_turns 1)
 (fighter a guizam blue (element neutral) (gauge 100) (growth 1) (speed 100) (max_hp 1000) (attack 1000) (defense 100)
   (effectiveness 100) (resilience 100) (critical_rate 0%%) (critical_damage 150%%) (penetration 0%%)
   (damage_increase 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%)
   (stat_source {statSource}) {gear})
 (fighter b dummy red (element earth)) (fighter c dummy red (element light))
 (act a blitz-commanders-spite))
"""
    let r = run "guizam" id src
    eq earth (10000-r.State.Units["b"].Hp)
    eq 889 (10000-r.State.Units["c"].Hp)
