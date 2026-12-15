#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"
#r "BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine
open BattleLab.Runtime

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let check test message = if not test then failwith message
let options = JsonSerializerOptions(WriteIndented = true)
let measure run =
    for _ in 1..3 do run () |> GC.KeepAlive
    let beforeGc = Array.init 3 GC.CollectionCount
    let samples =
        [| for _ in 1..7 do
               let before = GC.GetAllocatedBytesForCurrentThread()
               let start = Stopwatch.GetTimestamp()
               let value = run ()
               let ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
               GC.KeepAlive value
               yield ms, GC.GetAllocatedBytesForCurrentThread() - before |]
    {| Ms = samples |> Array.map fst |> Array.sort; Bytes = samples |> Array.map snd |> Array.sort
       Collections = beforeGc |> Array.mapi (fun generation before -> GC.CollectionCount generation - before) |}

let r4 =
    File.ReadAllText(Path.Combine(__SOURCE_DIRECTORY__, "../examples/analysis/expectiminimax-pvp.battle"))
let targets count =
    let foes = [ for i in 1..count -> $"(fighter b{i} dummy red)" ] |> String.concat " "
    $"""(unit probe (stats (speed 100) (max_hp 100)) (skill hit (input_targets enemies 1)
           (effect damage (targets chosen (damage 1)))))
(unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 77) (max_turns 1) (fighter a probe blue (gauge 100)) {foes})"""

let asActions (path: SearchPath) = path.Actions |> List.map (fun (action: SearchAction) -> action.ActorId, action.Choice)
let goal (result: ScenarioResult) = result.State.Units["a"].ActionPoints, DamageCoverage.ofEvents result.Events

let evaluate id depth take source choose =
    let scenario = Dsl.load "plans.battle" source |> ok
    let report = Search.run { MaxDepth = depth; MaxNodes = Some 1000 } (Scenario.prepare scenario |> ok) |> ok
    check report.IsComplete "Search did not generate the complete policy grid"
    let plans = report.Paths |> List.map asActions |> choose |> List.truncate take |> List.toArray
    check (plans.Length >= 2) "Expected multiple actual policies"
    let full () = plans |> Array.map (fun actions -> Scenario.runDetailed { scenario with Actions = actions })
    let batch () = Scenario.runPlans scenario plans
    let baseline, shared = full (), batch ()
    check (baseline = shared.Results) ("Path changed in " + id)
    check (Array.map (Result.map goal) baseline = Array.map (Result.map goal) shared.Results) "Objective changed"
    let badPlans = [| []; [("missing", snd plans[0].Head)]; plans[0] @ [plans[0].Head]; plans[0]; plans[0] |]
    let errors = badPlans |> Array.map (fun actions -> Scenario.runDetailed { scenario with Actions = actions })
    check ((Scenario.runPlans scenario badPlans).Results = errors) "An invalid plan affected another branch"
    let request =
        {| op = "batch_plans"; documents = [| {| file = "plans.battle"; source = source |} |]
           plans = plans |> Array.map (fun choices ->
               {| actions = choices |> List.map (fun (actor, action) ->
                   {| actorId = actor; skillId = action.SkillId; burstLevel = action.BurstLevel; targets = action.Targets |}) |}) |}
        |> JsonSerializer.SerializeToNode
    let runtime = RuntimeSession()
    let send (node: JsonNode) =
        let envelope = runtime.Handle(node.ToJsonString()) |> JsonNode.Parse
        check (envelope["ok"].GetValue<bool>()) (string envelope["error"])
        envelope["data"]
    let response = send request
    for i in 0 .. plans.Length - 1 do
        let actionLine (actor, action: ActionChoice) =
            let burst = if action.BurstLevel = 0 then "" else $" (burst {action.BurstLevel})"
            let suffix = String.concat " " action.Targets
            $"(act {actor} {action.SkillId}{burst} {suffix})"
        let text = source.TrimEnd()
        let withActions =
            text.Substring(0, text.Length - 1) + Environment.NewLine + String.concat " " (List.map actionLine plans[i]) + ")"
        let expected =
            {| op = "batch"; documents = [| {| file = "plans.battle"; source = withActions |} |] |}
            |> JsonSerializer.SerializeToNode |> send
        check (JsonNode.DeepEquals((response["results"][i])["data"], expected)) ("Runtime reply changed in " + id)
    let turns = baseline |> Array.sumBy (ok >> fun row -> row.Events |> List.sumBy (function TurnEnded _ -> 1 | _ -> 0))
    {| Id = id; SearchCandidates = report.Paths.Length; Candidates = plans.Length
       RegularTurns = turns; SharedTurns = shared.SettledTurns
       Submissions = shared.Submissions; ReusedSubmissions = shared.ReusedSubmissions
       SharedEvents = shared.GeneratedEvents
       RegularEvents = baseline |> Array.sumBy (ok >> fun row -> row.Events.Length)
       Reference = measure full; Shared = measure batch
       ResponseBytes = response.ToJsonString() |> Text.Encoding.UTF8.GetByteCount |},
       {| id = id; request = request |}

let commonFront plans =
    plans |> List.groupBy (List.truncate 3) |> List.maxBy (snd >> List.length) |> snd
let cases =
    [ evaluate "diverge-at-four" 4 8 (r4.Replace("(max_turns 2)", "(max_turns 4)")) commonFront
      evaluate "r4-depth-six" 6 32 (r4.Replace("(max_turns 2)", "(max_turns 6)")) id
      evaluate "different-targets" 1 7 (targets 7) id ]
let proc = Process.GetCurrentProcess()
printfn "%s" (JsonSerializer.Serialize(
    {| Framework = RuntimeInformation.FrameworkDescription; OS = RuntimeInformation.OSDescription
       PeakWorkingSet = proc.PeakWorkingSet64; Cases = cases |> List.map fst |}, options))
if fsi.CommandLineArgs.Length > 1 then File.WriteAllText(fsi.CommandLineArgs[1], JsonSerializer.Serialize(List.map snd cases, options))
