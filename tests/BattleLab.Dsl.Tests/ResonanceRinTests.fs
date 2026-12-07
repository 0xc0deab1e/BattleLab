module BattleLab.Dsl.ResonanceRinTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(root, file))
let private pack =
    [ "units/resonance-rin.battle"; "statuses/outerplane-penetration-up.battle"
      "statuses/resonance-rin-team-crit.battle"; "statuses/resonance-rin-attack.battle"
      "statuses/resonance-rin-growth-crit.battle" ] |> List.map read
let private run lines = Dsl.loadMany (("resonance-rin-test.battle", String.concat "\n" lines) :: pack) |> ok |> Scenario.run |> ok
let private target = "(unit dummy (stats (speed 1) (max_hp 5000)) (skill wait (input_targets none)))"
let private timer id (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind id |> Option.defaultValue 0
let private stacks id (unit: BattleUnit) = unit.Statuses[id].Head.Stacks

[<TestCase(2, 3)>]
[<TestCase(3, 2)>]
let slashDoesNotResetFromItsOwnLaterStack level expected =
    let r = run [ target; "(scenario (seed 17) (max_turns 1)"
                  sprintf "(fighter r resonance-rin blue (growth 3) (gauge 100) (levels (one-blade-moon-slash %d)))" level
                  "(fighter e dummy red) (act r one-blade-moon-slash))" ]
    eq expected (timer "one-blade-moon-slash" r.State.Units["r"])
    eq 1 (stacks "resonance-rin-attack" r.State.Units["r"])

[<TestCase(1, 3, 80, 1)>]
[<TestCase(2, 3, 120, 1)>]
[<TestCase(3, 5, 160, 0)>]
let cumulativeBurstCutsOrResetsUltimateWithoutResettingItsOwnContract tier growth cost expected =
    let r = run [ target; "(scenario (seed 17) (max_turns 2)"
                  sprintf "(fighter r resonance-rin blue (growth %d) (gauge 100) (ap %d))" growth cost
                  "(fighter e dummy red) (act r the-one-true-sword-path)"
                  sprintf "(act r one-blade-moon-slash (burst %d)))" tier ]
    let unit = r.State.Units["r"]
    eq 0 (timer "one-blade-moon-slash" unit)
    eq expected (timer "the-one-true-sword-path" unit)
    eq 0 unit.ActionPoints
    eq (tier = 3) (r.Events |> List.exists (function AttackVariantDeclared (_, "resonance-rin-moon-slash-enhanced") -> true | _ -> false))

[<TestCase(1, 4, 2, false)>]
[<TestCase(3, 3, 2, false)>]
[<TestCase(4, 3, 3, false)>]
[<TestCase(5, 3, 3, true)>]
let swordPathPenetrationGaugeAndRealFollowUpUseLevelBoundaries level timerRemaining duration iai =
    let r = run [ target; "(scenario (seed 17) (max_turns 1)"
                  sprintf "(fighter r resonance-rin blue (growth 3) (gauge 100) (levels (the-one-true-sword-path %d)))" level
                  "(fighter a dummy blue) (fighter e dummy red) (act r the-one-true-sword-path))" ]
    let unit = r.State.Units["r"]
    let buff = r.Events |> List.findIndex (function StatusApplied ("r", "outerplane-penetration-up", _) -> true | _ -> false)
    let hit = r.Events |> List.findIndex (function UnquantifiedAttackHit (_, "e", _) -> true | _ -> false)
    eq true (buff < hit)
    eq timerRemaining (timer "the-one-true-sword-path" unit)
    eq (Some duration) unit.Statuses["outerplane-penetration-up"].Head.RemainingTurns
    eq (Rational.ofInt 100) unit.Gauge
    let followUp = r.Events |> List.exists (function SkillUsed trace -> trace.Action.Kind = FollowUp && trace.Action.Choice.SkillId = "resonance-iai" | _ -> false)
    eq iai followUp
    eq iai (r.State.Units["a"].Statuses |> Map.containsKey "resonance-rin-team-crit")

[<Test>]
let iaiDoesNotInventMultiTargetContactsButAppliesItsOneTeamIncrement () =
    let r = run [ target; "(scenario (seed 17) (max_turns 1)"
                  "(fighter r resonance-rin blue (growth 3) (gauge 100) (levels (the-one-true-sword-path 5)))"
                  "(fighter a dummy blue) (fighter e dummy red) (fighter f dummy red) (act r the-one-true-sword-path))" ]
    let hits = r.Events |> List.choose (function UnquantifiedAttackHit (trace, id, _) -> Some(trace.Action.Choice.SkillId, id) | _ -> None)
    eq [ "the-one-true-sword-path", "e"; "the-one-true-sword-path", "f" ] (List.sort hits)
    eq 1 (stacks "resonance-rin-team-crit" r.State.Units["a"])

[<Test>]
let fallingMoonStacksCapForOwnerAndAllies () =
    let r = run [ target; "(scenario (seed 17) (max_turns 4)"
                  "(fighter r resonance-rin blue (growth 3) (gauge 100))"
                  "(fighter a dummy blue) (fighter e dummy red)"
                  for _ in 1 .. 4 do "(act r falling-moon e)"
                  ")" ]
    eq 3 (stacks "resonance-rin-team-crit" r.State.Units["r"])
    eq 3 (stacks "resonance-rin-team-crit" r.State.Units["a"])

[<Test>]
let moonSlashAttackStacksCapEvenWhenOrdinaryBuffExpires () =
    let r = run [ target; "(scenario (seed 17) (max_turns 5)"
                  "(fighter r resonance-rin blue (growth 3) (gauge 100) (attack 1000) (levels (the-one-true-sword-path 4)))"
                  "(fighter e dummy red) (act r the-one-true-sword-path)"
                  for _ in 1 .. 4 do "(act r one-blade-moon-slash)"
                  ")" ]
    let unit = r.State.Units["r"]
    eq 3 (stacks "resonance-rin-attack" unit)
    eq (Rational.ofInt 1450) (EffectiveStats.value r.State unit AttackStat)
    eq 3 (timer "one-blade-moon-slash" unit)

[<TestCase("fire", 5, 0, 0)>]
[<TestCase("water", 6, 0, 25)>]
[<TestCase("fire", 6, 20, 25)>]
let onlySixStarAndFireEnemyActionProvidePriority element growth gauge entry =
    let r = run [ target; "(scenario (seed 17) (max_turns 1)"
                  sprintf "(fighter r resonance-rin blue (growth %d))" growth
                  sprintf "(fighter e dummy red (element %s) (gauge 100)) (act e wait))" element ]
    eq (Rational.ofInt gauge) r.State.Units["r"].Gauge
    eq entry r.State.Units["r"].ActionPoints

[<TestCase(false)>]
[<TestCase(true)>]
let staticTeamCritIsNotDoubledForAssembledOwner assembled =
    let stats =
        if assembled then
            "(stat_source assembled) (speed 136) (max_hp 7618) (attack 2665) (defense 1326) (effectiveness 140) (resilience 144) (critical_rate 20%) (critical_damage 188%) (penetration 0%) (damage_increase 6%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else ""
    let r = run [ target; "(unit ally (stats (speed 1) (max_hp 1000) (critical_damage 180%)) (skill wait (input_targets none)))"
                  "(scenario (seed 17) (max_turns 1)"
                  sprintf "(fighter r resonance-rin blue (growth 4) (gauge 100) %s)" stats
                  "(fighter a ally blue) (fighter e dummy red) (act r the-one-true-sword-path))" ]
    eq (Rational.ofDecimal 1.88m) (EffectiveStats.value r.State r.State.Units["r"] CriticalDamageStat)
    eq (Rational.ofDecimal 1.84m) (EffectiveStats.value r.State r.State.Units["a"] CriticalDamageStat)
