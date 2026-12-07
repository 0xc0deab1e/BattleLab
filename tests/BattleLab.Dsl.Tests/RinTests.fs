module BattleLab.Dsl.RinTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/rin.battle"; "statuses/outerplane-critical-up.battle"; "statuses/rin-shura-critical.battle"
      "statuses/rin-doujikiri-attack.battle"; "statuses/rin-growth-critical.battle" ] |> List.map read

let private run source = Dsl.loadMany (("rin-test.battle", source) :: pack) |> ok |> Scenario.run |> ok
let private sample = "(unit dummy (stats (speed 1) (max_hp 5000)) (skill wait (input_targets none)))"
let private cooldown id (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind id |> Option.defaultValue 0

[<TestCase("earth", 20)>]
[<TestCase("fire", 40)>]
let requiemPriorityFollowsRealTargetElement element expected =
    let result =
        [ sample
          "(scenario (seed 17) (max_turns 1)"
          " (fighter r rin blue (growth 3) (gauge 100))"
          sprintf " (fighter e dummy red (element %s))" element
          " (act r requiem e))" ] |> String.concat "\n" |> run
    eq (Rational.ofInt expected) result.State.Units["r"].Gauge

[<Test>]
let dualRequiemUsesItsOwnPriorityEvenAgainstFire () =
    let result =
        [ sample
          "(unit caller (stats (speed 200) (max_hp 1000)) (skill call (input_targets enemies 1) (effect hit (targets other_allies (assist)))))"
          "(scenario (seed 17) (max_turns 1)"
          " (fighter c caller blue (gauge 100)) (fighter r rin blue (growth 3)) (fighter e dummy red (element fire))"
          " (act c call e))" ] |> String.concat "\n" |> run
    eq (Rational.ofInt 20) result.State.Units["r"].Gauge

[<TestCase(2, 3)>]
[<TestCase(3, 2)>]
let shuraWithoutAnExistingBuffDoesNotResetFromItsOwnStack level expected =
    let result =
        [ sample
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rin blue (growth 3) (gauge 100) (levels (shura-slash %d)))" level
          " (fighter e dummy red) (act r shura-slash))" ] |> String.concat "\n" |> run
    let unit = result.State.Units["r"]
    eq expected (cooldown "shura-slash" unit)
    eq 1 unit.Statuses["rin-shura-critical"].Head.Stacks
    eq (Rational.ofDecimal 1.87m) (EffectiveStats.value result.State unit CriticalDamageStat)

[<TestCase(1, 4)>]
[<TestCase(3, 3)>]
let doujikiriBuffPrecedesContactAndCooldownChangesAtLevelThree level expected =
    let result =
        [ sample
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rin blue (growth 3) (gauge 100) (levels (doujikiri-yasutsuna %d)))" level
          " (fighter e dummy red) (act r doujikiri-yasutsuna))" ] |> String.concat "\n" |> run
    let unit = result.State.Units["r"]
    let buff = result.Events |> List.findIndex (function StatusApplied ("r", "outerplane-critical-up", _) -> true | _ -> false)
    let hit = result.Events |> List.findIndex (function UnquantifiedAttackHit (_, "e", _) -> true | _ -> false)
    eq true (buff < hit)
    eq (Some 2) unit.Statuses["outerplane-critical-up"].Head.RemainingTurns
    eq expected (cooldown "doujikiri-yasutsuna" unit)

[<TestCase(1, 3, 80)>]
[<TestCase(2, 3, 120)>]
[<TestCase(3, 5, 160)>]
let allBurstTiersRetainBuffResetAndOneTurnUltimateReduction tier growth cost =
    let result =
        [ sample
          "(scenario (seed 17) (max_turns 2)"
          sprintf " (fighter r rin blue (growth %d) (gauge 100) (ap %d))" growth cost
          " (fighter e dummy red) (act r doujikiri-yasutsuna)"
          sprintf " (act r shura-slash (burst %d)))" tier ] |> String.concat "\n" |> run
    let unit = result.State.Units["r"]
    eq 0 unit.ActionPoints
    eq 0 (cooldown "shura-slash" unit)
    eq 2 (cooldown "doujikiri-yasutsuna" unit)
    eq (tier = 3) (result.Events |> List.exists (function AttackVariantDeclared (_, "rin-shura-enhanced") -> true | _ -> false))

[<Test>]
let bothPersistentModifiersCapEvenWhenTheirSkillsContinue () =
    let result =
        [ sample
          "(scenario (seed 17) (max_turns 10)"
          " (fighter r rin blue (growth 3) (gauge 100) (attack 1000) (ap 480) (levels (doujikiri-yasutsuna 3)))"
          " (fighter e dummy red)"
          for i in 0 .. 9 do
              if i % 3 = 0 then " (act r doujikiri-yasutsuna)"
              else " (act r shura-slash (burst 1))"
          ")" ] |> String.concat "\n" |> run
    let unit = result.State.Units["r"]
    eq 5 unit.Statuses["rin-shura-critical"].Head.Stacks
    eq 3 unit.Statuses["rin-doujikiri-attack"].Head.Stacks
    eq (Rational.ofDecimal 2.15m) (EffectiveStats.value result.State unit CriticalDamageStat)
    eq (Rational.ofInt 1450) (EffectiveStats.value result.State unit AttackStat)
    eq 0 unit.ActionPoints

[<TestCase(false)>]
[<TestCase(true)>]
let growthDoesNotApplyOwnAlreadyAssembledTeamBonusTwice assembled =
    let stats =
        if assembled then
            "(stat_source assembled) (speed 136) (max_hp 7618) (attack 2665) (defense 1326) (effectiveness 140) (resilience 144) (critical_rate 20%) (critical_damage 188%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else ""
    let result =
        [ "(unit dummy (stats (speed 1) (max_hp 5000) (critical_damage 180%)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          sprintf " (fighter r rin blue (growth 6) (gauge 100) %s)" stats
          " (fighter a dummy blue) (fighter e dummy red) (act r requiem e))" ] |> String.concat "\n" |> run
    for id in [ "r"; "a" ] do
        eq (Rational.ofDecimal 1.88m) (EffectiveStats.value result.State result.State.Units[id] CriticalDamageStat)
    eq 25 result.State.Units["r"].ActionPoints

[<Test>]
let shuraAcceptsAnyOrdinaryBuffButNotTheEntryGrowthState () =
    let result =
        [ sample
          "(status rin-fixture-buff (category buff) (duration owner_turn_end 2))"
          "(unit aide (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))"
          " (passive (trigger grant entered_battle owner 1 (targets allies (apply rin-fixture-buff)))))"
          "(scenario (seed 17) (max_turns 1)"
          " (fighter r rin blue (growth 6) (gauge 100))"
          " (fighter a aide blue) (fighter e dummy red) (act r shura-slash))" ] |> String.concat "\n" |> run
    eq 0 (cooldown "shura-slash" result.State.Units["r"])
    let without =
        [ sample
          "(scenario (seed 17) (max_turns 1)"
          " (fighter r rin blue (growth 6) (gauge 100)) (fighter e dummy red) (act r shura-slash))" ] |> String.concat "\n" |> run
    eq 3 (cooldown "shura-slash" without.State.Units["r"])
