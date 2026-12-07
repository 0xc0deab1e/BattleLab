module BattleLab.Dsl.MaxieTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in [ "units/maxie.battle"; "statuses/maxie-growth-attack.battle"
                    "statuses/outerplane-attack-up.battle"; "statuses/outerplane-penetration-up.battle" ] do
          yield file, File.ReadAllText(Path.Combine(root, file)) ]
let private fixture = """
(unit maxie-test-mage
 (stats (speed 80) (max_hp 1000) (attack 100))
 (battle_type mage)
 (skill poke (input_targets enemies 1) (effect hit (targets chosen (attack_contact))))
 (skill sweep (input_targets none) (effect hit (targets enemies (attack_contact))))
 (skill idle (input_targets none)))
(unit maxie-test-ranger
 (stats (speed 80) (max_hp 1000) (attack 100))
 (battle_type ranger)
 (skill poke (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
(unit maxie-test-defender
 (stats (speed 80) (max_hp 1000) (attack 100))
 (battle_type defender)
 (skill idle (input_targets none)))
"""
let private simulate scenario =
    Dsl.loadMany (("maxie-test.battle", fixture + scenario) :: pack) |> ok |> Scenario.run |> ok
let private maxieContacts (result: ScenarioResult) =
    result.Events |> List.choose (function
        | UnquantifiedAttackHit(trace, id, _) when trace.Action.ActorId = "m" -> Some(trace.Action.Kind, id)
        | _ -> None)

[<TestCase(1, 25, 4)>]
[<TestCase(3, 25, 3)>]
[<TestCase(5, 40, 3)>]
let mageAreaQueuesOneHighestAttackFollowUpAndFiltersAp (level: int) gauge cooldown =
    let frame =
        [ "(scenario (seed 17) (max_turns 1)"
          $" (fighter m maxie blue (levels (together-as-one {level})))"
          " (fighter a maxie-test-mage blue (gauge 100))"
          " (fighter r maxie-test-ranger blue)"
          " (fighter d maxie-test-defender blue)"
          " (fighter e maxie-test-defender red)"
          " (fighter f maxie-test-defender red (attack 250))"
          " (act a sweep))" ] |> String.concat "\n"
    let result = simulate frame
    eq [ (FollowUp, "f") ] (maxieContacts result)
    let units = result.State.Units
    eq (Rational.ofInt gauge) units["m"].Gauge
    eq cooldown units["m"].Cooldowns["together-as-one"]
    for id in [ "m"; "a"; "r" ] do eq 25 units[id].ActionPoints
    eq 0 units["d"].ActionPoints

[<TestCase("ranger", "poke")>]
[<TestCase("mage", "idle")>]
let nonMageHitsAndNonAttackingMageActionsDoNotFollowUp (battleType: string) skill =
    let action = if skill = "poke" then " (act a poke e))" else " (act a idle))"
    let frame =
        [ "(scenario (seed 17) (max_turns 1)"
          " (fighter m maxie blue)"
          $" (fighter a maxie-test-{battleType} blue (gauge 100))"
          " (fighter e maxie-test-defender red)"
          action ] |> String.concat "\n"
    let result = simulate frame
    eq [] (maxieContacts result)
    eq 0 result.State.Units["m"].ActionPoints

[<TestCase(1, 0, 0, 10)>]
[<TestCase(5, 0, 0, 20)>]
[<TestCase(1, 2, 90, 10)>]
[<TestCase(5, 3, 120, 60)>]
let basicAndBurstKeepOwnPriorityAndQueueOnlyBurstThree (level: int) burst (cost: int) gauge =
    let choice = if burst = 0 then "e" else $"(burst {burst}) e"
    let frame =
        [ "(scenario (seed 17) (max_turns 1)"
          $" (fighter m maxie blue (growth 5) (gauge 100) (levels (playing-with-fire {level}) (together-as-one 5)) (ap {cost}))"
          " (fighter e maxie-test-defender red)"
          " (fighter f maxie-test-defender red (attack 250))"
          $" (act m playing-with-fire {choice}))" ] |> String.concat "\n"
    let result = simulate frame
    let contacts = if burst = 3 then [ Selected, "e"; FollowUp, "f" ] else [ (Selected, "e") ]
    eq contacts (maxieContacts result)
    eq (Rational.ofInt gauge) result.State.Units["m"].Gauge
    eq (if burst = 3 then 25 else 0) result.State.Units["m"].ActionPoints

[<Test>]
let burstTwoResetsAnAlreadyActiveFollowUpCooldown () =
    let frame = """
(scenario (seed 17) (max_turns 2)
 (fighter a maxie-test-mage blue (gauge 101))
 (fighter m maxie blue (levels (together-as-one 5)) (gauge 100) (ap 65))
 (fighter e maxie-test-defender red)
 (act a poke e)
 (act m playing-with-fire (burst 2) e))
"""
    let result = simulate frame
    eq [ FollowUp, "e"; Selected, "e" ] (maxieContacts result)
    eq None (result.State.Units["m"].Cooldowns |> Map.tryFind "together-as-one" |> Option.filter (fun cd -> cd > 0))
    eq 0 result.State.Units["m"].ActionPoints

[<TestCase(1, 4, 1, false)>]
[<TestCase(4, 3, 1, false)>]
[<TestCase(5, 3, 2, true)>]
let ultimateUsesLevelCooldownAndSharedBuffs (level: int) cooldown turns penetration =
    let frame =
        [ "(scenario (seed 17) (max_turns 1)"
          $" (fighter m maxie blue (gauge 100) (levels (little-sister-attack {level})))"
          " (fighter e maxie-test-defender red)"
          " (fighter f maxie-test-defender red)"
          " (act m little-sister-attack))" ] |> String.concat "\n"
    let result = simulate frame
    eq [ Selected, "e"; Selected, "f" ] (maxieContacts result)
    let own = result.State.Units["m"]
    eq cooldown own.Cooldowns["little-sister-attack"]
    eq (Some turns) own.Statuses["outerplane-attack-up"].Head.RemainingTurns
    eq penetration (Map.containsKey "outerplane-penetration-up" own.Statuses)

[<TestCase(3, "", 100, 0, false)>]
[<TestCase(4, "", 105, 0, false)>]
[<TestCase(6, "(equipment maxie-ee-plus10)", 110, 25, true)>]
let growthAndEquipmentDoNotReapplyAssembledOwnerAttack (rank: int) (equipment: string) allyAttack ap hasBuff =
    let stats = "(stat_source assembled) (speed 162) (max_hp 6526) (attack 200) (defense 1382) (effectiveness 190) (resilience 144) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 2.4%) (critical_damage_reduction 0%)"
    let frame =
        [ "(scenario (seed 17) (max_turns 1)"
          $" (fighter m maxie blue (growth {rank}) {stats} {equipment})"
          " (fighter a maxie-test-mage blue (gauge 100))"
          " (fighter e maxie-test-defender red)"
          " (act a idle))" ] |> String.concat "\n"
    let result = simulate frame
    let own = result.State.Units["m"]
    eq (Rational.ofInt allyAttack) (EffectiveStats.value result.State result.State.Units["a"] AttackStat)
    eq (Rational.ofInt (if hasBuff then 260 else 200)) (EffectiveStats.value result.State own AttackStat)
    eq ap own.ActionPoints
    eq hasBuff (Map.containsKey "outerplane-attack-up" own.Statuses)
