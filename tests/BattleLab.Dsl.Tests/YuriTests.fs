module BattleLab.Dsl.YuriTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ read "units/yuri.battle"
      read "statuses/yuri-growth-resilience.battle"
      read "statuses/outerplane-defense-up.battle"
      read "statuses/outerplane-taunt.battle" ]
let private parse source = BattleLab.Dsl.ChainPackFixtures.load (("yuri-fixture.battle", source) :: pack) |> ok
let private run source = parse source |> Scenario.run
let private fixture =
    String.concat "\n"
        [ "(unit yuri-ally (stats (speed 80) (max_hp 1000))"
          " (skill ally-strike (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))"
          "(unit yuri-enemy (stats (speed 80) (max_hp 1000))"
          " (skill enemy-strike (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact))))"
          " (skill enemy-special (slot 2) (input_targets none)))" ]
let private sources action =
    String.concat "\n" [ fixture; action ]
let private duration status (unit: BattleUnit) =
    unit.Statuses[status].Head.RemainingTurns


let private runCoefficient scenario =
    let statuses = Path.Combine(root, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(root, "units/yuri.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<TestCase(1, 0, 1, 0, 40)>]
[<TestCase(2, 0, 1, 0, 40)>]
[<TestCase(3, 1, 1, 80, 80)>]
[<TestCase(4, 2, 3, 120, 80)>]
[<TestCase(5, 3, 5, 160, 90)>]
let secondSkillPreservesSourceRatesAndBurstCost level burst growth ap expectedRate =
    let suffix = if burst = 0 then "" else $"(burst {burst})"
    let source =
        String.concat "\n"
            [ "(scenario (seed 17) (max_turns 1)"
              $" (fighter y yuri blue (attack 100) (damage_increase 0%%) (critical_rate 0%%) (growth {growth}) (gauge 100) (effectiveness 999) (ap {ap}) (levels (no-i-really-cant {level})))"
              " (fighter a yuri-ally blue)"
              " (fighter e yuri-enemy red)"
              $" (act y no-i-really-cant {suffix} e))" ]
    let result = run (sources source) |> ok
    let check =
        result.Events |> List.pick (function
            | EffectApplicationChecked row when row.Kind = StatusEffect "outerplane-taunt" -> Some row
            | _ -> None)
    eq (Some(Rational.ofDecimal (decimal expectedRate / 100m))) check.ActivationRate
    eq 0 result.State.Units["y"].ActionPoints
    eq 2 result.State.Units["y"].Cooldowns["no-i-really-cant"]
    let assist = result.Events |> List.exists (function SkillUsed row -> row.Action.Kind = Assist | _ -> false)
    eq (burst = 3) assist

[<TestCase(1, 2, 2, 4)>]
[<TestCase(2, 2, 1, 4)>]
[<TestCase(3, 2, 1, 3)>]
[<TestCase(4, 3, 1, 3)>]
[<TestCase(5, 3, 0, 3)>]
let thirdSkillBuffsBothAlliesAndCleansesOnlyTheCaster level turns remaining cooldown =
    let source =
        String.concat "\n"
            [ fixture
              "(status yuri-test-debuff-a (category debuff) (duration permanent))"
              "(status yuri-test-debuff-b (category debuff) (duration permanent))"
              "(unit yuri-debuff-seeder (stats (speed 80) (max_hp 1000))"
              " (passive (trigger afflict entered_battle owner 1"
              "   (each enemies (apply yuri-test-debuff-a) (apply yuri-test-debuff-b))))"
              " (skill wait (input_targets none)))"
              "(scenario (seed 17) (max_turns 1)"
              $" (fighter y yuri blue (attack 100) (damage_increase 0%%) (critical_rate 0%%) (gauge 100) (levels (yiiiiiiiiikes {level})))"
              " (fighter a yuri-ally blue)"
              " (fighter e yuri-debuff-seeder red)"
              " (act y yiiiiiiiiikes))" ]
    let result = run source |> ok
    let countDebuffs (unit: BattleUnit) =
        [ "yuri-test-debuff-a"; "yuri-test-debuff-b" ]
        |> List.filter (fun name -> Map.containsKey name unit.Statuses) |> List.length
    let yuri = result.State.Units["y"]
    let ally = result.State.Units["a"]
    eq (Some turns) (duration "outerplane-defense-up" yuri)
    eq (Some turns) (duration "outerplane-defense-up" ally)
    eq remaining (countDebuffs yuri)
    eq 2 (countDebuffs ally)
    eq cooldown yuri.Cooldowns["yiiiiiiiiikes"]

[<TestCase(3, "", 209, 0)>]
[<TestCase(4, "", 215, 0)>]
[<TestCase(6, "", 221, 25)>]
[<TestCase(6, "(stat_source assembled) (speed 102) (max_hp 9027) (attack 1284) (defense 1908) (effectiveness 80) (resilience 250) (critical_rate 15%) (critical_damage 180%) (penetration 0%) (damage_increase 0%) (damage_reduction 4%) (critical_damage_reduction 0%)", 250, 25)>]
let entryResilienceIsNotDoubleApplied growth input expectedResilience ap =
    let source =
        String.concat "\n"
            [ "(scenario (seed 17) (max_turns 1)"
              $" (fighter y yuri blue (growth {growth}) (gauge 100) {input})"
              " (fighter e yuri-enemy red)"
              " (act y i-cant-do-it e))" ]
    let result = run (sources source) |> ok
    eq (Rational.ofInt expectedResilience) (EffectiveStats.value result.State result.State.Units["y"] ResilienceStat)
    eq ap result.State.Units["y"].ActionPoints

[<TestCase("(equipment yuri-ee)", 80)>]
[<TestCase("(equipment yuri-ee yuri-ee-plus10)", 100)>]
let gearUsesOneEffectivenessCheckedTaunt equipment rate =
    let source =
        String.concat "\n"
            [ "(scenario (seed 17) (max_turns 1)"
              $" (fighter y yuri blue (attack 100) (damage_increase 0%%) (critical_rate 0%%) (gauge 100) (effectiveness 999) {equipment})"
              " (fighter e yuri-enemy red)"
              " (act y i-cant-do-it e))" ]
    let result = run (sources source) |> ok
    let checks =
        result.Events |> List.choose (function
            | EffectApplicationChecked row when row.Kind = StatusEffect "outerplane-taunt" -> Some row
            | _ -> None)
    eq 1 checks.Length
    eq (Some(Rational.ofDecimal (decimal rate / 100m))) checks.Head.ActivationRate
    let immuneSource = source.Replace("(fighter e yuri-enemy red)", "(fighter e yuri-enemy red (immunity outerplane-taunt))")
    let immune = run (sources immuneSource) |> ok
    let denied = immune.Events |> List.pick (function
        | EffectApplicationChecked row when row.Kind = StatusEffect "outerplane-taunt" -> Some row.Result
        | _ -> None)
    eq ImmuneApplication denied

[<Test>]
let gearTauntForcesOnlyTheBasicAttackAgainstYuri () =
    let runEnemy skill target =
        let source =
            String.concat "\n"
                [ "(scenario (seed 17) (max_turns 2)"
                  " (fighter y yuri blue (attack 100) (damage_increase 0%) (critical_rate 0%) (gauge 100) (effectiveness 999) (equipment yuri-ee yuri-ee-plus10))"
                  " (fighter a yuri-ally blue)"
                  " (fighter e yuri-enemy red (gauge 99))"
                  " (act y i-cant-do-it e)"
                  $" (act e {skill} {target}))" ]
        parse (sources source) |> Scenario.runDetailed
    let accepted = runEnemy "enemy-strike" "y" |> ok
    eq false (Map.containsKey "outerplane-taunt" accepted.State.Units["e"].Statuses)
    match runEnemy "enemy-special" "" with
    | Error(ScenarioRunError.Engine (UnavailableSkill("e", "enemy-special"))) -> ()
    | other -> Assert.Fail($"Expected taunt to disallow the enemy's special: {other}")
    match runEnemy "enemy-strike" "a" with
    | Error(ScenarioRunError.Engine (InvalidActionTargets("e", _))) -> ()
    | other -> Assert.Fail($"Expected taunt to reject an alternate target: {other}")

[<TestCase(1,0,103)>]
[<TestCase(2,0,113)>]
[<TestCase(3,0,123)>]
[<TestCase(4,0,133)>]
[<TestCase(5,0,144)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor yuri blue (gauge 100) (growth 3) (ap 300) (attack 100) (max_hp 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (i-cant-do-it {level})))
      (fighter enemy coefficient-dummy red )
       (act actor i-cant-do-it {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,154)>]
[<TestCase(2,0,164)>]
[<TestCase(3,0,164)>]
[<TestCase(4,0,174)>]
[<TestCase(5,0,184)>]
[<TestCase(1,1,154)>]
[<TestCase(5,1,184)>]
[<TestCase(1,2,231)>]
[<TestCase(5,2,276)>]
[<TestCase(1,3,231)>]
[<TestCase(5,3,276)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 89) (max_turns 1)
      (fighter actor yuri blue (gauge 100) (growth 5) (ap 300) (attack 100) (max_hp 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (no-i-really-cant {level})))
      (fighter enemy coefficient-dummy red )
       (act actor no-i-really-cant {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp
