module BattleLab.Dsl.OuterplaneDamagePolicyTests

open System.IO
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")

let private compile unit source =
    let read path = path, File.ReadAllText path
    let docs =
        [ yield read (Path.Combine(root, "units", unit + ".battle"))
          yield read (Path.Combine(root, "equipment", "talisman-mages-charm.battle"))
          yield! Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") |> Array.sort |> Array.map read
          yield "d4-policy-input.battle", source ]
    Dsl.loadMany docs |> ok

let private load unit source = compile unit source |> Scenario.run |> ok

let private fixture = """
(unit dummy (stats (speed 1) (max_hp 10000) (defense 0))
 (skill wait (input_targets none)))
(unit setup (stats (speed 1) (max_hp 10000))
 (passive (trigger grant entered_battle owner 1 (targets other_allies (apply ame-sakura-chiru))))
 (skill wait (input_targets none)))
"""

let private check id skill tier isArea expectedTargets expectedAp (events: BattleEvent list) =
    let cast =
        events |> List.pick (function
          | SkillUsed trace when trace.Action.ActorId = id && trace.Action.Choice.SkillId = skill -> Some trace
          | _ -> None)
    eq isArea cast.IsArea
    eq tier cast.Action.Choice.BurstLevel
    let damage =
        events |> List.choose (function
          | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun source -> source.Id = cast.Id) -> Some hit
          | _ -> None)
    eq expectedTargets (damage |> List.map _.TargetId |> Set.ofList)
    eq true (damage |> List.forall (fun hit -> hit.Result.Context.Profile.Policy.IsArea = isArea))
    let ap =
        events |> List.choose (function ActionPointsChanged(actor, before, after) when actor = id && after > before -> Some (after-before) | _ -> None)
    eq (if expectedAp > 0 then [expectedAp] else []) ap

[<TestCase("k", "raging-storm", 1)>]
[<TestCase("k", "raging-storm", 2)>]
[<TestCase("lily", "bear-hunt", 1)>]
[<TestCase("lily", "bear-hunt", 2)>]
let sourceAreaUltimateStaysAreaWithAnyLivingEnemyCount unit skill enemies =
    let another = if enemies = 2 then "(fighter y dummy red (weakness_gauge 10))" else ""
    let result = load unit $"""
      {fixture}
      (scenario (seed 17) (max_turns 1)
        (fighter a {unit} blue (growth 3) (gauge 100) (attack 100) (critical_rate 0%%)
          (equipment (talisman-mages-charm (stars 6))))
        (fighter x dummy red (weakness_gauge 10)) {another}
        (act a {skill}))"""
    let targets = if enemies = 2 then set ["x"; "y"] else set ["x"]
    check "a" skill 0 true targets 30 result.Events
    for id in targets do
        Assert.That(result.State.Units[id].Hp, Is.LessThan(10000))
        eq 8 result.State.Units[id].WeaknessGauge.Value.Current

[<TestCase(0, false, false, 0)>]
[<TestCase(0, true, true, 30)>]
[<TestCase(1, false, true, 30)>]
[<TestCase(2, false, true, 30)>]
[<TestCase(3, false, true, 30)>]
let regularAmeScopeFollowsSakuraOrAnyBurst burst sakura area checkAp =
    let ally = if sakura then "(fighter s setup blue)" else ""
    let act =
        if burst > 0 then $"(act a blooming (burst {burst}))"
        elif sakura then "(act a blooming)"
        else "(act a blooming x)"
    let growth = if burst = 3 then 5 else 3
    let result = load "ame" $"""
      {fixture}
      (scenario (seed 17) (max_turns 1)
        (fighter a ame blue (growth {growth}) (gauge 100) (ap 160) (critical_rate 0%%) (attack 100)
          (equipment (talisman-mages-charm (stars 6))))
        {ally}
        (fighter x dummy red) (fighter y dummy red)
        {act})"""
    check "a" "blooming" burst area (if area then set ["x"; "y"] else set ["x"]) checkAp result.Events
    let spent = Map.ofList [0,0; 1,80; 2,120; 3,160]
    eq (160 - spent[burst] + checkAp) result.State.Units["a"].ActionPoints

[<TestCase(0, false, 0)>]
[<TestCase(1, false, 0)>]
[<TestCase(2, false, 0)>]
[<TestCase(3, true, 30)>]
let onlyFusionLishaThirdBurstIsAllEnemyArea burst area checkAp =
    let act =
        if burst = 3 then "(act a fierce-lightning-storm (burst 3))"
        elif burst > 0 then $"(act a fierce-lightning-storm (burst {burst}) x y)"
        else "(act a fierce-lightning-storm x y)"
    let result = load "core-fusion-lisha" $"""
      {fixture}
      (scenario (seed 17) (max_turns 1)
        (fighter a core-fusion-lisha blue (growth 5) (gauge 100) (ap 160) (critical_rate 0%%) (attack 100)
          (equipment (talisman-mages-charm (stars 6))))
        (fighter x dummy red) (fighter y dummy red) (fighter z dummy red)
        {act})"""
    check "a" "fierce-lightning-storm" burst area (if area then set ["x"; "y"; "z"] else set ["x"; "y"]) checkAp result.Events
    eq (if area then 30 else 160 - (Map.ofList [0,0; 1,80; 2,120])[burst]) result.State.Units["a"].ActionPoints

[<TestCase(false, false, 20)>]
[<TestCase(true, false, 0)>]
[<TestCase(false, true, 30)>]
[<TestCase(true, true, 0)>]
let fatalOnlySealsRevivalOfTargetsDefeatedUnderStealth stealth lethalRecovery targetHp =
    let prep =
        if stealth then
            "(passive (trigger grant entered_battle owner 1 (targets other_allies (apply fatal-stealth))))"
        else ""
    let recovery =
        if lethalRecovery then
            "(passive (trigger recovery entered_battle owner 1 (targets self (apply outerplane-revival))))"
        else
            "(passive (trigger rise death any 1 (target owner) (kind death_reaction) (eligibility dead false false true) (targets (life self dead) (revive 20))))"
    let source = $"""
      (unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
      (unit helper (stats (speed 1) (max_hp 100)) {prep} (skill wait (input_targets none)))
      (unit survivor (stats (speed 1) (max_hp 100))
        {recovery}
        (skill wait (input_targets none)))
      (scenario (seed 23) (max_turns 1)
        (fighter a fatal blue (growth 3) (gauge 100) (critical_rate 0%%) (attack 300))
        (fighter h helper blue) (fighter x survivor red) (fighter y dummy red)
        (act a requiem-serket x))"""
    use registration = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"registrations/fatal.json")))
    let entry = registration.RootElement.GetProperty("entries").EnumerateArray() |> Seq.find (fun row -> row.GetProperty("id").GetString() = "fatal")
    let files =
        [ yield entry.GetProperty("file").GetString()
          for dep in entry.GetProperty("dependencies").EnumerateArray() do
              yield "statuses/" + dep.GetString().Split('/')[1] + ".battle"
          if lethalRecovery then yield "statuses/outerplane-revival.battle" ]
        |> List.map (fun path -> path, File.ReadAllText(Path.Combine(root,path)))
    let result = Dsl.loadMany (files @ ["fatal-revival-policy.battle",source]) |> ok |> Scenario.run |> ok

    eq targetHp result.State.Units["x"].Hp
    eq 10000 result.State.Units["y"].Hp
    check "a" "requiem-serket" 0 false (set ["x"]) 0 result.Events
    let prohibited =
        result.Events |> List.exists (function RevivalProhibited context when context.TargetId = "x" -> true | _ -> false)
    eq stealth prohibited
    let died = result.Events |> List.exists (function Died "x" -> true | _ -> false)
    eq (stealth || not lethalRecovery) died

[<TestCase(3, false, 0)>]
[<TestCase(4, true, 30)>]
let aisArielChangesBothScopeAndActualContactTargets growth area checkAp =
    let aim = if area then "" else "x"
    let result = load "ais-wallenstein" $"""
      {fixture}
      (scenario (seed 17) (max_turns 1)
        (fighter a ais-wallenstein blue (growth {growth}) (gauge 100) (ap 0) (critical_rate 0%%) (attack 100)
          (equipment (talisman-mages-charm (stars 6))))
        (fighter x dummy red) (fighter y dummy red)
        (act a gale-of-sword-princess {aim}))"""
    check "a" "gale-of-sword-princess" 0 area (if area then set ["x"; "y"] else set ["x"]) checkAp result.Events

[<TestCase(false, 0)>]
[<TestCase(true, 30)>]
let lishaAttackUpChangesUnquantifiedContactPolicyWithNoSyntheticDamage boosted checkAp =
    let prep = if boosted then "(passive (trigger start entered_battle owner 1 (targets other_allies (apply outerplane-attack-up))))" else ""
    let aim = if boosted then "" else "x z"
    let result = load "lisha" $"""
      {fixture}
      (unit helper (stats (speed 1) (max_hp 100)) {prep} (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter a lisha blue (growth 3) (gauge 100) (ap 0) (critical_rate 0%%) (attack 100)
          (equipment (talisman-mages-charm (stars 6))))
        (fighter h helper blue)
        (fighter x dummy red (weakness_gauge 10))
        (fighter y dummy red (weakness_gauge 10))
        (fighter z dummy red (weakness_gauge 10))
        (act a lightning-bolt {aim}))"""
    let area, eventTargets =
        result.Events |> List.fold (fun (resolved, targets) e ->
            match e with
            | SkillUsed t when t.Action.Choice.SkillId = "lightning-bolt" -> t.IsArea, targets
            | PolicyAttackContact(t, id, _, _, p) when t.Action.Choice.SkillId = "lightning-bolt" ->
                eq boosted p.IsArea
                resolved, id :: targets
            | UnquantifiedAttackHit(t, id, _) when t.Action.Choice.SkillId = "lightning-bolt" ->
                eq false boosted
                resolved, id :: targets
            | _ -> resolved, targets) (false, [])
    eq boosted area
    let targets = if boosted then set ["x"; "y"; "z"] else set ["x"; "z"]
    eq targets (Set.ofList eventTargets)
    eq checkAp result.State.Units["a"].ActionPoints
    for id in ["x"; "y"; "z"] do
        eq 10000 result.State.Units[id].Hp
        eq (if targets.Contains id then 9 else 10) result.State.Units[id].WeaknessGauge.Value.Current

[<TestCase("water", "defender", 0)>]
[<TestCase("fire", "healer", 0)>]
[<TestCase("water", "healer", 0)>]
[<TestCase("fire", "defender", 20)>]
let reyUltimateRevivalBlockStaysOnTheMatchingDamageRequest affinity battleType targetHp =
    let result = load "rey" $"""
      {fixture}
      (unit survivor (element {affinity}) (battle_type {battleType}) (stats (speed 1) (max_hp 100))
        (passive (trigger rise death any 1 (target owner) (kind death_reaction) (eligibility dead false false true)
          (targets (life self dead) (revive 20))))
        (skill wait (input_targets none)))
      (scenario (seed 23) (max_turns 1)
        (fighter a rey blue (growth 3) (gauge 100) (critical_rate 0%%) (attack 300))
        (fighter x survivor red) (fighter y dummy red)
        (act a faster-than-bullets x))"""
    eq targetHp result.State.Units["x"].Hp
    eq 10000 result.State.Units["y"].Hp
    check "a" "faster-than-bullets" 0 false (set ["x"]) 0 result.Events
    let prohibited = result.Events |> List.exists (function RevivalProhibited c when c.TargetId = "x" -> true | _ -> false)
    eq (targetHp = 0) prohibited

[<Test>]
let reyThirdBurstPiercesOnlyQualifyingFoesAndNotTwiceWhenBothMatch () =
    let result = load "rey" $"""
      {fixture}
      (unit ordinary (stats (speed 1) (max_hp 10000) (defense 900))
        (battle_type defender) (skill wait (input_targets none)))
      (unit healer (stats (speed 1) (max_hp 10000) (defense 900))
        (battle_type healer) (skill wait (input_targets none)))
      (scenario (seed 23) (max_turns 1)
        (fighter a rey blue (growth 5) (element light) (gauge 100) (critical_rate 0%%) (attack 100) (ap 160)
          (equipment (talisman-mages-charm (stars 6))))
        (fighter n ordinary red (element fire) (weakness_gauge 10))
        (fighter w ordinary red (element water) (weakness_gauge 10))
        (fighter h healer red (element fire) (weakness_gauge 10))
        (fighter b healer red (element water) (weakness_gauge 10))
        (act a pulse-release (burst 3)))"""
    check "a" "pulse-release" 3 true (set ["n"; "w"; "h"; "b"]) 30 result.Events
    let hp id = result.State.Units[id].Hp
    for id in ["w"; "h"; "b"] do
        eq (hp "w") (hp id)
        Assert.That(hp id, Is.LessThan(hp "n"))
    eq 30 result.State.Units["a"].ActionPoints
    for id in ["n"; "w"; "h"; "b"] do eq 8 result.State.Units[id].WeaknessGauge.Value.Current

let private quantitative atk factor defense pierce rate =
    QuantifiedDamage.calculate
        { AttackStat = bigint (atk: int); SkillFactor = bigint (factor: int); HitFactor = 1000I
          Defense = bigint (defense: int); PiercePowerRate = bigint (pierce: int); FlatPiercePower = 0I
          DamageRate = bigint (rate: int); ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }

let private requestedDamage (events: BattleEvent list) =
    events |> List.choose (function AttackHit hit -> Some (hit.TargetId, hit.Result.Context.Requested) | _ -> None)
           |> Map.ofList

[<Test>]
let gnosisDomineUltimateUsesPercentagePenetrationNotThreeHundredDefensePoints () =
    let result = load "gnosis-domine" $"""
      {fixture}
      (scenario (seed 19) (max_turns 1)
        (fighter a gnosis-domine blue (growth 3) (element light) (gauge 100)
          (defense 1000) (critical_rate 0%%) (damage_increase 0%%))
        (fighter x dummy red (defense 1800) (weakness_gauge 10))
        (act a return-to-origin))"""
    let attack = (requestedDamage result.Events)["x"]
    eq (quantitative 1300 1930 1800 300 1000) (bigint attack)
    eq (10000 - attack - 200) result.State.Units["x"].Hp
    eq 8 result.State.Units["x"].WeaknessGauge.Value.Current

[<Test>]
let iotaOneAreaAttackPiercesThirtyOrOneHundredPercentByTarget () =
    let result = load "monad-iota" $"""
      {fixture}
      (unit foe (stats (speed 1) (max_hp 10000) (defense 1800))
        (innate_immunity outerplane-defense-down) (skill wait (input_targets none)))
      (unit boss (stats (speed 1) (max_hp 10000) (defense 1800))
        (combat_tags boss) (innate_immunity outerplane-defense-down) (skill wait (input_targets none)))
      (scenario (seed 19) (max_turns 1)
        (fighter a monad-iota blue (growth 6) (element light) (gauge 100)
          (attack 100) (critical_rate 0%%) (damage_increase 0%%))
        (fighter x foe red (weakness_gauge 10)) (fighter y boss red (weakness_gauge 10))
        (act a code-ra))"""
    eq (10000 - int (quantitative 100 1466 1800 300 1000)) result.State.Units["x"].Hp
    eq (10000 - int (quantitative 100 1466 1800 1000 1000)) result.State.Units["y"].Hp
    for id in ["x"; "y"] do eq 8 result.State.Units[id].WeaknessGauge.Value.Current

[<TestCase(false, 1800, 30)>]
[<TestCase(true, 1800, 60)>]
[<TestCase(true, 2400, 30)>]
let anarkyThirdBurstAddsConditionalEquipmentPenetrationWithoutReplacingBurst equipped targetDefense percent =
    let gear = if equipped then "(equipment anarky-ee-plus10)" else ""
    let result = load "anarky" $"""
      {fixture}
      (scenario (seed 19) (max_turns 1)
        (fighter a anarky blue (growth 5) (gauge 100) (defense 2000)
          (critical_rate 0%%) (damage_increase 0%%) (ap 140) {gear})
        (fighter x dummy red (defense {targetDefense}))
        (act a freedom-of-expression (burst 3) x))"""
    eq (10000 - int (quantitative 2600 1660 targetDefense (percent*10) 1800)) result.State.Units["x"].Hp
    eq 0 result.State.Units["a"].ActionPoints

[<Test>]
let analysisPreservesActualLilyAreaAndMageResourceResult () =
    let scenario = compile "lily" $"""
      {fixture}
      (scenario (seed 17) (max_turns 1)
        (fighter a lily blue (growth 3) (gauge 100) (critical_rate 0%%)
          (equipment (talisman-mages-charm (stars 6))))
        (fighter x dummy red (weakness_gauge 10)))"""
    let ap (state: BattleState) = state.Units["a"].ActionPoints
    let limits = { MaxDepth = 1; MaxNodes = None }
    let choice = ActionPolicy.Fixed { SkillId = "bear-hunt"; BurstLevel = 0; Targets = [] }
    let policies = [{ Scope = PolicyScope.Actor "a"; Policy = choice }]
    let settings = { SearchSettings.Default with Policies = policies }
    let goal =
        { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun view -> ap view.State = 30) }
    let metric (view: EvaluationContext) = decimal (ap view.State)
    let objective = { Metric = metric; Direction = OptimizationDirection.Maximize }
    let search = Scenario.prepare scenario |> ok |> SearchStart.Simulation |> Search.runWith settings limits |> ok
    eq [30] (search.Paths |> List.map (fun path -> ap path.FinalState))
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.Equipment "talisman-mages-charm"; Values = InputValues.Discrete [0m;1m] }]
          MaxCombinations = None; Limits = limits; Window = None; Constraints = []; Goal = Some goal; Objective = objective }
    eq [Verdict.No; Verdict.Yes] ((Sweep.runWith policies sweep scenario |> ok).Combinations |> List.map (fun row -> (row.Evaluation |> ok).Exists))
    let seeded =
        { Seeds = SeedSet.Explicit [17UL;29UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = policies
          Window = None; Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    eq (Some 1.0) (SeedAnalysis.run seeded scenario |> ok).All.Value
    let exact =
        { Settings = settings; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = metric; RetainLeaves = false }
    eq [(30m, Rational.ofInt 1)] (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution
