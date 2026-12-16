#r "FParsecCS.dll"
#r "FParsec.dll"
#r "BattleLab.Engine.dll"
#r "BattleLab.Content.dll"
#r "BattleLab.Dsl.dll"

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text.Json
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

let ok = function Ok value -> value | Error issue -> failwithf "%A" issue
let require condition label = if not condition then failwith label
let ratio (r: Rational) = $"{r.Numerator}/{r.Denominator}"
let number (r: Rational) = float r.Numerator / float r.Denominator
let win state = Battle.outcome state = Victory "blue"
let hero id = id = "p" || id = "ally"
let root = Path.Combine(__SOURCE_DIRECTORY__, "..")
let document path = path, File.ReadAllText(Path.Combine(root, path))

let rival = """
(unit rival (stats (speed 92) (max_hp 115))
  (skill punish (input_targets enemies 1)
    (effect blow (targets chosen (damage 46)))))
"""

let synthetic random extra count turns ap =
    let hit = if random then "(each chosen (chance 75% (damage 65) (damage 29)))"
              else "(targets chosen (damage 56))"
    let aid = if extra then "(each self (apply focus) (extra_turn))" else "(targets self (apply focus))"
    let optional =
        if count = 4 then "(fighter ally attacker blue (gauge 64) (ap 42)) (fighter y rival red (gauge 61))"
        else ""
    $"""
    (status focus (category buff) (duration owner_turn_end 2))
    (unit attacker (stats (speed 100) (max_hp 100))
      (skill strike (input_targets enemies 1) (effect hit {hit})
        (burst 1 40 0 (effect push (targets chosen (damage 31)))))
      (skill setup (input_targets none) (cooldown 3) (effect aid {aid}))
      (skill sweep (input_targets none) (cooldown 3)
        (effect harm (targets enemies (damage (if (has_status actor focus) 71 24))))))
    {rival}
    (scenario (seed 0) (max_turns {turns})
      (fighter p attacker blue (gauge 100) (ap {ap}))
      (fighter x rival red (gauge 84) (hp 74)) {optional})
    """ |> Dsl.load "c24-scale-synthetic.battle" |> ok

let publicAme =
    let statuses =
        Directory.GetFiles(Path.Combine(root, "content/packs/outerplane/statuses"), "*.battle")
        |> Array.sort |> Array.map (fun path -> Path.GetFileName path, File.ReadAllText path) |> Array.toList
    let kit = document "content/packs/outerplane/units/mystic-sage-ame.battle"
    let source = $"""
    {rival}
    (scenario (seed 0) (max_turns 7)
      (fighter p mystic-sage-ame blue (growth 3) (attack 120) (defense 0) (critical_rate 25%%)
        (max_hp 100) (speed 100) (gauge 100) (ap 120))
      (fighter ally rival blue (gauge 64))
      (fighter x rival red (gauge 84) (max_hp 240) (resilience 0))
      (fighter y rival red (gauge 61) (max_hp 245) (resilience 0)))
    """
    Dsl.loadMany (kit :: ("c24-scale-ame.battle", source) :: statuses) |> ok

let name (choice: ActionChoice) =
    let targets = String.concat "," choice.Targets
    $"{choice.SkillId}/{choice.BurstLevel}/{targets}"
let lowest (state: BattleState) (choice: ActionChoice) =
    choice.Targets |> List.sumBy (fun id -> -state.Units[id].Hp)
let fixedChoice actor (state: BattleState) (choices: ActionChoice array) =
    let preference skill =
        match skill with
        | "strike" | "repent" | "punish" -> 3
        | "sweep" | "sacred-paw" -> 2
        | _ -> 1
    choices |> Array.maxBy (fun choice ->
        if hero actor then preference choice.SkillId, -choice.BurstLevel, lowest state choice
        else 0, 0, lowest state choice)

let heuristic horizonWeights actor (state: BattleState) (choices: ActionChoice array) =
    if not (hero actor) then fixedChoice actor state choices
    else
        let ally = state.Units[actor]
        let team = ally.Team
        let living = state.Units |> Map.values |> Seq.filter (fun unit -> not unit.IsDead) |> Seq.toArray
        let enemies = living |> Array.filter (fun unit -> unit.Team <> team)
        let threat = enemies |> Array.maxBy (fun unit -> unit.Gauge |> number)
        let focused = ally.Statuses.ContainsKey "focus"
        choices |> Array.maxBy (fun choice ->
            let estimate =
                match choice.SkillId with
                | "strike" -> 56 + 31 * choice.BurstLevel
                | "sweep" -> if focused then 71 else 24
                | "repent" -> 90
                | "sacred-paw" -> 105
                | "punish" -> 46
                | _ -> 0
            let targets =
                if List.isEmpty choice.Targets && estimate > 0 then enemies
                else choice.Targets |> List.map (fun id -> state.Units[id]) |> List.toArray
            targets |> Array.sumBy (fun unit -> min unit.Hp estimate)
            |> fun damage ->
                if not horizonWeights then damage
                else
                    let kills = targets |> Array.sumBy (fun unit ->
                        if unit.Hp <= estimate then (if unit.Id = threat.Id then 80 else 45) else 0)
                    let extra = if choice.SkillId = "setup" || choice.SkillId = "sacred-paw" then 70 else 0
                    let ready = if choice.SkillId = "setup" && not focused &&
                                   (ally.Cooldowns |> Map.tryFind "sweep" |> Option.defaultValue 0) = 0 then 22 else 0
                    let resource = if ally.ActionPoints < 80 then 8 * choice.BurstLevel else 3 * choice.BurstLevel
                    damage + kills + extra + ready - resource)

let openDecision sim =
    match Scenario.advance sim |> ok with
    | InputRequired decision -> decision
    | _ -> failwith "Expected a selectable opening."
let legal (decision: SimulationDecision) = Battle.enumerateChoices decision.Action |> Seq.toArray
let timed run =
    let start = Stopwatch.GetTimestamp()
    let before = GC.GetAllocatedBytesForCurrentThread()
    let result = run ()
    result, {| ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
               allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |}

let seeded input seed opening policy =
    let sim = Scenario.prepare { input with Seed = seed } |> ok
    let choicesTaken = ResizeArray<string>()
    let rec proceed step =
        match step with
        | TurnLimitReached final | SimulationEnded(final, _) -> win final.State
        | TurnAdvanced(next, _) -> Scenario.advance next |> ok |> proceed
        | InputRequired pending ->
            let actor = pending.Action.Turn.ActorId
            let choices = legal pending
            let selected =
                match opening with
                | Some choice when choicesTaken.Count = 0 ->
                    require (Array.contains choice choices) "Training opening was unavailable."
                    choice
                | _ -> policy actor pending.Action.State choices
            choicesTaken.Add($"{actor}:{name selected}")
            Scenario.submit selected pending |> ok |> proceed
    let won = Scenario.advance sim |> ok |> proceed
    won, choicesTaken.ToArray()

let goal =
    { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
      Predicate = (fun (point: EvaluationContext) -> win point.State) }
let settings = SearchSettings.Default
let other (view: PolicyContext) =
    Some(fixedChoice view.Turn.ActorId view.State (Seq.toArray view.Choices))
let limits (input: Scenario) = { MaxDepth = input.MaxTurns; MaxNodes = Some 8000 }
let exact input attempts =
    Expectimax.run
        { Settings = settings; Optimize = PolicyScope.Team "blue"; Other = other
          Limits = limits input; Budget = { MaxAttempts = Some attempts; MaxSplits = Some attempts }
          Goal = goal; Constraints = []; Purpose = ExpectimaxPurpose.GoalProbability } input |> ok

let evaluateExact input opening policy =
    let selector (view: PolicyContext) =
        match opening with
        | Some choice when view.Depth = 0 -> Some choice
        | _ -> Some(policy view.Turn.ActorId view.State (Seq.toArray view.Choices))
    let report =
        ExactAnalysis.run { Settings = settings; Mode = ExactMode.Single selector
                            Limits = limits input; Budget = { MaxAttempts = Some 3000; MaxSplits = Some 3000 }
                            Goal = goal; Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = false } input |> ok
    let summary = report.Summary.Value
    require (summary.Total = Rational.ofInt 1 && summary.Error = Rational.ofInt 0 &&
             summary.PolicyRejected = Rational.ofInt 0) "Invalid fixed-policy assessment."
    {| lower = ratio summary.SuccessLowerBound; upper = ratio summary.SuccessUpperBound
       unexplored = ratio summary.Unexplored; indeterminate = ratio summary.Indeterminate
       attempts = report.Attempts; splits = report.Splits |}

let trainRange = [|200UL .. 215UL|]
let validation = [|3200UL .. 3263UL|]
let evaluate input opening policy =
    let samples, cost = timed (fun () -> validation |> Array.map (fun seed -> seeded input seed opening policy))
    {| wins = samples |> Array.sumBy (fun (won, _) -> if won then 1 else 0)
       actionSubmissions = samples |> Array.sumBy (snd >> Array.length)
       exampleWin = samples |> Array.tryFind fst |> Option.map snd
       exampleMiss = samples |> Array.tryFind (fst >> not) |> Option.map snd
       timings = cost; exact = evaluateExact input opening policy |}

let research label (input: Scenario) budgets =
    let sim = Scenario.prepare input |> ok
    let opening = openDecision sim
    let choices = legal opening
    let actor, state = opening.Action.Turn.ActorId, opening.Action.State
    let optimized =
        budgets |> Array.map (fun attempts ->
            let runs = Array.init 3 (fun _ -> timed (fun () -> exact input attempts))
            let report = fst runs[0]
            let lo, hi = report.Root.Bounds.Lower.Value, report.Root.Bounds.Upper.Value
            require (lo.Numerator * hi.Denominator <= hi.Numerator * lo.Denominator &&
                     report.Statistics.ErrorMessages.IsEmpty) "Invalid search bounds."
            {| lower = number lo; upper = number hi; lowerRatio = ratio lo; upperRatio = ratio hi
               proven = report.IsProvenOptimal; complete = report.ExplorationComplete; attemptCap = attempts
               attempts = report.Statistics.Attempts; choiceNodes = report.Statistics.ChoiceNodes
               splits = report.Statistics.Splits; depth = report.Statistics.MaxDepthReached
               selectedOpenings = report.FirstOptimizedDecisions |> List.map (fun item -> name item.Selected)
               selectedUnexplored = ratio report.Selected.Unexplored
               observedDamageUnknown = ratio report.Selected.UnquantifiedDamageMass
               timings = runs |> Array.map snd |})
    optimized |> Array.pairwise |> Array.iter (fun (small, large) ->
        require (small.lower <= large.upper && large.lower <= small.upper) "Exact bounds disagree across budgets.")
    let rollouts =
        [|4; 16|] |> Array.map (fun count ->
            let rows, timings = timed (fun () ->
                choices |> Array.map (fun choice ->
                    let entries = trainRange |> Array.take count
                                  |> Array.map (fun seed -> seeded input seed (Some choice) (heuristic true))
                    choice, (entries |> Array.sumBy (fun (won, _) -> if won then 1 else 0)), (entries |> Array.sumBy (snd >> Array.length))))
            let choice, wins, _ = rows |> Array.maxBy (fun (_, wins, _) -> wins)
            {| opening = name choice; trainingPerChoice = count; wins = wins
               trainingEvaluations = count * choices.Length
               submissions = rows |> Array.sumBy (fun (_, _, actions) -> actions)
               candidates = rows |> Array.map (fun (choice, wins, actions) -> {| action = name choice; wins = wins; submissions = actions |})
               timings = timings; assessment = evaluate input (Some choice) (heuristic true) |})
    let policies =
        [| "fixed", fixedChoice; "hp", heuristic false; "opportunity", heuristic true |]
        |> Array.map (fun (id, select) ->
            {| policy = id; opening = select actor state choices |> name; result = evaluate input None select |})
    let unitPolicies =
        [ yield! policies |> Array.choose (fun row -> if row.result.exact.lower = "1/1" then Some row.policy else None)
          yield! rollouts |> Array.choose (fun row ->
              if row.assessment.exact.lower = "1/1" then Some $"rollout-{row.trainingPerChoice}" else None) ]
    {| label = label; participants = input.Units.Length; turns = input.MaxTurns; openingBranch = choices.Length
       initialAp = state.Units[actor].ActionPoints; budgets = optimized; rollouts = rollouts; policies = policies
       policiesProvingUnitWin = unitPolicies |}

let result =
    {| referenceMain = "fd895761a561cf6999809663cab58a8521669391"; mainChecked = "93d42f4"
       runtime = RuntimeInformation.FrameworkDescription; os = RuntimeInformation.OSDescription
       trainingSeeds = Array.map string trainRange; validationSeeds = Array.map string validation
       cases = [|research "deterministic-small" (synthetic false false 2 4 0) [|40; 160; 640|]
                 research "deterministic-targets" (synthetic false false 4 6 42) [|40; 160; 640|]
                 research "stochastic-extra" (synthetic true true 4 8 42) [|160; 640; 2500|]
                 research "public-ame-encounter" publicAme [|160; 640; 2500|]|] |}
let destination = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c24-action-search-scale.json"
File.WriteAllText(destination, JsonSerializer.Serialize(result, JsonSerializerOptions(WriteIndented = true)))
printfn "C24: completed %d scale cases" result.cases.Length
