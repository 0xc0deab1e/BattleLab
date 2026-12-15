#load "db01-generate.fsx"

open System
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open ``Db01-generate``

let output, block =
    match fsi.CommandLineArgs with
    | [| _; output; ("discover" | "holdout" | "robustness") as block |] -> output, block
    | _ -> invalidArg "arguments" "usage: db03-generate.fsx NEW_DIRECTORY discover|holdout|robustness"

let blockBase, seeds, variants =
    match block with
    | "discover" -> 31000UL, 12, [| "training", 100, 52, false |]
    | "holdout" -> 41000UL, 12, [| "training", 100, 52, false |]
    | _ -> 51000UL, 12, [| "swift", 122, 52, false; "sturdy", 100, 100, false; "reactive", 100, 52, true |]

let source seed initialAp speed foeSpeed foeHp reacts limit =
    let reaction =
        if reacts then "(passive (trigger reply attack_contact enemy (per_action 1) (target owner) (kind counter) (targets (role event_source)) (use_skill echo keep)))"
        else ""
    $"""(status mark (category debuff) (duration owner_turn_end 2))
(unit striker (stats (speed {speed}) (max_hp 74))
  (skill prepare (input_targets none)
    (cooldown 2)
    (effect tempo (targets self (gauge 15%%p)))
    (burst 1 200 1
      (effect clear (targets self (clear_cooldown finish)))
      (effect tempo (targets self (extra_turn)))))
  (skill finish (input_targets enemies 1) (cooldown 3)
    (effect impact (each chosen (chance 75%% (damage 31) (damage 19))))
    (effect mark (targets chosen (apply mark))))
  (skill strike (input_targets enemies 1)
    (effect impact (targets chosen (damage 13))))
  (skill probe (input_targets enemies 1)
    (effect contact (each chosen (attack_contact) (damage 13)))))
(unit rival (stats (speed {foeSpeed}) (max_hp {foeHp}))
  (skill strike (input_targets enemies 1) (effect impact (targets chosen (damage 22))))
  (skill echo (input_targets enemies 1) (effect impact (targets chosen (damage 6))))
  {reaction})
(scenario (seed {seed}) (max_turns {limit})
  (fighter a striker blue (growth 1) (ap {initialAp}))
  (fighter b rival red))"""

let chooser policy =
    let mutable firstBlue = true
    fun (decision: JsonNode) ->
        let options = decision["options"] |> nodes |> Seq.toArray
        let available skill =
            options |> Array.tryFind (fun n -> str "skillId" n = skill && n["available"].GetValue<bool>())
        let eligible skill burst =
            options
            |> Array.exists (fun n -> str "skillId" n = skill && n["available"].GetValue<bool>() && n["burstLevel"].GetValue<int>() = burst)
        if str "actorId" decision = "b" then "strike", 0
        else
            let opening = firstBlue
            firstBlue <- false
            let choices =
                match policy with
                | "combo" when opening -> [| "prepare", 1; "prepare", 0 |]
                | "combo" -> [| "finish", 0; "prepare", 1; "strike", 0 |]
                | "probe" -> [| "probe", 0 |]
                | _ -> [| "finish", 0; "strike", 0 |]
            choices |> Array.find (fun (skill, burst) -> Option.isSome (available skill) && eligible skill burst)

let goal (rows: JsonNode array) =
    let selected = rows |> Array.filter (fun row ->
        str "kind" row = "skill_used" && str "actionKind" (row["data"]["action"]) = "Selected")
    let goalIndex = selected |> Array.tryFindIndex (fun row ->
        str "actorId" (row["data"]["action"]) = "a" && str "skillId" (row["data"]["action"]) = "finish")
    let enemyIndex = selected |> Array.tryFindIndex (fun row -> str "actorId" (row["data"]["action"]) = "b")
    match goalIndex, enemyIndex with
    | Some a, Some b -> if a < b then "yes" else "no"
    | None, Some _ -> "no"
    | _ -> "unknown"  // Strict two-observed-event relation; this is not a battle win flag.

let generate () =
    if Directory.Exists output then invalidArg "output" "output must not exist"
    Directory.CreateDirectory output |> ignore
    use writer = new StreamWriter(Path.Combine(output, "battles.jsonl"))
    use expected = new StreamWriter(Path.Combine(output, "expected.jsonl"))
    let mutable id = 0
    for variant, foeSpeed, foeHp, reacts in variants do
        for seedOffset in 0 .. seeds - 1 do
            let seed = blockBase + uint64 seedOffset
            // Paired cells use identical seeds and differ only on the configured axes.
            for policy in [| "combo"; "direct"; "probe" |] do
                for initialAp in [|199; 200|] do
                    for speed in [|90; 110|] do
                        let limit = if seedOffset % 6 = 0 then 1 else 8
                        let prepare, finalTeam, actions, frames =
                            replay "db03.battle" (source seed initialAp speed foeSpeed foeHp reacts limit) (chooser policy)
                        let events = frames |> Seq.collect (fun frame -> nodes frame["events"]) |> Seq.toArray
                        let won = finalTeam = "blue"
                        let outcome = str "kind" (frames[frames.Length - 1]["outcome"])
                        let baseline = facts id won frames
                        let row =
                            {| id = id; block = block; variant = variant; seed = string seed
                               policy = policy; initialAp = initialAp; speed = speed; foeSpeed = foeSpeed; foeHp = foeHp; limit = limit
                               engine = runtime.EngineVersion; content = "db03-synthetic-v1"; input = prepare
                               won = won; actions = actions; frames = frames |}
                        writer.WriteLine(JsonSerializer.Serialize row)
                        expected.WriteLine(JsonSerializer.Serialize {| facts = baseline; outcome = outcome; goal = goal events |})
                        id <- id + 1
    writer.Flush()
    expected.Flush()
    printfn "%d %s battles" id block

generate ()
