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

let check condition message = if not condition then failwith message
let ok = function Ok value -> value | Error error -> failwithf "%A" error
let display (r: Rational) = $"{r.Numerator}/{r.Denominator}"
let number (r: Rational) = float r.Numerator / float r.Denominator
let difference (a: Rational) (b: Rational) =
    Rational.tryCreate (a.Numerator * b.Denominator - b.Numerator * a.Denominator)
        (a.Denominator * b.Denominator) |> Option.get
let won state = Battle.outcome state = Victory "blue"

let scenario prepChance extraChoices =
    let gamble = if prepChance = 100 then "(targets chosen (damage 55))"
                 else "(each chosen (chance 50% (damage 110) (damage 0)))"
    let decoys = [for i in 1 .. extraChoices ->
                      $"(skill decoy-{i} (input_targets enemies 1) (effect weak (targets chosen (damage {i}))))"]
                 |> String.concat " "
    $"""(status prepared (category buff))
    (unit player (stats (speed 100) (max_hp 100))
      (skill blast (input_targets enemies 1)
         (effect hit (if (has_status actor prepared)
            (each chosen (chance {prepChance}%% (damage 110) (damage 70)))
            (targets chosen (damage 70)))))
      (skill prepare (input_targets none) (cooldown 3)
         (effect setup (each self (apply prepared) (extra_turn))))
      (skill gamble (input_targets enemies 1)
         (effect hit {gamble}))
      {decoys})
    (unit enemy (stats (speed 1) (max_hp 100))
      (skill punish (input_targets enemies 1) (effect lethal (targets chosen (damage 150)))))
    (scenario (seed 0) (max_turns 4)
       (fighter p player blue (gauge 100))
       (fighter e enemy red (gauge 99.75)))"""
    |> Dsl.load "c24-action-search.battle" |> ok

// The selector only uses the public actor and the offered choices. Neither RNG
// state nor unmaterialized future random results enter the policy.
let choose skill (choices: seq<ActionChoice>) =
    choices |> Seq.tryFind (fun choice -> choice.SkillId = skill && choice.BurstLevel = 0)
let normal actor choices = choose (if actor = "p" then "blast" else "punish") choices
let fixedOpening opening (context: PolicyContext) =
    if context.Turn.ActorId = "p" && context.Depth = 0 then
        context.Choices |> Seq.tryFind ((=) opening)
    else normal context.Turn.ActorId context.Choices

let exactGoal =
    { Scope = EvaluationScope.Final; InWindow = (fun _ -> true)
      Predicate = (fun (point: EvaluationContext) -> won point.State) }
let limits = { MaxDepth = 4; MaxNodes = Some 4096 }
let budget = { MaxAttempts = Some 4096; MaxSplits = Some 2048 }
let exact input opening =
    let report =
        ExactAnalysis.run
            { Settings = SearchSettings.Default; Mode = ExactMode.Single(fixedOpening opening)
              Limits = limits; Budget = budget; Goal = exactGoal
              Constraints = []; Metric = (fun _ -> 0m); RetainLeaves = true } input |> ok
    let summary = report.Summary.Value
    check (summary.IsDeterminate && summary.Total = Rational.ofInt 1 &&
           summary.PolicyRejected = Rational.ofInt 0 && report.ErrorMessages.IsEmpty)
        "Fixed-policy evaluation was incomplete"
    summary.Success, report

let solve input budget =
    Expectimax.run
        { Settings = SearchSettings.Default; Optimize = PolicyScope.Actor "p"
          Other = (fun point -> normal point.Turn.ActorId point.Choices)
          Limits = limits; Budget = budget; Goal = exactGoal; Constraints = []
          Purpose = ExpectimaxPurpose.GoalProbability } input |> ok

let openingDecision (simulation: Simulation) =
    match Scenario.advance simulation |> ok with
    | InputRequired decision when decision.Action.Turn.ActorId = "p" -> decision
    | step -> failwithf "Unexpected opening: %A" step

type Trial =
    { InitialDamage: int
      Opportunity: bool
      Won: bool
      Actions: int }

let afterAction step =
    match step with
    | TurnAdvanced(next, _) | SimulationEnded(next, _) | TurnLimitReached next -> next
    | InputRequired _ -> failwith "Unexpected nested input"

let trial throughEnd (decision: SimulationDecision) opening =
    let next = Scenario.submit opening decision |> ok |> afterAction
    let hp = next.State.Units["e"].Hp
    let opportunity = next.State.ExtraTurn = Some "p"
    let rec finish count sim =
        match Scenario.advance sim |> ok with
        | SimulationEnded(ended, _) | TurnLimitReached ended -> won ended.State, count
        | TurnAdvanced(next, _) -> finish count next
        | InputRequired pending ->
            let choice = normal pending.Action.Turn.ActorId (Battle.enumerateChoices pending.Action) |> Option.get
            let next = Scenario.submit choice pending |> ok |> afterAction
            finish (count + 1) next
    let win, actions = if throughEnd then finish 1 next else won next.State, 1
    { InitialDamage = 100 - hp; Opportunity = opportunity; Won = win; Actions = actions }

let timed run =
    let start = Stopwatch.GetTimestamp()
    let before = GC.GetAllocatedBytesForCurrentThread()
    let result = run ()
    result, {| milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds
               allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |}

let measure run =
    run () |> ignore
    Array.init 7 (fun _ -> timed run |> snd)

let profile (report: ExpectimaxReport) =
    let queue = System.Collections.Generic.Queue<int * ExpectimaxNode>()
    queue.Enqueue(0, report.Root)
    let mutable nodes, maxDepth, maxBranch = 0, 0, 0
    while queue.Count > 0 do
        let depth, node = queue.Dequeue()
        nodes <- nodes + 1
        maxDepth <- max maxDepth depth
        let children =
            match node.Step with
            | ExpectimaxStep.Terminal _ -> []
            | ExpectimaxStep.Decision decision -> List.map snd decision.Candidates
            | ExpectimaxStep.Chance(_, children) -> children |> List.map (fun (_, _, node) -> node)
        maxBranch <- max maxBranch children.Length
        for child in children do queue.Enqueue(depth + 1, child)
    {| attempts = report.Statistics.Attempts; chanceSplits = report.Statistics.Splits
       decisions = report.Statistics.ChoiceNodes; choiceDepth = report.Statistics.MaxDepthReached
       nodes = nodes; totalDepth = maxDepth; maxBranch = maxBranch
       lower = report.Root.Bounds.Lower |> Option.map display; upper = report.Root.Bounds.Upper |> Option.map display
       optimal = report.IsProvenOptimal; complete = report.ExplorationComplete
       selectedUnexplored = display report.Selected.Unexplored; selectedError = display report.Selected.Error |}

let trainSeeds = [|10UL .. 25UL|]
let heldOutSeeds = [|1000UL .. 1063UL|]
let costs = [|1; 4; 16|]

let research name chance decoys =
    let input = scenario chance decoys
    let withSeed seed = Scenario.prepare { input with Seed = seed } |> ok |> openingDecision
    let initial = withSeed 0UL
    let choices = Battle.enumerateChoices initial.Action |> Seq.toArray
    check (choices.Length = 3 + decoys) "Wrong opening branch count"
    let full = solve input budget
    let optimal = full.OptimalValue.Value
    let root = full.FirstOptimizedDecisions |> List.exactlyOne
    check (root.Selected.SkillId = "prepare" && full.ExplorationComplete && number optimal = float chance / 100.)
        "Expectimax did not choose the expected setup opening"
    let condition (choice: ActionChoice) = choice.SkillId = "prepare"
    let exactRows =
        choices |> Array.map (fun opening ->
            let win, report = exact input opening
            let actions =
                report.Leaves |> List.map (fun leaf ->
                    {| weight = display leaf.Weight; disposition = string leaf.Disposition
                       sequence = leaf.History.Value.Path.Actions |> List.map (fun action -> action.Choice.SkillId) |})
            let expected =
                if condition opening then float chance / 100.
                elif opening.SkillId = "gamble" && chance < 100 then 0.5
                else 0.
            if number win <> expected then
                failwithf "Unexpected %s %s (expected %f): %A" opening.SkillId (display win) expected
                    (report.Leaves |> List.map (fun leaf ->
                        leaf.Route, leaf.Disposition, leaf.History |> Option.map (fun history ->
                            history.Path.End, history.Path.FinalState.Units["e"].Hp)))
            opening, win,
            {| opening = opening; exactWin = display win; actions = actions; attempts = report.Attempts
               splits = report.Splits |})
    let chosen, bestFixed, _ = exactRows |> Array.maxBy (fun (_, win, _) -> number win)
    check (bestFixed = optimal && chosen = root.Selected) "Fixed and adaptive optima differ"
    check (Expectimax.replay full input |> ok |> _.Success = optimal) "Selected policy replay changed Exact mass"
    let capped = [|1; 8; 32|] |> Array.map (fun attempts ->
        let report = solve input { budget with MaxAttempts = Some attempts }
        let within value lower upper = number lower <= number value && number value <= number upper
        check (within optimal report.Root.Bounds.Lower.Value report.Root.Bounds.Upper.Value) "Invalid optimal bounds"
        {| attemptCap = attempts; result = profile report |})
    let reference = choices |> Array.find (fun choice -> choice.SkillId = "blast")
    let verify choice =
        let _, win, _ = exactRows |> Array.find (fun (opening, _, _) -> opening = choice)
        let trials, timing = timed (fun () -> heldOutSeeds |> Array.map (fun seed -> trial true (withSeed seed) choice))
        {| exactWin = display win; regret = display (difference optimal win)
           heldOutWins = trials |> Array.sumBy (fun row -> if row.Won then 1 else 0)
           heldOutTrials = trials.Length; evaluation = timing |}
    let policies =
        [| for count in costs do
               let observations throughEnd =
                   let decisions = trainSeeds |> Array.take count |> Array.map withSeed
                   choices |> Array.map (fun choice ->
                       let rows = decisions |> Array.map (fun decision -> trial throughEnd decision choice)
                       {| choice = choice
                          meanDamage = rows |> Array.averageBy (fun row -> float row.InitialDamage)
                          extraTurnRate = rows |> Array.averageBy (fun row -> if row.Opportunity then 1. else 0.)
                          trainingWins = rows |> Array.sumBy (fun row -> if row.Won then 1 else 0)
                          submittedActions = rows |> Array.sumBy _.Actions |})
               let training = [|"damage", false; "opportunity", false; "rollout", true|]
               for label, throughEnd in training do
                   let rows, _ = timed (fun () -> observations throughEnd)
                   let selected =
                       match label with
                       | "damage" -> rows |> Array.maxBy _.meanDamage
                       | "opportunity" -> rows |> Array.maxBy (fun row -> row.meanDamage + 80. * row.extraTurnRate)
                       | _ -> rows |> Array.maxBy _.trainingWins
                   if label = "damage" && count = 16 then check (selected.choice = reference) "Damage heuristic control changed"
                   yield {| mode = label; perChoiceTrials = count; trainingTrials = count * choices.Length
                            trainingSubmissions = rows |> Array.sumBy _.submittedActions
                            selected = selected.choice; observations = rows; result = verify selected.choice
                            timing = measure (fun () -> observations throughEnd) |} |]
    {| name = name; powerChance = chance; extraChoices = decoys; benchmarkSeed = 0
       exactChoices = exactRows |> Array.map (fun (_, _, row) -> row)
       baseline = {| choice = reference; result = verify reference |}
       expectimax = {| selected = root.Selected; value = display optimal; search = profile full
                       validation = verify root.Selected; timing = measure (fun () -> solve input budget) |}
       limitedExpectimax = capped; policies = policies |}

let destination = fsi.CommandLineArgs |> Array.tryItem 1 |> Option.defaultValue "benchmarks/results/c24-action-search.json"
let output =
    {| referenceMain = "fd895761a561cf6999809663cab58a8521669391"
       runtime = RuntimeInformation.FrameworkDescription; os = RuntimeInformation.OSDescription
       warmup = 1; samples = 7; trainingSeeds = Array.map string trainSeeds
       evaluationSeeds = Array.map string heldOutSeeds
       cases = [|research "certain" 100 0; research "probabilistic-wide" 75 6|] |}
File.WriteAllText(destination, JsonSerializer.Serialize(output, JsonSerializerOptions(WriteIndented = true)))
printfn "C24: proven Expectimax results and fixed-policy controls verified"
