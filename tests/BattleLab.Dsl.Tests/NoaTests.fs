module BattleLab.Dsl.NoaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/noa.battle"; "statuses/noa-burst-critical.battle"; "statuses/noa-kaizer-energy.battle"; "statuses/noa-growth-critical.battle"
      "statuses/outerplane-critical-up.battle" ]
    |> List.map read
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("noa-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
let private energy (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind "noa-kaizer-energy" |> Option.map (fun entries -> entries.Head.Stacks) |> Option.defaultValue 0


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/noa.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase("0%", 0, 0, false, 0)>]
[<TestCase("100%", 0, 0, true, 0)>]
[<TestCase("50%", 0, 0, false, 1)>]
[<TestCase("50%", 0, 2, true, 3)>]
[<TestCase("0%", 1, 0, true, 0)>]
let criticalKnuckleQueuesOneAreaCannon rate burst seed critical draws =
    let ap, selected = if burst = 1 then 80, "(burst 1) " else 0, ""
    let source =
        [ dummy; sprintf "(scenario (seed %d) (max_turns 1)" seed
          sprintf " (fighter n noa blue (attack 100) (growth 3) (gauge 100) (critical_rate %s) (ap %d))" rate ap
          " (fighter e dummy red) (fighter f dummy red)"
          sprintf " (act n kaizer-knuckle %se))" selected ]
        |> String.concat "\n"
    let result = run source
    let unit = result.State.Units["n"]
    let skills =
        result.Events |> List.choose (function SkillUsed trace -> Some (trace.Action.Choice.SkillId, trace.Action.Kind) | _ -> None)
    eq (if critical then [("kaizer-knuckle", Selected); ("kaizer-cannon", FollowUp)] else [("kaizer-knuckle", Selected)]) skills
    let cannonTargets =
        result.Events |> List.choose (function
            | DamageResolved row when (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "kaizer-cannon")) -> Some row.Context.TargetId
            | _ -> None)
    eq (if critical then ["e"; "f"] else []) (List.sort cannonTargets)
    eq (if critical then 2 else 1) (energy unit)
    eq 0 unit.ActionPoints
    eq (bigint (draws: int)) result.State.Random.DrawCount
    eq (if critical then 3 else 1) (result.Events |> List.sumBy (function DamageResolved _ -> 1 | _ -> 0))

[<Test>]
let assistCriticalDoesNotGrantEnergyOrQueueCannon () =
    let source =
        [ dummy
          "(unit caller (stats (speed 150) (max_hp 1000))"
          " (skill call (input_targets enemies 1) (effect assist (targets other_allies (assist)))))"
          "(scenario (seed 17) (max_turns 1)"
          " (fighter c caller blue (gauge 100)) (fighter n noa blue (attack 100) (critical_rate 100%))"
          " (fighter f dummy red) (act c call f))" ]
        |> String.concat "\n"
    let result = run source
    eq 0 (energy result.State.Units["n"])
    let kinds =
        result.Events |> List.choose (function SkillUsed trace when trace.Action.ActorId = "n" -> Some trace.Action.Kind | _ -> None)
    eq [Assist] kinds

[<TestCase(1, 3, 80, 3)>]
[<TestCase(2, 3, 120, 1)>]
[<TestCase(3, 5, 160, 0)>]
let cumulativeBurstsConsumeApAndReduceOrResetKaizerCooldown tier growth ap cooldown =
    let source =
        [ dummy; "(scenario (seed 17) (max_turns 2)"
          sprintf " (fighter n noa blue (attack 100) (growth %d) (gauge 100) (critical_rate 0%%) (ap %d))" growth ap
          " (fighter e dummy red) (act n noa-kaizer-x)"
          sprintf " (act n kaizer-knuckle (burst %d) e))" tier ]
        |> String.concat "\n"
    let result = run source
    let unit = result.State.Units["n"]
    eq 0 unit.ActionPoints
    eq cooldown (unit.Cooldowns |> Map.tryFind "noa-kaizer-x" |> Option.defaultValue 0)
    eq 2 (energy unit)

[<TestCase(1,277)>]
[<TestCase(3,300)>]
[<TestCase(5,351)>]
let kaizerXConsumesFiveAndQuantifiesDamage level damage =
    let _, scenario = read "scenarios/noa-kaizer-cycle.battle"
    let scenario = scenario.Replace("(fighter n noa blue", $"(fighter n noa blue (levels (noa-kaizer-x {level}))")
    let result = run scenario
    let removed =
        result.Events |> List.choose (function
            | StatusRemoved ("n", "noa-kaizer-energy", instance, _) -> Some instance.Stacks
            | _ -> None)
    eq [5] removed
    eq 0 (energy result.State.Units["n"])
    eq (5000 - 2*270 - 3*210 - damage) result.State.Units["e"].Hp
    eq (5000 - 270 - 3*210 - damage) result.State.Units["f"].Hp
    eq (Some 2) (result.State.Units["n"].Statuses["outerplane-critical-up"].Head.RemainingTurns)

[<TestCase(3, false, 180, 0)>]
[<TestCase(4, false, 184, 0)>]
[<TestCase(6, false, 188, 25)>]
[<TestCase(6, true, 188, 25)>]
let growthApAndTeamCritDamageDoNotDoubleCountAssembledOwner growth assembled expected ap =
    let ownStats =
        if assembled then
            "(stat_source assembled) (speed 136) (max_hp 7618) (attack 2665) (defense 1326) (effectiveness 140) (resilience 144) (critical_rate 0%) (critical_damage 188%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else "(critical_rate 0%)"
    let source =
        [ dummy; "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter n noa blue (growth %d) (gauge 100) %s)" growth ownStats
          " (fighter a dummy blue (critical_damage 180%)) (fighter e dummy red) (act n kaizer-knuckle e))" ]
        |> String.concat "\n"
    let result = run source
    for id in ["n"; "a"] do
        eq (Rational.ofDecimal (decimal expected / 100m)) (EffectiveStats.value result.State result.State.Units[id] CriticalDamageStat)
    eq ap result.State.Units["n"].ActionPoints

[<TestCase(1,0,150)>]
[<TestCase(2,0,160)>]
[<TestCase(3,0,170)>]
[<TestCase(4,0,180)>]
[<TestCase(5,0,190)>]
[<TestCase(1,1,270)>]
[<TestCase(5,1,342)>]
[<TestCase(1,2,270)>]
[<TestCase(5,2,342)>]
[<TestCase(1,3,270)>]
[<TestCase(5,3,342)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor noa blue (stat_source assembled) (speed 100) (max_hp 8000) (defense 0) (effectiveness 0) (resilience 0) (critical_damage 180%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%) (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (kaizer-knuckle {level})))
      (fighter enemy coefficient-dummy red )
       (act actor kaizer-knuckle {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "kaizer-knuckle")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,216)>]
[<TestCase(2,0,235)>]
[<TestCase(3,0,247)>]
[<TestCase(4,0,267)>]
[<TestCase(5,0,281)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor noa blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 100%%) (damage_increase 0%%) (levels (kaizer-cannon {level})))
      (fighter enemy coefficient-dummy red )
      (fighter sacrificed coefficient-dummy red) (act actor kaizer-knuckle sacrificed))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,150)>]
[<TestCase(2,0,160)>]
[<TestCase(3,0,160)>]
[<TestCase(4,0,170)>]
[<TestCase(5,0,180)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor noa blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (noa-kaizer-x {level})))
      (fighter enemy coefficient-dummy red )
       (act actor noa-kaizer-x {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,80)>]
[<TestCase(2,120)>]
[<TestCase(3,160)>]
let auditBurstCritBuffEndsBeforeKaizerCannon tier cost =
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter actor noa blue (gauge 100) (growth 5) (ap {cost}) (attack 100) (critical_rate 0%%))
      (fighter e foe red)
      (act actor kaizer-knuckle (burst {tier}) e))
    """
    let hits = result.Events |> List.choose (function
        | DamageResolved r -> r.Context.Origin |> Option.map (fun a -> a.Action.Choice.SkillId,r.Context.Profile.IsCritical)
        | _ -> None)
    eq true (hits |> List.exists ((=) ("kaizer-knuckle",true)))
    eq true (hits |> List.exists ((=) ("kaizer-cannon",false)))
    eq false (result.State.Units["actor"].Statuses.ContainsKey "noa-burst-critical")
