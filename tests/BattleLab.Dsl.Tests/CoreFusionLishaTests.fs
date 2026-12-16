module BattleLab.Dsl.CoreFusionLishaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in ["units/core-fusion-lisha.battle"; "statuses/cf-lisha-action-pierce.battle"; "statuses/core-fusion-lisha-gear-attack.battle"
                   "statuses/outerplane-attack-up.battle"; "statuses/outerplane-critical-damage-up.battle"
                   "statuses/outerplane-penetration-up.battle"; "statuses/lisha-growth-critical.battle"; "statuses/cf-lisha-team-mage-damage.battle"] do
        yield file, File.ReadAllText(Path.Combine(root, file)) ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("fusion-lisha-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private contacts skill events =
    events |> List.choose (function
        | DamageResolved row when (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = skill)) -> Some row.Context.TargetId
        | _ -> None)
let private duration id (unit: BattleUnit) = unit.Statuses[id].Head.RemainingTurns
let private gauge expected (unit: BattleUnit) = eq (Rational.ofInt expected) unit.Gauge


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/core-fusion-lisha.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 3, 2)>]
[<TestCase(3, 2, 2)>]
[<TestCase(5, 2, 3)>]
let unbuffedStormUsesTwoTargetsAndOneEarthPriority level cooldown span =
    let result = run $"""
    (unit foe (stats (speed 10) (max_hp 10000)) (element earth) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l core-fusion-lisha blue (gauge 100) (levels (fierce-lightning-storm {level})))
      (fighter a foe red) (fighter b foe red) (fighter c foe red)
      (act l fierce-lightning-storm a c))
    """
    eq ["a"; "c"] (contacts "fierce-lightning-storm" result.Events)
    let lisha = result.State.Units["l"]
    eq cooldown lisha.Cooldowns["fierce-lightning-storm"]
    eq (Some span) (duration "outerplane-penetration-up" lisha)
    gauge 30 lisha

[<Test>]
let ultimateBuffChangesStormToOneTargetAndReducesUltimate () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/core-fusion-lisha-walpurgis-cycle.battle")) |> run
    eq ["e"; "w"] (contacts "walpurgis-light" result.Events)
    eq ["e"] (contacts "fierce-lightning-storm" result.Events)
    let lisha = result.State.Units["l"]
    eq 1 lisha.Cooldowns["walpurgis-light"]
    eq (Some 2) (duration "outerplane-critical-damage-up" lisha)
    eq 25 lisha.ActionPoints
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State lisha CriticalRateStat)

[<Test>]
let burstThreeUsesAreaAndTakesImmediateExtraTurn () =
    let result = run """
    (unit foe (stats (speed 200) (max_hp 10000)) (element water) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter l core-fusion-lisha blue (gauge 100) (ap 160) (levels (swoosh-zap 5)))
      (fighter a foe red (gauge 99)) (fighter b foe red) (fighter c foe red)
      (act l fierce-lightning-storm (burst 3)) (act l swoosh-zap b))
    """
    eq ["a"; "b"; "c"] (contacts "fierce-lightning-storm" result.Events)
    eq ["b"] (contacts "swoosh-zap" result.Events)
    let lisha = result.State.Units["l"]
    eq 0 lisha.ActionPoints
    eq (Some 2) (duration "outerplane-attack-up" lisha)

// Seed 17 selects bucket 3 of 5: it fails at 60% and succeeds at 80%.
[<TestCase(1, false, 1)>]
[<TestCase(2, false, 1)>]
[<TestCase(3, true, 1)>]
[<TestCase(4, true, 1)>]
[<TestCase(5, true, 2)>]
let basicBuffPrecedesContactAtEveryLevel level grants span =
    let result = run $"""
    (unit foe (stats (speed 10) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l core-fusion-lisha blue (gauge 100) (levels (swoosh-zap {level})))
      (fighter a foe red)
      (act l swoosh-zap a))
    """
    let beforeContact =
        result.Events |> List.takeWhile (function
           | DamageResolved row -> not (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "swoosh-zap"))
           | _ -> true)
    eq grants (beforeContact |> List.exists (function StatusApplied("l", "outerplane-attack-up", _) -> true | _ -> false))
    let status = Map.tryFind "outerplane-attack-up" result.State.Units["l"].Statuses
    eq (if grants then Some span else None) (status |> Option.bind (fun rows -> rows.Head.RemainingTurns))

[<TestCase("mage", 5)>]
[<TestCase("striker", 0)>]
let plusTenCountsOnlyOtherMageActionsAndCapsAtFive battleType stacks =
    let result = run $"""
    (unit ally (stats (speed 1000) (max_hp 10000)) (battle_type {battleType}) (skill wait (input_targets none)))
    (unit foe (stats (speed 10) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 6)
      (fighter a ally blue (gauge 100))
      (fighter l core-fusion-lisha blue (speed 1) (equipment core-fusion-lisha-ee-plus10))
      (fighter e foe red)
      (act a wait) (act a wait) (act a wait) (act a wait) (act a wait) (act a wait))
    """
    let lisha = result.State.Units["l"]
    eq stacks (lisha.Statuses |> Map.tryFind "core-fusion-lisha-gear-attack" |> Option.map (fun rows -> rows.Head.Stacks) |> Option.defaultValue 0)

[<Test>]
let assembledCritDoesNotReapplyTranscendence () =
    let result = run """
    (unit foe (stats (speed 10) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter m core-fusion-lisha blue (growth 5))
      (fighter l core-fusion-lisha blue (growth 6) (stat_source assembled)
        (speed 124) (max_hp 7665) (attack 2679) (defense 1217) (critical_rate 21%)
        (critical_damage 180%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%)
        (critical_damage_reduction 0%) (final_damage_increase 0%) (final_damage_reduction 0%)
        (effectiveness 140) (resilience 130))
      (fighter e foe red (gauge 100)) (act e wait))
    """
    eq (Rational.ofDecimal 0.18m) (EffectiveStats.value result.State result.State.Units["m"] CriticalRateStat)
    eq (Rational.ofDecimal 0.21m) (EffectiveStats.value result.State result.State.Units["l"] CriticalRateStat)
    eq 25 result.State.Units["l"].ActionPoints

[<TestCase(1,0,169)>]
[<TestCase(2,0,182)>]
[<TestCase(3,0,182)>]
[<TestCase(4,0,195)>]
[<TestCase(5,0,195)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 130%%)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (unit prep-unit (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)) (passive (trigger prep entered_battle owner 1 (targets other_allies (apply outerplane-attack-up)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-lisha blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (swoosh-zap {level})))
      (fighter enemy coefficient-dummy red )
      (fighter prep prep-unit blue) (act actor swoosh-zap {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,132)>]
[<TestCase(2,0,142)>]
[<TestCase(3,0,142)>]
[<TestCase(4,0,152)>]
[<TestCase(5,0,162)>]
[<TestCase(1,1,171)>]
[<TestCase(5,1,210)>]
[<TestCase(1,2,237)>]
[<TestCase(5,2,291)>]
[<TestCase(1,3,320)>]
[<TestCase(5,3,393)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (true && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 130%%)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-lisha blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (fierce-lightning-storm {level})))
      (fighter enemy coefficient-dummy red )
       (act actor fierce-lightning-storm {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,144)>]
[<TestCase(2,0,154)>]
[<TestCase(3,0,154)>]
[<TestCase(4,0,164)>]
[<TestCase(5,0,174)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 130%%)) (element fire)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor core-fusion-lisha blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (walpurgis-light {level})))
      (fighter enemy coefficient-dummy red )
       (act actor walpurgis-light {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(false, 0)>]
[<TestCase(true, 500)>]
let walpurgisAddsTwentyPierceOnlyWhenNormalPenetrationIsAlreadyActive active (pierce:int) =
    let prep = if active then "(passive (trigger start entered_battle owner 1 (targets other_allies (apply outerplane-penetration-up))))" else ""
    let result = run $"""
    (unit partner (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)) {prep})
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element fire) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter l core-fusion-lisha blue (element fire) (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100))
      (fighter a partner blue) (fighter e foe red)
      (act l walpurgis-light))
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = 1440I; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1000I
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000-result.State.Units["e"].Hp))
    eq active (Map.containsKey "outerplane-penetration-up" result.State.Units["l"].Statuses)
    eq false (Map.containsKey "cf-lisha-action-pierce" result.State.Units["l"].Statuses)

[<TestCase("", false, false, 0)>]
[<TestCase("", true, false, 300)>]
[<TestCase("", true, true, 800)>]
[<TestCase("(equipment lisha-ee-plus10)", true, true, 1100)>]
[<TestCase("(equipment (lisha-ee (enhancement 10)))", true, true, 1100)>]
[<TestCase("(equipment (lisha-ee (enhancement 10)) lisha-ee-plus10)", true, true, 1100)>]
[<TestCase("(equipment (lisha-ee (enhancement 9)))", true, true, 800)>]
[<TestCase("(equipment core-fusion-lisha-ee-plus10)", false, false, 0)>]
let walpurgisCombinesEarthPierceWithTheExistingStatusAndOriginalBrush gear earth startsBuffed (pierce:int) =
    let element = if earth then "earth" else "fire"
    let prep = if startsBuffed then "(passive (trigger start entered_battle owner 1 (targets other_allies (apply outerplane-penetration-up))))" else ""
    let result = run $"""
      (unit ally (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)) {prep})
      (unit foe (element {element}) (stats (speed 1) (max_hp 10000) (defense 900)) (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter l core-fusion-lisha blue (growth 5) (element fire) (attack 100)
          (critical_rate 0%%) (damage_increase 0%%) (gauge 100) {gear})
        (fighter s ally blue) (fighter x foe red (weakness_gauge 10))
        (act l walpurgis-light))"""
    let hit =
        { AttackStat = 100I; SkillFactor = 1440I; HitFactor = 1000I; Defense = 900I
          PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1000I
          ElementRate = (if earth then 1200I else 1000I); FinalReductions = []; Marked = false; Outcome = NormalHit }
    let expected = QuantifiedDamage.calculateClip hit [({hit with HitFactor=250I},1);({hit with HitFactor=75I},4);({hit with HitFactor=75I},6)]
    eq (10000 - int expected.RequestedDamage) result.State.Units["x"].Hp
    eq 8 result.State.Units["x"].WeaknessGauge.Value.Current

[<TestCase("", 100)>]
[<TestCase("(equipment lisha-ee)", 100)>]
[<TestCase("(equipment core-fusion-lisha-ee)", 150)>]
[<TestCase("(equipment (core-fusion-lisha-ee (enhancement 10)))", 150)>]
[<TestCase("(equipment core-fusion-lisha-ee-plus10)", 150)>]
[<TestCase("(equipment (core-fusion-lisha-ee (enhancement 10)) core-fusion-lisha-ee-plus10)", 150)>]
let fusionExclusiveOnlyBoostsOtherMageDamageWithoutAliasDoubleCounting gear expected =
    let result = run $"""
    (unit mage (battle_type mage) (stats (speed 50) (max_hp 10000) (attack 100))
      (skill tap (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
    (unit striker (battle_type striker) (stats (speed 40) (max_hp 10000) (attack 100))
      (skill tap (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
    (unit enemy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter m mage blue (gauge 100))
      (fighter s striker blue (gauge 100))
      (fighter l core-fusion-lisha blue {gear})
      (fighter e enemy red)
      (act m tap e) (act s tap e))
    """
    eq (10000 - expected - 100) result.State.Units["e"].Hp
    let marked = Map.containsKey "cf-lisha-team-mage-damage"
    eq false (marked result.State.Units["l"].Statuses)
    eq false (marked result.State.Units["s"].Statuses)
    eq (expected=150) (marked result.State.Units["m"].Statuses)

[<Test>]
let fusionExclusiveStopsOnSourceDeathInTheModel () =
    let result = run """
    (unit mage (battle_type mage) (stats (speed 50) (max_hp 10000) (attack 100))
      (skill tap (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
    (unit enemy (stats (speed 70) (max_hp 10000))
      (skill kill (input_targets enemies 1) (effect hit (targets chosen (damage 20000)))))
    (scenario (seed 17) (max_turns 2)
      (fighter m mage blue (gauge 100))
      (fighter l core-fusion-lisha blue (equipment core-fusion-lisha-ee))
      (fighter e enemy red (gauge 100))
      (act e kill l) (act m tap e))
    """
    eq 0 result.State.Units["l"].Hp
    eq 9900 result.State.Units["e"].Hp
    eq false (Map.containsKey "cf-lisha-team-mage-damage" result.State.Units["m"].Statuses)
