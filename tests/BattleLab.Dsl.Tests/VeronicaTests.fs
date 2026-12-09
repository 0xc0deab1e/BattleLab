module BattleLab.Dsl.VeronicaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/veronica.battle"; read "statuses/veronica-turn-barrier.battle"
      read "statuses/veronica-growth-damage-reduction.battle"
      read "statuses/veronica-burst-contact.battle"
      read "statuses/outerplane-defense-up.battle"
      read "statuses/outerplane-effectiveness-up.battle"
      read "statuses/outerplane-taunt.battle" ]
let private fixture =
    String.concat "\n" [
        "(status command-debuff-1 (category debuff) (duration permanent))"
        "(status command-debuff-2 (category debuff) (duration permanent))"
        "(status command-boon (category buff) (duration permanent))"
        "(unit command-ally (stats (speed 80) (max_hp 1000) (attack 100))"
        " (skill tap (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))"
        "(unit command-foe (stats (speed 80) (max_hp 1000) (resilience 999))"
        " (passive (trigger start entered_battle owner 1 (sequence"
        "   (each enemies (apply command-debuff-1) (apply command-debuff-2))"
        "   (targets self (apply command-boon)))))"
        " (skill foe-tap (slot 1) (input_targets enemies 1)))" ]
let private parse lines =
    BattleLab.Dsl.ChainPackFixtures.load (("veronica-test.battle", String.concat "\n" (fixture :: lines)) :: pack) |> ok
let private run lines = parse lines |> Scenario.run |> ok
let private assists result =
    result.Events |> List.choose (function SkillUsed row when row.Action.Kind = Assist -> Some row.Action | _ -> None)


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/veronica.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 0, 3, 0, 50, 0)>]
[<TestCase(3, 0, 3, 0, 60, 0)>]
[<TestCase(5, 0, 3, 0, 70, 0)>]
[<TestCase(1, 1, 3, 60, 50, 1)>]
[<TestCase(3, 2, 3, 90, 90, 1)>]
[<TestCase(5, 3, 5, 120, 100, 2)>]
let tauntRatesAndCumulativeBurst level burst growth ap rate count =
    let variant = if burst = 0 then "" else $"(burst {burst})"
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter v veronica blue (attack 100) (critical_rate 0%%) (growth {growth}) (gauge 100) (ap {ap}) (levels (battlefield-commander {level})))"
        " (fighter a command-ally blue) (fighter b command-ally blue (attack 250)) (fighter e command-foe red)"
        $" (act v battlefield-commander {variant} e))" ]
    let checks =
        result.Events |> List.choose (function
            | EffectApplicationChecked row when row.Kind = StatusEffect "outerplane-taunt" -> Some row.ActivationRate
            | _ -> None)
    eq [Some (Rational.ofDecimal (decimal rate / 100m))] checks
    eq count (assists result).Length
    for action in assists result do eq ["e"] action.Choice.Targets
    if count = 1 then eq "b" (assists result).Head.ActorId
    eq 0 result.State.Units["v"].ActionPoints
    eq false (result.State.Units["v"].Statuses.ContainsKey "veronica-burst-contact")

[<TestCase(1, 1, 2, true)>]
[<TestCase(2, 5, 2, false)>]
[<TestCase(4, 5, 3, false)>]
let turnCleanseAndCannonIndependentlyCohere cannon passive duration keepsBoon =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter v veronica blue (attack 100) (critical_rate 0%%) (gauge 100) (levels (endurance-cannon {cannon}) (commanders-resolve {passive})))"
        " (fighter a command-ally blue) (fighter e command-foe red)"
        " (act v endurance-cannon))" ]
    let v = result.State.Units["v"]
    let a = result.State.Units["a"]
    let e = result.State.Units["e"]
    let debuffs (u: BattleUnit) =
        ["command-debuff-1"; "command-debuff-2"] |> List.filter (fun id -> Map.containsKey id u.Statuses)
    eq (if passive = 5 then 0 else 1) (debuffs v).Length
    eq 2 (debuffs a).Length
    eq keepsBoon (e.Statuses.ContainsKey "command-boon")
    eq (Some duration) v.Statuses["outerplane-effectiveness-up"].Head.RemainingTurns
    eq (Some duration) a.Statuses["outerplane-defense-up"].Head.RemainingTurns
    eq 3 v.Cooldowns["endurance-cannon"]

[<Test>]
let ordinaryAssistNeedsDefenseAndUsesHighestAttack () =
    let result = run [
        "(status commander-fixture-aux (duration permanent))"
        "(unit command-buffer (stats (speed 120) (max_hp 1000) (attack 110))"
        " (passive (trigger buff entered_battle owner 1 (targets allies (apply outerplane-defense-up))))"
        " (skill buffer-tap (slot 1) (input_targets enemies 1)))"
        "(scenario (seed 17) (max_turns 1)"
        " (fighter v veronica blue (attack 100) (critical_rate 0%) (gauge 100)) (fighter a command-buffer blue)"
        " (fighter b command-ally blue (attack 300)) (fighter e command-foe red)"
        " (act v battlefield-commander e))" ]
    eq [("b", ["e"])] (assists result |> List.map (fun x -> x.ActorId, x.Choice.Targets))

[<Test>]
let guaranteedBurstTauntBlocksAnotherTargetOnExactEngine () =
    let lines action = [
        "(scenario (seed 17) (max_turns 2)"
        " (fighter v veronica blue (attack 100) (critical_rate 0%) (gauge 100) (ap 90) (effectiveness 999) (levels (battlefield-commander 5)))"
        " (fighter a command-ally blue) (fighter e command-foe red (gauge 99))"
        $" (act v battlefield-commander (burst 2) e) {action})" ]
    lines "(act e foe-tap v)" |> parse |> Scenario.run |> ok |> ignore
    match lines "(act e foe-tap a)" |> parse |> Scenario.run with
    | Error _ -> ()
    | Ok _ -> Assert.Fail("Taunt accepted a non-source attack.")

[<TestCase("(equipment veronica-ee-plus10)", 1200, 6, 25)>]
[<TestCase("", 1000, 6, 25)>]
let equipmentAndGrowthAreAppliedToManualInput gear maxHp growth ap =
    let result = run [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter v veronica blue (attack 100) (critical_rate 0%%) (growth {growth}) (max_hp 1000) (gauge 100) {gear})"
        " (fighter a command-ally blue) (fighter e command-foe red)"
        " (act v endurance-cannon))" ]
    let v = result.State.Units["v"]
    let a = result.State.Units["a"]
    eq maxHp v.MaxHp
    eq ap v.ActionPoints
    for unit in [v; a] do
        eq (Rational.ofDecimal 0.048m) (EffectiveStats.value result.State unit DamageReductionStat)

[<TestCase(1,0,100)>]
[<TestCase(2,0,110)>]
[<TestCase(3,0,110)>]
[<TestCase(4,0,120)>]
[<TestCase(5,0,130)>]
[<TestCase(1,1,130)>]
[<TestCase(5,1,169)>]
[<TestCase(1,2,130)>]
[<TestCase(5,2,169)>]
[<TestCase(1,3,130)>]
[<TestCase(5,3,169)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor veronica blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (battlefield-commander {level})))
      (fighter enemy coefficient-dummy red )
      (act actor battlefield-commander {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,212)>]
[<TestCase(2,0,212)>]
[<TestCase(3,0,222)>]
[<TestCase(4,0,222)>]
[<TestCase(5,0,242)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor veronica blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (endurance-cannon {level})))
      (fighter enemy coefficient-dummy red )
      (act actor endurance-cannon {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1, 200, false)>]
[<TestCase(2, 250, false)>]
[<TestCase(3, 300, false)>]
[<TestCase(4, 350, false)>]
[<TestCase(5, 400, false)>]
[<TestCase(5, 400, true)>]
let startOfTurnBarrierUsesCasterHpAndLowestRatioIncludingSelf (rank:int) (amount:int) selfLowest =
    let ownHp = if selfLowest then 325 else 1000
    let recipient = if selfLowest then "v" else "injured"
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter v veronica blue (max_hp 1000) (hp {ownHp}) (attack 100) (gauge 100)
        (levels (commanders-resolve {rank})))
      (fighter injured foe blue (max_hp 2000) (hp 800))
      (fighter healthier foe blue (max_hp 1000) (hp 500))
      (fighter e foe red)
      (act v endurance-cannon))
    """
    eq (Rational.ofInt amount) result.State.Units[recipient].Statuses["veronica-turn-barrier"].Head.Value
    eq (Some 1) result.State.Units[recipient].Statuses["veronica-turn-barrier"].Head.RemainingTurns
    eq false (Map.containsKey "veronica-turn-barrier" result.State.Units["healthier"].Statuses)
