module BattleLab.Dsl.SharedEquipmentTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private gear = """
(status ward (category buff))
(equipment seal
  (display_name Synthetic Seal)
  (passive (trigger open entered_battle owner 1 (targets self (ap 20))))
  (passive (equipment seal (stars 6) (enhancement 10))
    (trigger open entered_battle owner 1 (targets self (ap 30))))
  (passive (equipment seal (stars 6) (enhancement 10))
    (trigger veteran entered_battle owner 1 (each self (cp 2) (apply ward))))
  (passive (trigger impact attack_hit owner (per_battle 1)
    (when (not (event_action_kind assist))) (targets self (ap 5))))
  (wg_bonus hit (if (action_kind assist) 0 1))
  (wg_bonus hit (equipment seal (stars 6) (enhancement 10)) (if (action_kind assist) 0 2)))
(equipment badge
  (passive (trigger open entered_battle owner 1 (targets self (ap 3))))
  (wg_bonus hit (if (action_kind assist) 0 1)))
"""

let private units = """
(unit lead (stats (speed 120) (max_hp 100) (attack 10))
  (equipment_max_hp seal 20%)
  (passive (trigger open entered_battle owner 1 (targets self (ap 1))))
  (passive (trigger impact attack_hit owner (per_action 1) (targets self (ap 1))))
  (skill area (input_targets enemies 1) (damage_policy area allow_revival)
    (effect hit (targets enemies (integer_damage 1000 normal (hit 500 2 reuse))))
    (effect wg (targets (contacts action) (wg_damage 2)))
    (effect request (targets other_allies (assist)))))
(unit helper (stats (speed 70) (max_hp 100))
  (skill basic (slot 1) (input_targets enemies 1)
    (effect hit (each chosen (damage 2) (wg_damage 2)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
"""

let private ap id (state: BattleState) = state.Units[id].ActionPoints
let private cp (state: BattleState) = Map.tryFind "blue" state.TeamChainPoints |> Option.defaultValue 0
let private wg id (state: BattleState) = state.Units[id].WeaknessGauge.Value.Current
let private scenarioWith gearFields =
    let text = $"""
    (scenario (seed 12) (max_turns 2)
      (fighter a lead blue (gauge 101) {gearFields}) (fighter h helper blue (gauge 100) (equipment seal))
      (fighter x dummy red (weakness_gauge 20)) (fighter y dummy red (weakness_gauge 20))
      (act a area x) (act h basic x))
    """
    Dsl.loadMany ["gear.battle", gear; "units.battle", units; "scenario.battle", text] |> ok

let private ranked = "(equipment seal (seal (stars 6) (enhancement 10)) badge)"

[<Test>]
let sharedGearReplacesItsOwnTiersAndKeepsOwnersAndOtherSourcesIndependent () =
    let scenario = scenarioWith ranked
    let initial = Scenario.prepare scenario |> ok
    eq (34, 20, 2) (ap "a" initial.State, ap "h" initial.State, cp initial.State)
    eq true (initial.State.Units["a"].Statuses.ContainsKey "ward")
    eq false (initial.State.Units["h"].Statuses.ContainsKey "ward")
    let result = Scenario.run scenario |> ok
    eq (40, 25, 2) (ap "a" result.State, ap "h" result.State, cp result.State)
    eq (10, 15) (wg "x" result.State, wg "y" result.State)
    let procs =
        result.Events |> List.choose (function
            | EffectActivated trace -> trace.TriggerId |> Option.map (fun id -> trace.Action.ActorId, id)
            | _ -> None)
    eq 1 (procs |> List.filter ((=) ("a", "equipment/seal/impact")) |> List.length)
    eq 1 (procs |> List.filter ((=) ("h", "equipment/seal/impact")) |> List.length)
    eq ["open"; "equipment/badge/open"; "equipment/seal/open"; "equipment/seal/veteran"]
       (procs |> List.filter (fst >> (=) "a") |> List.map snd |> List.take 4)

[<TestCase("", 1, 0, 100, 18)>]
[<TestCase("(equipment (seal (stars 5) (enhancement 10)))", 21, 0, 120, 17)>]
[<TestCase("(equipment (seal (stars 6) (enhancement 9)))", 21, 0, 120, 17)>]
let absentOrUnderRankGearDoesNotActivateHigherTiers fields initialAp initialCp hp yWg =
    let scenario = scenarioWith fields
    let initial = Scenario.prepare scenario |> ok
    eq (initialAp, initialCp, hp) (ap "a" initial.State, cp initial.State, initial.State.Units["a"].MaxHp)
    let final = Scenario.run scenario |> ok
    eq yWg (wg "y" final.State)

[<Test>]
let catalogIncludesStandaloneEquipmentAndItsDependencies () =
    let catalog = Dsl.loadCatalog ["gear.battle", gear; "units.battle", units] |> ok
    eq ["badge"; "seal"] (catalog.Equipment |> List.map (fst >> _.Id))
    let seal, pos = List.last catalog.Equipment
    eq (Some "Synthetic Seal", "gear.battle") (seal.DisplayName, pos.StreamName)
    eq 4 seal.Contribution.Passives.Length
    eq 2 seal.Contribution.WeaknessBonuses.Length
    eq true (catalog.Statuses |> List.exists (fun (item, _) -> item.Policy.Id = "ward"))

[<TestCase("(equipment seal)")>]
[<TestCase("(equipment extra (passive (trigger same entered_battle owner 1 (targets self (ap 1)))) (passive (trigger same entered_battle owner 1 (targets self (ap 2)))))")>]
[<TestCase("(equipment extra (wg_bonus same 1) (wg_bonus same 2))")>]
let duplicateDefinitionsAndDuplicateEffectDeclarationsAreRejected duplicate =
    eq true (Dsl.loadCatalog ["base.battle", gear; "duplicate.battle", duplicate] |> Result.isError)

[<Test>]
let aUnitCannotSilentlyReplaceAnAlreadyQualifiedEquipmentTrigger () =
    let source = units.Replace("(trigger open entered_battle", "(trigger equipment/seal/open entered_battle")
    let text = "(scenario (seed 9) (max_turns 0) (fighter a lead blue (equipment seal)) (fighter b dummy red))"
    match Dsl.loadMany ["gear.battle", gear; "units.battle", source; "scenario.battle", text] with
    | Error diagnostic -> eq "Duplicate configured trigger ID" diagnostic.Message
    | Ok _ -> Assert.Fail("Qualified trigger ID collision accepted")

[<Test>]
let searchSeedAndExactUseTheSameCompositionAndSweepCanUnequipSharedGear () =
    let scenario = scenarioWith ranked
    let limits = { MaxDepth = 2; MaxNodes = None }
    let policies =
        [ { Scope = PolicyScope.Actor "a"; Policy = ActionPolicy.Fixed { SkillId = "area"; BurstLevel = 0; Targets = ["x"] } }
          { Scope = PolicyScope.Actor "h"; Policy = ActionPolicy.Fixed { SkillId = "basic"; BurstLevel = 0; Targets = ["x"] } } ]
    let settings = { SearchSettings.Default with Policies = policies }
    let goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = fun context -> ap "a" context.State = 40 }
    let metric (context: EvaluationContext) = decimal (wg "y" context.State)
    let objective = { Metric = metric; Direction = OptimizationDirection.Minimize }
    let initial = Scenario.prepare scenario |> ok
    let search = Analysis.findUsing settings true goal limits (SearchStart.Simulation initial) |> ok
    eq 1 search.MatchCount
    eq (Scenario.run scenario |> ok).Events search.FirstFound.Value.At.Events
    let sweep =
        { Variables = [{ ActorId = "a"; Field = InputField.Equipment "seal"; Values = InputValues.Discrete [0m; 1m] }]
          MaxCombinations = None; Limits = limits; Window = None; Goal = Some goal; Constraints = []; Objective = objective }
    let report = Sweep.runWith settings.Policies sweep scenario |> ok
    eq [Verdict.No, 17m; Verdict.Yes, 15m] (report.Combinations |> List.map (fun row ->
        let value = row.Evaluation |> ok
        value.Exists, value.Minimum.Value.Value))
    let seeds =
        { Seeds = SeedSet.Explicit [12UL]; MaxSeeds = None; Mode = SeedMode.Paths; Policies = settings.Policies
          Window = None; Limits = limits; Goal = goal; Constraints = []; Objective = objective; Quantiles = [] }
    let seed = (SeedAnalysis.run seeds scenario |> ok).Samples.Head.Evaluation |> ok
    eq Verdict.Yes seed.All
    let exact =
        { Settings = settings; Mode = ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits = limits
          Budget = { MaxAttempts = None; MaxSplits = None }; Goal = goal; Constraints = []; Metric = metric; RetainLeaves = false }
    let exactResult = ExactAnalysis.run exact scenario |> ok
    eq [(15m, Rational.ofInt 1)] exactResult.Summary.Value.Distribution
