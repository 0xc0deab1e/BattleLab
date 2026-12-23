namespace BattleLab.Runtime

open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Engine

module internal HypothesisProtocol =
    open Projection

    let private invalid message = raise (AnalysisProtocolError message)
    type SidePolicy =
        | Explicit of JsonObject list
        | Legal of JsonObject
        | FirstLegal

    let readPolicy (permitted: Set<string>) (row: JsonObject) =
        match row.ContainsKey "actors", row.ContainsKey "legalPolicy", row.ContainsKey "firstLegal" with
        | true, false, false ->
            let actors = AnalysisProtocol.rows "actors" 1 32 row |> List.map AnalysisProtocol.objectValue
            let ids = actors |> List.map (AnalysisProtocol.text "actorId")
            if List.distinct ids <> ids || Set.ofList ids <> permitted then
                invalid "Provide priorities for exactly the participants controlled by the policy."
            Explicit actors
        | false, true, false -> Legal (AnalysisProtocol.objectValue row["legalPolicy"])
        | false, false, true ->
            match row["firstLegal"] with
            | :? JsonValue as value when value.TryGetValue<bool>() = (true, true) -> FirstLegal
            | _ -> invalid "firstLegal must be true."
        | _ -> invalid "Provide exactly one of actors, legalPolicy, or firstLegal."

    let policyField = function
        | Explicit rows -> "actors", array (fun (row: JsonObject) -> row.DeepClone()) rows
        | Legal row -> "legalPolicy", row.DeepClone()
        | FirstLegal -> "firstLegal", flag true

    let private legalPolicy (world: Scenario) (row: JsonObject) =
        if row |> Seq.exists (fun field -> not (List.contains field.Key ["skillSlots"; "burst"; "targets"]) || isNull field.Value) then
            invalid "Legal policy accepts skillSlots, burst and targets."
        let option field fallback = AnalysisProtocol.optional field AnalysisProtocol.text row |> Option.defaultValue fallback
        let burst = option "burst" "never"
        if burst <> "never" && burst <> "highest_available" then invalid "Unknown legal policy burst priority."
        let targets = option "targets" "legal_order"
        if targets <> "legal_order" && targets <> "lowest_hp" then invalid "Unknown legal policy target priority."
        let slots =
            AnalysisProtocol.optional "skillSlots" (fun key row ->
                AnalysisProtocol.rows key 1 3 row |> List.map (fun node ->
                    match node with
                    | :? JsonValue as value ->
                        match value.TryGetValue<int>() with
                        | true, slot when slot >= 1 && slot <= 3 -> slot
                        | _ -> invalid "Legal policy skill slots must be integers from 1 through 3."
                    | _ -> invalid "Expected an integer skill slot.")) row
            |> Option.defaultValue [3; 2; 1]
        if List.distinct slots <> slots then invalid "Legal policy skill slots must be distinct."
        let skillOrder =
            world.Units |> List.map (fun unit ->
                let numbered = unit.Definition.SkillSlots
                let ranks = slots |> List.mapi (fun rank slot -> Map.tryFind slot numbered |> Option.map (fun id -> id, rank))
                                  |> List.choose id |> Map.ofList
                unit.Input.Participant.Combatant.Id, (ranks, numbered |> Map.values |> Set.ofSeq))
            |> Map.ofList
        fun (view: PolicyContext) ->
            let ranks, numbered = skillOrder[view.Turn.ActorId]
            view.Choices
            |> Seq.indexed
            |> Seq.choose (fun (index, choice) ->
                let skillRank =
                    match ranks |> Map.tryFind choice.SkillId with
                    | Some rank -> Some rank
                    | None when not (numbered.Contains choice.SkillId) -> Some slots.Length
                    | None -> None
                skillRank |> Option.bind (fun rank ->
                    if burst = "never" && choice.BurstLevel <> 0 then None
                    else
                        let hp = if targets = "lowest_hp" then choice.Targets |> List.map (fun id -> view.State.Units[id].Hp) else []
                        Some((rank, -choice.BurstLevel, hp, index), choice)))
            |> Seq.fold (fun best candidate ->
                match best with
                | Some previous when fst previous <= fst candidate -> best
                | _ -> Some candidate) None
            |> Option.map snd

    let private zero = Rational.ofInt 0
    let private one = Rational.ofInt 1
    let private exact numerator denominator = Rational.tryCreate numerator denominator |> Option.get
    let private add (a: Rational) (b: Rational) =
        exact (a.Numerator * b.Denominator + b.Numerator * a.Denominator) (a.Denominator * b.Denominator)
    let private sum items = Seq.fold add zero items
    let private divide (a: Rational) (b: Rational) = exact (a.Numerator * b.Denominator) (a.Denominator * b.Numerator)
    let private multiply (a: Rational) (b: Rational) = exact (a.Numerator * b.Numerator) (a.Denominator * b.Denominator)
    let private greater = AnalysisProtocol.improves OptimizationDirection.Maximize
    let private minR a b = if greater a b then b else a
    let private maxR a b = if greater a b then a else b

    let runPrepared engine validateDepth (baseline: Scenario) (prepared: Map<string, Scenario>)
            (assemble: (string * string * string * string) list -> Result<Scenario, Diagnostic>) (request: JsonObject) =
        let team = AnalysisProtocol.text "teamId" request
        let actorId (unit: ConfiguredUnit) = unit.Input.Participant.Combatant.Id
        let teamByActor = baseline.Units |> List.map (fun unit -> actorId unit, unit.Input.Participant.Team) |> Map.ofList
        let allies, opponents = teamByActor |> Map.partition (fun _ value -> value = team)
        if allies.IsEmpty || opponents.IsEmpty then invalid "teamId must have allies and opponents."
        let damageTeam = DamageParticipant.Team team
        let damage = MetricExpr.Damage(Some damageTeam, None, EventRange.ThroughCheckpoint)
        let forSide actors = readPolicy (actors |> Map.keys |> Set.ofSeq)
        let policies =
            AnalysisProtocol.rows "policies" 1 8 request |> List.map (fun node ->
                let row = AnalysisProtocol.objectValue node
                AnalysisProtocol.text "id" row, forSide allies row)
        let hypotheses =
            AnalysisProtocol.rows "hypotheses" 1 12 request |> List.map (fun node ->
                let row = AnalysisProtocol.objectValue node
                let swaps =
                    AnalysisProtocol.rows "fighters" 0 32 row |> List.map (fun node ->
                        let replacement = AnalysisProtocol.objectValue node
                        let actor = AnalysisProtocol.text "actorId" replacement
                        let opponent = opponents |> Map.tryFind actor |> Option.defaultWith (fun () -> invalid "Only opposing fighters may be replaced.")
                        let fighter = AnalysisProtocol.text "fighter" replacement
                        if fighter.Length > 8192 then invalid "A fighter form may contain up to 8,192 characters."
                        validateDepth fighter
                        actor, opponent, AnalysisProtocol.text "definitionId" replacement, fighter)
                if (swaps |> List.distinctBy (fun (actor, _, _, _) -> actor)).Length <> swaps.Length then
                    invalid "Each opponent may be replaced once per hypothesis."
                let id = AnalysisProtocol.text "id" row
                let world =
                    match Map.tryFind id prepared with
                    | Some world -> world
                    | None -> assemble swaps |> function Ok world -> world | Error e -> invalid e.Message
                let weight = AnalysisProtocol.optional "weight" (fun key row -> AnalysisProtocol.rational row[key]) row
                if weight |> Option.exists (fun w -> w.Numerator < 0I) then invalid "Hypothesis weights must be nonnegative."
                id, world, forSide opponents row, weight)
        let distinct = List.map (fun (id, _) -> id) policies
        let hypothesisIds = List.map (fun (id, _, _, _) -> id) hypotheses
        if List.distinct distinct <> distinct || List.distinct hypothesisIds <> hypothesisIds then
            invalid "Policy IDs and hypothesis IDs must be unique."
        let witnessCase =
            AnalysisProtocol.optional "witness" (fun key request ->
                let row = AnalysisProtocol.objectValue request[key]
                let policyId, hypothesisId = AnalysisProtocol.text "policyId" row, AnalysisProtocol.text "hypothesisId" row
                if not (List.contains policyId distinct && List.contains hypothesisId hypothesisIds) then
                    invalid "Witness selection must name an evaluated policy and hypothesis."
                policyId, hypothesisId) request
        let weights =
            let explicit = hypotheses |> List.choose (fun (_, _, _, weight) -> weight)
            if explicit.IsEmpty then None
            elif explicit.Length <> hypotheses.Length || (sum explicit).Numerator = 0I then
                invalid "Provide weights on every hypothesis and positive total weight."
            else Some (List.map (fun value -> divide value (sum explicit)) explicit)
        let detail = AnalysisProtocol.summarizeEvidence request
        let cases = policies.Length * hypotheses.Length
        let terminalOnly =
            match request["requireBattleEnd"] with
            | null -> false
            | :? JsonValue as value ->
                match value.TryGetValue<bool>() with
                | true, enabled -> enabled
                | _ -> invalid "requireBattleEnd must be a boolean."
            | _ -> invalid "requireBattleEnd must be a boolean."
        let stratified =
            if AnalysisProtocol.text "mode" request = "stratified" then
                for key in ["goals"; "constraints"; "window"; "horizon"; "budget"; "seeds"] do
                    if request[key] <> null then invalid $"'{key}' is not supported in stratified victory evaluation."
                let threshold = AnalysisProtocol.rational request["minSuccess"]
                if threshold.Numerator <= 0I || threshold.Numerator > threshold.Denominator then
                    invalid "minSuccess must be greater than zero and at most one."
                Some(threshold, InitialGaugeProtocol.readSettings cases team true request)
            else None
        let options world ally rival =
            let input = request.DeepClone().AsObject()
            let resolve = function
                | Explicit actors -> actors, None
                | Legal row -> [], Some(legalPolicy world row)
                | FirstLegal -> [], Some(fun (view: PolicyContext) -> Seq.tryHead view.Choices)
            let allyActors, selectAlly = resolve ally
            let rivalActors, selectRival = resolve rival
            let explicitActors = allyActors @ rivalActors
            input["policy"] <-
                if explicitActors.IsEmpty then obj ["kind", str "first_legal"]
                else obj ["kind", str "priorities"; "actors", array (fun (row: JsonObject) -> row.DeepClone()) explicitActors]
            let select explicit (view: PolicyContext) =
                let selection = if allies.ContainsKey view.Turn.ActorId then selectAlly else selectRival
                (defaultArg selection explicit) view
            input, select
        let measure (history: SearchHistory) =
            let final = history.Path.FinalState
            let units = allies |> Map.keys |> Seq.map (fun id -> final.Units[id])
            let surviving = units |> Seq.sumBy (fun unit -> if unit.IsDead then 0 else 1) |> Rational.ofInt
            let victory = if history.Path.End = PathEnd.BattleFinished (Victory team) then one else zero
            let amount =
                Analysis.measurePath (fun context ->
                    AnalysisAst.tryValue damage context |> Option.map (fun value -> decimal value.Numerator) |> Option.defaultValue -1m) history
                |> fun row -> if row.Value < 0m then None else Some(Rational.ofDecimal row.Value)
            victory, surviving, amount
        let projectWitness (world: Scenario) seed replay (history: SearchHistory) =
            let definitions = world.Units |> List.map (fun unit -> actorId unit, unit.DefinitionId) |> Map.ofList
            let projectState = state definitions seed world.MaxTurns
            let events = history.Checkpoints |> List.collect _.Events
            obj ["replay", replay
                 "actions", array searchAction history.Path.Actions
                 "initialState", history.Checkpoints |> List.tryHead |> optional (fun checkpoint -> projectState checkpoint.State)
                 "state", projectState history.Path.FinalState
                 "outcome", outcome (Battle.outcome history.Path.FinalState)
                 "events", array event events
                 "damageCoverage", damageCoverage history.Path.DamageCoverage]
        let evaluateStratified capture world select (input: JsonObject) (threshold, settings) =
            let policies, explicit = AnalysisProtocol.inversePolicy world input["policy"]
            let settings: InitialGaugeRequest = settings policies (select explicit)
            let mutable win = None
            let mutable loss = None
            let observe actors (trial: InitialGaugeTrial) history =
                let retain () =
                    let replay = obj ["kind", str "seed"; "seed", str (string trial.Seed)
                                      "initialGaugeBonuses", obj (List.map2 (fun actor bonus -> actor, intNode bonus) actors trial.BonusPoints)]
                    Some(projectWitness world trial.Seed replay history)
                if capture then
                    match trial.Outcome with
                    | InitialGaugeOutcome.Won when win.IsNone -> win <- retain ()
                    | InitialGaugeOutcome.Lost when loss.IsNone -> loss <- retain ()
                    | _ -> ()
            match InitialGaugeAnalysis.runObserving observe settings world with
            | Error message -> invalid message
            | Ok report ->
                let lower = report.WinMass
                let known = sum [lower; report.LossMass; report.DrawMass]
                let upper = add lower (sum [report.UnrunMass; report.UnresolvedMass; report.ErrorMass])
                let verdict =
                    if not (greater threshold lower) then "success"
                    elif greater threshold upper then "failure"
                    else "undetermined"
                let evidence = (InitialGaugeProtocol.project settings.MaxSamples report).AsObject()
                evidence["complete"] <- flag (known = one)
                (lower, upper),
                obj ["verdict", str verdict; "goalObservations", array id []
                     "evidence", evidence
                     "success", obj ["lower", rational lower; "upper", rational upper]
                     "observedMass", rational known
                     "victoryRate", optional rational (if known = one then Some lower else None)
                     "expectedSurvivors", null; "expectedDamage", null
                     if capture then "witnesses", obj ["win", optional id win; "loss", optional id loss]]
        let evaluateLegacy capture (world: Scenario) select input =
            let threshold, goals, eligible, requested, _ = AnalysisProtocol.readEvaluationWith select world input cases
            let observations = ResizeArray<_>()
            let mutable win = None
            let mutable loss = None
            let retain replay (history: SearchHistory) =
                if capture && history.Path.DamageCoverage.UnquantifiedContacts = 0 then
                    match history.Path.End with
                    | PathEnd.BattleFinished (Victory winner) when winner = team && win.IsNone -> win <- Some(replay, history)
                    | PathEnd.BattleFinished (Victory winner) when winner <> team && loss.IsNone -> loss <- Some(replay, history)
                    | _ -> ()
            let observe seed verdict history =
                if capture && verdict <> Verdict.Unknown then retain (DiagnosticReplay.Seed seed) history
            let evaluateEligibility history =
                match requested with
                | AnalysisProtocol.SeedEvaluation _ -> observations.Add(measure history)
                | _ -> ()
                let verdict = eligible history
                match terminalOnly, verdict, history.Path.End with
                | true, Verdict.Yes, (PathEnd.ScenarioTurnLimit | PathEnd.DepthLimit) -> Verdict.Unknown
                | _ -> verdict
            let evaluation =
                match requested with
                | AnalysisProtocol.ExactEvaluation exact ->
                    let settings =
                        if terminalOnly then { exact.Settings with Window = Some { ThroughTime = None; StopAt = [WindowBoundary.BattleEnd] } }
                        else exact.Settings
                    AnalysisProtocol.ExactEvaluation { exact with Settings = settings; RetainLeaves = true }
                | value -> value
            let verdict, evidence, goals =
                AnalysisProtocol.evaluateObservingSeeds observe world threshold goals evaluateEligibility evaluation
                |> function Ok value -> value | Error message -> Verdict.Unknown, InverseEvidence.Error message, array id []
            let bounds, samples =
                match evidence with
                | InverseEvidence.SeedResults seed ->
                    let requested = seed.Samples.Length + seed.UnrunSeeds.Length
                    let weight = divide one (Rational.ofInt requested)
                    (seed.SuccessLowerBound, seed.SuccessUpperBound), (observations |> Seq.map (fun row -> weight, row) |> Seq.toList)
                | InverseEvidence.ExactResult exact ->
                    let result = exact.Summary.Value
                    let rows =
                        exact.Leaves |> List.choose (fun leaf ->
                            match leaf.Disposition, leaf.History with
                            | ExactDisposition.Succeeded _, Some history
                            | ExactDisposition.Failed _, Some history ->
                                if capture then retain (DiagnosticReplay.Exact(leaf.Weight, leaf.Route)) history
                                Some(leaf.Weight, measure history)
                            | ExactDisposition.Indeterminate, Some history
                            | ExactDisposition.ConstraintExcluded, Some history -> Some(leaf.Weight, measure history)
                            | _ -> None)
                    (result.SuccessLowerBound, result.SuccessUpperBound), rows
                | _ -> (zero, one), []
            let mass = samples |> Seq.map fst |> sum
            let mean project = samples |> Seq.map (fun (weight, sample) -> multiply weight (project sample)) |> sum
            let fullMean project = if mass = one then Some(mean project) else None
            let modeledDamage =
                if mass = one && List.forall (fun (_, (_, _, amount)) -> Option.isSome amount) samples then
                    fullMean (fun (_, _, amount) -> amount.Value)
                else None
            let lower, upper = bounds
            let project (replay, history) =
                let seed = match replay with DiagnosticReplay.Seed seed -> seed | _ -> world.Seed
                projectWitness world seed (diagnosticReplay replay) history
            bounds, obj ["verdict", str (AnalysisProtocol.verdictLabel verdict evidence); "goalObservations", goals
                         "evidence", AnalysisProtocol.inverseEvidence detail evidence
                         "success", obj ["lower", rational lower; "upper", rational upper]
                         "observedMass", rational mass; "victoryRate", optional rational (fullMean (fun (v, _, _) -> v))
                         "expectedSurvivors", optional rational (fullMean (fun (_, n, _) -> n))
                         "expectedDamage", optional rational modeledDamage
                         if capture then "witnesses", obj ["win", optional project win; "loss", optional project loss]]
        let evaluate capture world ally rival =
            let input, select = options world ally rival
            match stratified with
            | Some settings -> evaluateStratified capture world select input settings
            | None -> evaluateLegacy capture world select input
        let average rows = divide (sum rows) (Rational.ofInt (List.length rows))
        let bounds lower upper = obj ["lower", rational lower; "upper", rational upper]
        let aggregate pairs =
            let lower, upper = List.unzip pairs
            let weighted values = weights |> Option.map (fun w -> List.map2 multiply values w |> sum)
            obj ["mean", bounds (average lower) (average upper)
                 "worst", bounds (List.reduce minR lower) (List.reduce minR upper)
                 "weighted", (match weighted lower, weighted upper with Some lo, Some hi -> bounds lo hi | _ -> null)]
        let results =
            policies |> List.map (fun (policyId, ally) ->
                let rows = hypotheses |> List.map (fun (id, world, rival, _) -> evaluate (witnessCase = Some(policyId, id)) world ally rival)
                policyId, List.map fst rows, List.map snd rows)
        let oracle =
            hypothesisIds |> List.mapi (fun index id ->
                let scores = results |> List.map (fun (policy, values, _) -> policy, values[index])
                let winner, (lower, _) =
                    scores |> List.reduce (fun ((_, (best, _)) as previous) ((_, (candidate, _)) as next) ->
                        if greater candidate best then next else previous)
                let upper = scores |> List.map (snd >> snd) |> List.reduce maxR
                (lower, upper), obj ["hypothesisId", str id; "policyId", str winner; "success", bounds lower upper])
        obj ["kind", str "opponent_hypothesis_evaluation"; "engine", str engine; "teamId", str team
             "hypotheses", array id (hypothesisIds |> List.mapi (fun i id ->
                 obj ["id", str id; "weight", optional rational (weights |> Option.map (fun rows -> rows[i]))]))
             "policies", results |> array (fun (policyId, values, rows) ->
                 obj ["id", str policyId; "information", str "public_legal_choices"
                      "results", array id rows; "aggregate", aggregate values])
             "completeInformation", obj ["information", str "hypothesis_id"; "results", array snd oracle; "aggregate", aggregate (List.map fst oracle)]]

    let run engine validateDepth baseline assemble request =
        runPrepared engine validateDepth baseline Map.empty assemble request
