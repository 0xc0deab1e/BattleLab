module BattleLab.Dsl.StandardAmeTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in ["units/ame.battle"; "statuses/ame-ume-ichirin.battle"; "statuses/ame-sakura-chiru.battle"
                   "statuses/ame-pruning-15.battle"; "statuses/ame-pruning-20.battle"; "statuses/ame-pruning-25.battle"
                   "statuses/ame-growth-critical.battle"; "statuses/ame-bloom-advantage.battle"] do
        yield file, File.ReadAllText(Path.Combine(root, file)) ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("ame-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private hits events =
    events |> List.choose (function DamageResolved row -> Some row.Context.TargetId | _ -> None)
let private critical (result: ScenarioResult) id = EffectiveStats.value result.State result.State.Units[id] CriticalRateStat

[<TestCase(900, 1, "ame-ume-ichirin", 1)>]
[<TestCase(901, 1, "ame-sakura-chiru", 1)>]
[<TestCase(900, 3, "ame-ume-ichirin", 2)>]
[<TestCase(901, 3, "ame-sakura-chiru", 2)>]
[<TestCase(900, 5, "ame-ume-ichirin", 3)>]
[<TestCase(901, 5, "ame-sakura-chiru", 3)>]
let flowerCharmUsesPreContactHpAndLevel hp level form duration =
    let result = run $"""
    (unit foe (stats (speed 80) (max_hp 1000) (critical_damage_reduction 80%%)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a ame blue (attack 100) (damage_increase 0%%) (gauge 100) (levels (flower-charm {level})))
      (fighter e foe red (hp {hp}))
      (act a flower-charm e))
    """
    eq ["e"] (hits result.Events)
    let loss = result.Events |> List.sumBy (function DamageResolved row when row.Context.TargetId = "e" -> row.HpLost | _ -> 0)
    let factor = if level=1 then 2920 elif level<4 then 2970 elif level=4 then 3120 else 3220
    eq ((factor * (if hp>900 then 10 else 12)) / 100) loss
    eq (hp-loss) result.State.Units["e"].Hp
    eq (Some duration) result.State.Units["a"].Statuses[form].Head.RemainingTurns
    eq 4 result.State.Units["a"].Cooldowns["flower-charm"]

[<Test>]
let sakuraExtraTurnMakesBloomingAreaWithoutAddingPriority () =
    let result = File.ReadAllText(Path.Combine(root, "scenarios/ame-flower-forms.battle")) |> run
    eq ["first"; "first"; "second"] (hits result.Events)
    eq (Rational.ofInt 0) result.State.Units["a"].Gauge
    eq (Some 2) result.State.Units["a"].Statuses["ame-sakura-chiru"].Head.RemainingTurns
    eq (Rational.ofDecimal 0.46m) (critical result "a")

[<Test>]
let umeExtraTurnKeepsBloomingSingleAndRaisesPriority () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000) (critical_damage_reduction 80%)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter a ame blue (attack 100) (damage_increase 0%) (gauge 100) (levels (blooming 5) (flower-charm 3)))
      (fighter e foe red (hp 900)) (fighter z foe red)
      (act a flower-charm e) (act a blooming e))
    """
    eq ["e";"e"] (hits result.Events)
    eq (Rational.ofInt 20) result.State.Units["a"].Gauge
    eq (Some 1) result.State.Units["a"].Statuses["ame-ume-ichirin"].Head.RemainingTurns

[<TestCase(1, 3, 80)>]
[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let burstCombinesBothBranchesWithoutForm burst growth ap =
    let result = run $"""
    (unit foe (stats (speed 80) (max_hp 1000) (critical_damage_reduction 80%%)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a ame blue (attack 100) (damage_increase 0%%) (gauge 100) (growth {growth}) (ap {ap}) (levels (blooming 5)))
      (fighter e foe red) (fighter z foe red)
      (act a blooming (burst {burst})))
    """
    eq ["e";"z"] (hits result.Events)
    eq (Rational.ofInt 20) result.State.Units["a"].Gauge
    eq 0 result.State.Units["a"].ActionPoints

[<TestCase(1, 3, 30, 0)>]
[<TestCase(3, 4, 38, 3)>]
[<TestCase(4, 6, 46, 6)>]
let pruningAndTeamCriticalTrackOwnLevelAndGrowth level growth selfRate allyRate =
    let result = run $"""
    (unit foe (stats (speed 80) (max_hp 1000) (critical_damage_reduction 80%%)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a ame blue (attack 100) (damage_increase 0%%) (gauge 100) (growth {growth}) (levels (pruning {level})))
      (fighter ally foe blue) (fighter e foe red)
      (act a blooming e))
    """
    eq (Rational.ofDecimal (decimal selfRate / 100m)) (critical result "a")
    eq (Rational.ofDecimal (decimal allyRate / 100m)) (critical result "ally")
    eq (if growth >= 6 then 25 else 0) result.State.Units["a"].ActionPoints

[<Test>]
let assembledInputSkipsOwnPruningAndGrowthButRetainsAllyAndEntryAp () =
    let result = run """
    (unit foe (stats (speed 80) (max_hp 1000) (critical_damage_reduction 80%)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a ame blue (gauge 100) (growth 6) (levels (pruning 5))
        (stat_source assembled) (speed 124) (max_hp 1000) (attack 100) (defense 100)
        (effectiveness 140) (resilience 130) (critical_rate 46%) (critical_damage 180%)
        (penetration 0%) (damage_increase 6%) (damage_reduction 0%)
        (critical_damage_reduction 0%) (final_damage_increase 0%) (final_damage_reduction 0%))
      (fighter ally foe blue) (fighter e foe red)
      (act a blooming e))
    """
    eq (Rational.ofDecimal 0.46m) (critical result "a")
    eq (Rational.ofDecimal 0.06m) (critical result "ally")
    eq 25 result.State.Units["a"].ActionPoints

[<TestCase(0, 71)>]
[<TestCase(1, 214)>]
[<TestCase(2, 321)>]
[<TestCase(3, 321)>]
let bloomingUsesSeparateBurstFilm tier damage =
    let b = if tier=0 then " enemy" else $" (burst {tier})"
    let result = run $"""
    (unit dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a ame blue (gauge 100) (growth 5) (ap 160) (attack 100) (damage_increase 0%%) (critical_rate 0%%))
      (fighter enemy dummy red)
      (act a blooming{b}))"""
    eq (10000-damage) result.State.Units["enemy"].Hp
