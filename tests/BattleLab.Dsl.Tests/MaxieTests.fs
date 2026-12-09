module BattleLab.Dsl.MaxieTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in [ "units/maxie.battle"; "statuses/maxie-growth-attack.battle"; "statuses/maxie-burn.battle"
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
    BattleLab.Dsl.ChainPackFixtures.load (("maxie-test.battle", fixture + scenario) :: pack) |> ok |> Scenario.run |> ok
let private maxieContacts (result: ScenarioResult) =
    result.Events |> List.choose (function
        | DamageResolved row when row.Context.SourceId = "m" -> row.Context.Origin |> Option.map (fun x -> x.Action.Kind, row.Context.TargetId)
        | _ -> None)


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/maxie.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 25, 4)>]
[<TestCase(3, 25, 3)>]
[<TestCase(5, 40, 3)>]
let mageAreaQueuesOneHighestAttackFollowUpAndFiltersAp (level: int) gauge cooldown =
    let frame =
        [ "(scenario (seed 17) (max_turns 1)"
          $" (fighter m maxie blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (levels (together-as-one {level})))"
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
          " (fighter m maxie blue (attack 100) (critical_rate 0%) (damage_increase 0%))"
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
          $" (fighter m maxie blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth 5) (gauge 100) (levels (playing-with-fire {level}) (together-as-one 5)) (ap {cost}))"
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
 (fighter m maxie blue (attack 100) (critical_rate 0%) (damage_increase 0%) (levels (together-as-one 5)) (gauge 100) (ap 65))
 (fighter e maxie-test-defender red)
 (act a poke e)
 (act m playing-with-fire (burst 2) e))
"""
    let result = simulate frame
    eq [ FollowUp, "e"; Selected, "e" ] (maxieContacts result)
    eq None (result.State.Units["m"].Cooldowns |> Map.tryFind "together-as-one" |> Option.filter (fun cd -> cd > 0))
    eq 0 result.State.Units["m"].ActionPoints

[<TestCase(1, 4, 1, true)>]
[<TestCase(4, 3, 1, true)>]
[<TestCase(5, 3, 2, true)>]
let ultimateUsesLevelCooldownAndSharedBuffs (level: int) cooldown turns penetration =
    let frame =
        [ "(scenario (seed 17) (max_turns 1)"
          $" (fighter m maxie blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (little-sister-attack {level})))"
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

[<TestCase(1,0,130)>]
[<TestCase(2,0,140)>]
[<TestCase(3,0,150)>]
[<TestCase(4,0,160)>]
[<TestCase(5,0,160)>]
[<TestCase(1,1,130)>]
[<TestCase(5,1,160)>]
[<TestCase(1,2,130)>]
[<TestCase(5,2,160)>]
[<TestCase(1,3,130)>]
[<TestCase(5,3,160)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor maxie blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (playing-with-fire {level})))
      (fighter enemy coefficient-dummy red )
       (act actor playing-with-fire {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "playing-with-fire")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,170)>]
[<TestCase(2,0,180)>]
[<TestCase(3,0,180)>]
[<TestCase(4,0,195)>]
[<TestCase(5,0,195)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (unit caster-unit (stats (speed 1) (max_hp 1000)) (battle_type mage) (skill poke (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor maxie blue  (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (together-as-one {level})))
      (fighter enemy coefficient-dummy red )
      (fighter caster caster-unit blue (gauge 100)) (act caster poke enemy))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,110)>]
[<TestCase(2,0,120)>]
[<TestCase(3,0,120)>]
[<TestCase(4,0,120)>]
[<TestCase(5,0,120)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor maxie blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (little-sister-attack {level})))
      (fighter enemy coefficient-dummy red )
       (act actor little-sister-attack {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,1)>]
[<TestCase(2,1)>]
[<TestCase(3,1)>]
[<TestCase(4,1)>]
[<TestCase(5,2)>]
let auditUltimateAttackAndPenetrationBuffStartAfterDamage level turns =
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s maxie blue (growth 3) (gauge 100) (attack 100)
        (levels (little-sister-attack {level})))
      (fighter e foe red)
      (act s little-sister-attack))
    """
    for id in ["outerplane-attack-up";"outerplane-penetration-up"] do
        eq (Some turns) result.State.Units["s"].Statuses[id].Head.RemainingTurns
        let apply = result.Events |> List.findIndex (function StatusApplied("s", actual, _) when actual=id -> true | _ -> false)
        let damage = result.Events |> List.findIndex (function DamageResolved row when row.Context.TargetId="e" -> true | _ -> false)
        eq true (damage < apply)

[<TestCase(1,1)>]
[<TestCase(2,1)>]
[<TestCase(3,2)>]
[<TestCase(5,2)>]
let auditUltimateAppliesTwoIndependentBurnsAtRankedDuration level duration =
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter s maxie blue (growth 3) (gauge 100) (effectiveness 999)
        (levels (little-sister-attack {level})))
      (fighter e foe red) (fighter f foe red)
      (act s little-sister-attack))
    """
    for id in ["e";"f"] do
        let burns = result.State.Units[id].Statuses["maxie-burn"]
        eq 2 burns.Length
        eq [Some duration;Some duration] (burns |> List.map _.RemainingTurns)

[<TestCase("",false)>]
[<TestCase("(equipment maxie-ee)",true)>]
[<TestCase("(equipment maxie-ee maxie-ee-plus10)",true)>]
let auditEquipmentBurnIsOnSingleFollowUpTarget equipment burns =
    let result = simulate $"""
    (scenario (seed 17) (max_turns 1)
      (fighter m maxie blue (growth 5) (attack 10) (effectiveness 999) {equipment})
      (fighter a maxie-test-mage blue (gauge 100))
      (fighter e maxie-test-defender red)
      (fighter f maxie-test-defender red (attack 250))
      (act a sweep))
    """
    eq false (result.State.Units["e"].Statuses.ContainsKey "maxie-burn")
    let burn = result.State.Units["f"].Statuses |> Map.tryFind "maxie-burn"
    eq burns (Option.isSome burn)
    burn |> Option.iter (fun xs ->
        eq 1 xs.Length
        eq (Some 2) xs.Head.RemainingTurns)
