module BattleLab.Dsl.ReyTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/rey.battle"; "statuses/rey-action-pierce.battle"; "statuses/rey-natural-talent.battle"; "statuses/rey-reset-pending.battle"
      "statuses/rey-growth-critical.battle" ]
    |> List.map read

let private run source = BattleLab.Dsl.ChainPackFixtures.load (("rey-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private talent (unit: BattleUnit) = unit.Statuses["rey-natural-talent"].Head.Stacks
let private cooldown skill (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind skill |> Option.defaultValue 0


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/rey.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(3, "water", 1, 20)>]
[<TestCase(4, "earth", 2, 0)>]
let bladeDanceUsesRawLevelAndElement level element stacks ap =
    let source =
        [ "(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rey blue (growth 3) (gauge 100) (levels (blade-dance %d)))" level
          sprintf " (fighter e dummy red (element %s))" element
          " (act r blade-dance e))" ]
        |> String.concat "\n"
    let unit = (run source).State.Units["r"]
    eq stacks (talent unit)
    eq ap unit.ActionPoints

[<TestCase(1, 3, 80, 1)>]
[<TestCase(2, 3, 120, 1)>]
let pulseBurstKeepsTierOneCooldownEffect tier growth cost expected =
    let source =
        [ "(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rey blue (growth %d) (gauge 100) (ap %d))" growth cost
          " (fighter e dummy red)"
          sprintf " (act r pulse-release (burst %d) e))" tier ]
        |> String.concat "\n"
    let unit = (run source).State.Units["r"]
    eq 0 unit.ActionPoints
    eq expected (cooldown "pulse-release" unit)
    eq 1 (talent unit)

[<Test>]
let maxTalentClearsUltimateAndTheNextOwnTurnRebuilds () =
    let _, scenario = read "scenarios/rey-natural-talent.battle"
    let result = run scenario
    let unit = result.State.Units["r"]
    let consumed =
        result.Events |> List.choose (function
            | StatusRemoved ("r", "rey-natural-talent", status, _) -> Some status.Stacks
            | _ -> None)
    eq [ 5 ] consumed
    eq 4 (talent unit)
    eq 2 (cooldown "faster-than-bullets" unit)
    eq 65 unit.ActionPoints
    eq false (unit.Statuses.ContainsKey "rey-reset-pending")

[<Test>]
let burstThreeContactsBothEnemiesAndClearsUltimate () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 3)
 (fighter r rey blue (growth 5) (gauge 100) (ap 160) (levels (faster-than-bullets 2)))
 (fighter e dummy red)
 (fighter f dummy red)
 (act r faster-than-bullets e)
 (act r pulse-release (burst 3))
 (act r faster-than-bullets f))
"""
    let contacts =
        result.Events |> List.choose (function
            | DamageResolved row when (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "pulse-release")) -> Some row.Context.TargetId
            | _ -> None)
    eq [ "e"; "f" ] (List.sort contacts)
    eq 0 result.State.Units["r"].ActionPoints

[<TestCase(false)>]
[<TestCase(true)>]
let growthKeepsAllyBonusWithoutReapplyingAssembledOwner assembled =
    let ownStats =
        if assembled then
            "(stat_source assembled) (speed 136) (max_hp 7618) (attack 2665) (defense 1326) (effectiveness 140) (resilience 144) (critical_rate 20%) (critical_damage 188%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else ""
    let source =
        [ "(unit dummy (stats (speed 1) (max_hp 10000) (critical_damage 180%)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rey blue (growth 6) (gauge 100) %s)" ownStats
          " (fighter a dummy blue) (fighter e dummy red)"
          " (act r blade-dance e))" ]
        |> String.concat "\n"
    let result = run source
    let value id = EffectiveStats.value result.State result.State.Units[id] CriticalDamageStat
    eq (Rational.ofDecimal 1.88m) (value "r")
    eq (Rational.ofDecimal 1.88m) (value "a")
    eq 25 result.State.Units["r"].ActionPoints

[<TestCase(1,0,150)>]
[<TestCase(2,0,160)>]
[<TestCase(3,0,170)>]
[<TestCase(4,0,170)>]
[<TestCase(5,0,190)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor rey blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (blade-dance {level})))
      (fighter enemy coefficient-dummy red )
       (act actor blade-dance {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,190)>]
[<TestCase(2,0,200)>]
[<TestCase(3,0,200)>]
[<TestCase(4,0,215)>]
[<TestCase(5,0,230)>]
[<TestCase(1,1,247)>]
[<TestCase(5,1,299)>]
[<TestCase(1,2,247)>]
[<TestCase(5,2,299)>]
[<TestCase(1,3,333)>]
[<TestCase(5,3,385)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (true && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor rey blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (pulse-release {level})))
      (fighter enemy coefficient-dummy red )
       (act actor pulse-release {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,250)>]
[<TestCase(2,0,250)>]
[<TestCase(3,0,260)>]
[<TestCase(4,0,270)>]
[<TestCase(5,0,290)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor rey blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (faster-than-bullets {level})))
      (fighter enemy coefficient-dummy red )
       (act actor faster-than-bullets {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("water","striker",0,300)>]
[<TestCase("earth","healer",1,300)>]
[<TestCase("water","healer",2,300)>]
[<TestCase("earth","striker",0,0)>]
let pulsePiercesWaterOrHealersOnlyOnce element battleType tier (pierce:int) =
    let burst = if tier=0 then "" else $" (burst {tier})"
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element {element}) (battle_type {battleType})
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r rey blue (element {element}) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (growth 5) (ap 160))
      (fighter e foe red)
      (act r pulse-release{burst} e))
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = 1900I; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = (if tier=0 then 1000I else 1300I)
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000 - result.State.Units["e"].Hp))
    eq false (Map.containsKey "rey-action-pierce" result.State.Units["r"].Statuses)

[<TestCase(4, false, 0, 1000)>]
[<TestCase(5, false, 300, 1000)>]
[<TestCase(5, true, 300, 1300)>]
let ultimateConsumesFiveToPierceAndBossDamageIsIndependent stacks boss (pierce:int) (multiplier:int) =
    let tags = if boss then "(combat_tags boss)" else ""
    let applications = List.replicate stacks "(apply rey-natural-talent)" |> String.concat " "
    let result = run $"""
    (unit prep (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))
      (passive (trigger start entered_battle owner 1 (each other_allies {applications}))))
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element earth) {tags} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r rey blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (growth 3))
      (fighter a prep blue) (fighter e foe red)
      (act r faster-than-bullets e))
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = 2500I; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = bigint multiplier
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000-result.State.Units["e"].Hp))
    eq (if stacks=5 then 0 else 3) (cooldown "faster-than-bullets" result.State.Units["r"])
