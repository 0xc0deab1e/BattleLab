module BattleLab.Dsl.OuterplaneSourceAuditTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open NUnit.Framework

let private packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path, File.ReadAllText(Path.Combine(packRoot, path))
let private ok = function
    | Ok result -> result
    | Error error -> failwithf "%A" error
let private run entries source =
    BattleLab.Dsl.ChainPackFixtures.load (("source-audit.battle",source) :: entries) |> ok |> Scenario.run |> ok
let private equal (expected: 'a) (actual: 'a) = Assert.That<'a>(actual, Is.EqualTo(box expected))

[<TestCase(101, false, 30)>]
[<TestCase(2, false, 1)>]
[<TestCase(101, true, 0)>]
let sharedRevivalReplacesDeathAndUsesHolderMaxHp maxHp blocked hp =
    let policy = if blocked then "block_revival" else "allow_revival"
    let source = $"""
(unit support (stats (speed 200) (max_hp 555))
 (skill save (input_targets allies 1)
  (effect grant (targets chosen (apply outerplane-revival)))))
(unit recipient (stats (speed 1) (max_hp {maxHp}))
 (skill wait (input_targets none)))
(unit attacker (stats (speed 100) (max_hp 1000) (attack 1000))
 (skill kill (input_targets enemies 1)
  (damage_policy single {policy})
  (effect strike (targets chosen (integer_damage 1000 normal)))))
(scenario (seed 2) (max_turns 2)
 (fighter support support blue (gauge 100))
 (fighter recipient recipient blue)
 (fighter attacker attacker red (gauge 99))
 (act support save recipient)
 (act attacker kill recipient))
"""
    let result = run [read "statuses/outerplane-revival.battle"] source
    let recipient = result.State.Units["recipient"]
    equal hp recipient.Hp
    equal blocked recipient.IsDead
    let count f = result.Events |> List.filter f |> List.length
    equal (if blocked then 1 else 0) (count (function Died "recipient" -> true | _ -> false))
    equal 0 (count (function Revived "recipient" -> true | _ -> false))
    equal (if blocked then 0 else 1) (count (function StatusRemoved("recipient", "outerplane-revival", _, Depleted) -> true | _ -> false))
    equal blocked (Map.containsKey "outerplane-revival" recipient.Statuses)

let private brandFiles =
    [ yield read "units/gnosis-nella.battle"
      for id in ["gnosis-nella-ee-accuracy"; "gnosis-nella-ee-boss"; "gnosis-nella-effectiveness-team"
                 "gnosis-nella-last-brand"; "gnosis-nella-seal"; "outerplane-defense-down"
                 "outerplane-effectiveness-up"; "outerplane-stun"; "outerplane-silence"
                 "outerplane-speed-down"; "outerplane-revival"] do
          yield read ("statuses/" + id + ".battle") ]

[<TestCase("confirmed", 1, 0, 1, 0)>]
[<TestCase("replacement", 0, 0, 0, 309)>]
[<TestCase("revived", 2, 1, 2, 0)>]
[<TestCase("mixed-nella-recovers", 0, 0, 0, 309)>]
[<TestCase("mixed-nella-dies", 1, 0, 1, 0)>]
let gnosisNellaBrandFollowsConfirmedDeath scenario deaths revivals activations hp =
    let actions, turns =
        match scenario with
        | "replacement" -> "(act s grant n) (act e hit n)", 2
        | "revived" -> "(act e hit n) (act s raise) (act e hit n)", 3
        | "mixed-nella-recovers" -> "(act s grant n) (act e wave)", 2
        | "mixed-nella-dies" -> "(act s grant s) (act e wave)", 2
        | _ -> "(act e hit n)", 1
    let supportGauge = if turns = 2 then 100 elif scenario = "revived" then 99 else 0
    let enemyGauge = if turns = 2 then 99 else 100
    let source = $"""
(status ordinary (category buff))
(status persistent (category buff) (dispellable false))
(unit support (stats (speed 400) (max_hp 100))
 (skill grant (input_targets allies 1) (effect grant (targets chosen (apply outerplane-revival))))
 (skill raise (input_targets none) (effect raise (targets (life allies dead) (revive 50)))))
(unit attacker (stats (speed 1000) (max_hp 1000))
 (passive (trigger start entered_battle owner 1 (each self (apply ordinary) (apply persistent))))
 (skill hit (input_targets enemies 1) (effect hit (targets chosen (damage 2000))))
 (skill wave (input_targets none) (damage_policy area allow_revival) (effect hit (targets enemies (damage 2000)))))
(unit watcher (stats (speed 1) (max_hp 1000))
 (passive (trigger start entered_battle owner 1 (each self (apply ordinary) (apply persistent))))
 (skill wait (input_targets none)))
(scenario (seed 123) (max_turns {turns})
 (fighter n gnosis-nella blue (max_hp 1030))
 (fighter s support blue (gauge {supportGauge}))
 (fighter e attacker red (gauge {enemyGauge}))
 (fighter w watcher red)
 {actions})"""
    let result = run brandFiles source
    let count f = result.Events |> List.filter f |> List.length
    let unit id = result.State.Units[id]
    let has id key = Map.containsKey key (unit id).Statuses
    equal hp (unit "n").Hp
    equal (int64 deaths) (unit "n").DeathCount
    equal deaths (count (function Died "n" -> true | _ -> false))
    equal revivals (count (function Revived "n" -> true | _ -> false))
    equal activations (count (function EffectActivated trace -> trace.Action.Choice.SkillId = "nella-final-brand" | _ -> false))
    equal (deaths = 0) (has "n" "gnosis-nella-last-brand")
    for enemy in ["e"; "w"] do
        equal (activations = 0) (has enemy "ordinary")
        equal true (has enemy "persistent")
        equal (activations > 0) (has enemy "outerplane-silence")
        equal (activations > 0) (has enemy "outerplane-speed-down")
        for status in ["outerplane-silence"; "outerplane-speed-down"] do
            equal activations (count (function
                | StatusApplied(id, key, row) when id = enemy && key = status && row.RemainingTurns = Some 2 -> true
                | StatusRefreshed(id, key, _, row) when id = enemy && key = status && row.RemainingTurns = Some 2 -> true
                | _ -> false))
    if scenario.StartsWith "mixed" then
        let survivor, fallen, restored =
            if scenario = "mixed-nella-recovers" then "n", "s", 309 else "s", "n", 30
        equal restored (unit survivor).Hp
        equal true (unit fallen).IsDead
        equal 1 (count (function Died id -> id = fallen | _ -> false))
        equal 0 (count (function Died id | Revived id -> id = survivor | _ -> false))
        equal 1 (count (function StatusRemoved(id, "outerplane-revival", _, Depleted) -> id = survivor | _ -> false))

let private actualRevivalFiles =
    lazy
        (([ "gnosis-nella"; "demiurge-delta"; "saeran"; "monad-eva" ]
         |> List.map (fun id -> read ("units/" + id + ".battle")))
        @ (Directory.EnumerateFiles(Path.Combine(packRoot, "statuses"), "*.battle")
           |> Seq.sort |> Seq.map (fun file -> file, File.ReadAllText file) |> Seq.toList))

[<TestCase("delta", 1)>]
[<TestCase("saeran", 1)>]
[<TestCase("eva", 2)>]
[<TestCase("delta-then-saeran", 1)>]
[<TestCase("saeran-then-delta", 1)>]
let actualRevivalSkillsShareFinalBrandBoundary mode duration =
    let delta = "(act d code-reverse)"
    let saeran = "(act s gaze-upon-us (burst 3))"
    let eva = "(act v moving-clockwork (burst 3) e)"
    let dg, sg, vg, actions, turns =
        match mode with
        | "delta" -> 200, 0, 0, delta, 2
        | "saeran" -> 0, 200, 0, saeran, 2
        | "eva" -> 0, 0, 200, eva, 2
        | "delta-then-saeran" -> 300, 200, 0, delta + saeran, 3
        | "saeran-then-delta" -> 200, 300, 0, saeran + delta, 3
        | _ -> failwithf "Unexpected case %s" mode
    let source = $"""
(unit foe (stats (speed 200) (max_hp 50000))
 (skill hit (input_targets enemies 1)
   (damage_policy single allow_revival)
   (effect hit (targets chosen (damage 10000)))))
(scenario (seed 17) (max_turns {turns})
 (fighter n gnosis-nella blue (max_hp 1030))
 (fighter d demiurge-delta blue (gauge {dg}) (levels (code-reverse 1)))
 (fighter s saeran blue (gauge {sg}) (growth 5) (ap 160) (max_ap 160))
 (fighter v monad-eva blue (gauge {vg}) (growth 5) (ap 140) (max_ap 140))
 (fighter e foe red (gauge 100))
 {actions} (act e hit n))
"""
    let result = run actualRevivalFiles.Value source
    let nella = result.State.Units["n"]
    let recovered = nella.MaxHp * 3 / 10
    equal (recovered, 0L, false) (nella.Hp, nella.DeathCount, nella.IsDead)
    equal [ recovered ] (result.Events |> List.choose (function
        | HpChanged change when change.TargetId = "n" && change.Before = 0 -> Some change.After
        | _ -> None))
    equal true (Map.containsKey "gnosis-nella-last-brand" nella.Statuses)
    equal false (Map.containsKey "outerplane-revival" nella.Statuses)
    equal [] (result.Events |> List.choose (function
        | Died "n" | Revived "n" -> Some "life"
        | EffectActivated trace when trace.Action.Choice.SkillId = "nella-final-brand" -> Some "brand"
        | _ -> None))
    let applications, refreshes, removals =
        let shared f = result.Events |> List.choose f
        shared (function StatusApplied("n", "outerplane-revival", row) -> Some row.InstanceId | _ -> None),
        shared (function StatusRefreshed("n", "outerplane-revival", before, after) -> Some(before.InstanceId, after.InstanceId) | _ -> None),
        shared (function StatusRemoved("n", "outerplane-revival", row, Depleted) -> Some(row.InstanceId, row.RemainingTurns) | _ -> None)
    match applications with
    | [ id ] ->
        equal (if turns = 3 then [ id, id ] else []) refreshes
        equal [ id, Some duration ] removals
    | _ -> failwithf "Expected one shared status instance, got %A" applications

let private notiaFiles =
    [ "units/core-fusion-notia.battle"; "statuses/core-fusion-notia-fierce-offensive.battle"
      "statuses/core-fusion-notia-poison.battle"; "statuses/core-fusion-notia-team-attack-base.battle"
      "statuses/core-fusion-notia-poison-amplification.battle"
      "statuses/core-fusion-notia-team-attack-high.battle"; "statuses/outerplane-attack-down.battle"
      "statuses/outerplane-silence.battle" ]
    |> List.map read

[<TestCase(1,0)>]
[<TestCase(2,0)>]
[<TestCase(3,0)>]
[<TestCase(4,0)>]
[<TestCase(5,0)>]
[<TestCase(1,1)>]
[<TestCase(2,1)>]
[<TestCase(3,1)>]
[<TestCase(4,1)>]
[<TestCase(5,1)>]
[<TestCase(1,2)>]
[<TestCase(2,2)>]
[<TestCase(3,2)>]
[<TestCase(4,2)>]
[<TestCase(5,2)>]
[<TestCase(1,3)>]
[<TestCase(2,3)>]
[<TestCase(3,3)>]
[<TestCase(4,3)>]
[<TestCase(5,3)>]
let galeforceUsesDecemberAttackRowsAndAllyPriority level burst =
    let burstInput = if burst = 0 then "" else $"(burst {burst})"
    let targets = if burst = 3 then "" else "enemy"
    let source = $"""
(unit target (stats (speed 1) (max_hp 10000000) (attack 100) (defense 0))
 (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1)
 (fighter notia core-fusion-notia blue (growth 5) (gauge 100) (attack 2000000)
   (critical_rate 0%%) (damage_increase 0%%) (ap 160) (levels (gale-sword {level})))
 (fighter friend target blue (gauge 10))
 (fighter enemy target red (element earth))
 (act notia gale-sword {burstInput} {targets}))
"""
    let result = run notiaFiles source
    let factor =
        (if burst = 3 then [|1579;1579;1729;1879;1879|] else [|1170;1170;1320;1470;1470|])[level-1]
    let hpByHit =
        (if burst = 3 then [100;100;100;100;600] else List.replicate 5 200)
        |> List.map (fun hit -> int (2100000L * int64 factor * int64 hit * 1300L / 1000000000L))
    let actualHits = result.Events |> List.choose (function
        | AttackHit { Source = AttackDamage (trace,_); TargetId = "enemy"; Damage = damage }
          when trace.Action.Choice.SkillId = "gale-sword" -> Some damage
        | _ -> None)
    equal [List.sum hpByHit] actualHits
    let priority = [|10;15;15;15;20|][level-1]
    equal (Rational.ofInt (10 + priority)) result.State.Units["friend"].Gauge

[<TestCase(false)>]
[<TestCase(true)>]
let notiaGrowthUsesStatsSourceWithoutReapplyingImportedOwnerAttack assembled =
    let input =
        if assembled then "(stat_source assembled) (attack 105) (speed 138) (max_hp 1000) (defense 0) (effectiveness 0) (resilience 0) (critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else "(attack 100)"
    let source = $"""
(unit target (stats (speed 1) (max_hp 10000) (attack 100) (defense 0))
 (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 0)
 (fighter notia core-fusion-notia blue (growth 5) {input})
 (fighter friend target blue)
 (fighter enemy target red))
"""
    let result = run notiaFiles source
    let attack id = EffectiveStats.value result.State result.State.Units[id] AttackStat
    equal (Rational.ofInt 105) (attack "notia")
    equal (Rational.ofInt 105) (attack "friend")
    equal (Rational.ofInt 100) (attack "enemy")

[<TestCase(0, 130, 109)>]
[<TestCase(1, 170, 141)>]
[<TestCase(2, 196, 163)>]
[<TestCase(3, 282, 235)>]
let shuraForcesOnlyItsOwnElementalDamage burst earthDamage neutralDamage =
    let burstInput = if burst = 0 then "" else $"(burst {burst})"
    let source = $"""
(unit target (stats (speed 1) (max_hp 10000) (defense 0)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2)
 (fighter rin rin blue (growth 5) (gauge 100) (attack 100)
   (critical_rate 0%%) (damage_increase 0%%) (ap 160))
 (fighter earth target red (element earth))
 (fighter fire target red (element fire))
 (fighter neutral target red)
 (act rin shura-slash {burstInput})
 (act rin requiem earth))
"""
    let files =
        [ "units/rin.battle"; "statuses/rin-shura-advantage.battle"; "statuses/rin-shura-critical.battle"
          "statuses/rin-doujikiri-attack.battle"; "statuses/rin-growth-critical.battle"; "statuses/outerplane-critical-up.battle" ]
        |> List.map read
    let result = run files source
    let damage skill target = result.Events |> List.choose (function
        | AttackHit { Source = AttackDamage (trace,_); TargetId = id; Damage = amount }
          when trace.Action.Choice.SkillId = skill && id = target -> Some amount
        | _ -> None)
    equal [earthDamage] (damage "shura-slash" "earth")
    equal [neutralDamage] (damage "shura-slash" "neutral")
    equal [if burst = 3 then 335 else earthDamage] (damage "shura-slash" "fire")
    equal [120] (damage "requiem" "earth")
    // The attack-only state is Unique, not a qualifying buff for S2 reset.
    equal (Some 2) (Map.tryFind "shura-slash" result.State.Units["rin"].Cooldowns)
    equal false (Map.containsKey "rin-shura-advantage" result.State.Units["rin"].Statuses)

[<TestCase(1,159,133)>]
[<TestCase(2,171,143)>]
[<TestCase(3,195,163)>]
[<TestCase(5,195,163)>]
let twinTornadoForcesAdvantageWithoutDoubleCountingOrLeaking level elemental neutral =
    let source = $"""
(unit target (stats (speed 1) (max_hp 10000) (defense 0)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2)
 (fighter roxie roxie blue (growth 3) (gauge 100) (attack 100)
   (critical_rate 0%%) (damage_increase 0%%) (levels (twin-tornado {level})))
 (fighter earth target red (element earth) (immunity debuff))
 (fighter fire target red (element fire) (immunity debuff))
 (fighter neutral target red (immunity debuff))
 (act roxie twin-tornado)
 (act roxie chilling-isnt-it earth))
"""
    let files =
        [ "units/roxie.battle"; "statuses/roxie-growth-crit.battle"; "statuses/roxie-tornado-advantage.battle"
          "statuses/outerplane-effectiveness-up.battle"; "statuses/sigma-shock.battle" ]
        |> List.map read
    let result = run files source
    let damage skill target = result.Events |> List.choose (function
        | AttackHit { Source = AttackDamage (trace,_); TargetId = id; Damage = amount }
          when trace.Action.Choice.SkillId = skill && id = target -> Some amount
        | _ -> None)
    equal [elemental] (damage "twin-tornado" "earth")
    equal [elemental] (damage "twin-tornado" "fire")
    equal [neutral] (damage "twin-tornado" "neutral")
    equal [104] (damage "chilling-isnt-it" "earth")
    equal false (Map.containsKey "roxie-tornado-advantage" result.State.Units["roxie"].Statuses)

[<TestCase(false,0,57)>]
[<TestCase(true,0,85)>]
[<TestCase(false,1,257)>]
[<TestCase(false,2,386)>]
[<TestCase(false,3,386)>]
let bloomingAdvantageIsLimitedToSakuraAndBursts sakura burst damage =
    let burstInput = if burst = 0 then "" else $"(burst {burst})"
    let targets = if burst > 0 || sakura then "" else "fire"
    let initialHp = if sakura then 10000 else 9000
    let source = $"""
(unit target (stats (speed 1) (max_hp 10000) (defense 0)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2)
 (fighter ame ame blue (growth 5) (gauge 100) (ap 160)
  (stat_source assembled) (speed 124) (max_hp 1000) (attack 100) (defense 0) (effectiveness 0) (resilience 0)
  (critical_rate 0%%) (critical_damage 150%%) (damage_increase 0%%) (penetration 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%))
 (fighter flower-target target red (element fire) (hp {initialHp}))
 (fighter fire target red (element fire))
 (act ame flower-charm flower-target)
 (act ame blooming {burstInput} {targets}))
"""
    let files =
        [ "units/ame.battle"; "statuses/ame-sakura-chiru.battle"; "statuses/ame-ume-ichirin.battle"
          "statuses/ame-pruning-15.battle"; "statuses/ame-pruning-20.battle"; "statuses/ame-pruning-25.battle"
          "statuses/ame-growth-critical.battle"; "statuses/ame-bloom-advantage.battle" ]
        |> List.map read
    let result = run files source
    let amounts skill target = result.Events |> List.choose (function
        | AttackHit { Source = AttackDamage (trace,_); TargetId = id; Damage = amount }
          when trace.Action.Choice.SkillId = skill && id = target -> Some amount
        | _ -> None)
    equal [damage] (amounts "blooming" "fire")
    equal [if sakura then 233 else 280] (amounts "flower-charm" "flower-target")
    equal false (Map.containsKey "ame-bloom-advantage" result.State.Units["ame"].Statuses)
