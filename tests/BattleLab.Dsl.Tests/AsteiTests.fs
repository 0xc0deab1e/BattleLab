module BattleLab.Dsl.AsteiTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private caretaker = "demiurge-astei-caretaker"
let private martyrdom = "demiurge-astei-martyrdom"
let private s1 = "the-gods-in-heaven"
let private s2 = "the-people-on-earth"
let private s3 = "sanctuary-for-all"
let private lab = """
(unit lab
 (stats (speed 120) (max_hp 10000))
 (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 10000))))
 (skill sweep (input_targets none) (effect hit (targets enemies (damage 10000))))
 (skill rest (input_targets none))
 (skill deaths (input_targets none)
   (effect report (targets self (ap (death_count (life enemies any)))))))
"""
let private documents =
    [ yield "units/demiurge-astei.battle"
      yield! [caretaker; martyrdom; "demiurge-astei-growth-critical"; "outerplane-speed-up"; "outerplane-debuff-immunity"; "outerplane-revival"]
             |> List.map (fun id -> "statuses/" + id + ".battle") ]
    |> List.map (fun file -> file, File.ReadAllText(Path.Combine(pack, file)))

let private load source =
    BattleLab.Dsl.ChainPackFixtures.load (documents @ ["lab.battle", source]) |> ok |> Scenario.prepare |> ok

let private ready simulation =
    match Scenario.advance simulation |> ok with
    | InputRequired input -> input
    | step -> failwithf "Expected input: %A" step

let private submit skill burst targets input =
    match Scenario.submit { SkillId = skill; BurstLevel = burst; Targets = targets } input |> ok with
    | TurnAdvanced(simulation, events) -> simulation, events
    | step -> failwithf "Expected turn: %A" step

let private has id (unit: BattleUnit) = Map.containsKey id unit.Statuses
let private remaining id (unit: BattleUnit) = unit.Statuses[id].Head.RemainingTurns


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/demiurge-astei.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 9, 20, false)>]
[<TestCase(2, 8, 20, false)>]
[<TestCase(3, 8, 20, true)>]
[<TestCase(4, 7, 35, true)>]
[<TestCase(5, 7, 50, true)>]
let revivalSkillUsesConfiguredLevel level cooldown hpPercent gauge =
    let simulation = load (lab + $"""
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 100) (levels ({s2} {level})))
 (fighter enemy lab red (gauge 99)))
    """)
    let start = ready simulation
    eq false (start.Options |> List.exists (fun row -> row.SkillId = s2))
    eq false (start.Presentation |> List.exists (fun row -> row.Option.SkillId = s2))
    let cast, _ = submit s3 0 [] start
    let enemy = ready cast
    let before = enemy.Action.State.Units["astei"].Gauge
    let after, events = submit "strike" 0 ["astei"] enemy
    let astei = after.State.Units["astei"]
    eq (astei.MaxHp * hpPercent / 100) astei.Hp
    let added = if gauge then 80I else 0I
    eq (Rational.tryCreate (before.Numerator + added * before.Denominator) before.Denominator) (Some astei.Gauge)
    eq (Some cooldown) (Map.tryFind s2 astei.Cooldowns)
    eq (if level = 5 then None else Some 4) (Map.tryFind s3 astei.Cooldowns)
    eq (Some 1) (remaining caretaker astei)
    eq (Some 1) (remaining martyrdom astei)
    eq 1L astei.DeathCount
    eq 1L astei.TurnsConsumed
    eq ["death"; "revive"] (events |> List.choose (function Died "astei" -> Some "death" | Revived "astei" -> Some "revive" | _ -> None))
    eq Ongoing (Battle.outcome after.State)

[<TestCase(false)>]
[<TestCase(true)>]
let martyrdomBranchesKeepTheirOwnStateAndCausalEvents succeeds =
    let text = File.ReadAllText(Path.Combine(pack, "scenarios/astei-martyrdom.battle"))
    let source = text.Substring(0, text.IndexOf(" (act enemy")) + ")"
    let simulation = load source
    let revived, _ = simulation |> ready |> submit "strike" 0 ["astei"]
    let input = ready revived
    let final, events =
        if succeeds then submit s1 0 ["enemy"] input
        else submit s3 0 [] input
    let replay, replayEvents =
        if succeeds then submit s1 0 ["enemy"] input
        else submit s3 0 [] input
    eq final.State replay.State
    eq events replayEvents
    let astei = final.State.Units["astei"]
    eq (not succeeds) astei.IsDead
    eq (if succeeds then 1L else 2L) astei.DeathCount
    eq false (has caretaker astei)
    eq false (has martyrdom astei)
    eq (Victory (if succeeds then "blue" else "red")) (Battle.outcome final.State)
    eq (not succeeds) (events |> List.exists (function Defeated("astei", "martyrdom-expired", Some trace) when trace.Action.ActorId = "astei" -> true | _ -> false))
    eq false (events |> List.exists (function DamageResolved row when row.Context.TargetId = "astei" -> true | _ -> false))

[<Test>]
let simultaneouslyDeadUnitsAreSettledBeforeRevivalAndCanDieAgain () =
    let simulation = load (lab + """
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 90))
 (fighter ally lab blue)
 (fighter enemy lab red (gauge 100)))
    """)
    let after, events = simulation |> ready |> submit "sweep" 0 []
    eq ["astei"; "ally"; "revived"] (events |> List.choose (function Died id -> Some id | Revived "astei" -> Some "revived" | _ -> None))
    eq Ongoing (Battle.outcome after.State)
    let failed, failure = after |> ready |> submit s1 0 ["enemy"]
    eq 2L failed.State.Units["astei"].DeathCount
    eq false (failure |> List.exists (function Revived _ -> true | _ -> false))
    eq 3L (failed.State.Units |> Map.values |> Seq.sumBy _.DeathCount)
    eq 2 (failed.State.Units |> Map.values |> Seq.filter _.IsDead |> Seq.length)

[<TestCase(3, 0, false, false)>]
[<TestCase(4, 50, false, false)>]
[<TestCase(5, 50, true, false)>]
[<TestCase(6, 50, true, true)>]
let entryGrowthDoesNotDoubleCountSelfCriticalRate growth ap manager immunity =
    let simulation = load (lab + $"""
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 100) (growth {growth}))
 (fighter ally lab blue)
 (fighter enemy lab red))
    """)
    let state = simulation.State
    let astei = state.Units["astei"]
    eq ap astei.ActionPoints
    eq manager (has caretaker astei)
    eq immunity (has "outerplane-debuff-immunity" astei)
    eq (Rational.ofDecimal (if growth >= 4 then 0.21m else 0.15m)) (EffectiveStats.value state astei CriticalRateStat)
    eq (Rational.ofDecimal (if growth >= 4 then 0.06m else 0m)) (EffectiveStats.value state state.Units["ally"] CriticalRateStat)

[<TestCase("", 50, false)>]
[<TestCase("(equipment demiurge-astei-ee)", 50, true)>]
[<TestCase("(equipment demiurge-astei-ee-plus10)", 80, true)>]
[<TestCase("(equipment demiurge-astei-ee demiurge-astei-ee-plus10)", 80, true)>]
let S3EquipmentExtendsCaretakerAtMostOnce equipment ap extended =
    let simulation = load (lab + $"""
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 100) (growth 5) {equipment})
 (fighter enemy lab red))
    """)
    let final, events = simulation |> ready |> submit s3 0 []
    eq ap final.State.Units["astei"].ActionPoints
    eq extended (has caretaker final.State.Units["astei"])
    eq (if extended then 1 else 0) (events |> List.filter (function StatusDurationExtended("astei", id, _, _) when id = caretaker -> true | _ -> false) |> List.length)

[<TestCase(3)>]
[<TestCase(5)>]
let burstUnlocksAndManagerExtensionFollowIndependentConditions growth =
    let simulation = load (lab + $"""
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 100) (growth {growth}) (ap 160))
 (fighter enemy lab red))
    """)
    let input = ready simulation
    let bursts = input.Presentation |> List.filter (fun row -> row.Option.SkillId = s1 && row.Option.BurstLevel > 0)
    eq [80, true; 120, true; 160, growth = 5] (bursts |> List.map (fun row -> row.Option.ApCost, row.Option.Available))
    let after, events = submit s1 1 ["enemy"] input
    eq (if growth = 5 then 160 else 110) after.State.Units["astei"].ActionPoints
    eq (growth = 5) (has caretaker after.State.Units["astei"])
    eq (growth = 5) (events |> List.exists (function AttackVariantDeclared(_, "enhanced") -> true | _ -> false))

[<Test>]
let burstThreeClearsTheReactiveCooldownBeforeTheDeadline () =
    let simulation = load (lab + """
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 90) (growth 5) (ap 160)
   (levels (the-people-on-earth 5)))
 (fighter enemy lab red (gauge 100)))
    """)
    let revived, _ = simulation |> ready |> submit "strike" 0 ["astei"]
    eq (Some 7) (Map.tryFind s2 revived.State.Units["astei"].Cooldowns)
    let after, events = revived |> ready |> submit s1 3 ["enemy"]
    eq 2L after.State.Units["astei"].DeathCount
    eq false after.State.Units["astei"].IsDead
    eq 80 after.State.Units["astei"].ActionPoints
    eq true (has "outerplane-speed-up" after.State.Units["astei"])
    eq 1 (events |> List.filter (function Revived "astei" -> true | _ -> false) |> List.length)

[<Test>]
let deathCountExpressionIncludesRevivedTargets () =
    let simulation = load (lab + """
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue)
 (fighter ally lab blue)
 (fighter enemy lab red (gauge 100))
 (fighter observer lab red (gauge 100)))
    """)
    let after, _ = simulation |> ready |> submit "sweep" 0 []
    eq false after.State.Units["astei"].IsDead
    let reported, _ = after |> ready |> submit "deaths" 0 []
    eq 2 reported.State.Units["observer"].ActionPoints

[<TestCase(4, 2)>]
[<TestCase(5, 1)>]
let onlyLevelFiveEnhancedS1ReducesSanctuaryCooldown level remainingTurns =
    let simulation = load (lab + $"""
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 100) (growth 5)
    (equipment demiurge-astei-ee) (levels ({s1} {level}) ({s3} 3)))
 (fighter enemy lab red (speed 1)))
    """)
    let after, _ = simulation |> ready |> submit s3 0 []
    eq (Some 3) (Map.tryFind s3 after.State.Units["astei"].Cooldowns)
    let next, events = after |> ready |> submit s1 0 ["enemy"]
    eq (Some remainingTurns) (Map.tryFind s3 next.State.Units["astei"].Cooldowns)
    eq true (events |> List.exists (function AttackVariantDeclared(_, "enhanced") -> true | _ -> false))

[<Test>]
let martyrdomExpiresEvenWhenTheHolderCannotAct () =
    let custom = """
(status fixture-block (category debuff) (duration permanent) (blocks_action true))
(unit foe (stats (speed 120) (max_hp 10000))
 (skill strike (input_targets enemies 1)
   (effect mark (targets chosen (apply fixture-block)))
   (effect hit (targets chosen (damage 10000)))))
(scenario (seed 4) (max_turns 5)
 (fighter astei demiurge-astei blue (gauge 90))
 (fighter enemy foe red (gauge 100)))
"""
    let after, _ = load custom |> ready |> submit "strike" 0 ["astei"]
    match Scenario.advance after |> ok with
    | TurnAdvanced(ended, events) ->
        eq (Victory "red") (Battle.outcome ended.State)
        eq true (events |> List.exists (function ActionSkipped(_, ActionBlocked) -> true | _ -> false))
        eq true (events |> List.exists (function Defeated("astei", "martyrdom-expired", _) -> true | _ -> false))
    | step -> failwithf "Expected skipped turn: %A" step

[<Test>]
let externalLethalRecoveryDoesNotTriggerTheInnateDeathReaction () =
    let custom = """
(unit helper (stats (speed 120) (max_hp 10000))
 (skill protect (input_targets allies 1)
   (effect revival (targets chosen (apply outerplane-revival)))))
(scenario (seed 4) (max_turns 5)
 (fighter helper helper blue (gauge 100))
 (fighter enemy lab red (gauge 99))
 (fighter astei demiurge-astei blue))
"""
    let protectedState, _ = load (lab + custom) |> ready |> submit "protect" 0 ["astei"]
    let revived, events = protectedState |> ready |> submit "strike" 0 ["astei"]
    let astei = revived.State.Units["astei"]
    // Source terms distinguish external 소생 from Astei's innate 부활 after death.
    // This asserts the modeled boundary, not a measured order for the live game.
    eq (astei.MaxHp * 3 / 10) astei.Hp
    eq false (has "outerplane-revival" astei)
    eq 0L astei.DeathCount
    eq false (events |> List.exists (function Died "astei" | Revived "astei" -> true | _ -> false))

[<TestCase(1,0,150)>]
[<TestCase(2,0,160)>]
[<TestCase(3,0,175)>]
[<TestCase(4,0,190)>]
[<TestCase(5,0,210)>]
[<TestCase(1,1,253)>]
[<TestCase(5,1,354)>]
[<TestCase(1,2,390)>]
[<TestCase(5,2,546)>]
[<TestCase(1,3,253)>]
[<TestCase(5,3,354)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-astei blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (the-gods-in-heaven {level})))
      (fighter enemy coefficient-dummy red )
       (act actor the-gods-in-heaven {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,286)>]
[<TestCase(2,0,302)>]
[<TestCase(3,0,302)>]
[<TestCase(4,0,326)>]
[<TestCase(5,0,358)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element dark)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-astei blue (gauge 100) (growth {if tier=3 then 5 else 3}) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (sanctuary-for-all {level})))
      (fighter enemy coefficient-dummy red )
       (act actor sanctuary-for-all {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(3, 150)>]
[<TestCase(5, 253)>]
let caretakerChoosesSeparateFirstSkillClip growth damage =
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000) (critical_damage_reduction 80%%)) (element dark) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-astei blue (growth {growth}) (gauge 100) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%))
      (fighter enemy dummy red)
      (act actor the-gods-in-heaven enemy))"""
    eq (10000-damage) result.State.Units["enemy"].Hp

[<TestCase(3, true, 150)>]
[<TestCase(5, false, 253)>]
[<TestCase(5, true, 351)>]
let caretakerAddsTheBossBonusOnlyWhileActive (growth:int) boss (expected:int) =
    let tags = if boss then "(combat_tags boss)" else ""
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (element dark) {tags} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a demiurge-astei blue (growth {growth}) (gauge 100) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%))
      (fighter e foe red)
      (act a the-gods-in-heaven e))
    """
    eq expected (10000-result.State.Units["e"].Hp)
