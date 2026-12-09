module BattleLab.Dsl.LiselotteTests
open System.IO
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Content
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read path = path,File.ReadAllText(Path.Combine(root,path))
let private pack =
    read "units/liselotte.battle" ::
    (["liselotte-astral-shield";"liselotte-team-speed-5";"liselotte-team-speed-10";"outerplane-defense-up"]
     |> List.map(fun id -> read ("statuses/"+id+".battle")))
let private units = """
(status healing-seal (category debuff) (duration owner_turn_end 3) (blocks_healing true))
(unit dummy (stats (speed 1) (max_hp 4000)) (element fire)
 (skill wait (input_targets none))
 (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival) (cooldown 5)
   (effect dmg (targets enemies (integer_damage 1000 normal))))
 (skill single (input_targets enemies 1) (skill_class attack)
   (effect dmg (targets chosen (integer_damage 1000 normal))))
 (skill seal (input_targets none) (effect seal (targets enemies (apply healing-seal)))))
"""
let private run sc = BattleLab.Dsl.ChainPackFixtures.load (("liselotte-test.battle", units+sc)::pack) |> ok |> Scenario.run |> ok
let private hp id r = r.State.Units[id].Hp
let private statuses id name r = Map.tryFind name r.State.Units[id].Statuses |> Option.defaultValue []
let private shield id r = statuses id "liselotte-astral-shield" r |> List.map _.Value
let private used r = r.Events |> List.choose(function SkillUsed p -> Some p.Action.Choice.SkillId | _ -> None)
let private hpGauge = Rational.ofInt

[<TestCase(0,0,1400,2300,0,false)>]
[<TestCase(1,70,1700,2300,0,false)>]
[<TestCase(2,105,1700,2300,50,false)>]
[<TestCase(3,140,1700,2300,50,true)>]
let meteorSeparatesTargetsAndCumulativeBursts (tier:int) (ap:int) (selfHp:int) (allyHp:int) (allyAp:int) (shielded:bool) =
    let burst = if tier=0 then "" else $"(burst {tier})"
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter l liselotte blue (growth 5) (gauge 100) (max_hp 2000) (hp 1400) (attack 1000) (ap {ap})
  (critical_rate 0%%) (levels (imitation-meteor 5)))
 (fighter a dummy blue (hp 1700)) (fighter d dummy red)
 (act l imitation-meteor {burst} d))"""
    // The ally has the lower HP ratio, despite Liselotte having less absolute HP.
    eq selfHp (hp "l" r)
    eq allyHp (hp "a" r)
    eq allyAp r.State.Units["a"].ActionPoints
    eq 0 r.State.Units["l"].ActionPoints
    eq (if shielded then [hpGauge 500] else []) (shield "l" r)
    eq (if shielded then [hpGauge 1000] else []) (shield "a" r)

[<TestCase(1,400,1,4)>]
[<TestCase(2,600,1,4)>]
[<TestCase(4,600,2,3)>]
[<TestCase(5,800,2,3)>]
let otherAllyAreaTriggersOnlyOnceAndUsesTargetHp (level:int) (value:int) (duration:int) (cooldown:int) =
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter a dummy blue (gauge 100) (attack 1000))
 (fighter l liselotte blue (growth 3) (max_hp 2000) (levels (stellar-blessing {level})))
 (fighter d dummy red) (fighter e dummy red)
 (act a area))"""
    eq ["area";"stellar-blessing"] (used r)
    eq [hpGauge value] (shield "a" r)
    eq [hpGauge (value/2)] (shield "l" r)
    eq [Some duration] (statuses "l" "outerplane-defense-up" r |> List.map _.RemainingTurns)
    eq cooldown r.State.Units["l"].Cooldowns["stellar-blessing"]

[<Test>]
let singleTargetAttackDoesNotConsumeTheResponse () =
    let r = run """
(scenario (seed 89) (max_turns 1)
 (fighter a dummy blue (gauge 100) (attack 1000))
 (fighter l liselotte blue (growth 3))
 (fighter d dummy red) (act a single d))"""
    eq ["single"] (used r)
    eq [] (shield "a" r)
    eq false (Map.containsKey "stellar-blessing" r.State.Units["l"].Cooldowns)

[<TestCase(1,600,4,3)>]
[<TestCase(2,1000,4,3)>]
[<TestCase(4,1400,3,3)>]
[<TestCase(5,1400,3,2)>]
let ultimateCleansesBeforeHealingAndOnlyRefundsOthers (level:int) (amount:int) (ownCt:int) (allyCt:int) =
    let r = run $"""
(scenario (seed 89) (max_turns 3)
 (fighter d dummy red (gauge 100) (speed 310))
 (fighter a dummy blue (gauge 100) (speed 300) (hp 1000) (attack 100))
 (fighter l liselotte blue (growth 3) (gauge 100) (speed 200) (max_hp 4000) (hp 1000)
   (levels (astra-luminous {level})))
 (act d seal) (act a area) (act l astra-luminous))"""
    eq [] (statuses "a" "healing-seal" r)
    eq [] (statuses "l" "healing-seal" r)
    eq (1000+amount) (hp "a" r)
    eq (1000+amount) (hp "l" r)
    eq ownCt r.State.Units["l"].Cooldowns["astra-luminous"]
    eq allyCt r.State.Units["a"].Cooldowns["area"]

[<TestCase(3,0)>]
[<TestCase(4,0)>]
[<TestCase(6,25)>]
let speedGrowthReplacesItsPreviousStage (g:int) (ap:int) =
    let r = run $"""
(scenario (seed 89) (max_turns 1)
 (fighter l liselotte blue (gauge 100) (growth {g}))
 (fighter a dummy blue) (fighter d dummy red) (act l astra-luminous))"""
    let names id = r.State.Units[id].Statuses |> Map.toList |> List.map fst |> List.filter(fun x -> x.StartsWith("liselotte-team-speed-"))
    let expected = if g=3 then [] elif g=4 then ["liselotte-team-speed-5"] else ["liselotte-team-speed-10"]
    eq expected (names "l")
    eq expected (names "a")
    eq ap r.State.Units["l"].ActionPoints

[<Test>]
let responseCooldownPreventsTheNextAlliedAreaAttack () =
    let r = run """
(scenario (seed 89) (max_turns 2)
 (fighter a dummy blue (gauge 100) (speed 300) (attack 100))
 (fighter c dummy blue (gauge 100) (speed 200) (attack 100))
 (fighter l liselotte blue (growth 3) (levels (stellar-blessing 5)))
 (fighter d dummy red) (fighter e dummy red)
 (act a area) (act c area))"""
    eq ["area";"stellar-blessing";"area"] (used r)
    eq 3 r.State.Units["l"].Cooldowns["stellar-blessing"]
