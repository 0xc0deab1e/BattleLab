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
    [ "units/resonance-rin.battle"; "statuses/resonance-rin-ee-boss.battle"; "statuses/resonance-rin-ee-fire.battle"; "statuses/outerplane-penetration-up.battle"
      "statuses/resonance-rin-team-crit.battle"; "statuses/resonance-rin-attack.battle"
      "statuses/resonance-rin-growth-crit.battle" ] |> List.map read
let private run lines = BattleLab.Dsl.ChainPackFixtures.load (("resonance-rin-test.battle", String.concat "\n" lines) :: pack) |> ok |> Scenario.run |> ok
let private target = "(unit dummy (stats (speed 1) (max_hp 100000)) (skill wait (input_targets none)))"
let private timer id (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind id |> Option.defaultValue 0
let private stacks id (unit: BattleUnit) = unit.Statuses[id].Head.Stacks


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/resonance-rin.battle")
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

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
    let hit = r.Events |> List.findIndex (function DamageResolved row when row.Context.TargetId = "e" -> true | _ -> false)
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
    let hits = r.Events |> List.choose (function DamageResolved row -> row.Context.Origin |> Option.map (fun trace -> trace.Action.Choice.SkillId, row.Context.TargetId) | _ -> None)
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

[<TestCase(1,0,105)>]
[<TestCase(2,0,115)>]
[<TestCase(3,0,125)>]
[<TestCase(4,0,135)>]
[<TestCase(5,0,145)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor resonance-rin blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (falling-moon {level})))
      (fighter enemy coefficient-dummy red )
       (act actor falling-moon {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,125)>]
[<TestCase(2,0,135)>]
[<TestCase(3,0,135)>]
[<TestCase(4,0,145)>]
[<TestCase(5,0,160)>]
[<TestCase(1,1,162)>]
[<TestCase(5,1,208)>]
[<TestCase(1,2,187)>]
[<TestCase(5,2,240)>]
[<TestCase(1,3,253)>]
[<TestCase(5,3,305)>]
let publishedDamageSlot2 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor resonance-rin blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (one-blade-moon-slash {level})))
      (fighter enemy coefficient-dummy red )
       (act actor one-blade-moon-slash {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,145)>]
[<TestCase(2,0,155)>]
[<TestCase(3,0,165)>]
[<TestCase(4,0,180)>]
[<TestCase(5,0,195)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element water)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor resonance-rin blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (the-one-true-sword-path {level})))
      (fighter enemy coefficient-dummy red )
       (act actor the-one-true-sword-path {burst}{target}))"""
    let result = runCoefficient scenario
    let hits = result.Events |> List.choose (function DamageResolved row when row.Context.TargetId = "enemy" && row.Context.Profile.Kind = AttackDamageKind && (row.Context.Origin |> Option.exists (fun a -> a.Action.Choice.SkillId = "the-one-true-sword-path")) -> Some row.HpLost | _ -> None)
    eq [damage] hits

[<TestCase("water", 253)>]
[<TestCase("fire", 405)>]
let moonSlashThirdBurstAddsFireTargetBonus element damage =
    let result = runCoefficient $"""
    (unit dummy (stats (speed 1) (max_hp 10000)) (element {element}) (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter actor resonance-rin blue (gauge 100) (growth 5) (ap 160) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%))
      (fighter enemy dummy red)
      (act actor one-blade-moon-slash (burst 3)))"""
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase("", "fire", true, 0)>]
[<TestCase("(equipment resonance-rin-ee)","fire",true,500)>]
[<TestCase("(equipment resonance-rin-ee)","fire",false,0)>]
[<TestCase("(equipment resonance-rin-ee-plus10)","water",true,500)>]
[<TestCase("(equipment resonance-rin-ee-plus10)","fire",false,750)>]
[<TestCase("(equipment resonance-rin-ee resonance-rin-ee-plus10)","fire",true,1250)>]
let gearDamageAppliesIndependentlyToBossesAndFire equipment element boss (bonus:int) =
    let tags = if boss then "(combat_tags boss)" else ""
    let result = runCoefficient $"""
    (unit foe (stats (speed 1) (max_hp 10000)) (element {element}) {tags} (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter r resonance-rin blue (element {element}) (attack 100) (gauge 100)
        (critical_rate 0%%) (damage_increase 0%%) {equipment})
      (fighter e foe red)
      (act r falling-moon e))
    """
    eq ((105*(1000+bonus))/1000) (10000-result.State.Units["e"].Hp)
