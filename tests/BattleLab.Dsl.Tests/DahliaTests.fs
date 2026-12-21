module BattleLab.Dsl.DahliaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ yield "dahlia.battle", File.ReadAllText(Path.Combine(root, "units/dahlia.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]

let private run source =
    BattleLab.Dsl.ChainPackFixtures.load (("dahlia-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private runGnosis source =
    let units =
        ["gnosis-dahlia"; "mystic-sage-ame"]
        |> List.map (fun id ->
            let file = Path.Combine(root, "units", id + ".battle")
            file, File.ReadAllText file)
    BattleLab.Dsl.ChainPackFixtures.load (("gnosis-dahlia-defense.battle", source) :: units @ pack) |> ok |> Scenario.run |> ok

[<TestCase(5, false, 11000, 1300, 650)>]
[<TestCase(5, true, 11000, 1300, 520)>]
[<TestCase(5, true, 9000, 1300, 520)>]
[<TestCase(4, false, 11000, 800, 600)>]
[<TestCase(4, true, 11000, 600, 480)>]
let finalWinterBypassesDefenseOnlyForTheFirstHighestHpEnemy level boosted maxHp first second =
    let source = """
      (status ward (modifier defense rate 50% always dynamic))
      (unit target (element neutral) (stats (speed 1) (max_hp 9000) (defense 1000))
        (skill wait (input_targets none)) WARD)
      (scenario (seed 17) (max_turns 1)
        (fighter d gnosis-dahlia blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%)
          (damage_increase 0%) (levels (final-winter LEVEL)))
        (fighter x target red (max_hp HP) (weakness_gauge 10))
        (fighter y target red (weakness_gauge 10))
        (act d final-winter))
    """
    let ward = if boosted then "(passive (trigger grant entered_battle owner 1 (targets self (apply ward))))" else ""
    let result = runGnosis (source.Replace("WARD", ward).Replace("LEVEL", string level).Replace("HP", string maxHp))
    let hits = result.Events |> List.choose (function DamageResolved row -> Some row | _ -> None)
    eq ["x", first, true; "y", second, true]
        (hits |> List.map (fun row -> row.Context.TargetId, row.Context.Requested, row.Context.Profile.Policy.IsArea))
    eq 1 (hits |> List.map (fun row -> row.Context.Origin.Value.Id) |> List.distinct |> List.length)
    eq [7; 7] (["x"; "y"] |> List.map (fun id -> result.State.Units[id].WeaknessGauge.Value.Current))

[<Test>]
let defenseBypassKeepsTheSharedAreaSnapshotForLaterTargets () =
    let source = """
      (status sharing (category unique) (interceptor other_ally_incoming 0 (share_by_max_hp 35%)))
      (status wounded-target
        (damage_rate_modifier wounded (when (< (hp_ratio target) 100%)) 1000))
      (unit witness (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))
        (passive (trigger entry entered_battle owner 1 (targets other_allies (apply wounded-target)))))
      (unit donor (stats (speed 1) (max_hp 11000) (defense 1000)) (skill wait (input_targets none)))
      (unit recipient (stats (speed 1) (max_hp 9000) (defense 1000))
        (skill wait (input_targets none))
        (passive (trigger entry entered_battle owner 1 (targets self (apply sharing)))))
      (scenario (seed 17) (max_turns 1)
        (fighter d gnosis-dahlia blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%)
          (damage_increase 0%) (levels (final-winter 5)))
        (fighter w witness blue)
        (fighter p donor red) (fighter r recipient red) (act d final-winter))
    """
    let result = runGnosis source
    eq ["p", StatFormula, 1300, 845; "r", SharedAllocation, 455, 455; "r", StatFormula, 650, 650]
        (result.Events |> List.choose (function
            | DamageResolved row -> Some(row.Context.TargetId, row.Context.Basis, row.Context.Requested, row.HpLost)
            | _ -> None))

[<TestCase(1000, 650)>]
[<TestCase(1500, 520)>]
let mandalaRepentUsesDefenseAfterFinalWinter defense repent =
    let source = """
      (unit target (element neutral) (stats (speed 1) (max_hp 10000))
        (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 2)
        (fighter a mystic-sage-ame blue (growth 3) (gauge 101) (attack 1000)
          (critical_rate 0%) (damage_increase 0%))
        (fighter d gnosis-dahlia blue (growth 3) (gauge 100) (attack 1000)
          (critical_rate 0%) (damage_increase 0%) (levels (final-winter 5)))
        (fighter e target red (defense DEF))
        (act a time-of-enlightenment)
        (act d final-winter))
    """
    let result = runGnosis (source.Replace("DEF", string defense))
    eq ["final-winter", Selected, StatFormula, 1300; "repent", Reaction, StatFormula, repent; "repent", Reaction, FixedAmount, 200]
        (result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = "e" ->
                let action = row.Context.Origin.Value.Action
                Some(action.Choice.SkillId, action.Kind, row.Context.Basis, row.Context.Requested)
            | _ -> None))

let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/dahlia.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 20)>]
[<TestCase(4, 30)>]
let icicleLanceRaisesOwnPriority level points =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dahlia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (icicle-lance {level})))
      (fighter e dummy red)
      (act d icicle-lance e))
    """
    eq (Rational.ofInt points) result.State.Units["d"].Gauge

[<TestCase(1, true, 3)>]
[<TestCase(5, false, 2)>]
let absoluteZeroDispelsOneOrTwoOnlyFromUnfrozenTargets level secondBuffSurvives remainingCooldown =
    let result = run $"""
    (status red-buff (category buff))
    (status blue-buff (category buff))
    (unit dummy (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger buffs entered_battle owner 1
        (each self (apply red-buff) (apply blue-buff)))))
    (unit frozen-dummy (stats (speed 80) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger buffs entered_battle owner 1
        (each self (apply red-buff) (apply outerplane-freeze)))))
    (scenario (seed 17) (max_turns 1)
      (fighter d dahlia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (effectiveness 999) (levels (absolute-zero {level})))
      (fighter e dummy red)
      (fighter f frozen-dummy red)
      (act d absolute-zero))
    """
    let enemy = result.State.Units["e"].Statuses
    eq (if secondBuffSurvives then 1 else 0) enemy.Count
    eq true (Map.containsKey "red-buff" result.State.Units["f"].Statuses)
    eq remainingCooldown result.State.Units["d"].Cooldowns["absolute-zero"]

[<TestCase(2, 3, 90)>]
[<TestCase(3, 5, 120)>]
let absoluteZeroBurstFreezesAtCorrectGrowthGate burst growth ap =
    let result = run $"""
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dahlia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (gauge 100) (effectiveness 999) (ap {ap}))
      (fighter e dummy red)
      (act d absolute-zero (burst {burst})))
    """
    eq 0 result.State.Units["d"].ActionPoints
    eq (Some 1) result.State.Units["e"].Statuses["outerplane-freeze"].Head.RemainingTurns

[<Test>]
let diamondDustAppliesBothEffectsAtMaxLevel () =
    let result = run """
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dahlia blue (attack 100) (critical_rate 0%) (damage_increase 0%) (gauge 100) (effectiveness 999) (levels (diamond-dust 5)))
      (fighter e dummy red)
      (act d diamond-dust))
    """
    let statuses = result.State.Units["e"].Statuses
    eq (Some 1) statuses["outerplane-freeze"].Head.RemainingTurns
    eq (Some 2) statuses["outerplane-speed-down"].Head.RemainingTurns

[<Test>]
let entrySpeedAndAPAreAlreadyAppliedBeforeFirstAction () =
    let result = run """
    (unit dummy (stats (speed 80) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter d dahlia blue (attack 100) (critical_rate 0%) (damage_increase 0%) (growth 6) (equipment dahlia-ee-plus10))
      (fighter e dummy red (gauge 100))
      (act e wait))
    """
    eq 25 result.State.Units["d"].ActionPoints
    eq (Some 1) result.State.Units["d"].Statuses["outerplane-speed-up"].Head.RemainingTurns

[<TestCase("counter")>]
[<TestCase("revenge")>]
[<TestCase("swift_response")>]
let diamondDustSuppressesEnemyResponseEvenIfFreezeFails kind =
    let scenario skill = run $"""
    (status ward (immunity debuff))
    (unit foe (stats (speed 80) (max_hp 1000))
      (skill reply (input_targets enemies 1) (effect hit (targets chosen (attack_contact))))
      (passive (trigger enter entered_battle owner 1 (targets self (apply ward))))
      (passive (trigger respond attack_contact enemy 1 (target owner) (kind {kind})
        (targets (role event_source)) (use_skill reply effect))))
    (scenario (seed 17) (max_turns 1)
      (fighter d dahlia blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (diamond-dust 5)))
      (fighter e foe red)
      (act d {skill}))
    """
    let replies result =
        result |> List.choose (function SkillUsed trace when trace.Action.Choice.SkillId = "reply" -> Some trace | _ -> None)
    let control = scenario "absolute-zero"
    let protectedHit = scenario "diamond-dust"
    eq 1 (replies control.Events).Length
    eq 0 (replies protectedHit.Events).Length
    eq false (Map.containsKey "outerplane-freeze" protectedHit.State.Units["e"].Statuses)

[<TestCase(1,0,125)>]
[<TestCase(2,0,130)>]
[<TestCase(3,0,140)>]
[<TestCase(4,0,140)>]
[<TestCase(5,0,160)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor dahlia blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (icicle-lance {level})))
      (fighter enemy coefficient-dummy red )
       (act actor icicle-lance {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,90)>]
[<TestCase(2,0,95)>]
[<TestCase(3,0,95)>]
[<TestCase(4,0,105)>]
[<TestCase(5,0,120)>]
[<TestCase(1,1,90)>]
[<TestCase(5,1,120)>]
[<TestCase(1,2,90)>]
[<TestCase(5,2,120)>]
[<TestCase(1,3,170)>]
[<TestCase(5,3,212)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor dahlia blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (absolute-zero {level})))
      (fighter enemy coefficient-dummy red )
       (act actor absolute-zero {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,118)>]
[<TestCase(2,0,128)>]
[<TestCase(3,0,128)>]
[<TestCase(4,0,128)>]
[<TestCase(5,0,138)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor dahlia blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (diamond-dust {level})))
      (fighter enemy coefficient-dummy red )
       (act actor diamond-dust {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(0, false, 90)>]
[<TestCase(0, true, 126)>]
[<TestCase(2, false, 90)>]
[<TestCase(2, true, 126)>]
[<TestCase(3, false, 170)>]
[<TestCase(3, true, 170)>]
let zeroReadsPreHitFreezeButEnhancedHasItsOwnBonus tier frozen damage =
    let start = if frozen then "(passive (trigger freeze-now entered_battle owner 1 (targets self (apply outerplane-freeze))))" else ""
    let burst = if tier=0 then "" else $" (burst {tier})"
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000)) (element water) {start} (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor dahlia blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%))
      (fighter enemy dummy red)
      (act actor absolute-zero{burst}))"""
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(0,0,false,false,90)>]
[<TestCase(1,60,true,true,90)>]
[<TestCase(2,90,true,true,135)>]
[<TestCase(3,120,true,true,170)>]
let absoluteZeroShieldIsInheritedAndBossDamageOnlyBelongsToBurstTwo tier cost shield boss damage =
    let tag = if boss then "(combat_tags boss)" else ""
    let choice = if tier = 0 then "" else $"(burst {tier})"
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 10000) (attack 1000)) (element water) {tag}
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter d dahlia blue (gauge 100) (growth 5) (ap {cost}) (attack 100) (critical_rate 0%%))
      (fighter a dummy blue)
      (fighter e dummy red)
      (act d absolute-zero {choice}))
    """
    for id in ["d";"a"] do
        let barrier = result.State.Units[id].Statuses |> Map.tryFind "dahlia-burst-shield"
        eq shield (Option.isSome barrier)
        barrier |> Option.iter (fun x ->
            eq (Rational.ofInt 70) x.Head.Value
            eq (Some 2) x.Head.RemainingTurns)
    eq (10000-damage) result.State.Units["e"].Hp

[<TestCase(1,60,true)>]
[<TestCase(3,120,false)>]
let enhancedDispelIgnoresDispelImmunityAndDoesNotSkipFrozenTargets burst cost remains =
    let result = run $"""
    (status buff-protection (category buff) (immunity buff_dispel) (dispellable false))
    (status ordinary (category buff))
    (unit dummy (stats (speed 1) (max_hp 10000))
      (skill wait (input_targets none))
      (passive (trigger entry entered_battle owner 1
        (each self (apply buff-protection) (apply ordinary) (apply outerplane-freeze)))))
    (scenario (seed 89) (max_turns 1)
      (fighter d dahlia blue (gauge 100) (growth 5) (ap {cost}) (attack 100) (effectiveness 9999))
      (fighter e dummy red)
      (act d absolute-zero (burst {burst})))
    """
    let statuses = result.State.Units["e"].Statuses
    eq remains (Map.containsKey "ordinary" statuses)
    eq true (Map.containsKey "buff-protection" statuses)
