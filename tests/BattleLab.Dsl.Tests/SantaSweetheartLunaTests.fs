module BattleLab.Dsl.SantaSweetheartLunaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private id = "santa-sweetheart-luna"
let private boxes = "santa-luna-gift-boxes"
let private aura = "santa-luna-team-gift"
let private holiday = "santa-luna-holiday-master"
let private gearAttack = "santa-luna-gear-attack"
let private docs =
    [ yield "units/" + id + ".battle"
      yield "equipment/santa-sweetheart-luna-ee.battle"
      for key in [boxes; aura; holiday; gearAttack; "santa-luna-ee-water-equipped"; "santa-luna-ee-water-legacy"; "santa-luna-growth-pierce"; "santa-luna-light-dark-advantage";
                  "outerplane-attack-up"; "outerplane-stun"; "outerplane-freeze";
                  "outerplane-silence"; "outerplane-petrify"; "outerplane-invincibility"] do
        yield "statuses/" + key + ".battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run contents = BattleLab.Dsl.ChainPackFixtures.load (("santa-fixture.battle",contents)::docs) |> ok |> Scenario.run |> ok
let private stacks (unit:BattleUnit) status =
    unit.Statuses |> Map.tryFind status |> Option.defaultValue [] |> List.sumBy _.Stacks
let private remaining (unit:BattleUnit) status = unit.Statuses[status].Head.RemainingTurns
let private ordered result =
    result.Events |> List.choose (function SkillUsed row -> Some(row.Action.Choice.SkillId,row.Action.Choice.BurstLevel) | _ -> None)
let private standardTarget = "(unit foe (stats (speed 1) (max_hp 10000)) (element earth) (skill wait (input_targets none)))"

[<Test>]
let holidayLoopUsesCanonicalBurstThreeAndAwardsExtraTurn () =
    let result = run (File.ReadAllText(Path.Combine(root,"scenarios/santa-luna-holiday-loop.battle")))
    eq ["gifty-holiday",0; "santa-cannon",3; "gifty-holiday",0] (ordered result)
    eq 0 result.State.Units["l"].ActionPoints
    eq 8 (stacks result.State.Units["l"] boxes)
    eq 2 (stacks result.State.Units["l"] holiday)
    eq 600 result.State.Units["l"].Hp
    eq 547 result.State.Units["e"].Hp
    eq 4 result.State.Units["l"].Cooldowns["gifty-holiday"]

[<TestCase(1,175)>]
[<TestCase(2,189)>]
[<TestCase(3,189)>]
[<TestCase(4,203)>]
[<TestCase(5,217)>]
let santaCannonUsesGameRankCoefficientsAndEarnsPriority (level:int) (expected:int) =
    let result = run (standardTarget + $"""
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 3) (attack 100) (gauge 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (santa-cannon {level})))
      (fighter e foe red) (act l santa-cannon e))
    """)
    eq expected (10000-result.State.Units["e"].Hp)
    eq (Rational.ofInt 10) result.State.Units["l"].Gauge
    eq true (stacks result.State.Units["l"] boxes >= 2)
    eq true (stacks result.State.Units["l"] boxes <= 3)
    if level=5 then eq 3 (stacks result.State.Units["l"] boxes)

[<TestCase(1,3,2,200)>]
[<TestCase(2,3,2,214)>]
[<TestCase(3,2,2,214)>]
[<TestCase(4,2,2,228)>]
[<TestCase(5,2,3,228)>]
let spreeConsumesOneOwnTurnAndGrantsScopedBuff (level:int) (timer:int) (turns:int) (expected:int) =
    let result = run (standardTarget + $"""
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 3) (attack 100) (gauge 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (santas-spree {level})))
      (fighter e foe red) (fighter f foe red) (act l santas-spree))
    """)
    for key in ["e";"f"] do eq expected (10000-result.State.Units[key].Hp)
    let l = result.State.Units["l"]
    eq 3 (stacks l boxes)
    eq timer l.Cooldowns["santas-spree"]
    eq (Some turns) (remaining l "outerplane-attack-up")

[<TestCase(399,599)>]
[<TestCase(400,600)>]
[<TestCase(401,401)>]
let holidayHealIncludesPreciselyFortyPercent (hp:int) (after:int) =
    let result = run (standardTarget + $"""
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 3) (attack 100) (gauge 100)
        (max_hp 1000) (hp {hp}) (critical_rate 0%%) (damage_increase 0%%))
      (fighter e foe red) (act l gifty-holiday e))
    """)
    eq after result.State.Units["l"].Hp

[<TestCase(1,100,true,false)>]
[<TestCase(2,150,false,false)>]
[<TestCase(3,200,false,true)>]
let onlyUpperTiersDispelAndOnlyTierThreeGrantsExtraTurn (tier:int) (cost:int) buffsRemain extra =
    let result = run $"""
    (status active-a (category buff))
    (status active-b (category buff))
    (status resistance (category buff) (dispellable false) (immunity buff_dispel))
    (unit foe (stats (speed 1) (max_hp 10000) (resilience 99999)) (element earth)
      (skill wait (input_targets none))
      (passive (trigger prep entered_battle owner 1 (each self (apply active-a) (apply active-b) (apply resistance)))))
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 5) (attack 100) (critical_rate 0%%)
        (damage_increase 0%%) (gauge 100) (ap {cost-50}) (levels (santa-cannon 5)))
      (fighter e foe red) (act l santa-cannon (burst {tier}) e))
    """
    let e=result.State.Units["e"]
    eq buffsRemain (Map.containsKey "active-a" e.Statuses)
    eq buffsRemain (Map.containsKey "active-b" e.Statuses)
    eq true (Map.containsKey "resistance" e.Statuses)
    eq (if extra then Some "l" else None) result.State.ExtraTurn
    eq 0 result.State.Units["l"].ActionPoints
    eq 4 (stacks result.State.Units["l"] boxes)

[<TestCase(3,false,0,0)>]
[<TestCase(4,false,50,0)>]
[<TestCase(5,false,50,300)>]
[<TestCase(5,true,50,0)>]
[<TestCase(6,false,50,300)>]
let growthPolicyDoesNotDoubleAssembledPenetration (growth:int) assembled (ap:int) (pierce:int) =
    let mode=if assembled then "(stat_source assembled) (speed 134) (max_hp 1000) (attack 100) (defense 0) (effectiveness 140) (resilience 110) (critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)" else ""
    let result = run (standardTarget + $"""
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth {growth}) (gauge 100) {mode})
      (fighter e foe red) (act l gifty-holiday e))
    """)
    let l=result.State.Units["l"]
    eq (growth >= 5) (Map.containsKey "santa-luna-light-dark-advantage" l.Statuses)
    eq ap l.ActionPoints
    eq (Rational.ofDecimal (decimal pierce/1000m)) (EffectiveStats.value result.State l PenetrationStat)
    eq (if growth=6 then 5 else 4) (stacks l boxes)

[<TestCase("santas-spree",1,true)>]
[<TestCase("santas-spree",2,false)>]
[<TestCase("gifty-holiday",2,true)>]
let sixStarFollowUpIsNotASecondSelectedTurn skill (foes:int) follow =
    let grants=List.replicate 6 "(apply santa-luna-gift-boxes)" |> String.concat " "
    let other=if foes=2 then "(fighter f foe red)" else ""
    let target=if skill="gifty-holiday" then " e" else ""
    let result=run (standardTarget + $"""
    (unit partner (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none))
      (passive (trigger prep entered_battle owner 1 (each other_allies {grants}))))
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 6) (gauge 100) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (santa-cannon 5)))
      (fighter a partner blue) (fighter e foe red) {other}
      (act l {skill}{target}))
    """)
    eq (if follow then [skill,0; "santa-cannon",0] else [skill,0]) (ordered result)
    eq 10 (stacks result.State.Units["l"] boxes)
    eq 1 (stacks result.State.Units["a"] aura)
    eq 0 (stacks result.State.Units["l"] aura)
    eq (Rational.ofDecimal 0.5m) (EffectiveStats.value result.State result.State.Units["a"] DamageIncreaseStat)

[<TestCase("",0)>]
[<TestCase("(equipment santa-sweetheart-luna-ee)",1)>]
[<TestCase("(equipment santa-sweetheart-luna-ee-plus10)",1)>]
[<TestCase("(equipment santa-sweetheart-luna-ee santa-sweetheart-luna-ee-plus10)",1)>]
let upgradedEquipmentRetainsTheBaseAttackStack equipment (expected:int) =
    let result = run (standardTarget + $"""
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 3) (attack 100) (gauge 100) {equipment})
      (fighter e foe red) (act l gifty-holiday e))
    """)
    let l=result.State.Units["l"]
    eq expected (stacks l gearAttack)
    eq (Rational.ofInt (100+15*expected)) (EffectiveStats.value result.State l AttackStat)

[<Test>]
let santaIsImmuneOnlyToTheFourDocumentedControlTypes () =
    let result=run """
    (status ordinary (category debuff))
    (unit foe (stats (speed 1) (max_hp 10000)) (element earth)
      (skill try-control (input_targets enemies 1)
        (effect control
          (each chosen
            (attempt outerplane-freeze skip ignore check (apply outerplane-freeze))
            (attempt outerplane-petrify skip ignore check (apply outerplane-petrify))
            (attempt outerplane-silence skip ignore check (apply outerplane-silence))
            (attempt outerplane-stun skip ignore check (apply outerplane-stun))
            (attempt ordinary skip ignore check (apply ordinary))))))
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 3))
      (fighter e foe red (gauge 100)) (act e try-control l))
    """
    let s=result.State.Units["l"].Statuses
    for k in ["outerplane-freeze";"outerplane-petrify";"outerplane-silence";"outerplane-stun"] do eq false (Map.containsKey k s)
    eq true (Map.containsKey "ordinary" s)

[<TestCase(4,false)>]
[<TestCase(5,true)>]
let holidayDefeatCannotTriggerRevivalAndMasteryGrantsInvulnerability (level:int) invinc =
    let result=run $"""
    (unit revived (stats (speed 1) (max_hp 100)) (element earth)
      (skill wait (input_targets none))
      (passive (trigger return death any 1 (target owner) (kind death_reaction) (eligibility dead false true true)
        (targets (life self dead) (revive 50)))))
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth 3) (gauge 100) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (gifty-holiday {level})))
      (fighter e revived red)
      (act l gifty-holiday e))
    """
    eq 0 result.State.Units["e"].Hp
    let l=result.State.Units["l"]
    eq invinc (Map.containsKey "outerplane-invincibility" l.Statuses)
    if invinc then eq (Some 1) (remaining l "outerplane-invincibility")

[<TestCase("",false)>]
[<TestCase("(equipment santa-sweetheart-luna-ee-plus10)",true)>]
let gearPriorityTriggersAtMostOnceBetweenOwnerTurns equipment enabled =
    let result=run $"""
    (unit attacker (stats (speed 100) (max_hp 10000) (attack 10)) (element earth)
      (skill poke (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
    (scenario (seed 17) (max_turns 2)
      (fighter l santa-sweetheart-luna blue (growth 3) (speed 1) {equipment})
      (fighter e attacker red (gauge 100))
      (act e poke l)
      (act e poke l))
    """
    let g=result.State.Units["l"].Gauge
    eq enabled (g.Numerator >= 60I * g.Denominator)
    eq true (g.Numerator < 100I * g.Denominator)

[<Test>]
let assistsUseDedicatedClipAndGuaranteedGift () =
    let result=run (standardTarget+"""
    (unit partner (stats (speed 80) (max_hp 5000))
      (skill call (input_targets enemies 1) (effect partner (targets other_allies (assist)))))
    (scenario (seed 17) (max_turns 1)
      (fighter a partner blue (gauge 100))
      (fighter l santa-sweetheart-luna blue (growth 3) (attack 100) (critical_rate 0%) (damage_increase 0%)
        (levels (santa-cannon 5)))
      (fighter e foe red)
      (act a call e))
    """)
    eq ["call",0;"cooperative-strike",0] (ordered result)
    eq 140 (10000-result.State.Units["e"].Hp)
    let l=result.State.Units["l"]
    eq 3 (stacks l boxes)
    eq (Rational.ofInt 10) l.Gauge

[<TestCase(4, false)>]
[<TestCase(5, false)>]
[<TestCase(5, true)>]
let santasSpreeHasLightDarkAdvantageFromFiveStarsInBothStatModes (growth:int) assembled =
    let elements = ["fire"; "water"; "earth"; "light"; "dark"; "neutral"]
    let foes =
        elements |> List.map (fun e ->
            $"(unit foe-{e} (element {e}) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))")
        |> String.concat "\n"
    let fighters = elements |> List.map (fun e -> $"(fighter {e} foe-{e} red)") |> String.concat "\n"
    let mode =
        if assembled then "(stat_source assembled) (speed 134) (max_hp 1000) (attack 100) (defense 0) (effectiveness 140) (resilience 110) (critical_rate 0%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)"
        else "(attack 100) (critical_rate 0%) (damage_increase 0%)"
    let result = run $"""
    {foes}
    (scenario (seed 17) (max_turns 1)
      (fighter l santa-sweetheart-luna blue (growth {growth}) (gauge 100) {mode})
      {fighters}
      (act l santas-spree))
    """
    eq Earth (EffectiveStats.element result.State.Units["l"])
    for e in elements do
        // Base Lv1 with two Gift Boxes: 200; Earth still wins vs Water and loses vs Fire.
        let expected =
            match e with
            | "water" -> 240
            | "fire" -> 160
            | "light" | "dark" when growth >= 5 -> 240
            | _ -> 200
        eq expected (10000 - result.State.Units[e].Hp)

[<TestCase("", 2002)>]
[<TestCase("(equipment santa-sweetheart-luna-ee)", 2245)>]
[<TestCase("(equipment (santa-sweetheart-luna-ee (enhancement 5)))", 2283)>]
[<TestCase("(equipment (santa-sweetheart-luna-ee (enhancement 10)))", 2330)>]
[<TestCase("(equipment santa-sweetheart-luna-ee-plus10)", 2330)>]
[<TestCase("(equipment (santa-sweetheart-luna-ee (enhancement 10)) santa-sweetheart-luna-ee-plus10)", 2330)>]
let exclusiveEquipmentRanksApplyOnlyToTheOwnersWaterTarget (equipment: string) (waterLoss: int) =
    // The attack coefficient is 1430‰. No elemental advantage is present. At two Gift Boxes the rate is
    // 1400‰ unarmed, then 1570/1597/1630‰ at +0/+5/+10 vs water only.
    // Max HP is high enough to keep all actors alive for the next action.
    let result = run (standardTarget + $"""
      (unit probe (stats (speed 100) (max_hp 10000) (attack 100))
        (skill hit (input_targets enemies 1) (effect damage (targets chosen (integer_damage 1000 normal)))))
      (scenario (seed 17) (max_turns 2)
        (fighter l santa-sweetheart-luna blue (element neutral) (growth 3) (attack 1000) (gauge 100)
            (critical_rate 0%%) (damage_increase 0%%) {equipment})
        (fighter p probe blue (gauge 99) (equipment santa-sweetheart-luna-ee))
        (fighter w foe red (element water))
        (fighter e foe red)
        (act l santas-spree) (act p hit w))
    """)
    eq waterLoss (10000 - result.State.Units["w"].Hp - 100)
    eq 2002 (10000 - result.State.Units["e"].Hp)
