module BattleLab.Dsl.AisWallensteinTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/ais-wallenstein.battle"
      read "statuses/ais-ariel.battle"
      read "statuses/ais-growth-defense.battle"
      read "statuses/ais-action-pierce.battle"
      read "statuses/ais-boss-rate.battle"
      read "statuses/ais-boss-rate-five.battle" ]
let private run source = BattleLab.Dsl.ChainPackFixtures.load (("ais-fixture.battle", source) :: pack) |> ok |> Scenario.run |> ok

let private fixture =
    String.concat "\n"
        [ "(unit foe (stats (speed 80) (max_hp 1000))"
          " (skill jab (slot 1) (input_targets enemies 1)"
          "   (effect strike (targets chosen (attack_contact)))))" ]
let private cases lines = String.concat "\n" (fixture :: lines) |> run

let private contacts result =
    result.Events |> List.choose (function
        | DamageResolved row when (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "gale-of-sword-princess")) -> Some row.Context.TargetId
        | _ -> None)

[<TestCase(1, 1, 4)>]
[<TestCase(3, 1, 3)>]
[<TestCase(4, 2, 3)>]
[<TestCase(5, 2, 3)>]
let untransformedGaleHitsOnlyChosenTargetThenGrantsAriel level turns cooldown =
    let result =
        cases
            [ "(scenario (seed 17) (max_turns 1)"
              $" (fighter a ais-wallenstein blue (attack 100) (damage_increase 0%%) (critical_rate 0%%) (growth 3) (gauge 100) (levels (gale-of-sword-princess {level})))"
              " (fighter e foe red) (fighter f foe red)"
              " (act a gale-of-sword-princess e))" ]
    let ais = result.State.Units["a"]
    eq ["e"] (contacts result)
    eq (Some turns) ais.Statuses["ais-ariel"].Head.RemainingTurns
    eq cooldown ais.Cooldowns["gale-of-sword-princess"]

[<TestCase(4, 0)>]
[<TestCase(5, 0)>]
[<TestCase(6, 25)>]
let firstGaleAtFourStarsUsesNoTargetAndAttacksAllEnemies growth ap =
    let result =
        cases
            [ "(scenario (seed 17) (max_turns 1)"
              $" (fighter a ais-wallenstein blue (attack 100) (damage_increase 0%%) (critical_rate 0%%) (growth {growth}) (gauge 100))"
              " (fighter ally foe blue) (fighter e foe red) (fighter f foe red)"
              " (act a gale-of-sword-princess))" ]
    eq ["e"; "f"] (contacts result)
    eq ap result.State.Units["a"].ActionPoints
    eq (growth >= 5) (result.State.Units["ally"].Statuses.ContainsKey "ais-growth-defense")
    eq false (result.State.Units["a"].Statuses.ContainsKey "ais-growth-defense")

[<TestCase(1, 80, 2)>]
[<TestCase(2, 120, 0)>]
let swiftBurstGrantsArielAndSecondTierClearsGale burst ap expected =
    let result =
        cases
            [ "(scenario (seed 17) (max_turns 2)"
              $" (fighter a ais-wallenstein blue (attack 100) (damage_increase 0%%) (critical_rate 0%%) (growth 3) (speed 100) (gauge 100) (ap {ap}) (levels (swift-strike 5)))"
              " (fighter e foe red (speed 1))"
              " (act a gale-of-sword-princess e)"
              $" (act a swift-strike (burst {burst}) e))" ]
    let ais = result.State.Units["a"]
    eq 0 ais.ActionPoints
    eq expected (ais.Cooldowns |> Map.tryFind "gale-of-sword-princess" |> Option.defaultValue 0)
    eq ["e"] (contacts result)

[<Test>]
let burstThreeCarriesArielIntoImmediateUntargetedGale () =
    let result =
        cases
            [ "(scenario (seed 17) (max_turns 2)"
              " (fighter a ais-wallenstein blue (attack 100) (damage_increase 0%) (critical_rate 0%) (growth 5) (gauge 100) (ap 160))"
              " (fighter e foe red (gauge 99)) (fighter f foe red)"
              " (act a swift-strike (burst 3) e)"
              " (act a gale-of-sword-princess))" ]
    let skills = result.Events |> List.choose (function SkillUsed trace -> Some trace.Action.Choice.SkillId | _ -> None)
    eq ["swift-strike"; "gale-of-sword-princess"] skills
    eq ["e"; "f"] (contacts result)
    eq 0 result.State.Units["a"].ActionPoints

[<TestCase("", 0)>]
[<TestCase("(equipment ais-wallenstein-ee)", 25)>]
[<TestCase("(equipment ais-wallenstein-ee ais-wallenstein-ee-plus10)", 50)>]
let gearAppliesOneRateAcrossTwoHitsBeforeAisActs gear priority =
    let result =
        cases
            [ "(scenario (seed 17) (max_turns 2)"
              $" (fighter a ais-wallenstein blue (speed 1) {gear})"
              " (fighter e foe red (gauge 101)) (fighter f foe red (gauge 100))"
              " (act e jab a) (act f jab a))" ]
    eq (Rational.ofInt priority) result.State.Units["a"].Gauge

[<TestCase(1, 0, 117)>]
[<TestCase(2, 1, 107)>]
[<TestCase(5, 2, 107)>]
[<TestCase(5, 3, 336)>]
let swiftUsesSeparateBurstCoefficients level tier hpLost =
    let burst = if tier=0 then "" else $" (burst {tier})"
    let result = cases [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter a ais-wallenstein blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth 5) (gauge 100) (ap 160) (levels (swift-strike {level})))"
        " (fighter e foe red)"
        $" (act a swift-strike{burst} e))" ]
    eq (1000-hpLost) result.State.Units["e"].Hp

[<TestCase(3)>]
[<TestCase(4)>]
let galeUsesFormTargetingAndClip growth =
    let action = if growth = 3 then "(act a gale-of-sword-princess e))" else "(act a gale-of-sword-princess))"
    let result = cases [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter a ais-wallenstein blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth {growth}) (gauge 100) (levels (gale-of-sword-princess 5)))"
        " (fighter e foe red) (fighter f foe red)"
        action ]
    eq 827 result.State.Units["e"].Hp
    eq (if growth=3 then 1000 else 827) result.State.Units["f"].Hp

[<TestCase(3,1,false,0,0)>]
[<TestCase(3,1,true,0,300)>]
[<TestCase(4,1,false,300,0)>]
[<TestCase(4,5,true,300,500)>]
let galeFiltersBossDamageAndPiercesOnlyInAriel growth tempest boss (pierce:int) (bonus:int) =
    let tag = if boss then "(combat_tags boss)" else ""
    let choice = if growth >= 4 then "" else " e"
    let result = run $"""
    (unit foe (stats (speed 1) (max_hp 10000) (defense 900)) (element light) {tag}
      (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter a ais-wallenstein blue (gauge 100) (attack 100) (growth {growth})
        (critical_rate 0%%) (damage_increase 0%%) (levels (tempest {tempest})))
      (fighter e foe red)
      (act a gale-of-sword-princess{choice}))
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = 1430I; HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1000I + bigint bonus
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000-result.State.Units["e"].Hp))
    eq false (result.State.Units["a"].Statuses.ContainsKey "ais-action-pierce")
