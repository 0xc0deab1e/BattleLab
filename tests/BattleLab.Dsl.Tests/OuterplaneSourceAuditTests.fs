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
let sharedRevivalRestoresFromTheHolderAndConsumesOnce maxHp blocked hp =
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
    if not blocked then equal false (Map.containsKey "outerplane-revival" recipient.Statuses)
    equal (if blocked then 0 else 1) (result.Events |> List.filter (function Revived "recipient" -> true | _ -> false) |> List.length)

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
