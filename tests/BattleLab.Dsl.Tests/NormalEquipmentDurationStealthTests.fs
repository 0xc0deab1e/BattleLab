module BattleLab.Dsl.NormalEquipmentDurationStealthTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Outerplane
open NUnit.Framework

let private fixture = """
(status curse1 (category debuff) (duration owner_turn_end 1) (blocks_action true))
(status curse2 (category debuff) (duration owner_turn_end 2) (dispellable false))
(status curse3 (category debuff) (duration owner_turn_end 3))
(status eternal-curse (category debuff) (duration permanent))
(status boon (category buff) (duration owner_turn_end 3))
(unit afflicted (stats (speed 1) (max_hp 10000))
 (passive (trigger start entered_battle owner 1
  (each self (apply curse1) (apply curse2) (apply curse3) (apply eternal-curse) (apply boon))))
 (skill wait (input_targets none) (skill_class non_attack)))
(unit mobile-afflicted (stats (speed 1) (max_hp 10000))
 (passive (trigger start entered_battle owner 1 (each self (apply curse2) (apply curse3))))
 (skill wait (input_targets none) (skill_class non_attack)))
(unit dummy (stats (speed 1) (max_hp 10000))
 (skill wait (input_targets none) (skill_class non_attack)))
(unit doomed (stats (speed 1) (max_hp 10000))
 (passive (trigger defeat entered_battle owner 1 (targets self (defeat fixture))))
 (skill wait (input_targets none)))
(unit enemy (stats (speed 1000) (max_hp 10000))
 (skill wait (input_targets none) (skill_class non_attack))
 (skill boost (input_targets none) (effect boost (targets enemies (gauge 100%p))))
 (skill hit (input_targets enemies 1) (skill_class attack) (effect hit (targets chosen (damage 100))))
 (skill area (input_targets none) (damage_policy area allow_revival)
  (effect hit (targets enemies (damage 100))))
 (skill clear (input_targets enemies 1) (effect clear (targets chosen (clear_buffs 1))))
 (skill clear-area (input_targets none) (effect clear (targets enemies (clear_buffs 1)))))
(unit burst-owner (stats (speed 1000) (max_hp 10000))
 (skill single (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (damage 1))) (burst 1 1 0) (burst 2 2 0) (burst 3 3 0))
 (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
  (effect hit (targets enemies (damage 1))) (burst 1 1 0))
 (skill support (input_targets none) (skill_class non_attack)
  (effect support (targets self (heal 1))) (burst 1 1 0)))
"""
let private rank slot id tier = $"(equipment (outerplane-{slot}-{id} (breakthrough {tier})))"
let private load seed turns fighters actions =
    Dsl.load "normal-gear-duration-stealth.battle" (fixture + $"""
      (scenario (seed {seed}) (max_turns {turns}) {fighters} {actions})""") |> ok
let private run turns fighters actions = load 7 turns fighters actions |> Scenario.run |> ok
let private duration actor status (state: BattleState) =
    state.Units[actor].Statuses |> Map.tryFind status |> Option.map (List.head >> _.RemainingTurns)
let private has actor status (state: BattleState) = state.Units[actor].Statuses.ContainsKey status
let private courage id tier = rank "accessory" id tier
let private blessing id tier = rank "weapon" id tier
let private stealth = "fatal-stealth"
let private reductions events =
    events |> List.choose (function StatusDurationReduced("a", id, _, _) -> Some id | _ -> None)
let private grants events =
    events |> List.choose (function
        | StatusApplied(actor, id, _) | StatusRefreshed(actor, id, _, _) when id=stealth -> Some actor
        | _ -> None)

[<TestCase(1038)>]
[<TestCase(1188)>]
[<TestCase(1338)>]
[<TestCase(1488)>]
[<TestCase(1638)>]
[<TestCase(1657)>]
[<TestCase(1788)>]
[<TestCase(93241)>]
[<TestCase(93242)>]
[<TestCase(93243)>]
let courageShortensFiniteDebuffsEvenWhenBlocked id =
    let r = run 1 $"(fighter a afflicted blue {courage id 4}) (fighter e enemy red (gauge 100))" "(act e wait)"
    eq None (duration "a" "curse1" r.State)
    eq (Some(Some 1)) (duration "a" "curse2" r.State)
    eq (Some(Some 2)) (duration "a" "curse3" r.State)
    eq (Some None) (duration "a" "eternal-curse" r.State)
    eq (Some(Some 3)) (duration "a" "boon" r.State)

[<Test>]
let courageUsesOwnerTurnRechargeNotEnemyTurnCount () =
    let fighters = $"(fighter a afflicted blue {courage 1788 4}) (fighter e enemy red (gauge 100))"
    let r = run 2 fighters "(act e wait) (act e wait)"
    eq ["curse2";"curse3"] (reductions r.Events |> List.sort)
    let refreshed = run 3 fighters "(act e boost) (act a wait) (act e wait)"
    // curse3 expires after the wearer turn and the next enemy-triggered shortening.
    eq None (duration "a" "curse3" refreshed.State)

[<Test>]
let courageDoesNotApplyOnOwnOrAllyTurnOrWithoutGear () =
    let own = run 1 $"(fighter a mobile-afflicted blue (gauge 100) {courage 1788 4}) (fighter e dummy red)" "(act a wait)"
    eq [] (reductions own.Events)
    eq (Some(Some 2)) (duration "a" "curse3" own.State)
    let r = run 1 $"(fighter a afflicted blue {courage 1788 4}) (fighter h enemy blue (gauge 100)) (fighter e dummy red)" "(act h wait)"
    eq [] (reductions r.Events)
    let r = run 1 "(fighter a afflicted blue) (fighter e enemy red (gauge 100))" "(act e wait)"
    eq [] (reductions r.Events)
    let r = run 1 $"(fighter a dummy blue {courage 1788 4}) (fighter e enemy red (gauge 100))" "(act e wait)"
    eq [] (reductions r.Events)

[<Test>]
let courageFailedRollDoesNotConsumeOwnerTurnLimit () =
    let fighters = $"(fighter a afflicted blue {courage 1788 0}) (fighter e enemy red (gauge 100))"
    let firstFailedThenSucceeded =
        [0..63]
        |> List.exists(fun seed ->
            let first = Scenario.run (load seed 1 fighters "(act e wait)") |> ok
            let second = Scenario.run (load seed 2 fighters "(act e wait) (act e wait)") |> ok
            has "a" "curse1" first.State && not (has "a" "curse1" second.State))
    eq true firstFailedThenSucceeded

[<TestCase(0,500)>]
[<TestCase(1,625)>]
[<TestCase(2,750)>]
[<TestCase(3,875)>]
[<TestCase(4,1000)>]
let courageExactActivation tier chance =
    let inputs = load 7 1 $"(fighter a afflicted blue {courage 1788 tier}) (fighter e enemy red (gauge 100))" ""
    let policies = [{ Scope=PolicyScope.Actor "e"; Policy=ActionPolicy.Fixed { SkillId="wait"; BurstLevel=0; Targets=[] }}]
    let shortened (v: EvaluationContext) = not (has "a" "curse1" v.State)
    let p = decimal chance / 1000m
    let exact = { Settings={ SearchSettings.Default with Policies=policies }
                  Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices)
                  Limits={ MaxDepth=1; MaxNodes=None }; Budget={ MaxAttempts=None; MaxSplits=None }
                  Goal={ Scope=EvaluationScope.Final; InWindow=(fun _ -> true); Predicate=shortened }
                  Constraints=[]; Metric=(fun v -> if shortened v then 1m else 0m); RetainLeaves=false }
    let expected = [ if p<1m then yield 0m,Rational.ofDecimal(1m-p)
                     yield 1m,Rational.ofDecimal p ]
    eq expected (ExactAnalysis.run exact inputs |> ok).Summary.Value.Distribution

[<TestCase(785,"single (burst 1) e")>]
[<TestCase(92291,"single (burst 2) e")>]
[<TestCase(92292,"single (burst 3) e")>]
[<TestCase(92293,"area (burst 1)")>]
[<TestCase(785,"support (burst 1)")>]
let blessingGrantsOnAllBurstModes id action =
    let r = run 1 $"(fighter a burst-owner blue (gauge 100) (ap 100) {blessing id 4}) (fighter h dummy blue (hp 1000)) (fighter e dummy red)" $"(act a {action})"
    eq ["h"] (grants r.Events)
    eq (Some(Some 1)) (duration "h" stealth r.State)

[<Test>]
let blessingExcludesB0AndIncludesWearer () =
    let fighters = $"(fighter a burst-owner blue (gauge 100) (hp 1000) (ap 100) {blessing 785 4}) (fighter h dummy blue) (fighter e dummy red)"
    eq [] (grants (run 1 fighters "(act a single e)").Events)
    let r = run 1 fighters "(act a single (burst 1) e)"
    eq ["a"] (grants r.Events)
    eq (Some(Some 1)) (duration "a" stealth r.State)

[<TestCase(0,2)>]
[<TestCase(1,2)>]
[<TestCase(2,2)>]
[<TestCase(3,3)>]
[<TestCase(4,6)>]
let blessingUsesOwnerTurnIntervals tier expected =
    let fighters = $"(fighter a burst-owner blue (gauge 100) (ap 100) {blessing 785 tier}) (fighter h dummy blue (hp 1000)) (fighter e dummy red)"
    let actions = List.replicate 6 "(act a single (burst 1) e)" |> String.concat " "
    let r = run 6 fighters actions
    eq (List.replicate expected "h") (grants r.Events)

[<Test>]
let blessingExcludesDeadAndUsesExistingTieOrder () =
    let fighters = $"(fighter a burst-owner blue (gauge 100) (ap 100) {blessing 785 4}) (fighter dead doomed blue) (fighter h dummy blue (hp 500)) (fighter j dummy blue (hp 500)) (fighter e dummy red)"
    let r = run 1 fighters "(act a single (burst 1) e)"
    eq ["h"] (grants r.Events)
    eq false (has "dead" stealth r.State)

[<Test>]
let blessingRestrictsDirectButNotAreaTargetingAndCanBeDispelled () =
    let fighters = $"(fighter a burst-owner blue (gauge 100) (ap 100) {blessing 785 4}) (fighter h dummy blue (hp 500)) (fighter e enemy red (gauge 99))"
    let attack = "(act a single (burst 1) e)"
    match Scenario.run (load 7 2 fighters (attack + " (act e hit h)")) with
    | Ok _ -> Assert.Fail("Stealthed target accepted despite another visible enemy")
    | Error error -> Assert.That(sprintf "%A" error, Does.Contain("Invalid targets for e/hit"))
    let r = run 2 fighters (attack + " (act e area)")
    eq 400 r.State.Units["h"].Hp
    eq true (has "h" stealth r.State)
    let r = run 2 fighters (attack + " (act e clear-area)")
    eq false (has "h" stealth r.State)

[<Test>]
let blessingAllowsDirectTargetWhenEverySurvivingEnemyIsStealthed () =
    let fighters = $"(fighter a burst-owner blue (gauge 100) (ap 100) (hp 500) {blessing 785 4}) (fighter e enemy red (gauge 99))"
    let r = run 2 fighters "(act a single (burst 1) e) (act e hit a)"
    eq ["a"] (grants r.Events)
    eq 400 r.State.Units["a"].Hp
    eq true (has "a" stealth r.State)

[<Test>]
let blessingRanksHpRatioNotRawHp () =
    let fighters = $"(fighter a burst-owner blue (gauge 100) (ap 100) {blessing 785 4}) (fighter h dummy blue (hp 1000)) (fighter j dummy blue (max_hp 20000) (hp 1000)) (fighter e dummy red)"
    let r = run 1 fighters "(act a single (burst 1) e)"
    eq ["j"] (grants r.Events)

[<Test>]
let blessingExpiresAfterRecipientsOwnTurn () =
    let fighters = $"(fighter a burst-owner blue (gauge 100) (ap 100) {blessing 785 4}) (fighter h dummy blue (gauge 100) (hp 500)) (fighter e dummy red)"
    let r = run 2 fighters "(act a single (burst 1) e) (act h wait)"
    eq ["h"] (grants r.Events)
    eq false (has "h" stealth r.State)
    eq true (r.Events |> List.exists(function StatusRemoved("h",id,_,Expired) when id=stealth -> true | _ -> false))

[<Test>]
let aliasesAreRegisteredOnlyInCorrectSlot () =
    for row in NormalEquipmentPassives.Definitions |> Seq.filter(fun r -> r.Effect = NormalEquipmentEffect.Courage || r.Effect = NormalEquipmentEffect.RecklessnessBlessing) do
        eq (if row.Effect = NormalEquipmentEffect.Courage then 10 else 4) row.DefinitionIds.Count
        for id in row.DefinitionIds do
            for tier in 0..4 do eq true (NormalEquipmentPassives.Supports(row.Slot,id,System.Nullable tier))
            eq false (NormalEquipmentPassives.Supports((if row.Slot="weapon" then "accessory" else "weapon"),id,System.Nullable 4))
