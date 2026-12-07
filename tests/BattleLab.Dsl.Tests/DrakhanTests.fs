module BattleLab.Dsl.DrakhanTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private s1 = "conquerors-fang"
let private s2 = "doom-heralding-cry"
let private s3 = "dragon-rulers-breath"
let private loyalty = "demiurge-drakhan-loyalty"
let private fixture = """
(unit probe
 (stats (speed 120) (max_hp 1000))
 (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 100))))
 (skill area (input_targets none) (damage_policy area allow_revival)
   (effect hit (targets enemies (damage 100))))
 (skill crit (input_targets none) (damage_policy area allow_revival)
   (effect hit (targets enemies (profile_damage attack true true true 100))))
 (skill restore (input_targets none)
   (effect revive (targets (life enemies dead) (revive 50))))
 (skill rest (input_targets none)))
"""
let private drakhan file = File.ReadAllText(Path.Combine(root, "units/demiurge-drakhan.battle")) |> file
let private loadWith transform source =
    let documents =
        [ yield "drakhan.battle", drakhan transform
          for id in ["demiurge-astei"; "demiurge-delta"] do
              let path = Path.Combine(root, "units", id + ".battle")
              yield path, File.ReadAllText path
          for path in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
              yield path, File.ReadAllText path
          yield "fixture.battle", fixture + source ]
    Dsl.loadMany documents |> ok

let private start source = loadWith id source |> Scenario.prepare |> ok
let private ready simulation =
    match Scenario.advance simulation |> ok with
    | InputRequired input -> input
    | step -> failwithf "Expected a decision: %A" step
let private submit skill burst targets input =
    match Scenario.submit { SkillId = skill; BurstLevel = burst; Targets = targets } input |> ok with
    | TurnAdvanced(next, events) -> next, events
    | step -> failwithf "Expected a consumed turn: %A" step
let private has key (unit: BattleUnit) = Map.containsKey key unit.Statuses
let private duration key (unit: BattleUnit) = unit.Statuses[key].Head.RemainingTurns
let private blocked id events =
    events |> List.exists (function RevivalAttemptBlocked(target, _) when target = id -> true | _ -> false)

[<TestCase(4, false)>]
[<TestCase(5, true)>]
let cryAppliesTwoTurnBuffsAndOnlyLevelFiveGrantsExtraTurn level extra =
    let simulation = start $"""
 (scenario (seed 1) (max_turns 6)
   (fighter guard demiurge-drakhan blue (gauge 100) (levels ({s2} {level})))
   (fighter ward probe blue)
   (fighter foe probe red))
    """
    let next, _ = simulation |> ready |> submit s2 0 []
    let guard = next.State.Units["guard"]
    let ward = next.State.Units["ward"]
    eq (Some 2) (duration loyalty guard)
    eq false (has loyalty ward)
    eq (Some 1) (Map.tryFind s2 guard.Cooldowns)
    for unit in [guard; ward] do
        eq (Some 2) (duration "outerplane-defense-up" unit)
        eq (Some 2) (duration "outerplane-penetration-up" unit)
    eq (Rational.ofInt 2646) (EffectiveStats.value next.State guard DefenseStat)
    eq (if extra then Some "guard" else None) next.State.ExtraTurn

[<TestCase(1000, "first")>]
[<TestCase(2000, "second")>]
let sharingChoosesOneProviderByMaxHpNeitherRecursingNorKilling secondMax provider =
    let simulation = start $"""
 (scenario (seed 1) (max_turns 6)
   (fighter first demiurge-drakhan blue (growth 5) (max_hp 1000) (hp 900))
   (fighter second demiurge-drakhan blue (growth 5) (max_hp {secondMax}) (hp 10))
   (fighter ward probe blue)
   (fighter foe probe red (gauge 100)))
    """
    for id in ["first"; "second"] do
        let unit = simulation.State.Units[id]
        eq (Some 1) (duration loyalty unit)
        eq 50 unit.ActionPoints
    let next, events = simulation |> ready |> submit "strike" 0 ["ward"]
    eq 935 next.State.Units["ward"].Hp
    eq (if provider = "first" then 865 else 900) next.State.Units["first"].Hp
    eq (if provider = "second" then 1 else 10) next.State.Units["second"].Hp
    eq [Some provider, 35] (events |> List.choose (function DamageShared row -> Some(row.SharedWith, row.Shared) | _ -> None))
    eq 1 (events |> List.filter (function DamageResolved row when row.Context.Transfer.IsSome -> true | _ -> false) |> List.length)

[<Test>]
let areaReductionKeepsScopeAndAPreviouslyKilledProviderCannotShare () =
    let source = """
 (scenario (seed 1) (max_turns 6)
   (fighter guard demiurge-drakhan blue (growth 5) (hp 50))
   (fighter ward probe blue)
   (fighter foe probe red (gauge 100)))
"""
    let next, events = start source |> ready |> submit "area" 0 []
    eq true next.State.Units["guard"].IsDead
    eq 930 next.State.Units["ward"].Hp
    eq false (events |> List.exists (function DamageShared _ -> true | _ -> false))
    let solo = source.Replace("   (fighter ward probe blue)", "").Replace("(hp 50)", "")
    let next, _ = start solo |> ready |> submit "area" 0 []
    eq 9336 next.State.Units["guard"].Hp

[<TestCase(1, false)>]
[<TestCase(2, true)>]
[<TestCase(3, true)>]
let onlyExtinctionBurstsBlockAsteisSelfRevival burst extinct =
    let simulation = start """
 (scenario (seed 1) (max_turns 6)
   (fighter guard demiurge-drakhan blue (growth 5) (gauge 100) (ap 160))
   (fighter astei demiurge-astei red (max_hp 1000) (hp 20)))
"""
    let next, events = simulation |> ready |> submit s1 burst ["astei"]
    let astei = next.State.Units["astei"]
    eq extinct astei.IsDead
    eq extinct astei.RevivalProhibited
    eq extinct (blocked "astei" events)
    eq (if extinct then None else Some 9) (Map.tryFind "the-people-on-earth" astei.Cooldowns)
    eq (if extinct then Victory "blue" else Ongoing) (Battle.outcome next.State)
    let marker = events |> List.tryFindIndex (function RevivalProhibited _ -> true | _ -> false)
    let death = events |> List.findIndex (function Died "astei" -> true | _ -> false)
    eq extinct (marker |> Option.exists (fun index -> index < death))

[<Test>]
let survivingABurstDoesNotProhibitAnUnrelatedDeath () =
    let simulation = start """
 (scenario (seed 1) (max_turns 6)
   (fighter guard demiurge-drakhan blue (growth 5) (speed 500) (gauge 100) (ap 160))
   (fighter astei demiurge-astei red (max_hp 1000) (hp 40) (speed 1)))
"""
    let after, events = simulation |> ready |> submit s1 2 ["astei"]
    eq 20 after.State.Units["astei"].Hp
    eq false after.State.Units["astei"].RevivalProhibited
    eq false (blocked "astei" events)
    let final, events = after |> ready |> submit s1 0 ["astei"]
    eq 200 final.State.Units["astei"].Hp
    eq true (events |> List.exists (function Revived "astei" -> true | _ -> false))

[<Test>]
let quantifyingBreathInFixtureBlocksDeltaAndLaterActiveRevival () =
    let addDamage (source: string) =
        source.Replace("(cooldown 5) (damage_policy single block_revival)", "(cooldown 5) (damage_policy single block_revival) (effect kill (targets chosen (damage 10000)))")
    let simulation = loadWith addDamage """
 (scenario (seed 1) (max_turns 8)
   (fighter guard demiurge-drakhan blue (gauge 99))
   (fighter witness probe blue (gauge 70))
   (fighter delta demiurge-delta red (max_hp 1000) (gauge 100))
   (fighter reserve probe red))
    """
    let simulation = Scenario.prepare simulation |> ok
    let withRevival, _ = simulation |> ready |> submit "code-reverse" 0 []
    let killed, events = withRevival |> ready |> submit s3 0 ["delta"]
    eq true killed.State.Units["delta"].RevivalProhibited
    eq true (has "outerplane-revival" killed.State.Units["delta"])
    eq true (blocked "delta" events)
    let tried, events = killed |> ready |> submit "restore" 0 []
    eq true tried.State.Units["delta"].IsDead
    eq true (blocked "delta" events)

[<Test>]
let oneBatchCanConfirmBothExtinctionAndNormalDeaths () =
    let custom = """
(unit agent (stats (speed 999) (max_hp 1000))
 (skill mixed (input_targets enemies 1) (damage_policy single block_revival)
   (effect hit (targets chosen (damage 9999)))
   (effect normal (targets self (follow_up ordinary (where enemies (> (stat target hp) 0))))))
 (skill ordinary (selectable false) (input_targets enemies 1)
   (effect hit (targets chosen (damage 9999)))))
(scenario (seed 1) (max_turns 4)
  (fighter actor agent blue (gauge 100))
  (fighter a demiurge-astei red (max_hp 1000))
  (fighter b demiurge-astei red (max_hp 1000)))
"""
    let next, events = start custom |> ready |> submit "mixed" 0 ["a"]
    eq true next.State.Units["a"].RevivalProhibited
    eq false next.State.Units["b"].RevivalProhibited
    eq 200 next.State.Units["b"].Hp
    let deaths = events |> List.choose (function Died id -> Some id | _ -> None)
    eq ["a"; "b"] deaths

[<Test>]
let gaugeAndPenetrationTriggersRespectTheirDifferentLimits () =
    let simulation = start """
 (scenario (seed 1) (max_turns 12)
   (fighter guard demiurge-drakhan blue (growth 6) (speed 1))
   (fighter ally probe blue (gauge 100) (speed 200))
   (fighter foe probe red (speed 999))
   (fighter other probe red (speed 1)))
"""
    let after, _ = simulation |> ready |> submit "crit" 0 []
    eq (Rational.ofInt 25) after.State.Units["guard"].Gauge
    let mutable current = after
    for index in 1..4 do
        let input = ready current
        eq "foe" input.Action.Turn.ActorId
        current <- submit "area" 0 [] input |> fst
        let guard = current.State.Units["guard"]
        eq (min 3 index) guard.Statuses["demiurge-drakhan-growth-penetration"].Head.Stacks

[<Test>]
let burstThreeResetsBreathAfterTheEarlierUse () =
    let simulation = start """
 (scenario (seed 1) (max_turns 6)
   (fighter guard demiurge-drakhan blue (growth 5) (gauge 100) (ap 160))
   (fighter foe probe red (speed 1)))
"""
    let after, _ = simulation |> ready |> submit s3 0 ["foe"]
    eq (Some 4) (Map.tryFind s3 after.State.Units["guard"].Cooldowns)
    eq false after.State.Units["foe"].RevivalProhibited
    eq 1000 after.State.Units["foe"].Hp
    let next, events = after |> ready |> submit s1 3 ["foe"]
    eq None (Map.tryFind s3 next.State.Units["guard"].Cooldowns)
    eq 50 next.State.Units["guard"].ActionPoints
    eq true (events |> List.exists (function AttackVariantDeclared(_, "enhanced") -> true | _ -> false))

[<TestCase(false, false, 810, 500)>]
[<TestCase(false, true, 1012, 650)>]
[<TestCase(true, true, 1012, 650)>]
let onlyARealBreathCriticalHealsAndGearHpAppliesOnce assembled critical hp wardHp =
    let addDamage (source: string) =
        if not critical then source
        else source.Replace("(cooldown 5) (damage_policy single block_revival)",
                            "(cooldown 5) (damage_policy single block_revival) (effect hit (targets chosen (profile_damage attack true true true 50)))")
    let stats =
        if assembled then
            "(stat_source assembled) (speed 120) (max_hp 1350) (hp 810) (attack 1000) (defense 10) (effectiveness 20) (resilience 30) (critical_rate 1) (critical_damage 1.5) (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0)"
        else "(max_hp 1000) (hp 600)"
    let scenario = loadWith addDamage ("""
 (scenario (seed 1) (max_turns 6)
   (fighter guard demiurge-drakhan blue (gauge 100) STATS
      (equipment demiurge-drakhan-ee demiurge-drakhan-ee-plus10))
   (fighter ward probe blue (hp 500))
   (fighter foe probe red))
""".Replace("STATS",stats))
    let units = scenario.Units |> List.map (fun unit -> Content.configure unit.Definition unit.Input |> ok)
    let withGear = { scenario with Units = units } |> Scenario.prepare |> ok
    eq 1350 withGear.State.Units["guard"].MaxHp
    eq 810 withGear.State.Units["guard"].Hp
    let next, _ = withGear |> ready |> submit s3 0 ["foe"]
    eq hp next.State.Units["guard"].Hp
    eq wardHp next.State.Units["ward"].Hp

[<Test>]
let assembledEntryPassivesKeepTheirEffectsOnAllies () =
    let simulation = start """
 (scenario (seed 1) (max_turns 4)
   (fighter healer demiurge-delta blue (growth 6) (stat_source assembled)
      (speed 130) (max_hp 1500) (attack 300) (defense 200) (effectiveness 20) (resilience 20)
      (critical_rate 0.1) (critical_damage 1.5) (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0))
   (fighter mage demiurge-astei blue (growth 6) (stat_source assembled)
      (speed 100) (max_hp 1000) (attack 200) (defense 200) (effectiveness 10) (resilience 10)
      (critical_rate 0.2) (critical_damage 1.5) (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0))
   (fighter foe probe red))
"""
    let state = simulation.State
    let healer, mage = state.Units["healer"], state.Units["mage"]
    eq false (has "demiurge-delta-growth-speed" healer)
    eq true (has "demiurge-delta-growth-speed" mage)
    eq true (has "demiurge-astei-growth-critical" healer)
    eq false (has "demiurge-astei-growth-critical" mage)
    eq true (has "demiurge-delta-entry-resistance" healer)
    eq true (has "outerplane-debuff-immunity" mage)
    eq 25 healer.ActionPoints
    eq 50 mage.ActionPoints

[<TestCase(0, 0)>]
[<TestCase(1, 30)>]
[<TestCase(2, 30)>]
[<TestCase(3, 30)>]
let firstBurstPenetrationIsActionScopedAndCumulative burst penetration =
    let quantify (source: string) =
        let fixedEffect = "(effect fixed (targets chosen (additional_damage (* (stat target max_hp) 2%))))"
        source.Replace(fixedEffect, "(effect fixture-hit (targets chosen (scaled_damage 100 1 (critical never)))) " + fixedEffect)
    let simulation = loadWith quantify """
 (scenario (seed 1) (max_turns 5)
   (fighter guard demiurge-drakhan blue (growth 5) (gauge 100) (ap 160))
   (fighter foe probe red (defense 1000) (speed 1)))
    """
    let initial = Scenario.prepare simulation |> ok
    let after, events = initial |> ready |> submit s1 burst ["foe"]
    eq [Rational.ofDecimal (decimal penetration / 100m)] (events |> List.choose (function DamageCalculated trace -> Some trace.Calculation.EffectivePenetration | _ -> None))
    eq (Rational.ofInt 0) (EffectiveStats.value after.State after.State.Units["guard"] PenetrationStat)
    eq [20] (events |> List.choose (function DamageResolved row when row.Context.Basis = FixedAmount -> Some row.Context.Requested | _ -> None))
