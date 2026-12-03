module BattleLab.Dsl.AmeTests

open System.IO
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private mandala = "mystic-sage-ame-mandala"
let private immortality = "outerplane-immortality"
let private support = """
(unit lab (stats (speed 1) (max_hp 1000) (defense 100))
 (skill idle (input_targets none))
 (skill prepare (input_targets none) (cooldown 5)
  (effect other-cooldown (targets self (set_cooldown idle 3))))
 (skill strike (effect hit (targets chosen (damage 10000))))
 (skill clean (effect remove (targets chosen (remove mystic-sage-ame-mandala))))
 (skill wake (input_targets none)
  (effect revive (targets (life enemies dead) (revive 50)))
  (effect reset (targets enemies (lower_all_cooldowns 5))))
 (skill reset (effect clear (targets chosen (lower_all_cooldowns 5))))
 (skill stun (effect try (each chosen (attempt outerplane-stun 100% ignore check (apply outerplane-stun))))))
"""
let private loadAme turns fighters =
    let content =
        [ yield Path.Combine(root,"units/mystic-sage-ame.battle")
          yield Path.Combine(root,"statuses/outerplane-stun.battle")
          yield Path.Combine(root,"statuses/outerplane-immortality.battle")
          yield! Directory.EnumerateFiles(Path.Combine(root,"statuses"),"mystic-sage-ame-*.battle") |> Seq.sort ]
        |> List.map (fun file -> file, File.ReadAllText file)
    let scenario = sprintf "(scenario (seed 1) (max_turns %d) %s)" turns fighters
    Dsl.loadMany (content @ ["lab.battle",support+scenario]) |> ok |> Scenario.prepare |> ok

let private decision sim =
    match Scenario.advance sim |> ok with
    | InputRequired value -> value
    | step -> failwithf "Expected input, got %A" step

let private submit expected skill targets (value: SimulationDecision) =
    eq expected value.Action.Turn.ActorId
    match Scenario.submit { SkillId = skill; BurstLevel = 0; Targets = targets } value |> ok with
    | TurnAdvanced(result,events) -> result, events
    | step -> failwithf "Expected action, got %A" step

let private cast actor skill targets sim = sim |> decision |> submit actor skill targets
let private has (state: BattleState) actor status = Map.containsKey status state.Units[actor].Statuses
let private stat (state: BattleState) actor key = EffectiveStats.value state state.Units[actor] key

[<TestCase(1,10,3)>]
[<TestCase(2,10,3)>]
[<TestCase(3,10,2)>]
[<TestCase(4,15,2)>]
[<TestCase(5,25,2)>]
let s2UsesLevelGaugeAndCooldown level gauge cooldown =
    let sim = loadAme 1 (sprintf """
        (fighter a mystic-sage-ame blue (gauge 100) (levels (time-of-enlightenment %d)))
        (fighter b lab blue) (fighter e lab red)""" level)
    let state,_ = cast "a" "time-of-enlightenment" [] sim
    eq (Rational.ofInt gauge) state.State.Units["b"].Gauge
    eq (Rational.ofInt 0) state.State.Units["a"].Gauge
    eq (Some cooldown) (Map.tryFind "time-of-enlightenment" state.State.Units["a"].Cooldowns)
    eq true (has state.State "a" mandala)
    eq true (has state.State "a" immortality)
    eq (Rational.ofDecimal 16.2m) (stat state.State "a" SpeedStat)

[<TestCase(1,980)>]
[<TestCase(2,980)>]
[<TestCase(3,980)>]
[<TestCase(4,970)>]
[<TestCase(5,970)>]
let s1UsesOnlySupportedFixedDamage level hp =
    let sim = loadAme 1 (sprintf """
        (fighter a mystic-sage-ame blue (gauge 100) (levels (repent %d))) (fighter e lab red)""" level)
    let result,events = cast "a" "repent" ["e"] sim
    eq hp result.State.Units["e"].Hp
    eq false (has result.State "e" "mystic-sage-ame-defense-stacks")
    eq 1 result.State.Units["a"].Statuses["mystic-sage-ame-repent-uses"].Head.Stacks
    eq false (events |> List.exists (function AttackHit _ -> true | _ -> false))

[<TestCase(3,false,4,0)>]
[<TestCase(4,false,3,0)>]
[<TestCase(4,true,3,25)>]
let mandalaRanksLivingTargetsAndAppliesPerUseBonuses growth equipped bCooldown bGauge =
    let gear = if equipped then "(equipment mystic-sage-ame-ee-plus10)" else ""
    let initial = loadAme 3 (sprintf """
        (fighter a mystic-sage-ame blue (speed 100) (attack 20) (gauge 100) (growth %d) %s)
        (fighter b lab blue (attack 100) (speed 80) (gauge 90))
        (fighter e lab red (attack 80) (immunity mystic-sage-ame-defense-stacks) (resilience 900))
        (fighter f lab red (attack 80))""" growth gear)
    let first,_ = initial |> cast "a" "time-of-enlightenment" []
    let result, events = first |> cast "b" "prepare" []
    eq 2L result.State.TurnsConsumed
    eq 1L result.State.Units["a"].TurnsConsumed
    eq 980 result.State.Units["e"].Hp
    eq 1000 result.State.Units["f"].Hp
    eq (Rational.ofInt 95) (stat result.State "e" DefenseStat)
    eq (Rational.ofInt 40) result.State.Units["a"].Gauge
    eq (Rational.ofInt bGauge) result.State.Units["b"].Gauge
    eq (Some bCooldown) (Map.tryFind "prepare" result.State.Units["b"].Cooldowns)
    eq (Some (bCooldown - 2)) (Map.tryFind "idle" result.State.Units["b"].Cooldowns)
    eq [Reaction,["e"]] (events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "repent" -> Some(trace.Action.Kind,trace.Action.Choice.Targets)
        | _ -> None))

[<TestCase(false,0)>]
[<TestCase(true,25)>]
let directRepentUsesMandalaAndExpiresWithoutAutoGauge equipped expectedGauge =
    let gear = if equipped then "(equipment mystic-sage-ame-ee-plus10)" else ""
    let sim = loadAme 2 (sprintf "(fighter a mystic-sage-ame blue (speed 100) (gauge 100) %s) (fighter b lab blue) (fighter e lab red)" gear)
    let first,_ = sim |> cast "a" "time-of-enlightenment" []
    let next = decision first
    eq true (has next.Action.State "a" mandala)
    eq false (has next.Action.State "a" immortality)
    let result,_ = submit "a" "repent" ["e"] next
    eq false (has result.State "a" mandala)
    eq true (has result.State "e" "mystic-sage-ame-defense-stacks")
    eq (Rational.ofInt expectedGauge) result.State.Units["a"].Gauge

[<Test>]
let immortalityAndMandalaHaveIndependentBoundaries () =
    let sim = loadAme 3 """
        (fighter a mystic-sage-ame blue (max_hp 100) (speed 100) (gauge 100))
        (fighter b lab blue) (fighter e lab red (gauge 100))"""
    let first,_ = sim |> cast "a" "time-of-enlightenment" []
    let second,_ = first |> cast "e" "strike" ["a"]
    eq 1 second.State.Units["a"].Hp
    let next = decision second
    eq "a" next.Action.Turn.ActorId
    eq true (has next.Action.State "a" mandala)
    eq false (has next.Action.State "a" immortality)

[<Test>]
let capturedSlowSurvivesDeathAndRevivalUntilReapplication () =
    let sim = loadAme 6 """
        (fighter a mystic-sage-ame blue (max_hp 100) (speed 100) (gauge 100))
        (fighter b lab blue)
        (fighter e lab red (speed 2) (gauge 100))
        (fighter f lab red (speed 1) (gauge 100))"""
    let first,_ = sim |> cast "a" "time-of-enlightenment" []
    let dead,_ = first |> cast "e" "strike" ["b"]
    eq true dead.State.Units["b"].IsDead
    eq (Rational.ofInt 10) (stat dead.State "a" SpeedStat)
    let back,_ = dead |> cast "f" "wake" []
    eq false back.State.Units["b"].IsDead
    eq (Rational.ofInt 10) (stat back.State "a" SpeedStat)

[<Test>]
let mandalaRefreshWhileAloneDropsSlowAndSkipsGrantTurn () =
    let sim = loadAme 5 """
        (fighter a mystic-sage-ame blue (max_hp 100) (speed 100) (gauge 100))
        (fighter b lab blue)
        (fighter e lab red (speed 2) (gauge 100))
        (fighter f lab red (speed 1) (gauge 100))"""
    let first,_ = sim |> cast "a" "time-of-enlightenment" []
    let killed,_ = first |> cast "e" "strike" ["b"]
    let reset,_ = killed |> cast "f" "reset" ["a"]
    let result,_ = reset |> cast "a" "time-of-enlightenment" []
    eq (Set.empty<int>) result.State.Units["a"].Statuses[mandala].Head.ActiveApplicationModifiers
    eq (Rational.ofInt 100) (stat result.State "a" SpeedStat)

[<Test>]
let ordinaryRemovalAndStatusImmunity () =
    let sim = loadAme 5 """
        (fighter a mystic-sage-ame blue (speed 100) (gauge 100))
        (fighter b lab blue) (fighter e lab red (speed 2) (gauge 100)) (fighter f lab red (gauge 100))"""
    let first,_ = sim |> cast "a" "time-of-enlightenment" []
    let next,_ = first |> cast "e" "clean" ["a"]
    eq true (has next.State "a" mandala)
    let stunned,_ = next |> cast "f" "stun" ["a"]
    eq false (has stunned.State "a" "outerplane-stun")
    eq Light (EffectiveStats.element stunned.State.Units["a"])

[<TestCase(3,1,100,0)>]
[<TestCase(4,3,100,0)>]
[<TestCase(5,3,107,0)>]
[<TestCase(6,3,107,10)>]
let cumulativeGrowthRunsBeforeOwnerSelection growth speed attack damage =
    let next = loadAme 1 (sprintf """
        (fighter a mystic-sage-ame blue (gauge 100) (growth %d))
        (fighter b lab blue (attack 100)) (fighter e lab red)""" growth) |> decision
    eq (Rational.ofInt speed) (stat next.Action.State "b" SpeedStat)
    eq (Rational.ofInt attack) (stat next.Action.State "b" AttackStat)
    eq (Rational.ofDecimal (decimal damage / 100m)) (stat next.Action.State "b" DamageIncreaseStat)

[<Test>]
let sacredPawSchedulesAnExtraTurn () =
    let sim = loadAme 2 """(fighter a mystic-sage-ame blue (gauge 100) (levels (sacred-paw 3))) (fighter e lab red (gauge 99))"""
    let result,_ = sim |> cast "a" "sacred-paw" []
    eq (Some 3) (Map.tryFind "sacred-paw" result.State.Units["a"].Cooldowns)
    let next = decision result
    eq "a" next.Action.Turn.ActorId
    eq Extra next.Action.Turn.Source

[<Test>]
let automaticRepentExcludesDefeatedHigherAttackEnemy () =
    let sim = loadAme 3 """
        (fighter a mystic-sage-ame blue (speed 100) (gauge 100))
        (fighter b lab blue (speed 80) (gauge 90))
        (fighter e lab red (attack 1000))
        (fighter f lab red (attack 80))
        (fighter x lab red (speed 90) (gauge 100) (attack 20))"""
    let applied,_ = cast "a" "time-of-enlightenment" [] sim
    let killed,_ = cast "x" "strike" ["e"] applied
    let result,_ = cast "b" "idle" [] killed
    eq true result.State.Units["e"].IsDead
    eq 980 result.State.Units["f"].Hp

[<Test>]
let soloCaptureStaysUnslowedAfterRevivalAndRefreshRechecks () =
    let sim = loadAme 5 """
        (fighter a mystic-sage-ame blue (speed 100) (gauge 100))
        (fighter b lab blue)
        (fighter e lab red (speed 190) (gauge 100))
        (fighter f lab red (speed 1) (gauge 100))"""
    let dead,_ = cast "e" "strike" ["b"] sim
    let alone,_ = cast "a" "time-of-enlightenment" [] dead
    eq (Rational.ofInt 100) (stat alone.State "a" SpeedStat)
    let back,_ = cast "f" "wake" [] alone
    eq false back.State.Units["b"].IsDead
    eq (Rational.ofInt 100) (stat back.State "a" SpeedStat)
    // The faster enemy gets the next normal turn. No attack is needed for the refresh.
    let intervening,_ = cast "e" "idle" [] back
    let refreshed,_ = cast "a" "time-of-enlightenment" [] intervening
    eq (Rational.ofInt 10) (stat refreshed.State "a" SpeedStat)

[<Test>]
let extraTurnDoesNotKeepExpiredSelfStatuses () =
    let sim = loadAme 3 """(fighter a mystic-sage-ame blue (speed 100) (gauge 100)) (fighter e lab red)"""
    let applied,_ = cast "a" "time-of-enlightenment" [] sim
    let extra,_ = cast "a" "sacred-paw" [] applied
    let next = decision extra
    eq Extra next.Action.Turn.Source
    eq false (has next.Action.State "a" mandala)
    eq false (has next.Action.State "a" immortality)
