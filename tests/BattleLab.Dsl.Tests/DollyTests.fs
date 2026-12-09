module BattleLab.Dsl.DollyTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private pack =
    [ for file in [ "units/dolly.battle"; "statuses/dolly-growth-effectiveness.battle"
                    "statuses/dolly-burst-cooldown-pending.battle"; "statuses/outerplane-attack-down.battle"
                    "statuses/outerplane-speed-up.battle"; "statuses/outerplane-speed-down.battle"
                    "statuses/outerplane-silence.battle"; "statuses/outerplane-critical-down.battle" ] ->
        file, File.ReadAllText(Path.Combine(root, file)) ]

let private fixture = """
(status rehearsal-buff (category buff) (duration owner_turn_end 4))
(status rehearsal-other-buff (category buff) (duration owner_turn_end 4))
(unit dolly-rehearsal (stats (speed 80) (max_hp 1000)) (element earth)
 (skill rehearsal-basic (slot 1) (input_targets none))
 (skill rehearsal-special (slot 2) (input_targets none))
 (passive (trigger enter entered_battle owner 1
   (each self (apply rehearsal-buff) (apply rehearsal-other-buff)))))
"""

let private loadFixture source =
    BattleLab.Dsl.ChainPackFixtures.load (("dolly-fixture.battle", fixture + source) :: pack) |> ok

let private run source = source |> loadFixture |> Scenario.run |> ok
let private duration id unitId (result: ScenarioResult) =
    result.State.Units[unitId].Statuses
    |> Map.tryFind id |> Option.bind (fun entries -> entries.Head.RemainingTurns)

[<TestCase(1, 30, 70, 70, 3)>]
[<TestCase(2, 30, 85, 70, 3)>]
[<TestCase(3, 40, 85, 85, 2)>]
[<TestCase(4, 40, 100, 85, 2)>]
[<TestCase(5, 50, 100, 100, 2)>]
let levelRatesAndCooldowns level attackRate slowRate silenceRate stillCooldown =
    let runSkill skill target =
        run (String.concat "\n" [
            "(scenario (seed 17) (max_turns 1)"
            $" (fighter a dolly blue (gauge 100) (effectiveness 999) (attack 100) (critical_rate 0%%) (levels ({skill} {level})))"
            " (fighter e dolly-rehearsal red) (fighter f dolly-rehearsal red)"
            $" (act a {skill}{target}))" ])
    let check id count rate (result: ScenarioResult) =
        let expected = Some(Rational.ofDecimal (decimal rate / 100m))
        let rates =
            result.Events |> List.choose (function
                | EffectApplicationChecked report when report.Kind = StatusEffect id -> Some report.ActivationRate
                | _ -> None)
        eq (List.replicate count expected) rates
    check "outerplane-attack-down" 1 attackRate (runSkill "i-sleepwalk" " e")
    let slow = runSkill "still-drowsy" ""
    check "outerplane-speed-down" 2 slowRate slow
    check "outerplane-critical-down" 2 slowRate slow
    eq stillCooldown slow.State.Units["a"].Cooldowns["still-drowsy"]
    if level >= 4 then
        for id in ["e"; "f"] do
            let turns = Some (if level = 5 then 3 else 2)
            eq turns (duration "outerplane-speed-down" id slow)
            eq turns (duration "outerplane-critical-down" id slow)
    check "outerplane-silence" 2 silenceRate (runSkill "sweet-dreams" "")

[<TestCase(0, 2, 0, 2, 3)>]
[<TestCase(1, 2, 80, 1, 3)>]
[<TestCase(2, 3, 120, 1, 2)>]
[<TestCase(3, 5, 160, 0, 2)>]
let cumulativeBurstDispelAndCooldown burst (growth: int) (ap: int) remainingBuffs cooldown =
    let selection = if burst = 0 then "" else $" (burst {burst})"
    let result = run (String.concat "\n" [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter a dolly blue (gauge 100) (growth {growth}) (ap {ap}) (effectiveness 999) (attack 100) (critical_rate 0%%) (levels (sweet-dreams 5)))"
        " (fighter e dolly-rehearsal red) (fighter f dolly-rehearsal red)"
        $" (act a sweet-dreams{selection}))" ])
    eq 0 result.State.Units["a"].ActionPoints
    eq cooldown result.State.Units["a"].Cooldowns["sweet-dreams"]
    eq false (Map.containsKey "dolly-burst-cooldown-pending" result.State.Units["a"].Statuses)
    for id in ["e"; "f"] do
        let status = result.State.Units[id].Statuses
        eq remainingBuffs (["rehearsal-buff"; "rehearsal-other-buff"] |> List.filter (fun key -> Map.containsKey key status) |> List.length)
        eq (Some 2) (duration "outerplane-silence" id result)

[<TestCase("", 0)>]
[<TestCase("(equipment dolly-ee)", 1)>]
[<TestCase("(equipment dolly-ee-plus10)", 2)>]
let gearUsesSameSpeedStatus (equipment: string) turns =
    let result = run (String.concat "\n" [
        "(scenario (seed 17) (max_turns 1)"
        $" (fighter a dolly blue (gauge 100) {equipment})"
        " (fighter e dolly-rehearsal red)"
        " (act a still-drowsy))" ])
    eq (if turns = 0 then None else Some turns) (duration "outerplane-speed-up" "a" result)

[<Test>]
let silencePreventsSpecialChoiceUntilTwoEnemyTurns () =
    let setup = """
(scenario (seed 17) (max_turns 4)
 (fighter a dolly blue (gauge 100) (speed 1) (effectiveness 999) (attack 100) (critical_rate 0%) (levels (sweet-dreams 5)))
 (fighter e dolly-rehearsal red (gauge 99))
 (act a sweet-dreams)
"""
    let allowed = run (setup + " (act e rehearsal-basic) (act e rehearsal-basic) (act e rehearsal-special))")
    eq ["sweet-dreams"; "rehearsal-basic"; "rehearsal-basic"; "rehearsal-special"]
        (allowed.Events |> List.choose (function SkillUsed trace -> Some trace.Action.Choice.SkillId | _ -> None))
    let early = (setup + " (act e rehearsal-basic) (act e rehearsal-special) (act e rehearsal-special))")
                |> loadFixture |> Scenario.runDetailed
    match early with
    | Error (ScenarioRunError.Engine (UnavailableSkill ("e", "rehearsal-special"))) -> ()
    | other -> Assert.Fail($"Expected the silenced enemy’s special skill to be unavailable, got {other}")

[<TestCase(1, 120, 137)>]
[<TestCase(2, 130, 147)>]
[<TestCase(3, 130, 147)>]
[<TestCase(4, 140, 157)>]
[<TestCase(5, 150, 167)>]
let publishedAttackMultipliersAtEachRank (level:int) (basicDamage:int) (ultimateDamage:int) =
    let apply skill target =
        run (String.concat "\n" [
            "(scenario (seed 17) (max_turns 1)"
            $" (fighter a dolly blue (gauge 100) (attack 100) (critical_rate 0%%) (levels ({skill} {level})))"
            " (fighter e dolly-rehearsal red) (fighter f dolly-rehearsal red)"
            $" (act a {skill}{target}))" ])
    let basic = apply "i-sleepwalk" " e"
    eq (1000 - basicDamage) basic.State.Units["e"].Hp
    eq 1000 basic.State.Units["f"].Hp
    let ultimate = apply "sweet-dreams" ""
    eq (1000 - ultimateDamage) ultimate.State.Units["e"].Hp
    eq (1000 - ultimateDamage) ultimate.State.Units["f"].Hp
