module BattleLab.Dsl.OuterplaneD6RoleTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private doc path = path, File.ReadAllText path
let private definitions =
    lazy (
        (Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") |> Array.sort |> Array.map doc |> Array.toList)
        @ (["akari";"valentine";"vera";"kate"] |> List.map (fun id -> doc (Path.Combine(root, "units", id + ".battle")))))

let private battle order =
    let fixture = $"""
(chain_opener d6-role-fixture (chain_cost 50) (member_count 4)
  (member_skill chain-strike) (normal_turn_only true))
(unit d6-role-target (stats (speed 1) (max_hp 10000) (defense 0))
  (skill wait (input_targets none)))
(scenario (seed 23) (max_turns 1) (team_cp blue 50)
 (enable_chain d6-role-fixture (openers k) (members a v r k))
 (fighter a akari blue (speed 10) (growth 3) (attack 100))
 (fighter v valentine blue (speed 10) (growth 3) (attack 100) (critical_damage 150%%))
 (fighter r vera blue (speed 10) (growth 2) (attack 100))
 (fighter k kate blue (gauge 100) (growth 2))
 (fighter x d6-role-target red)
 (act k d6-role-fixture {order}))
"""
    ("d6-role-fixture.battle",fixture) :: definitions.Value |> Dsl.loadMany |> ok |> Scenario.run |> ok

let private status (r: ScenarioResult) actor id =
    r.State.Units[actor].Statuses |> Map.tryFind id |> Option.bind (fun v -> v.Head.RemainingTurns)

[<Test>]
let ordinaryStarterAndFinisherBuffsStillWorkAtTheirOwnBoundaries () =
    let qualifying = battle "a r k v"
    let notQualifying = battle "r a v k"
    let attack = "outerplane-attack-up"
    let critical = "outerplane-critical-damage-up"
    let damageBy (r: ScenarioResult) actor =
        r.Events |> List.sumBy (function AttackHit info when info.Result.Context.SourceId = actor -> info.HpLost | _ -> 0)
    let index (r: ScenarioResult) rule = r.Events |> List.findIndex rule
    let applied id event = match event with StatusApplied(_,key,_) when key = id -> true | _ -> false
    let attackContact by event =
        match event with
        | AttackHit hit when hit.Result.Context.SourceId=by -> true
        | UnquantifiedAttackHit(trace,_,_) when trace.Action.ActorId=by -> true
        | _ -> false
    let veraBase,veraBuffed = damageBy notQualifying "r", damageBy qualifying "r"
    Assert.That(veraBase, Is.GreaterThan(0))
    Assert.That(veraBuffed, Is.GreaterThan(veraBase))
    Assert.That(index qualifying (applied attack), Is.LessThan(index qualifying (attackContact "a")))
    Assert.That(index qualifying (applied critical), Is.GreaterThan(index qualifying (attackContact "v")))
    Assert.That(index qualifying (applied critical), Is.LessThan(index qualifying (function ChainFinished _ -> true | _ -> false)))
    for id in ["a";"v";"r";"k"] do
        eq (Some 2) (status qualifying id attack)
        eq (Some 2) (status qualifying id critical)
        eq None (status notQualifying id attack)
        eq None (status notQualifying id critical)
    eq (Rational.ofInt 2) (EffectiveStats.value qualifying.State qualifying.State.Units["v"] CriticalDamageStat)
    eq (Rational.ofDecimal 1.5m) (EffectiveStats.value notQualifying.State notQualifying.State.Units["v"] CriticalDamageStat)

let private findWeaknessId = "outerplane-chain-find-weakness-formula"
let private findWeaknessUnits =
    lazy (
        (Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") |> Array.sort |> Array.map doc |> Array.toList)
        @ (["dahlia";"dianne";"epsilon";"eternal";"hanbyul-lee";"sigma";"viella"]
           |> List.map (fun id -> doc (Path.Combine(root, "units", id + ".battle")))))

let private findWeakness role order turns =
    let actions =
        if turns = 2 then ""
        elif turns = 3 then "(act d icicle-lance e)"
        else "(act d icicle-lance e) (act d icicle-lance e)"
    let fixture = $"""
(chain_opener d9-find (chain_cost 50) (member_count 4)
  (member_skill chain-strike) (normal_turn_only true))
(unit d9-find-dummy (stats (speed 1) (max_hp 10000) (attack 100))
  (skill soften (input_targets enemies 1) (effect weaken (targets chosen (wg_damage 1))))
  (skill chain-strike (selectable false) (input_targets none)
    (damage_policy area allow_revival)
    (effect strike (targets enemies (integer_damage 1000 normal))))
  (skill wait (input_targets none)))
(unit d9-find-target (stats (speed 1) (max_hp 10000) (defense 0))
  (skill wait (input_targets none)))
(scenario (seed 23) (max_turns {turns}) (team_cp blue 50)
 (enable_chain d9-find (openers v) (members r d u v))
 (fighter r {role} blue (speed 1) (growth 3) (attack 100))
 (fighter d dahlia blue (speed 100) (gauge 90) (growth 3) (attack 100) (critical_rate 0%%))
 (fighter u d9-find-dummy blue (speed 1) (gauge 100))
 (fighter v d9-find-dummy blue (speed 60) (gauge 99))
 (fighter e d9-find-target red (weakness_gauge 10 1))
 (fighter f d9-find-target red (weakness_gauge 50))
 (act u soften e)
 (act v d9-find {order})
 {actions})
"""
    ("d9-find-weakness.battle",fixture) :: findWeaknessUnits.Value |> Dsl.loadMany |> ok |> Scenario.run |> ok

[<TestCase("dianne", "r d u v", true)>]
[<TestCase("dianne", "d r u v", false)>]
[<TestCase("viella", "r d u v", true)>]
[<TestCase("viella", "u d v r", false)>]
[<TestCase("eternal", "u r d v", true)>]
[<TestCase("sigma", "u v r d", true)>]
[<TestCase("hanbyul-lee", "d u v r", true)>]
[<TestCase("hanbyul-lee", "r d u v", false)>]
[<TestCase("dahlia", "r d u v", false)>]
[<TestCase("epsilon", "r d u v", false)>]
let findWeaknessGrantKeepsRoleAndAfterContactBoundary (role:string) (order:string) applies =
    let result = findWeakness role order 2
    let indexed = result.Events |> List.indexed
    let contactBy actor event =
        match event with
        | AttackHit hit when hit.Result.Context.SourceId = actor -> true
        | UnquantifiedAttackHit(trace,_,_) when trace.Action.ActorId = actor -> true
        | _ -> false
    let grants =
        indexed |> List.choose (function
            | i, StatusApplied(id,key,_) when key = findWeaknessId -> Some(i,id)
            | _ -> None)
    if applies then
        let lastRoleContact = indexed |> List.filter (snd >> contactBy "r") |> List.last |> fst
        let chainEnd = indexed |> List.find (snd >> function ChainFinished _ -> true | _ -> false) |> fst
        eq ["d";"r";"u";"v"] (grants |> List.map snd |> List.sort)
        for i, id in grants do
            Assert.That(i, Is.GreaterThan(lastRoleContact))
            Assert.That(i, Is.LessThan(chainEnd))
            eq (Some 2) (status result id findWeaknessId)
    else
        eq [] grants
        eq None (status result "d" findWeaknessId)

[<Test>]
let findWeaknessFormulaReadsOnlyActiveTargetAndExpiresAfterTwoHolderTurns () =
    let full = findWeakness "dianne" "r d u v" 2
    let baseline = findWeakness "dianne" "d r u v" 2
    let loss result actor target =
        result.Events |> List.sumBy (function
            | AttackHit hit when hit.Result.Context.SourceId = actor && hit.TargetId = target -> hit.HpLost
            | _ -> 0)
    eq true full.State.Units["e"].IsBreakActive
    eq false full.State.Units["f"].IsBreakActive
    eq false full.State.Units["d"].IsBreakActive
    eq 100 (loss baseline "d" "e")
    eq 150 (loss full "d" "e")
    eq 100 (loss full "d" "f")
    // u and v have no local Find Weakness formulas; the shared status now reaches them.
    eq 150 (loss full "u" "e")
    eq 150 (loss full "v" "e")
    eq 100 (loss full "u" "f")
    eq 100 (loss baseline "u" "e")
    eq (Some 1) (status (findWeakness "dianne" "r d u v" 3) "d" findWeaknessId)
    eq None (status (findWeakness "dianne" "r d u v" 4) "d" findWeaknessId)

let private findWeaknessRecoveryBattle settleBeforeRecovery =
    let refill = """
    (effect refill (targets chosen (restore_wg)))
    (effect recovered (targets enemies (integer_damage 1000 normal (damage_rate 200))))"""
    let finishStrike = if settleBeforeRecovery then "(effect extra (targets self (extra_turn)))" else refill
    let follow =
        if settleBeforeRecovery then $"""
  (skill follow (input_targets enemies 1)
    (effect broken (targets enemies (integer_damage 1000 normal (damage_rate 200))))
    {refill})"""
        else ""
    let turns, actions = if settleBeforeRecovery then 2, "(act a strike e) (act a follow e)" else 1, "(act a strike e)"
    let fixture = $"""
(unit lead (stats (speed 100) (max_hp 2000) (attack 100))
  (skill strike (input_targets enemies 1)
    (effect grant (each self
      (apply outerplane-chain-find-weakness-formula)
      (apply outerplane-chain-find-weakness-formula)))
    (effect weaken (targets chosen (wg_damage 1)))
    (effect pending (targets enemies (integer_damage 1000 normal (damage_rate 200))))
    {finishStrike})
  {follow})
(unit dummy (stats (speed 1) (max_hp 2000) (defense 0))
  (skill wait (input_targets none)))
(scenario (seed 23) (max_turns {turns})
  (fighter a lead blue (gauge 100))
  (fighter e dummy red (weakness_gauge 1))
  (fighter f dummy red (weakness_gauge 5))
  {actions})
"""
    let definition = doc (Path.Combine(root, "statuses", findWeaknessId + ".battle"))
    let result = [("d113-recovery.battle", fixture); definition] |> Dsl.loadMany |> ok |> Scenario.run |> ok
    let boundary =
        result.Events |> List.choose (function
            | WeaknessGaugeChanged("e",1,0,_) -> Some "WG zero"
            | TurnEnded _ -> Some "turn ended"
            | BreakEntered "e" -> Some "break entered"
            | TurnAcquired turn when turn.Source = Extra -> Some "extra turn acquired"
            | AttackHit h when h.TargetId = "e" -> Some $"HP lost: {h.HpLost}"
            | WeaknessGaugeChanged("e",0,1,_) -> Some "WG restored"
            | BreakRecovered "e" -> Some "break recovered"
            | _ -> None)
    eq (List.replicate (if settleBeforeRecovery then 3 else 2) 120)
        (result.Events |> List.choose (function AttackHit h when h.TargetId = "f" -> Some h.HpLost | _ -> None))
    eq (Some { Current = 1; Maximum = 1 }, false)
        (result.State.Units["e"].WeaknessGauge, result.State.Units["e"].IsBreakActive)
    eq 1 (result.State.Units["a"].Statuses[findWeaknessId].Length)
    boundary

[<Test>]
let findWeaknessDoesNotApplyAtZeroGaugeBeforeTurnEndAndRefillCancelsPendingBreak () =
    eq ["WG zero"; "HP lost: 120"; "WG restored"; "HP lost: 120"; "turn ended"]
        (findWeaknessRecoveryBattle false)

[<Test>]
let findWeaknessSharedRateStacksWithAuthoredRateOnceAndStopsAfterRecovery () =
    eq ["WG zero"; "HP lost: 120"; "turn ended"; "break entered"; "extra turn acquired"; "HP lost: 170"
        "WG restored"; "break recovered"; "HP lost: 120"; "turn ended"]
        (findWeaknessRecoveryBattle true)

let private markedId = "outerplane-chain-marked"
let private markedDocs =
    lazy (
        (Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") |> Array.sort |> Array.map doc |> Array.toList)
        @ (["lily";"mero";"monad-iota";"pesketh";"tamara"]
           |> List.map (fun id -> doc (Path.Combine(root, "units", id + ".battle")))))

let private markedBattle source =
    ("marked.battle", source) :: markedDocs.Value |> Dsl.loadMany |> ok |> Scenario.run |> ok

[<TestCase("lily", 1)>]
[<TestCase("mero", 3)>]
[<TestCase("monad-iota", 3)>]
[<TestCase("pesketh", 2)>]
[<TestCase("tamara", 3)>]
let markedCompanionRequiresAnUnambiguousLiveContactAndAppliesAfterAttack (actor:string) growth =
    let fixture =
        File.ReadAllText(Path.Combine(root, "scenarios/d11-marked-role.battle"))
            .Replace("fighter r lily blue (growth 1)", $"fighter r {actor} blue (growth {growth})")
    for mode in (if actor = "monad-iota" then ["one";"many";"immune";"killed"] else ["one";"many";"immune"]) do
        let setup =
            match mode with
            | "many" -> "(fighter f d11-target red (weakness_gauge 20))"
            | _ -> ""
        let state =
            match mode with
            | "killed" -> "(hp 1)"
            | _ -> ""
        let result =
            let input = fixture.Replace("(fighter e d11-target red (weakness_gauge 20))", $"(fighter e d11-target red (weakness_gauge 20) {state}) {setup}")
            let withMode =
                if mode = "immune" then input.Replace("(skill wait (input_targets none))", "(passive (trigger immunity entered_battle owner 1 (targets self (apply outerplane-debuff-immunity)))) (skill wait (input_targets none))")
                else input
            withMode |> markedBattle
        let grant =
            result.Events |> List.tryFindIndex (function StatusApplied("e",key,_) when key = markedId -> true | _ -> false)
        if mode = "one" then
            let contact = result.Events |> List.findIndexBack (function
                | AttackHit info -> info.Result.Context.SourceId = "r" && info.TargetId = "e"
                | UnquantifiedAttackHit(t,"e",_) -> t.Action.ActorId = "r"
                | _ -> false)
            let next = result.Events |> List.findIndex (function
                | SkillUsed t -> t.Action.ActorId = "i"
                | _ -> false)
            Assert.That(grant.Value, Is.GreaterThan(contact))
            Assert.That(grant.Value, Is.LessThan(next))
            eq (Some 2) (status result "e" markedId)
            eq 1150 (result.Events |> List.sumBy (function AttackHit hit when hit.Result.Context.SourceId = "i" -> hit.HpLost | _ -> 0))
        else
            eq None grant
            eq None (status result "e" markedId)
            if mode = "many" then eq None (status result "f" markedId)

[<TestCase(1, "none", "x", 1250)>]
[<TestCase(1, "many", "x", 1250)>]
[<TestCase(1, "many", "y", 1437)>]
[<TestCase(1, "dead", "x", 1250)>]
[<TestCase(1, "one", "x", 1250)>]
[<TestCase(1, "one", "y", 1437)>]
[<TestCase(2, "one", "x", 1350)>]
[<TestCase(2, "one", "y", 1552)>]
[<TestCase(3, "one", "x", 1450)>]
[<TestCase(3, "one", "y", 1667)>]
[<TestCase(4, "one", "x", 1550)>]
[<TestCase(4, "one", "y", 1782)>]
[<TestCase(5, "one", "x", 1550)>]
[<TestCase(5, "one", "y", 1782)>]
let markedPeskethSelectedAttackPreservesManuallyChosenRecipient level (mode:string) (chosen:string) damage =
    let target flag = if flag then "d11-flagged" else "d11-sentinel"
    let y = target (mode <> "none")
    let z = target (mode = "many")
    let death = if mode = "dead" then "(passive (trigger die entered_battle owner 1 (targets self (defeat synthetic))))" else ""
    let result = markedBattle $"""
(rule d11-witness (scope unit)
 (passive (trigger respond attack_hit enemy (per_action 1) (target owner) (targets self (ap 1)))))
(unit d11-sentinel (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
(unit d11-flagged (stats (speed 1) (max_hp 10000))
 (passive (trigger flag entered_battle owner 1 (targets self (apply {markedId}))))
 {death}
 (skill wait (input_targets none)))
(scenario (seed 12) (max_turns 1) (enable_rule d11-witness)
 (fighter a pesketh blue (gauge 100) (growth 2) (attack 1000) (critical_rate 0%%) (levels (wire-bind {level})))
 (fighter x d11-sentinel red (weakness_gauge 20))
 (fighter y {y} red (weakness_gauge 20))
 (fighter z {z} red (weakness_gauge 20))
 (act a wire-bind {chosen}))
"""
    let trace = result.Events |> List.pick (function SkillUsed t -> Some t | _ -> None)
    eq [chosen] trace.Action.Choice.Targets
    let hits = result.Events |> List.choose (function AttackHit info -> Some info | _ -> None)
    eq [chosen] (hits |> List.map _.TargetId |> List.distinct)
    eq damage (hits |> List.sumBy _.HpLost)
    for hit in hits do
        eq (Some trace.Id) (hit.Result.Context.Origin |> Option.map _.Id)
        eq false hit.Result.Context.Profile.Policy.IsArea
    eq [(chosen,20,(if level = 1 then 19 else 18),Some trace.Id)]
        (result.Events |> List.choose (function WeaknessGaugeChanged(id,before,after,action) -> Some(id,before,after,action) | _ -> None))
    eq 1 result.State.Units[chosen].ActionPoints
    for other in ["x";"y";"z"] |> List.filter ((<>) chosen) do
        eq 0 result.State.Units[other].ActionPoints

[<Test>]
let markedPeskethAssistStillUsesTheUnmarkedDamagePath () =
    let result = markedBattle $"""
(unit d11-caller (stats (speed 500) (max_hp 1000))
 (skill call (input_targets enemies 1) (effect invite (targets other_allies (assist)))))
(unit d11-marked-foe (stats (speed 1) (max_hp 10000))
 (passive (trigger flag entered_battle owner 1 (targets self (apply {markedId}))))
 (skill wait (input_targets none)))
(scenario (seed 12) (max_turns 1)
 (fighter c d11-caller blue (gauge 100))
 (fighter a pesketh blue (growth 2) (attack 1000) (critical_rate 0%%))
 (fighter y d11-marked-foe red)
 (act c call y))
"""
    let trace = result.Events |> List.pick (function SkillUsed t when t.Action.ActorId = "a" -> Some t | _ -> None)
    eq Assist trace.Action.Kind
    eq "wire-bind" trace.Action.Choice.SkillId
    eq 1250 (result.Events |> List.sumBy (function AttackHit hit when hit.TargetId = "y" -> hit.HpLost | _ -> 0))
