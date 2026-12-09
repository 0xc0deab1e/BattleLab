module BattleLab.Dsl.CharlotteTests
open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root=Path.Combine(__SOURCE_DIRECTORY__,"../../content/packs/outerplane")
let private read p = p,File.ReadAllText(Path.Combine(root,p))
let private files =
    read "units/charlotte.battle" ::
    (["charlotte-team-damage-2";"charlotte-team-damage-4";"outerplane-attack-up";"outerplane-critical-up";"outerplane-critical-damage-up"]
     |> List.map(fun p -> read ("statuses/"+p+".battle")))
let private units = """
(unit mage-dummy (stats (speed 1) (max_hp 10000)) (element earth) (battle_type mage)
 (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
  (effect dmg (targets enemies (integer_damage 1000 normal))))
 (skill wait (input_targets none))
 (skill tickle (input_targets enemies 1) (skill_class attack)
  (effect dmg (targets chosen (integer_damage 1000 normal)))))
(unit other-dummy (stats (speed 1) (max_hp 10000)) (element earth) (battle_type attacker)
 (skill wait (input_targets none)))
"""
let private run s = BattleLab.Dsl.ChainPackFixtures.load (("charlotte-test.battle",units+s)::files) |> ok |> Scenario.run |> ok
let private used r = r.Events |> List.choose(function SkillUsed p->Some p.Action.Choice.SkillId | _->None)
let private dur id key r = Map.tryFind key r.State.Units[id].Statuses |> Option.defaultValue [] |> List.map _.RemainingTurns
let private gauge id r = r.State.Units[id].Gauge
let private g = Rational.ofInt

[<TestCase(1,10,1,5)>]
[<TestCase(2,15,1,5)>]
[<TestCase(3,15,1,4)>]
[<TestCase(4,15,2,4)>]
[<TestCase(5,25,2,3)>]
let otherAlliedAreaBuffsOnceAndAdvancesOnlyMages (level:int) (inc:int) (duration:int) (ct:int) =
    let r=run $"""
(scenario (seed 89) (max_turns 1)
 (fighter a mage-dummy blue (gauge 100) (attack 100))
 (fighter c charlotte blue (growth 3) (levels (thinking-time {level})))
 (fighter o other-dummy blue) (fighter d other-dummy red) (fighter e other-dummy red)
 (act a area))"""
    eq ["area";"thinking-time"] (used r)
    eq (g inc) (gauge "a" r)
    eq (g 0) (gauge "c" r)
    eq (g 0) (gauge "o" r)
    for id in ["a";"c";"o"] do eq [Some duration] (dur id "outerplane-attack-up" r)
    eq ct r.State.Units["c"].Cooldowns["thinking-time"]

[<TestCase(1,1000,2,0,4)>]
[<TestCase(3,1100,2,2,4)>]
[<TestCase(5,1300,3,3,3)>]
let ownUltimateAlsoTriggersThinkingTime (level:int) (damage:int) (duration:int) (crit:int) (ct:int) =
    let r=run $"""
(scenario (seed 89) (max_turns 1)
 (fighter c charlotte blue (growth 3) (gauge 100) (attack 1000) (critical_rate 0%%) (damage_increase 0%%)
   (levels (found-the-culprit {level}) (thinking-time 5)))
 (fighter a mage-dummy blue) (fighter d other-dummy red)
 (act c found-the-culprit))"""
    eq ["found-the-culprit";"thinking-time"] (used r)
    eq (10000-damage) r.State.Units["d"].Hp
    eq [Some duration] (dur "a" "outerplane-critical-damage-up" r)
    eq (if crit=0 then [] else [Some crit]) (dur "a" "outerplane-critical-up" r)
    eq (g 25) (gauge "a" r)
    eq ct r.State.Units["c"].Cooldowns["found-the-culprit"]

[<TestCase(0,0,1530)>]
[<TestCase(1,60,1980)>]
[<TestCase(2,90,1980)>]
[<TestCase(3,120,1980)>]
let burstPreservesDamageAndConsumesOnlyItsListedAp (tier:int) (ap:int) (damage:int) =
    let b = if tier=0 then "" else $"(burst {tier})"
    let r=run $"""
(scenario (seed 89) (max_turns 1)
 (fighter c charlotte blue (growth 5) (gauge 100) (ap {ap}) (attack 1000) (critical_rate 0%%)
  (damage_increase 0%%) (levels (secure-the-culprit 5)))
 (fighter d other-dummy red) (act c secure-the-culprit {b} d))"""
    eq ["secure-the-culprit"] (used r)
    eq (10000-damage) r.State.Units["d"].Hp
    eq 0 r.State.Units["c"].ActionPoints

[<Test>]
let enhancedGearGivesSelfGaugeAndOnlyMagesAp () =
    let r=run """
(scenario (seed 89) (max_turns 1)
 (fighter a mage-dummy blue (gauge 100) (attack 100))
 (fighter c charlotte blue (growth 3) (equipment charlotte-ee charlotte-ee-plus10))
 (fighter o other-dummy blue) (fighter d other-dummy red) (act a area))"""
    eq (g 30) (gauge "c" r)
    eq 20 r.State.Units["a"].ActionPoints
    eq 0 r.State.Units["o"].ActionPoints
    eq 0 r.State.Units["c"].ActionPoints

[<Test>]
let burstTwoRefundsOneAdditionalTurnOfUltimateCooldown () =
    let r=run """
(scenario (seed 89) (max_turns 2)
 (fighter c charlotte blue (growth 5) (gauge 100) (speed 300) (ap 90)
  (levels (found-the-culprit 5) (secure-the-culprit 5)))
 (fighter d other-dummy red) (act c found-the-culprit) (act c secure-the-culprit (burst 2) d))"""
    eq 1 r.State.Units["c"].Cooldowns["found-the-culprit"]

[<Test>]
let burstThreeTakesExtraTurnBeforeAnAlreadyReadyEnemy () =
    let r=run """
(scenario (seed 89) (max_turns 2)
 (fighter c charlotte blue (growth 5) (gauge 100) (speed 300) (ap 120))
 (fighter d other-dummy red (gauge 100))
 (act c secure-the-culprit (burst 3) d) (act c secure-the-culprit d))"""
    eq ["secure-the-culprit";"secure-the-culprit"] (used r)
