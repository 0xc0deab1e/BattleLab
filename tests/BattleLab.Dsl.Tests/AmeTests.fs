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
 (skill boost (input_targets allies 1)
  (effect ether (targets chosen (apply outerplane-ether-boost))))
 (skill strike (effect hit (targets chosen (damage 10000))))
 (skill clean (effect remove (targets chosen (remove mystic-sage-ame-mandala))))
 (skill wake (input_targets none)
  (effect revive (targets (life enemies dead) (revive 50)))
  (effect reset (targets enemies (lower_all_cooldowns 5))))
 (skill reset (effect clear (targets chosen (lower_all_cooldowns 5))))
 (skill stun (effect try (each chosen (attempt outerplane-stun 100% ignore check (apply outerplane-stun))))))
(unit responder (stats (speed 1) (max_hp 10000) (defense 100) (resilience 900))
 (skill idle (input_targets none))
 (passive (trigger counter-hit attack_contact enemy (per_action 1) (target owner) (kind counter) (targets self (ap 1))))
 (passive (trigger revenge-hit attack_contact enemy (per_action 1) (target owner) (kind revenge) (targets self (ap 2))))
 (passive (trigger swift-hit attack_contact enemy (per_action 1) (target owner) (kind swift_response) (targets self (ap 4))))
 (passive (trigger ordinary-hit attack_contact enemy (per_action 1) (target owner) (targets self (ap 8)))))
"""
let private loadAme turns fighters =
    let content =
        [ yield Path.Combine(root,"units/mystic-sage-ame.battle")
          yield Path.Combine(root,"equipment/mystic-sage-ame-ee.battle")
          for id in ["stun"; "attack-up"; "defense-down"; "ether-boost"] do
              yield Path.Combine(root, "statuses/outerplane-" + id + ".battle")
          yield Path.Combine(root,"statuses/outerplane-immortality.battle")
          yield! Directory.EnumerateFiles(Path.Combine(root,"statuses"),"mystic-sage-ame-*.battle") |> Seq.sort ]
        |> List.map (fun file -> file, File.ReadAllText file)
    let fighters = if (string fighters).Contains("mystic-sage-ame blue (speed 100) (attack 20)") then fighters else (string fighters).Replace("mystic-sage-ame blue", "mystic-sage-ame blue (attack 10)")
    let scenario = sprintf "(scenario (seed 1) (max_turns %d) %s)" turns fighters
    BattleLab.Dsl.ChainPackFixtures.load (content @ ["lab.battle",support+scenario]) |> ok |> Scenario.prepare |> ok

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


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/mystic-sage-ame.battle")
    let gearPath = Path.Combine(root, "equipment/mystic-sage-ame-ee.battle")
    let content = [unitPath,File.ReadAllText unitPath; gearPath,File.ReadAllText gearPath] @ [for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

// #679 synthetic controls. Freeze blocks selection, not the start-of-turn bleed.
[<TestCase(10, true)>]
[<TestCase(200, true)>]
[<TestCase(10, false)>]
let frozenEntryBleed (attack:int) protectedEntry =
    let strip = if protectedEntry then "" else "(remove outerplane-immortality)"
    let result = runCoefficient $"""
      (unit foe (stats (speed 200) (attack {attack}) (max_hp 1000))
        (skill afflict (effect hit (each chosen {strip} (apply outerplane-bleed) (apply outerplane-freeze)))))
      (scenario (seed 1) (max_turns 2)
        (fighter e foe red (gauge 100))
        (fighter a mystic-sage-ame blue (max_hp 100) (hp 1) (gauge 99))
        (act e afflict a))"""
    let timeline = result.Events |> List.choose (function
        | DamageResolved d when d.Context.TargetId = "a" ->
            eq PeriodicDamage d.Context.Profile.Kind
            eq 1 d.HpBefore
            eq true (d.HpAttempted > 0)
            eq (attack = 10) (d.HpAttempted < 100)
            eq (if protectedEntry then 1 else 0) d.HpFloor
            eq (if protectedEntry then 1 else 0) d.HpAfter
            Some "bleed"
        | ActionSkipped(t,ActionBlocked) when t.ActorId = "a" -> Some "blocked"
        | TurnEnding t when t.ActorId = "a" -> Some "ending"
        | StatusRemoved("a",id,_,Expired) when id = immortality -> Some "expired"
        | TurnConsumed t when t.ActorId = "a" -> Some "consumed"
        | Died "a" -> Some "dead"
        | _ -> None)
    eq (not protectedEntry) result.State.Units["a"].IsDead
    if protectedEntry then
        eq ["bleed";"blocked";"ending";"expired";"consumed"] timeline
        eq 1L result.State.Units["a"].TurnsConsumed
    else eq ["bleed";"dead";"ending";"consumed"] timeline

[<Test>]
let s2ProtectsThroughBleedAndRetaliationThenExpires () =
    let result = runCoefficient """
      (unit foe (stats (speed 99) (attack 10) (max_hp 10000))
        (skill bleed (effect hit (targets chosen (apply outerplane-bleed))))
        (skill strike (effect hit (targets chosen (damage 10000))))
        (passive (trigger retaliation attack_contact enemy (per_action 1) (target owner)
          (targets enemies (damage 10000)))))
      (scenario (seed 1) (max_turns 4)
        (fighter a mystic-sage-ame blue (attack 10) (speed 100) (max_hp 100) (hp 1) (gauge 100))
        (fighter e foe red (gauge 99))
        (act a time-of-enlightenment)
        (act e bleed a)
        (act a repent e)
        (act e strike a))"""
    eq ["protected";"repent";"protected";"expired";"lethal";"dead"]
        (result.Events |> List.choose (function
            | DamageResolved d when d.Context.TargetId = "a" && d.HpAttempted > 0 ->
                Some (if d.HpAfter = 1 && d.HpFloor = 1 then "protected" else "lethal")
            | SkillUsed t when t.Action.Choice.SkillId = "repent" -> Some "repent"
            | StatusRemoved("a",id,_,Expired) when id = immortality -> Some "expired"
            | Died "a" -> Some "dead"
            | _ -> None))

[<TestCase("mystic-sage-ame", "time-of-enlightenment", 80, 120, 160)>]
[<TestCase("demiurge-luna", "heavens-fall", 100, 150, 200)>]
[<TestCase("demiurge-delta", "code-purifier", 60, 90, 120)>]
[<TestCase("demiurge-vlada", "twin-mega-cannon", 50, 75, 100)>]
let packGrowthAndBurstRequirementsAreIndependent unitId skillId b1 b2 b3 =
    let sources =
        Path.Combine(root, "units", unitId + ".battle")
        :: (Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") |> Array.toList)
        |> List.map (fun file -> file, File.ReadAllText file)
    let configure growth ap =
        let source = $"(unit dummy (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
                       (scenario (seed 1) (max_turns 1) (fighter actor {unitId} blue {growth} (gauge 100) (ap {ap}))
                                          (fighter dummy dummy red))"
        BattleLab.Dsl.ChainPackFixtures.load (sources @ ["growth.battle", source])
    let options growth ap =
        let input = configure growth ap |> ok |> Scenario.prepare |> ok |> decision
        input.Presentation
        |> List.filter (fun row -> row.Option.SkillId = skillId && row.Option.BurstLevel > 0)
        |> List.map (fun row -> row.Option.ApCost, row.Unavailable)
    eq [b1, None; b2, None; b3, Some "locked"] (options "" 1000)
    eq [b1, Some "ap"; b2, Some "ap"; b3, Some "locked"] (options "(growth 3)" 0)
    eq [b1, None; b2, None; b3, None] (options "(growth 5)" 1000)
    for growth in [2; 7] do
        match configure $"(growth {growth})" 1000 with
        | Error _ -> ()
        | Ok value -> match Scenario.prepare value with
                      | Error _ -> ()
                      | Ok _ -> Assert.Fail($"Growth {growth} was accepted")

[<TestCase(3, 1, 80, 25)>]
[<TestCase(3, 2, 120, 35)>]
[<TestCase(5, 3, 160, 35)>]
let s2BurstUsesCumulativeEffects (growth: int) (tier: int) cost gauge =
    let sim = loadAme 2 $"""
      (fighter ame mystic-sage-ame blue (growth {growth}) (gauge 100) (ap 160)
        (levels (time-of-enlightenment 5)))
      (fighter ally lab blue)
      (fighter foe lab red)
      """
    let afterS3, _ = cast "ame" "sacred-paw" [] sim
    let input = decision afterS3
    match Scenario.submit { SkillId = "time-of-enlightenment"; BurstLevel = tier; Targets = [] } input |> ok with
    | TurnAdvanced(next, _) ->
        eq (160 + (if growth = 5 then 50 else 0) - cost) next.State.Units["ame"].ActionPoints
        eq (Rational.ofInt gauge) next.State.Units["ally"].Gauge
        eq (Rational.ofInt 0) next.State.Units["ame"].Gauge
        for id in ["ame"; "ally"] do
            eq (tier >= 2) (has next.State id "outerplane-attack-up")
            if tier >= 2 then eq (Some 1) next.State.Units[id].Statuses["outerplane-attack-up"].Head.RemainingTurns
        eq (tier <> 3) (next.State.Units["ame"].Cooldowns.ContainsKey "sacred-paw")
    | step -> failwithf "Expected action, got %A" step

[<TestCase(1, 85)>]
[<TestCase(3, 85)>]
[<TestCase(4, 100)>]
[<TestCase(5, 100)>]
let s3MakesIndependentResistanceFreeChecksBeforeContact (level: int) (chance: int) =
    let sim = loadAme 1 $"""
      (fighter ame mystic-sage-ame blue (growth 6) (gauge 100) (levels (sacred-paw {level})))
      (fighter foe responder red (ap 50))
      (fighter second responder red (ap 80))
      """
    let next, events = cast "ame" "sacred-paw" [] sim
    let beforeContact = events |> List.takeWhile (function AttackHit _ -> false | _ -> true)
    let checks = beforeContact |> List.choose (function EffectApplicationChecked trace -> Some trace | _ -> None)
    eq [ActionPointReduction; StatusEffect "outerplane-defense-down"; ActionPointReduction; StatusEffect "outerplane-defense-down"]
       (checks |> List.map _.Kind)
    for check in checks do
        eq false check.ChecksResistance
        eq (Some(Rational.ofDecimal (decimal chance / 100m))) check.ActivationRate
    if level >= 4 then
        eq 8 next.State.Units["foe"].ActionPoints
        eq 28 next.State.Units["second"].ActionPoints
        eq (Rational.ofInt 50) (stat next.State "foe" DefenseStat)
        eq (Some 2) next.State.Units["foe"].Statuses["outerplane-defense-down"].Head.RemainingTurns
    eq (Some "ame") next.State.ExtraTurn

[<TestCase(5, 15)>]
[<TestCase(6, 8)>]
let directAndMandalaRepentProtectOnlyAgainstAttackResponses (growth: int) gain =
    let sim = loadAme 3 $"""
      (fighter ame mystic-sage-ame blue (growth {growth}) (gauge 101))
      (fighter ally lab blue (gauge 100))
      (fighter foe responder red)
      """
    let afterS2, _ = cast "ame" "time-of-enlightenment" [] sim
    let afterAlly, events = cast "ally" "idle" [] afterS2
    eq true (events |> List.exists (function SkillUsed trace -> trace.Action.Choice.SkillId = "repent" | _ -> false))
    eq gain afterAlly.State.Units["foe"].ActionPoints
    let afterDirect, _ = cast "ame" "repent" ["foe"] afterAlly
    eq (gain * 2) afterDirect.State.Units["foe"].ActionPoints

[<TestCase(1,0,0,3,1,0)>]
[<TestCase(2,1,80,4,2,0)>]
[<TestCase(5,3,160,4,2,10)>]
let mandalaRepentDoesNotInheritResourceFieldsFromPriorBurst (level: int) (burst: int) cost supportWg selectedWg explicitCp =
    let sim = loadAme 3 $"""
      (fighter ame mystic-sage-ame blue (growth 5) (gauge 101) (ap 160)
        (levels (time-of-enlightenment 5) (repent {level})))
      (fighter ally lab blue (gauge 100))
      (fighter foe responder red (weakness_gauge 20))
      """
    let input = decision sim
    let afterS2, supportEvents =
        match Scenario.submit { SkillId = "time-of-enlightenment"; BurstLevel = burst; Targets = [] } input |> ok with
        | TurnAdvanced(next, events) -> next, events
        | step -> failwithf "Expected action, got %A" step
    let afterAlly, reactionEvents = cast "ally" "idle" [] afterS2
    let afterDirect, directEvents = cast "ame" "repent" ["foe"] afterAlly
    let used skill events =
        events |> List.pick (function
            | SkillUsed trace when trace.Action.Choice.SkillId = skill -> Some trace
            | _ -> None)
    let support = used "time-of-enlightenment" supportEvents
    let reaction = used "repent" reactionEvents
    let selected = used "repent" directEvents
    // TurnEnded has no action origin; the earlier S2 does not become the parent.
    eq (Reaction, 0, None) (reaction.Action.Kind, reaction.Action.Choice.BurstLevel, reaction.ParentAction)
    eq (Selected, 0, None) (selected.Action.Kind, selected.Action.Choice.BurstLevel, selected.ParentAction)
    eq 3 ([support.Id; reaction.Id; selected.Id] |> List.distinct |> List.length)
    let wg events =
        events |> List.choose (function
            | WeaknessGaugeChanged("foe", before, after, origin) -> Some (before - after, origin)
            | _ -> None)
    eq [supportWg, Some support.Id] (wg supportEvents)
    // No confirmed independent WG amount for the automatic Mandala variant.
    eq [] (wg reactionEvents)
    eq [selectedWg, Some selected.Id] (wg directEvents)
    eq (210 - cost) afterDirect.State.Units["ame"].ActionPoints
    eq (if cost > 0 then [210, 210 - cost] else []) ((supportEvents @ reactionEvents @ directEvents) |> List.choose (function
        | ActionPointsChanged("ame", before, after) -> Some (before, after)
        | _ -> None))
    eq explicitCp (afterDirect.State.TeamChainPoints |> Map.tryFind "blue" |> Option.defaultValue 0)

[<TestCase(3, 2)>]
[<TestCase(5, 3)>]
let etherBoostWaivesCostButKeepsAmeBurstUnlocks (growth: int) maximum =
    let sim = loadAme 2 $"""
      (fighter partner lab blue (gauge 101))
      (fighter ame mystic-sage-ame blue (growth {growth}) (gauge 100))
      (fighter foe lab red)
      """
    let boosted, _ = cast "partner" "boost" ["ame"] sim
    let options =
        (decision boosted).Options
        |> List.filter (fun option -> option.SkillId = "time-of-enlightenment" && option.Available)
    eq [0..maximum] (options |> List.map _.BurstLevel)
    eq true (options |> List.forall (fun option -> option.ApCost = 0))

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
let s1KeepsSeparateFixedDamageAlongsideItsAttack level hp =
    let sim = loadAme 1 (sprintf """
        (fighter a mystic-sage-ame blue (gauge 100) (levels (repent %d))) (fighter e lab red)""" level)
    let result,events = cast "a" "repent" ["e"] sim
    let fixedDamage = events |> List.sumBy (function DamageResolved row when row.Context.Profile.Kind = AdditionalDamage -> row.HpLost | _ -> 0)
    eq (1000 - hp) fixedDamage
    eq false (has result.State "e" "mystic-sage-ame-defense-stacks")
    eq 1 result.State.Units["a"].Statuses["mystic-sage-ame-repent-uses"].Head.Stacks
    eq true (events |> List.exists (function DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> true | _ -> false))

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
    eq 957 result.State.Units["e"].Hp
    eq 1000 result.State.Units["f"].Hp
    eq (Rational.ofInt 95) (stat result.State "e" DefenseStat)
    eq (Rational.ofInt 40) result.State.Units["a"].Gauge
    eq (Rational.ofInt bGauge) result.State.Units["b"].Gauge
    eq (Some bCooldown) (Map.tryFind "prepare" result.State.Units["b"].Cooldowns)
    eq (Some (bCooldown - 2)) (Map.tryFind "idle" result.State.Units["b"].Cooldowns)
    eq [Reaction,["e"]] (events |> List.choose (function
        | SkillUsed trace when trace.Action.Choice.SkillId = "repent" -> Some(trace.Action.Kind,trace.Action.Choice.Targets)
        | _ -> None))

[<TestCase("", 0)>]
[<TestCase("(equipment mystic-sage-ame-ee-plus10)", 25)>]
[<TestCase("(equipment (mystic-sage-ame-ee (enhancement 10)))", 25)>]
[<TestCase("(equipment (mystic-sage-ame-ee (enhancement 10)) mystic-sage-ame-ee-plus10)", 25)>]
[<TestCase("(equipment (mystic-sage-ame-ee (enhancement 9)))", 0)>]
let directRepentUsesMandalaAndExpiresWithoutAutoGauge gear expectedGauge =
    let sim = loadAme 2 (sprintf "(fighter a mystic-sage-ame blue (speed 100) (gauge 100) %s) (fighter b lab blue) (fighter e lab red)" gear)
    let first,_ = sim |> cast "a" "time-of-enlightenment" []
    let next = decision first
    eq true (has next.Action.State "a" mandala)
    eq true (has next.Action.State "a" immortality)
    let result,_ = submit "a" "repent" ["e"] next
    eq false (has result.State "a" mandala)
    eq false (has result.State "a" immortality)
    eq true (has result.State "e" "mystic-sage-ame-defense-stacks")
    eq (Rational.ofInt expectedGauge) result.State.Units["a"].Gauge

[<Test>]
let immortalityAndMandalaSurviveUntilSelection () =
    let sim = loadAme 3 """
        (fighter a mystic-sage-ame blue (max_hp 100) (speed 100) (gauge 100))
        (fighter b lab blue) (fighter e lab red (gauge 100))"""
    let first,_ = sim |> cast "a" "time-of-enlightenment" []
    let second,_ = first |> cast "e" "strike" ["a"]
    eq 1 second.State.Units["a"].Hp
    let next = decision second
    eq "a" next.Action.Turn.ActorId
    eq true (has next.Action.State "a" mandala)
    eq true (has next.Action.State "a" immortality)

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
    eq (Some 1) result.State.Units["a"].Statuses[immortality].Head.RemainingTurns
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
    eq 969 result.State.Units["f"].Hp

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

[<TestCase(1,0,130)>]
[<TestCase(2,0,140)>]
[<TestCase(3,0,150)>]
[<TestCase(4,0,150)>]
[<TestCase(5,0,170)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor mystic-sage-ame blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (repent {level})))
      (fighter enemy coefficient-dummy red )
       (act actor repent {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "repent")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase(1,0,120)>]
[<TestCase(2,0,130)>]
[<TestCase(3,0,130)>]
[<TestCase(4,0,130)>]
[<TestCase(5,0,150)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor mystic-sage-ame blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (sacred-paw {level})))
      (fighter enemy coefficient-dummy red )
       (act actor sacred-paw {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<Test>]
let repentReadsOnlyEarlierUsesForItsQuantifiedHit () =
    let result = runCoefficient """
    (unit dummy (element light) (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 2)
      (fighter actor mystic-sage-ame blue (growth 3) (gauge 100) (speed 100) (attack 100) (critical_rate 0%))
      (fighter enemy dummy red)
      (act actor repent enemy)
      (act actor repent enemy))"""
    let hits = result.Events |> List.choose (function
        | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> Some row.HpLost
        | _ -> None)
    eq [130; 156] hits

[<TestCase(2,120,0)>]
[<TestCase(3,160,30)>]
let auditBurstPenetrationAttachesOnlyToEnhancedDamage tier cost (percent:int) =
    let target = if tier=2 then "" else ""
    let source = $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element water) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter actor ame blue (growth 5) (gauge 100) (attack 100) (max_hp 1000)
        (ap {cost}) (critical_rate 0%%) (damage_increase 0%%))
      (fighter e foe red)
      (act actor blooming (burst {tier}){target}))
    """
    let unitPath = Path.Combine(root, "units/ame.battle")
    let statuses = Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    let result = BattleLab.Dsl.ChainPackFixtures.load (("ame-burst-pierce.battle",source)::content) |> ok |> Scenario.run |> ok
    let found =
        result.Events
        |> List.choose (function
            | DamageResolved row when row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "blooming") ->
                Some row.Context.Profile.Policy.PenetrationBonus
            | _ -> None)
    eq false (List.isEmpty found)
    for value in found do
        eq (bigint percent * value.Denominator) (100I * value.Numerator)

let private darkGear rank =
    match rank with
    | -1 -> ""
    | 0 -> "(equipment mystic-sage-ame-ee)"
    | 11 -> "(equipment mystic-sage-ame-ee-plus10)"
    | 12 -> "(equipment (mystic-sage-ame-ee (enhancement 10)) mystic-sage-ame-ee-plus10)"
    | 13 -> "(equipment (mystic-sage-ame-ee (enhancement 9)) mystic-sage-ame-ee-plus10)"
    | n -> $"(equipment (mystic-sage-ame-ee (enhancement {n})))"

let private darkWitness = """
(unit dark-witness (stats (speed 1) (max_hp 1000000) (defense 0) (attack 100))
  (skill hold (input_targets none)))
(unit dark-boss (combat_tags boss) (stats (speed 1) (max_hp 1000000) (defense 0) (attack 100))
  (skill hold (input_targets none)))
"""
let private attackRequests (result: ScenarioResult) actor =
    result.Events |> List.choose (function
      | DamageCalculated row when row.SourceId = actor -> Some(row.TargetId, row.Clip.RequestedDamage)
      | _ -> None)

[<TestCase(-1,0)>]
[<TestCase(0,170)>]
[<TestCase(1,175)>]
[<TestCase(2,180)>]
[<TestCase(3,185)>]
[<TestCase(4,191)>]
[<TestCase(5,197)>]
[<TestCase(6,203)>]
[<TestCase(7,209)>]
[<TestCase(8,216)>]
[<TestCase(9,223)>]
[<TestCase(10,230)>]
[<TestCase(11,230)>]
[<TestCase(12,230)>]
[<TestCase(13,230)>]
let ameDarkGearAppliesPerTargetAcrossRanks rank bonus =
    let gear = darkGear rank
    for assembled in [""; "(stat_source assembled) (speed 162) (max_hp 6526) (defense 1382) (effectiveness 0) (resilience 0) (penetration 0%) (critical_damage 150%) (damage_reduction 0%) (critical_damage_reduction 0%)"] do
        let result = runCoefficient (darkWitness + $"""
          (scenario (seed 41) (max_turns 1)
            (fighter a mystic-sage-ame blue (growth 3) (gauge 100) (attack 100000)
              (critical_rate 0%%) (damage_increase 0%%) {gear} {assembled})
            (fighter d dark-witness red (element dark))
            (fighter l dark-witness red (element light))
            (fighter b dark-boss red (element dark))
            (act a sacred-paw))""")
        // S3 1200‰; 20% + 10×8% hits form one clip. The shared clip
        // truncation correction preserves total requested damage.
        // Dark advantage 1.2; boss bonus +500‰ in the ordinary rate.
        let expected (rate:int) (advantage:int) =
            bigint 120000 * bigint rate * bigint advantage / 1000000I
        let wanted = Map.ofList ["d",expected (1000+bonus) 1200; "l",120000I
                                 "b",expected (1000+bonus+(if rank < 0 then 0 else 500)) 1200]
        let actual = attackRequests result "a" |> Map.ofList
        if actual <> wanted then failwithf "Expected %A, got %A" wanted actual

[<TestCase(-1,0)>]
[<TestCase(0,170)>]
[<TestCase(12,230)>]
let ameDarkGearMandalaAndDirectKeepAdditionalDamageIndependent rank bonus =
    let gear = darkGear rank
    let expected = bigint 156000 * bigint (1000+bonus) / 1000I
    for automatic in [false;true] do
        let actions = if automatic then "(act a time-of-enlightenment) (act b hold)" else "(act a repent d)"
        let result = runCoefficient (darkWitness + $"""
          (scenario (seed 41) (max_turns {if automatic then 2 else 1})
            (fighter a mystic-sage-ame blue (growth 3) (gauge 100) (attack 100000)
              (critical_rate 0%%) (damage_increase 0%%) {gear})
            (fighter b dark-witness blue (gauge 99) (speed 100) (attack 200000))
            (fighter d dark-witness red (element dark))
            {actions})""")
        eq [("d",expected)] (attackRequests result "a")
        eq 20000 (result.Events |> List.sumBy (function
            | DamageResolved d when d.Context.TargetId = "d" && d.Context.Profile.Kind = AdditionalDamage -> d.HpLost
            | _ -> 0))
        if automatic then
            eq (Rational.ofInt (if rank=12 then 25 else 0)) result.State.Units["b"].Gauge

[<TestCase(-1,0)>]
[<TestCase(12,230)>]
let ameDarkGearAppliesToChainRecipients rank bonus =
    let gear = darkGear rank
    let result = runCoefficient (darkWitness + $"""
      (unit chain-quiet (stats (speed 1) (max_hp 1000000))
        (skill chain-strike (input_targets none) (selectable false) (skill_class attack)
          (effect hit (targets enemies (integer_damage 1 normal)))))
      (chain_opener chain-open (chain_cost 50) (member_count 4) (member_skill chain-strike) (normal_turn_only true))
      (scenario (seed 41) (max_turns 1) (team_cp blue 50)
         (enable_chain chain-open (openers a) (members a b c f))
         (fighter a mystic-sage-ame blue (growth 3) (gauge 100) (attack 100000)
            (critical_rate 0%%) (damage_increase 0%%) {gear})
         (fighter b chain-quiet blue)
         (fighter c chain-quiet blue)
         (fighter f chain-quiet blue)
         (fighter d dark-witness red (element dark))
         (fighter l dark-witness red (element light))
         (act a chain-open b c f a))""")
    // Ame's finishing chain coefficient 1200‰, one hit.
    eq (Map.ofList ["d",bigint 144000 * bigint (1000+bonus) / 1000I; "l",120000I])
        (attackRequests result "a" |> Map.ofList)

[<Test>]
let ameDarkGearDoesNotApplyToUnrelatedWearer () =
    let result = runCoefficient (darkWitness + """
      (unit wrong-wearer (element light) (stats (speed 100) (attack 10000) (max_hp 100000))
        (skill strike (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
      (scenario (seed 41) (max_turns 1)
        (fighter a wrong-wearer blue (gauge 100) (equipment (mystic-sage-ame-ee (enhancement 10))))
        (fighter d dark-witness red (element dark))
        (act a strike d))""")
    eq [("d",12000I)] (attackRequests result "a")
