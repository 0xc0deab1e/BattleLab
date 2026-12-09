module BattleLab.Dsl.SearchTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private synthetic = """
(unit blue (stats (speed 100) (max_hp 100))
 (skill wait (input_targets none))
 (skill attack (input_targets enemies 2)
  (effect hit (each chosen (chance 50% (damage 10) (damage 1))))))
(unit red (stats (speed 1) (max_hp 100))
 (skill wait (input_targets none))
 (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 4)))))
(scenario (seed 0) (max_turns 5)
 (fighter a blue blue (gauge 101))
 (fighter b red red (gauge 100))
 (fighter c red red))
"""

let private search depth cap scenario =
    let initial = Scenario.prepare scenario |> ok
    Search.run { MaxDepth = depth; MaxNodes = cap } initial |> ok

let private route (path: SearchPath) =
    path.Actions |> List.map (fun step -> step.ActorId, step.Choice)

let private choice skill targets = { SkillId = skill; BurstLevel = 0; Targets = targets }

let private replay scenario path =
    let explicitRun = Scenario.run { scenario with MaxTurns = path.ChoicesConsumed; Actions = route path } |> ok
    eq explicitRun.State path.FinalState
    explicitRun.Events

[<Test>]
let orderedTargetsAndBothTeamsAreExhaustiveAndReplayExactly () =
    let scenario = load synthetic |> ok
    let report = search 2 None scenario
    let expected =
        [ for first in [choice "attack" ["b"; "c"]; choice "attack" ["c"; "b"]; choice "wait" []] do
            for second in [choice "strike" ["a"]; choice "wait" []] do
                yield ["a", first; "b", second] ]
    eq expected (report.Paths |> List.map route)
    eq 10L report.VisitedNodes
    eq 6 report.CompletedPaths
    eq 2 report.MaxDepthReached
    eq false report.NodeLimitReached
    for path in report.Paths do
        eq PathEnd.DepthLimit path.End
        eq 2 path.ChoicesConsumed
        replay scenario path |> ignore
    let forward, reverse = report.Paths[0].FinalState, report.Paths[2].FinalState
    eq forward.Units["b"].Hp reverse.Units["c"].Hp
    eq forward.Units["c"].Hp reverse.Units["b"].Hp
    eq true (forward.Units["b"].Hp <> reverse.Units["b"].Hp)
    eq report.Paths (search 2 None scenario).Paths

[<Test>]
let nodeLimitIsIncompleteOnlyWhenChoicesRemain () =
    let scenario = load synthetic |> ok
    let full = search 2 (Some 10) scenario
    let cut = search 2 (Some 4) scenario
    eq false full.NodeLimitReached
    eq true cut.NodeLimitReached
    eq 4L cut.VisitedNodes
    eq full.Paths[..1] cut.Paths
    let root = search 0 (Some 1) scenario
    eq 1L root.VisitedNodes
    eq false root.NodeLimitReached
    eq PathEnd.DepthLimit root.Paths.Head.End
    eq (Scenario.prepare scenario |> ok).State root.Paths.Head.FinalState

[<Test>]
let unrestrictedInputEnumeratesEmptyAndOrderedSelections () =
    let scenario = load (synthetic.Replace("(input_targets enemies 2)", "")) |> ok
    let report = search 1 None scenario
    let choices = report.Paths |> List.map (fun path -> path.Actions.Head.Choice)
    let attack = choices |> List.filter (fun next -> next.SkillId = "attack")
    eq [1; 3; 6; 6] ([0..3] |> List.map (fun length -> attack |> List.filter (fun next -> next.Targets.Length = length) |> List.length))

[<Test>]
let terminalBattleAndScenarioTurnLimitAreReportedSeparately () =
    let scenario = load (synthetic.Replace("(max_turns 5)", "(max_turns 2)").Replace("(damage 10)", "(damage 200)").Replace("(damage 1)", "(damage 200)")) |> ok
    let report = search 9 None scenario
    eq 6L report.VisitedNodes
    eq 4 report.CompletedPaths
    let winners =
        report.Paths |> List.filter (fun path -> match path.End with PathEnd.BattleFinished _ -> true | _ -> false)
    eq [1; 1] (winners |> List.map _.ChoicesConsumed)
    eq 2 (report.Paths |> List.filter (fun path -> path.End = PathEnd.ScenarioTurnLimit) |> List.length)

[<Test>]
let automaticSkippedTurnsDoNotConsumeChoiceDepth () =
    let scenario =
        synthetic.ReplaceLineEndings("\n").Replace("(unit blue", "(status skip (blocks_action true))\n(unit blue")
                 .Replace("(skill wait (input_targets none))\n (skill attack",
                          "(passive (trigger entry entered_battle owner 1 (targets self (apply skip))))\n (skill wait (input_targets none))\n (skill attack")
                 .Replace("(max_turns 5)", "(max_turns 2)")
        |> load |> ok
    let report = search 3 None scenario
    eq 3L report.VisitedNodes
    eq 2 report.CompletedPaths
    for path in report.Paths do
        eq 1 path.ChoicesConsumed
        eq "b" path.Actions.Head.ActorId
        eq 2L path.FinalState.TurnsConsumed
        eq PathEnd.ScenarioTurnLimit path.End
        let replayed = Scenario.run { scenario with Actions = route path } |> ok
        eq replayed.State path.FinalState

[<Test>]
let registeredAmeAndLunaPreserveDynamicTargetsBurstExtraTurnsAndAutomaticRepent () =
    let packs = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs")
    let outer dir = Path.Combine(packs, "outerplane", dir)
    let files =
        [ yield! Directory.GetFiles(outer "statuses", "*.battle")
          yield Path.Combine(outer "units", "demiurge-luna.battle")
          yield Path.Combine(outer "units", "mystic-sage-ame.battle")
          yield Path.Combine(packs, "synthetic/units/reserve.battle") ]
    let source = File.ReadAllText(Path.Combine(outer "scenarios", "ame-luna-order.battle"))
    let scenario = BattleLab.Dsl.ChainPackFixtures.load ((files |> List.map (fun file -> file, File.ReadAllText file)) @ ["joint.battle", source]) |> ok
    let report = search 3 None scenario
    let afterShift =
        report.Paths |> List.filter (fun path ->
            match route path with
            | [("ame", first); ("luna", second); ("luna", _)] ->
                first.SkillId = "time-of-enlightenment" && second.SkillId = "abraxas"
            | _ -> false)
    let polar = afterShift |> List.find (fun path -> path.Actions[2].Choice = choice "moonlight-heralding-dawn" [])
    let burst = afterShift |> List.find (fun path -> path.Actions[2].Choice = { choice "heavens-fall" [] with BurstLevel = 3 })
    let events = replay scenario polar
    replay scenario burst |> ignore
    eq 3 polar.ChoicesConsumed
    eq true (events |> List.exists (function SkillUsed trace -> trace.Action.Kind = Reaction && trace.Action.Choice.SkillId = "repent" | _ -> false))
    eq true (report.Paths |> List.exists (fun path ->
        match route path with
        | ("ame", first) :: ("luna", second) :: _ ->
            first.SkillId = "time-of-enlightenment" && second = choice "moonlight-heralding-dawn" ["foe"]
        | _ -> false))
