#r "BattleLab.Runtime.dll"

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Runtime

let str (key: string) (node: JsonNode) = node[key].GetValue<string>()
let nodes (node: JsonNode) = node.AsArray() :> seq<JsonNode>
let runtime = RuntimeSession()
let call request =
    let reply = runtime.Handle(JsonSerializer.Serialize request) |> JsonNode.Parse
    if not (reply["ok"].GetValue<bool>()) then failwithf "%O" reply["error"]
    reply["data"]

let replay filename source choose =
    let documents = [| {| file = filename; source = source |} |]
    let prepare = {| op = "prepare"; observe = true; documents = documents |}
    let frames = ResizeArray<JsonNode>()
    let actions = ResizeArray<obj>()
    let rec record (frame: JsonNode) =
        // Keep the complete public replay and omit only ephemeral handles.
        let snapshot = frame.DeepClone().AsObject()
        snapshot.Remove("simulationId") |> ignore
        snapshot.Remove("decisionId") |> ignore
        frames.Add snapshot
        match str "kind" frame with
        | "input_required" ->
            let decision = frame["decision"]
            let actor = str "actorId" decision
            let desired, burst = choose decision
            let option = decision["options"] |> nodes |> Seq.find (fun n -> str "skillId" n = desired && n["available"].GetValue<bool>() && n["burstLevel"].GetValue<int>() = burst)
            let targets = option["eligibleTargets"] |> nodes |> Seq.truncate (option["count"].GetValue<int>()) |> Seq.map _.GetValue<string>() |> Seq.toArray
            let decisionId = str "decisionId" frame
            let action = {| actorId = actor; skillId = desired; targets = targets; burstLevel = burst |}
            actions.Add action
            let next = call {| op = "submit"; observe = true; decisionId = decisionId
                               skillId = action.skillId; targets = action.targets; burstLevel = action.burstLevel |}
            call {| op = "release"; id = decisionId |} |> ignore
            record next
        | "prepared" | "turn_advanced" ->
            let simulationId = str "simulationId" frame
            let next = call {| op = "advance"; observe = true; simulationId = simulationId |}
            call {| op = "release"; id = simulationId |} |> ignore
            record next
        | "simulation_ended" | "turn_limit" ->
            call {| op = "release"; id = str "simulationId" frame |} |> ignore
            if str "kind" frame["outcome"] = "victory" then str "team" frame["outcome"] else ""
        | kind -> failwithf "Unknown frame %s" kind
    let initial = call prepare
    let finalTeam = record initial
    prepare, finalTeam, actions.ToArray(), frames.ToArray()

let battle skew id =
    let seed = uint64 id + 20261215UL
    let roster = if skew && id % 10 <> 0 then 0 else id % 3
    let policy = if (id / 3) % 2 = 0 then "strike" else "probe"
    let limit = 5 + id % 12
    let source =
        $"""(unit striker (stats (speed {80 + id % 41}) (attack {14 + id % 49}) (max_hp 90))
              (skill strike (input_targets enemies 1)
                (effect hit (chance 65%% (targets chosen (damage (stat actor attack))) (targets chosen (damage 6)))))
              (skill probe (input_targets enemies 1)
                (effect hit (each chosen (attack_contact) (damage 19)))))
            (unit guard (stats (speed 105) (max_hp 78))
              (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 23)))))
            (unit helper (stats (speed 61) (max_hp 60))
              (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 11)))))
            (scenario (seed {seed}) (max_turns {limit})
              (fighter a {if roster = 2 then "guard" else "striker"} blue)
              (fighter b guard red)
              {if roster = 1 then "(fighter h helper blue)" elif roster = 2 then "(fighter h helper red)" else ""})"""
    let choose decision =
        (if str "actorId" decision = "a" && roster <> 2 then policy else "strike"), 0
    let prepare, finalTeam, actions, frames = replay "db01.battle" source choose
    {| id = id; seed = string seed; roster = roster; policy = policy; input = prepare
       engine = runtime.EngineVersion; content = "db01-synthetic-v1"; won = finalTeam = "blue"
       actions = actions; frames = frames |}

let facts (id: int) (won: bool) (frames: JsonNode array) =
    let events = frames |> Seq.collect (fun frame -> nodes frame["events"]) |> Seq.toArray
    let byKind kind = events |> Array.filter (fun node -> str "kind" node = kind)
    let skill (event: JsonNode) = event["data"]["action"]
    let used = byKind "skill_used" |> Array.map skill
    let lost = byKind "damage_resolved" |> Array.sumBy (fun (event: JsonNode) -> (event["data"]["hpLost"]).GetValue<int>())
    let missing = byKind "unquantified_attack_hit" |> Array.length
    let death = events |> Array.tryFindIndex (fun row -> str "kind" row = "died")
    let beforeDeath =
        death |> Option.map (fun index ->
            events[..index] |> Array.filter (fun row -> str "kind" row = "skill_used") |> Array.map skill
            |> Array.map (str "actorId") |> String.concat ",")
    {| id = id; won = int (if won then 1 else 0); modeled = lost
       unknown = missing; total = (if missing = 0 then Nullable lost else Nullable())
       strike = used |> Array.filter (fun row -> str "skillId" row = "strike") |> Array.length
       probe = used |> Array.filter (fun row -> str "skillId" row = "probe") |> Array.length
       order = used |> Array.map (str "actorId") |> String.concat ","
       firstDeath = defaultArg death -1; path = defaultArg beforeDeath null |}

let generate output maximum skew =
    Directory.CreateDirectory output |> ignore
    use writer = new StreamWriter(Path.Combine(output, "battles.jsonl"))
    use expected = new StreamWriter(Path.Combine(output, "expected.jsonl"))
    let timer = Stopwatch.StartNew()
    let mutable aggregateMs = 0.
    for id in 0 .. maximum - 1 do
        let row = battle skew id
        writer.WriteLine(JsonSerializer.Serialize row)
        let aggregation = Stopwatch.StartNew()
        let query = facts row.id row.won row.frames
        aggregateMs <- aggregateMs + aggregation.Elapsed.TotalMilliseconds
        expected.WriteLine(JsonSerializer.Serialize query)
    writer.Flush()
    expected.Flush()
    printfn "%s" (JsonSerializer.Serialize {| battles = maximum; generationAndWriteMs = timer.Elapsed.TotalMilliseconds;
                                             aggregateMs = aggregateMs; runtime = Environment.Version.ToString();
                                             os = Environment.OSVersion.ToString(); processors = Environment.ProcessorCount;
                                             peakBytes = Process.GetCurrentProcess().PeakWorkingSet64 |})

if Path.GetFileName fsi.CommandLineArgs[0] = "db01-generate.fsx" then
    generate fsi.CommandLineArgs[1] (Int32.Parse fsi.CommandLineArgs[2]) (fsi.CommandLineArgs[3] = "skew")
