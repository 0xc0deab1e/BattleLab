#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System.IO
open System.Text.Json
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl

let ok = function Ok value -> value | Error error -> failwithf "%A" error
let request =
    use fixtures = JsonDocument.Parse(File.ReadAllText fsi.CommandLineArgs[1])
    fixtures.RootElement.EnumerateArray()
    |> Seq.find (fun row -> row.GetProperty("id").GetString() = "policy-exact-full")
    |> fun row -> row.GetProperty("request").Clone()
let scenario =
    [ for row in request.GetProperty("documents").EnumerateArray() ->
        row.GetProperty("file").GetString(), row.GetProperty("source").GetString() ]
    |> Dsl.loadMany |> ok
let actor, skill = List.head scenario.Actions
let expression = ConditionExpr.Occurs(EventPattern.SkillUsed(actor, Some skill.SkillId, Some Selected))
let assess = AnalysisAst.assessHistory EvaluationScope.Final (fun _ -> true) expression
let policy = RecordedPlan.binding PolicyScope.Battle scenario.Actions ActionPolicy.Exhaustive
let settings = { SearchSettings.Default with Policies = [policy] }
let limits = { MaxDepth = request.GetProperty("horizon").GetProperty("maxDepth").GetInt32(); MaxNodes = Some 5000 }
let budget = { MaxAttempts = Some 5000; MaxSplits = Some 128 }
let run proof =
    ExactAnalysis.runGoalOnly proof (fun _ -> Verdict.Yes) assess settings
        (fun context -> Seq.tryHead context.Choices) limits budget scenario |> ok
let full = run None
let proved = run (Some(fun prior points ->
    AnalysisAst.proveFinal expression (Analysis.prefixContext prior points)
    |> Option.map (fun goal -> Verdict.Yes, goal)))
if full.Success <> proved.Success || full.Failure <> proved.Failure || full.Error <> proved.Error
   || full.Unexplored <> proved.Unexplored || full.Upper <> proved.Upper then
    failwith "Goal proof changed the controlled Exact result"
printfn "%s" (JsonSerializer.Serialize(
    {| Baseline = {| Attempts = full.Attempts; Splits = full.Splits; ChoiceNodes = full.ChoiceNodes;
                          Turns = full.SettledTurns; Events = full.SettledEvents |}
       GoalOnly = {| Attempts = proved.Attempts; Splits = proved.Splits; ChoiceNodes = proved.ChoiceNodes;
                          Turns = proved.SettledTurns; Events = proved.SettledEvents |}
       Success = string full.Success; StoppedMass = string proved.StoppedMass |}, JsonSerializerOptions(WriteIndented = true)))
