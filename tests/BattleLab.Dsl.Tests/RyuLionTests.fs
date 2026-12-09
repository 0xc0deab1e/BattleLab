module BattleLab.Dsl.RyuLionTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/ryu-lion.battle"; "statuses/ryu-buff-lock.battle"; "statuses/outerplane-speed-up.battle"; "statuses/mystic-sage-ame-growth-speed.battle" ]
    |> List.map read
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("ryu-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private dummy = "(unit ryu-fixture (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))"
let private cooldown key (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind key |> Option.defaultValue 0
let private speedBuff (unit: BattleUnit) = unit.Statuses.ContainsKey "outerplane-speed-up"
let private growthSpeed (unit: BattleUnit) = unit.Statuses["mystic-sage-ame-growth-speed"].Head.Stacks


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/ryu-lion.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 2, true, 3)>]
[<TestCase(2, 2, true, 3)>]
[<TestCase(3, 1, true, 3)>]
[<TestCase(4, 0, false, 3)>]
[<TestCase(5, 0, true, 1)>]
let surgeFollowsUpOnFastestWithIndependentAllyRolls level ct ownerSpeed (draws: int) =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 1)"
          sprintf " (fighter r ryu-lion blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (surge %d) (aero-mana %d)))" level level
          " (fighter a ryu-fixture blue)"
          " (fighter slow ryu-fixture red (speed 80))"
          " (fighter fast ryu-fixture red (speed 120))"
          " (act r surge slow))" ]
        |> String.concat "\n"
    let result = run source
    let state = result.State.Units
    let uses = result.Events |> List.choose (function SkillUsed t -> Some(t.Action.Kind, t.Action.Choice.SkillId, t.Action.Choice.Targets) | _ -> None)
    eq [(Selected, "surge", ["slow"]); (FollowUp, "aero-mana", ["fast"])] uses
    eq ct (cooldown "aero-mana" state["r"])
    eq ownerSpeed (speedBuff state["r"])
    eq true (speedBuff state["a"])
    eq (bigint draws) result.State.Random.DrawCount

[<TestCase(1, 10, 4)>]
[<TestCase(3, 10, 3)>]
[<TestCase(4, 10, 3)>]
[<TestCase(5, 20, 3)>]
let luminousWindGrantsEachAllyPriorityAtItsLevel level points ct =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 1)"
          sprintf " (fighter r ryu-lion blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (luminous-wind %d)))" level
          " (fighter a ryu-fixture blue)"
          " (fighter e ryu-fixture red)"
          " (act r luminous-wind e))" ]
        |> String.concat "\n"
    let result = run source
    let state = result.State.Units
    eq (Rational.ofInt points) state["r"].Gauge
    eq (Rational.ofInt points) state["a"].Gauge
    eq (Rational.ofInt 0) state["e"].Gauge
    eq ct (cooldown "luminous-wind" state["r"])

[<Test>]
let registeredBurstUsesAPAndKeepsIndependentFollowUp () =
    let result = run (read "scenarios/ryu-lion-rampaging-strike.battle" |> snd)
    eq 25 result.State.Units["r"].ActionPoints
    eq (Rational.ofInt 100) result.State.Units["r"].Gauge
    eq 1 (growthSpeed result.State.Units["r"])
    eq 1 (growthSpeed result.State.Units["a"])
    eq true (speedBuff result.State.Units["a"])
    eq false (result.State.Units["fast"].Statuses.ContainsKey "mystic-sage-ame-growth-speed")

[<Test>]
let growthSpeedCapsAtFiveStacks () =
    let source =
        ([ dummy; "(scenario (seed 97) (max_turns 6)"
           " (fighter r ryu-lion blue (attack 10) (critical_rate 0%) (damage_increase 0%) (growth 4) (gauge 100) (levels (aero-mana 5)))"
           " (fighter a ryu-fixture blue)"
           " (fighter e ryu-fixture red)" ]
         @ List.replicate 5 " (act r surge e)"
         @ [" (act r surge e))"])
        |> String.concat "\n"
    let result = run source
    eq 5 (growthSpeed result.State.Units["r"])
    eq 5 (growthSpeed result.State.Units["a"])


[<TestCase(1, 2)>]
[<TestCase(5, 3)>]
let surgeCooldownReductionIsOutcomeOfItsLevelChance level ct =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 2)"
          sprintf " (fighter r ryu-lion blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (surge %d) (aero-mana 5)))" level
          " (fighter e ryu-fixture red)"
          " (act r luminous-wind e)"
          " (act r surge e))" ]
        |> String.concat "\n"
    let result = run source
    eq ct (cooldown "luminous-wind" result.State.Units["r"])

[<TestCase(5, false)>]
[<TestCase(6, true)>]
let sixStarAddsEntrySpeedButBothGetEntryAP growth expected =
    let source =
        [ dummy; "(scenario (seed 97) (max_turns 1)"
          sprintf " (fighter r ryu-lion blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth %d) (gauge 100))" growth
          " (fighter e ryu-fixture red)"
          " (act r luminous-wind e))" ]
        |> String.concat "\n"
    let result = run source
    eq 25 result.State.Units["r"].ActionPoints
    eq expected (result.Events |> List.exists (function StatusApplied("r", "outerplane-speed-up", _) -> true | _ -> false))

[<TestCase(1,0,162)>]
[<TestCase(2,0,175)>]
[<TestCase(3,0,175)>]
[<TestCase(4,0,187)>]
[<TestCase(5,0,212)>]
[<TestCase(1,1,162)>]
[<TestCase(5,1,212)>]
[<TestCase(1,2,227)>]
[<TestCase(5,2,297)>]
[<TestCase(1,3,228)>]
[<TestCase(5,3,298)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor ryu-lion blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (surge {level})))
      (fighter enemy coefficient-dummy red )
       (act actor surge {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "surge")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,212)>]
[<TestCase(2,0,225)>]
[<TestCase(3,0,225)>]
[<TestCase(4,0,225)>]
[<TestCase(5,0,250)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor ryu-lion blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (aero-mana {level})))
      (fighter enemy coefficient-dummy red )
       (act actor surge enemy))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "aero-mana")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,337)>]
[<TestCase(2,0,350)>]
[<TestCase(3,0,350)>]
[<TestCase(4,0,350)>]
[<TestCase(5,0,375)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor ryu-lion blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100) (speed 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (luminous-wind {level})))
      (fighter enemy coefficient-dummy red )
       (act actor luminous-wind {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("",10000,20)>]
[<TestCase("(combat_tags boss)",10000,40)>]
[<TestCase("",40,40)>]
[<TestCase("(combat_tags boss)",40,40)>]
let ryuHighestAttackReceivesAtMostOneBossOrDefeatReward tag hp points =
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000)) {tag} (skill wait (input_targets none)))
    (unit other (stats (speed 1) (max_hp 10000) (attack 5000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r ryu-lion blue (growth 3) (gauge 100) (attack 100) (levels (luminous-wind 5)))
      (fighter a other blue)
      (fighter e foe red (hp {hp})) (fighter f other red)
      (act r luminous-wind e))
    """
    eq (Rational.ofInt points) result.State.Units["a"].Gauge

[<TestCase(1,60)>]
[<TestCase(2,90)>]
[<TestCase(3,120)>]
let ryuBurstCarriesBuffLockAndUsesThirtyPenetration tier cost =
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900) (resilience 99999)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r ryu-lion blue (growth 5) (gauge 100) (attack 100) (ap {cost}))
      (fighter e foe red)
      (act r surge (burst {tier}) e))
    """
    eq (Some 2) result.State.Units["e"].Statuses["ryu-buff-lock"].Head.RemainingTurns
    let profiles = result.Events |> List.choose (function
        | DamageResolved row when row.Context.Origin |> Option.exists (fun t -> t.Action.Choice.SkillId = "surge") -> Some row.Context.Profile.Policy.PenetrationBonus
        | _ -> None)
    eq false profiles.IsEmpty
    for penetration in profiles do
        eq (3I*penetration.Denominator) (10I*penetration.Numerator)
