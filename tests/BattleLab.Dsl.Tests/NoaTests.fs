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
    [ "units/noa.battle"; "statuses/noa-kaizer-energy.battle"; "statuses/noa-growth-critical.battle"
      "statuses/outerplane-critical-up.battle" ]
    |> List.map read
let private run source = Dsl.loadMany (("noa-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
let private energy (unit: BattleUnit) =
    unit.Statuses |> Map.tryFind "noa-kaizer-energy" |> Option.map (fun entries -> entries.Head.Stacks) |> Option.defaultValue 0

[<TestCase("0%", 0, 0, false, 0)>]
[<TestCase("100%", 0, 0, true, 0)>]
[<TestCase("50%", 0, 0, false, 1)>]
[<TestCase("50%", 0, 2, true, 1)>]
[<TestCase("0%", 1, 0, true, 0)>]
let criticalKnuckleQueuesOneNonDamagingAreaCannon rate burst seed critical draws =
    let ap, selected = if burst = 1 then 80, "(burst 1) " else 0, ""
    let source =
        [ dummy; sprintf "(scenario (seed %d) (max_turns 1)" seed
          sprintf " (fighter n noa blue (growth 3) (gauge 100) (critical_rate %s) (ap %d))" rate ap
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
            | UnquantifiedAttackHit (trace, id, _) when trace.Action.Choice.SkillId = "kaizer-cannon" -> Some id
            | _ -> None)
    eq (if critical then ["e"; "f"] else []) (List.sort cannonTargets)
    eq (if critical then 2 else 1) (energy unit)
    eq 0 unit.ActionPoints
    eq (bigint (draws: int)) result.State.Random.DrawCount
    eq false (result.Events |> List.exists (function AttackHit _ | DamageApplied _ | DamageCalculated _ | HpChanged _ -> true | _ -> false))

[<Test>]
let assistCriticalDoesNotGrantEnergyOrQueueCannon () =
    let source =
        [ dummy
          "(unit caller (stats (speed 150) (max_hp 1000))"
          " (skill call (input_targets enemies 1) (effect assist (targets other_allies (assist)))))"
          "(scenario (seed 17) (max_turns 1)"
          " (fighter c caller blue (gauge 100)) (fighter n noa blue (critical_rate 100%))"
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
          sprintf " (fighter n noa blue (growth %d) (gauge 100) (critical_rate 0%%) (ap %d))" growth ap
          " (fighter e dummy red) (act n noa-kaizer-x)"
          sprintf " (act n kaizer-knuckle (burst %d) e))" tier ]
        |> String.concat "\n"
    let result = run source
    let unit = result.State.Units["n"]
    eq 0 unit.ActionPoints
    eq cooldown (unit.Cooldowns |> Map.tryFind "noa-kaizer-x" |> Option.defaultValue 0)
    eq 2 (energy unit)

[<Test>]
let kaizerXConsumesFiveWithoutChangingHealth () =
    let _, scenario = read "scenarios/noa-kaizer-cycle.battle"
    let result = run scenario
    let removed =
        result.Events |> List.choose (function
            | StatusRemoved ("n", "noa-kaizer-energy", instance, _) -> Some instance.Stacks
            | _ -> None)
    eq [5] removed
    eq 0 (energy result.State.Units["n"])
    eq 5000 result.State.Units["e"].Hp
    eq 5000 result.State.Units["f"].Hp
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
