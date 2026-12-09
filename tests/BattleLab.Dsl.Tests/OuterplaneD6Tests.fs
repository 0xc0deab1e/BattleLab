module BattleLab.Dsl.OuterplaneD6Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private repo = Path.Combine(__SOURCE_DIRECTORY__, "../..")
let private pack = Path.Combine(repo, "content/packs/outerplane")
let private load folder name = let path = Path.Combine(pack, folder, name + ".battle") in path, File.ReadAllText path
let private closer = "outerplane-pve-chain-open"
let private statusDocs =
    lazy (Directory.GetFiles(Path.Combine(pack,"statuses"), "*.battle")
          |> Array.sort |> Array.map (fun path -> path, File.ReadAllText path) |> Array.toList)
let private compose units gear resources source =
    [ yield load "rules" closer
      if resources then
        yield load "rules" "class-ap-gv1.11.801"
        yield load "rules" "pve-observed-cp-gv1.11.801"
      for unit in units do yield load "units" unit
      for equipment in gear do yield load "equipment" equipment
      yield! statusDocs.Value
      yield "d6-test.battle", source ]
    |> Dsl.loadMany |> ok

let private d2units = ["maxwell";"rey";"demiurge-delta";"noa"]
let private d6units = ["maxwell";"mystic-sage-ame";"beth";"kanon"]
let private finish events =
    events |> List.choose (function ChainFinished c -> Some c | _ -> None) |> List.exactlyOne
let private ownAp id (state: BattleState) = state.Units[id].ActionPoints
let private wg id (state: BattleState) = state.Units[id].WeaknessGauge.Value.Current
let private cp (state: BattleState) = state.TeamChainPoints |> Map.tryFind "blue" |> Option.defaultValue 0
let private d2targets = """
(unit target (element earth) (stats (speed 10) (max_hp 90000)) (skill wait (input_targets none)))
"""
let private d2route = """
(scenario (seed 51) (max_turns 1)
 (team_cp blue 50)
 (enable_chain outerplane-pve-chain-open (openers m) (members m r d n))
 (fighter m maxwell blue (growth 3) (gauge 100))
 (fighter r rey blue (growth 4) (levels (chain-strike 2)))
 (fighter d demiurge-delta blue (growth 3))
 (fighter n noa blue (growth 3))
 (fighter x target red (weakness_gauge 30))
 (fighter y target red (weakness_gauge 30))
 (act m outerplane-pve-chain-open r m d n))
"""
let private completionStatus = Set.ofList ["beth-chain-starter-penetration";"outerplane-chain-defense-rate-50"]

[<TestCase(false)>]
[<TestCase(true)>]
let sharedOpenerMatchesLegacyFourUnitCompositionAndAssembledInput assembled =
    let testSource = if assembled then d2route.Replace("(growth 3) (gauge 100)", "(growth 3) (stat_source assembled) (speed 124) (max_hp 4396) (attack 1134) (defense 275) (effectiveness 140) (resilience 100) (critical_rate 5%) (critical_damage 150%) (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%) (gauge 100)") else d2route
    let result = compose d2units [] false (d2targets+testSource) |> Scenario.run |> ok
    let chain = finish result.Events
    eq true chain.Opener.IsChainOpener
    eq false chain.Opener.IsArea
    eq "m" chain.Opener.Action.ActorId
    eq ["r";"m";"d";"n"] (chain.Participants |> List.map (fun p -> p.ReservedAction.ActorId))
    eq true (chain.Participants |> List.forall (fun p -> p.Executed))
    eq [(50,0);(0,25)] (result.Events |> List.choose (function ChainPointsChanged("blue",a,b) -> Some(a,b) | _ -> None))
    eq [16;16] (["x";"y"] |> List.map (fun id -> wg id result.State))
    eq [25;25] (["m";"d"] |> List.map (fun id -> ownAp id result.State))
    eq 1L result.State.TurnsConsumed

let private decision source =
    let start = compose d2units [] false (d2targets+source) |> Scenario.prepare |> ok
    match Scenario.advanceUntilInput start |> ok |> fst with
    | InputRequired choice -> choice
    | _ -> failwith "Expected action choice."
let private canOpen source =
    let allowed = Battle.enumerateChoices (decision source).Action |> Seq.toList
    eq false (allowed |> List.exists (fun row -> row.SkillId="chain-strike"))
    allowed |> List.exists (fun row -> row.SkillId=closer)

[<TestCase("off",false)>]
[<TestCase("on",true)>]
[<TestCase("dead",false)>]
[<TestCase("disabled",false)>]
[<TestCase("short",false)>]
[<TestCase("cp",false)>]
let onlyExplicitEligiblePartyCanOpen variant expected =
    let flag = if variant="off" then "" else "(enable_chain outerplane-pve-chain-open (openers m) (members m r d n))"
    let extra = if variant="short" then "(fighter n noa red)" else "(fighter n noa blue)"
    let disabledFixture = """
(status cannot-move (blocks_action true))
(rule forced (scope unit)
 (passive (trigger entry entered_battle owner 1 (targets self (apply cannot-move)))))
"""
    let deadFixture = """
(rule forced (scope unit)
 (passive (trigger entry entered_battle owner 1
   (targets self (profile_damage additional false false true (stat target max_hp))))))
"""
    let control = match variant with "disabled" -> disabledFixture | "dead" -> deadFixture | _ -> ""
    let noAction = if variant="disabled" || variant="dead" then "(enable_rule forced (team blue) (except m r d))" else ""
    let startCp = if variant="cp" then 49 else 50
    let source = $"""
{control}
(scenario (seed 19) (max_turns 1) (team_cp blue {startCp})
  {flag} {noAction}
  (fighter m maxwell blue (gauge 100))
  (fighter r rey blue)
  (fighter d demiurge-delta blue)
  {extra}
  (fighter x target red))
"""
    eq expected (canOpen source)

[<TestCase(false)>]
[<TestCase(true)>]
let wholeChainExpiresBeforeMandalaWithD5AndSagesCharm gearOn =
    let source = File.ReadAllText(Path.Combine(repo,"examples/recipes/outerplane-chain-d6.battle"))
    let equipped = if gearOn then source else source.Replace(" (equipment (talisman-sages-charm (stars 6) (enhancement 10)))", "")
    let result = compose d6units (if gearOn then ["talisman-sages-charm"] else []) true equipped |> Scenario.run |> ok
    let traces = result.Events |> List.choose (function SkillUsed t -> Some t | _ -> None)
    eq ["time-of-enlightenment";closer;"chain-strike";"chain-strike";"chain-strike";"chain-strike";"repent"]
        (traces |> List.map (fun t -> t.Action.Choice.SkillId))
    let chain = finish result.Events
    eq ["r";"a";"m";"k"] (chain.Participants |> List.map (fun p -> p.ReservedAction.ActorId))
    let important =
        result.Events |> List.choose (function
           | ActionFinished a when a.Kind=ChainMember -> Some a.ActorId
           | StatusRemoved(_,id,_,EndCondition) when Set.contains id completionStatus -> Some "removed"
           | ChainFinished _ -> Some "finished"
           | SkillUsed t when t.Action.Choice.SkillId="repent" -> Some "mandala"
           | _ -> None)
    eq (["r";"a";"m";"k"] @ List.replicate 5 "removed" @ ["finished";"mandala"]) important
    eq [(50,0)] (result.Events |> List.choose (function ChainPointsChanged("blue",a,b) -> Some(a,b) | _ -> None))
    eq 2L result.State.TurnsConsumed
    eq [20;30;0;25] (["a";"m";"r";"k"] |> List.map (fun id -> ownAp id result.State))
    eq [21;21] (["x";"y"] |> List.map (fun id -> wg id result.State))

[<Test>]
let observedCpRuleCreditsOnlyTheTwoNaturalTurnsNotChainMembers () =
    let source = File.ReadAllText(Path.Combine(repo,"examples/recipes/outerplane-chain-d6.battle"))
    let enabled = source.Replace("(team_cp blue 50)",
        "(team_cp blue 50) (enable_rule outerplane-pve-observed-isolated-color-cp (team blue))")
    let result = compose d6units ["talisman-sages-charm"] true enabled |> Scenario.run |> ok
    // All four have distinct colors; Ame and Maxwell take natural turns, not all four ChainMembers.
    eq [(50,54);(54,58);(58,8)] (result.Events |> List.choose (function
        | ChainPointsChanged("blue",a,b) -> Some(a,b) | _ -> None))
    eq 8 (cp result.State)
    eq 4 ((finish result.Events).Participants |> List.filter _.Executed |> List.length)

[<Test>]
let lastEnemyDeathStopsRemainingParticipantsAndStillEmitsCompletion () =
    let source = d2route.Replace("(fighter y target red (weakness_gauge 30))","")
                           .Replace("(fighter x target red (weakness_gauge 30))","(fighter x target red (hp 1) (weakness_gauge 30))")
    let result = compose d2units [] false (d2targets+source) |> Scenario.run |> ok
    eq 0 result.State.Units["x"].Hp
    let chain = finish result.Events
    eq [true;false;false;false] (chain.Participants |> List.map _.Executed)
    eq 0 (cp result.State)

[<Test>]
let commonStarterAndWholeChainAreAvailableAcrossAnalysisModes () =
    let source = """
(unit analysis-target
 (stats (speed 1) (max_hp 10000) (defense 1000)) (element earth) (skill wait (input_targets none)))
(scenario (seed 19) (max_turns 1) (team_cp blue 50)
 (enable_chain outerplane-pve-chain-open (openers m) (members m r l b))
 (fighter m maxwell blue (gauge 100) (growth 3))
 (fighter l lisha blue (growth 3))
 (fighter r rey blue (attack 1000) (damage_increase 0%) (penetration 0%) (growth 3))
 (fighter b beth blue (growth 3))
 (fighter x analysis-target red (weakness_gauge 30)))
"""
    let scenario = compose ["maxwell";"lisha";"rey";"beth"] [] false source
    let hp (state: BattleState) = state.Units["x"].Hp
    let rolesClear (state: BattleState) =
        ["m";"l";"r";"b"] |> List.forall (fun id -> not (state.Units[id].Statuses.ContainsKey "lisha-chain-starter-attack"))
    let limits = { MaxDepth=1; MaxNodes=None }
    let picked = { SkillId=closer; BurstLevel=0; Targets=["l";"r";"m";"b"] }
    let policies = [{ Scope=PolicyScope.Actor "m"; Policy=ActionPolicy.Fixed picked }]
    let settings = { SearchSettings.Default with Policies=policies }
    let goal = { Scope=EvaluationScope.Final; InWindow=(fun _ -> true); Predicate=(fun view -> cp view.State=0 && wg "x" view.State=18 && hp view.State=9350 && rolesClear view.State) }
    let metric (view: EvaluationContext) = decimal (hp view.State)
    let objective = { Metric=metric; Direction=OptimizationDirection.Minimize }
    let search = Scenario.prepare scenario |> ok |> SearchStart.Simulation |> Search.runWith settings limits |> ok
    eq [(0,18,9350,true)] (search.Paths |> List.map (fun row -> cp row.FinalState, wg "x" row.FinalState, hp row.FinalState, rolesClear row.FinalState))
    let sweep =
        { Variables=[{ ActorId="m"; Field=InputField.Stat SpeedStat; Values=InputValues.Discrete [180m;181m] }]
          MaxCombinations=None; Limits=limits; Window=None; Constraints=[]; Goal=Some goal; Objective=objective }
    eq [Verdict.Yes;Verdict.Yes] ((Sweep.runWith policies sweep scenario |> ok).Combinations |> List.map (fun row -> (row.Evaluation |> ok).Exists))
    let seeded = { Seeds=SeedSet.Explicit [17UL;29UL]; MaxSeeds=None; Mode=SeedMode.Paths; Policies=policies
                   Window=None; Limits=limits; Goal=goal; Constraints=[]; Objective=objective; Quantiles=[] }
    eq (Some 1.0) (SeedAnalysis.run seeded scenario |> ok).All.Value
    let exact =
        { Settings=settings; Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits=limits
          Budget={ MaxAttempts=None; MaxSplits=None }; Goal=goal; Constraints=[]; Metric=metric; RetainLeaves=false }
    eq [(9350m,Rational.ofInt 1)] (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution
