namespace BattleLab.Benchmarks

open System
open System.IO
open System.Reflection
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Content
open BattleLab.Dsl
open BenchmarkDotNet.Attributes
open BenchmarkDotNet.Running

module Fixtures =
    let ok = function Ok value -> value | Error error -> failwithf "%A" error

    let lines =
        let read name = name, File.ReadAllText(Path.Combine(AppContext.BaseDirectory,name))
        lazy [read "relay-content.battle"; read "relay-scenario.battle"]

    let runPrepared simulation actions =
        let rec loop remaining turns events skills state =
            match Scenario.advance state |> ok with
            | TurnAdvanced(next, trace) -> collect remaining turns events skills next trace
            | InputRequired decision ->
                match remaining with
                | (actor,choice)::rest when actor = decision.Action.Turn.ActorId ->
                    match Scenario.submit choice decision |> ok with
                    | TurnAdvanced(next, trace) -> collect rest turns events skills next trace
                    | step -> failwithf "Unexpected submission: %A" step
                | _ -> failwith "Missing or out-of-order fixture choice"
            | TurnLimitReached final | SimulationEnded(final,_) ->
                if not (List.isEmpty remaining) then failwith "Fixture did not consume its choices"
                final.State, turns, skills, events
        and collect remaining turns events skills next trace =
            let actions = trace |> List.sumBy (function ActionStarted _ -> 1 | _ -> 0)
            loop remaining (turns+1) (events+List.length trace) (skills+actions) next
        loop actions 0 0 0 simulation

    let standalone count =
        let fighters =
            [ for i in 1..count ->
                let team = if i <= count / 2 then "blue" else "red"
                let gauge = if i = 1 then 100 else 50
                $"(fighter u{i} unit {team} (gauge {gauge}) (attack 20))" ] |> String.concat " "
        let definition =
            if count = 2 then "(effect hit (targets chosen (damage 10)))"
            else "(effect hit (targets chosen (scaled_damage (stat actor attack) 1 (penetration 20%)))) (effect ward (targets self (apply shield 7)))"
        [ "generated", $"(status shield (interceptor incoming 0 (shield))) (unit unit (stats (speed 100) (max_hp 100)) (skill hit (input_targets enemies 1) {definition})) (scenario (seed 42) (max_turns 1) {fighters} (act u1 hit u{count}))" ]

[<MemoryDiagnoser>]
type RelayBenchmarks() =
    let mutable source = []
    let mutable scenario = Unchecked.defaultof<Scenario>
    let mutable prepared = Unchecked.defaultof<Simulation>
    let mutable decision = Unchecked.defaultof<SimulationDecision>
    let mutable setupDefinition = Unchecked.defaultof<UnitDefinition>
    let mutable setupInput = Unchecked.defaultof<UnitConfig>

    [<GlobalSetup>]
    member _.Setup() =
        source <- Fixtures.lines.Value
        scenario <- Dsl.loadMany source |> Fixtures.ok
        prepared <- Scenario.prepare scenario |> Fixtures.ok
        let _,turns,skills,events = Fixtures.runPrepared prepared scenario.Actions
        printfn "Relay workload: turns=%d actions=%d events=%d" turns skills events
        if turns <> 5 then failwith "Unexpected relay turn count"
        let first =
            match Scenario.advance prepared |> Fixtures.ok with
            | InputRequired next -> next
            | _ -> failwith "Expected decision"
        let next =
            match Scenario.submit (snd scenario.Actions.Head) first |> Fixtures.ok with
            | TurnAdvanced(state,_) -> state
            | _ -> failwith "Expected turn"
        decision <-
            match Scenario.advance next |> Fixtures.ok with
            | InputRequired next -> next
            | _ -> failwith "Expected branching decision"
        let c = scenario.Units |> List.find (fun unit -> unit.Input.Participant.Combatant.Id = "c")
        setupDefinition <-
            { c.Definition with
                Defaults = None
                Element = None
                InnateImmunities = Set.empty
                Skills = c.Skills |> Map.map (fun id skill ->
                    { Base = skill; Levels = if id = "blitz" then [[SetSkillCooldown 3]] else [] })
                Unlocks = [Equipment "relay","blitz",[SetSkillCooldown 3]] }
        setupInput <- c.Input

    [<Benchmark>]
    member _.ParseAndValidate() = Dsl.loadMany source |> Fixtures.ok

    [<Benchmark>]
    member _.ConfigureUnit() = Content.configure setupDefinition setupInput |> Fixtures.ok

    [<Benchmark>]
    member _.Prepare() = Scenario.prepare scenario |> Fixtures.ok

    [<Benchmark>]
    member _.ExecutePrepared() = Fixtures.runPrepared prepared scenario.Actions

    [<Benchmark>]
    member _.EndToEnd() = Dsl.loadMany source |> Fixtures.ok |> Scenario.run |> Fixtures.ok

    [<Benchmark>]
    member _.BranchOnce() = Scenario.submit (snd scenario.Actions[1]) decision |> Fixtures.ok

    [<Benchmark(OperationsPerInvoke = 10)>]
    member _.BranchTen() =
        for i in 1..10 do
            let choice = { SkillId = "blitz"; BurstLevel = 0; Targets = [if i % 2 = 0 then "z" else "y"] }
            Scenario.submit choice decision |> Fixtures.ok |> ignore

    [<Benchmark(OperationsPerInvoke = 100)>]
    member _.BranchHundred() =
        for i in 1..100 do
            let choice = { SkillId = "blitz"; BurstLevel = 0; Targets = [if i % 2 = 0 then "z" else "y"] }
            Scenario.submit choice decision |> Fixtures.ok |> ignore

[<MemoryDiagnoser>]
type BattleBenchmarks() =
    let mutable scenario = Unchecked.defaultof<Scenario>
    let mutable prepared = Unchecked.defaultof<Simulation>

    [<Params(2,4)>]
    member val Units = 2 with get,set

    [<GlobalSetup>]
    member self.Setup() =
        scenario <- Fixtures.standalone self.Units |> Dsl.loadMany |> Fixtures.ok
        prepared <- Scenario.prepare scenario |> Fixtures.ok
        let _,turns,skills,events = Fixtures.runPrepared prepared scenario.Actions
        printfn "Battle workload: units=%d turns=%d actions=%d events=%d" self.Units turns skills events

    [<Benchmark>]
    member _.Execute() = Fixtures.runPrepared prepared scenario.Actions

[<MemoryDiagnoser>]
type ScheduleBenchmarks() =
    let mutable normal = Unchecked.defaultof<BattleState>
    let mutable excess = Unchecked.defaultof<BattleState>
    let mutable extra = Unchecked.defaultof<BattleState>
    let rules =
        { Choices = fun _ _ -> [{ SkillId = "wait"; BurstLevel = 0; Targets = [] }]
          Effects = fun _ -> []
          ResolveTargets = fun _ action -> Some action.Choice.Targets
          OnEvent = fun _ _ _ -> [] }

    [<Params(2,4,8)>]
    member val Units = 2 with get,set

    [<GlobalSetup>]
    member self.Setup() =
        normal <-
            [ for i in 1 .. self.Units ->
                { Combatant = { Id = string i; Name = string i; Speed = 90m + decimal i; InitialGauge = decimal (5*i) }
                  MaxHp = 100; Team = (if i = 1 then "a" else "b"); BattleType = None } ]
            |> Battle.initialize |> Fixtures.ok
        excess <- { normal with Units = Map.add "1" { normal.Units["1"] with Gauge = Rational.ofInt 150 } normal.Units }
        extra <- { normal with ExtraTurn = Some "1" }

    [<Benchmark>]
    member _.Normal() = Battle.advance rules normal

    [<Benchmark>]
    member _.Excess() = Battle.advance rules excess

    [<Benchmark>]
    member _.Extra() = Battle.advance rules extra

[<MemoryDiagnoser>]
type ModifierBenchmarks() =
    let mutable state = Unchecked.defaultof<BattleState>

    [<Params("none","few","many","dynamic","captured")>]
    member val Mode = "none" with get,set

    [<GlobalSetup>]
    member self.Setup() =
        let count = match self.Mode with "none" -> 0 | "many" -> 20 | "few" -> 3 | _ -> 5
        let condition,timing =
            match self.Mode with
            | "dynamic" -> "living_other_ally","dynamic"
            | "captured" -> "living_other_ally","on_application"
            | _ -> "always","dynamic"
        let statuses =
            [ for i in 1..count -> $"(status s{i} (modifier attack flat 2 {condition} {timing}))" ] |> String.concat " "
        let operations = [ for i in 1..count -> $"(targets self (apply s{i}))" ] |> String.concat " "
        let source = $"{statuses} (unit unit (stats (speed 100) (max_hp 100) (attack 10)) (skill prep (effect buffs (sequence {operations})))) (scenario (seed 0) (max_turns 1) (fighter a unit blue (gauge 100)) (fighter b unit blue) (fighter e unit red) (act a prep))"
        state <- (Dsl.load "generated" source |> Fixtures.ok |> Scenario.run |> Fixtures.ok).State
        if EffectiveStats.value state state.Units["a"] AttackStat <> Rational.ofInt (10 + 2*count) then
            failwith "Unexpected effective stat"

    [<Benchmark>]
    member _.EffectiveAttack() = EffectiveStats.value state state.Units["a"] AttackStat

[<MemoryDiagnoser>]
type DamageBenchmarks() =
    let mutable decision = Unchecked.defaultof<SimulationDecision>
    let choice = { SkillId = "strike"; BurstLevel = 0; Targets = ["b"] }

    [<Params("simple","scaled","shield","share","combined")>]
    member val Mode = "simple" with get,set

    [<GlobalSetup>]
    member self.Setup() =
        let setup =
            match self.Mode with
            | "shield" -> "(targets chosen (apply shield 8)) (targets chosen (apply floor))"
            | "share" -> "(targets (highest enemies defense) (apply guard))"
            | "combined" -> "(targets chosen (apply shield 8)) (targets chosen (apply floor)) (targets (highest enemies defense) (apply guard))"
            | _ -> ""
        let hit = if self.Mode = "scaled" then "(scaled_damage (stat actor attack) 2)" else "(damage 20)"
        let source = $"(status shield (interceptor incoming 5 (shield))) (status floor (interceptor incoming 0 (retain_hp 90))) (status guard (interceptor other_ally_incoming 0 (share 1/4))) (unit caster (stats (speed 100) (max_hp 100) (attack 20)) (skill prep (effect setup (sequence {setup} (targets self (extra_turn))))) (skill strike (effect hit (targets chosen {hit})))) (unit victim (stats (speed 100) (max_hp 100)) (skill wait)) (scenario (seed 42) (max_turns 2) (fighter a caster blue (gauge 100) (critical_rate 50%%)) (fighter b victim red) (fighter c victim red (defense 5)) (act a prep b) (act a strike b))"
        let scenario = Dsl.load "generated" source |> Fixtures.ok
        let prepared = Scenario.prepare scenario |> Fixtures.ok
        let next =
            match Scenario.advance prepared |> Fixtures.ok with
            | InputRequired input ->
                match Scenario.submit (snd scenario.Actions.Head) input |> Fixtures.ok with
                | TurnAdvanced(state,_) -> state
                | _ -> failwith "Expected completed setup"
            | _ -> failwith "Expected setup decision"
        decision <-
            match Scenario.advance next |> Fixtures.ok with
            | InputRequired input -> input
            | _ -> failwith "Expected strike decision"
        Scenario.submit choice decision |> Fixtures.ok |> ignore

    [<Benchmark>]
    member _.ResolveStrike() = Scenario.submit choice decision

[<MemoryDiagnoser>]
type FormulaBenchmarks() =
    let r = Rational.ofInt
    let input =
        { ScalingStat = r 55; SkillMultiplier = r 2; BaseBonus = r 0
          Defense = r 80; Penetration = Rational.ofDecimal 0.25m; CriticalDamage = Rational.ofDecimal 1.5m
          DamageIncrease = r 0; DamageReduction = r 0; CriticalDamageReduction = r 0
          AttackerElement = Neutral; DefenderElement = Neutral; FinalDamageIncrease = r 0; FinalDamageReduction = r 0 }

    [<Benchmark>]
    member _.Calculate() = DamageFormula.calculate true input

[<MemoryDiagnoser>]
type AnalysisComponentBenchmarks() =
    let mutable state = Unchecked.defaultof<BattleState>
    let mutable unit = Unchecked.defaultof<BattleUnit>
    let mutable events = []
    let mutable nextHp = 0
    let mutable add = Unchecked.defaultof<Func<Rational, Rational, Rational>>
    let mutable compare = Unchecked.defaultof<Func<Rational, Rational, int>>
    let fraction = Rational.tryCreate 23701I 9973I |> Option.get
    let rate = Rational.tryCreate 19331I 4943I |> Option.get

    [<GlobalSetup>]
    member _.Setup() =
        let scenario = Dsl.loadMany Fixtures.lines.Value |> Fixtures.ok
        let prepared = Scenario.prepare scenario |> Fixtures.ok
        state <- prepared.State
        let id = state.Order.Head
        unit <- state.Units[id]
        nextHp <- unit.Hp - 1
        events <- (Scenario.run scenario |> Fixtures.ok).Events
        let rationalModule = typeof<Rational>.Assembly.GetType("BattleLab.Engine.RationalModule", true)
        let binding = BindingFlags.Static ||| BindingFlags.NonPublic ||| BindingFlags.Public
        add <- rationalModule.GetMethod("add", binding).CreateDelegate<Func<Rational, Rational, Rational>>()
        compare <- rationalModule.GetMethod("compare", binding).CreateDelegate<Func<Rational, Rational, int>>()
        if add.Invoke(fraction, rate).Denominator <= 1I || compare.Invoke(fraction, rate) >= 0 then
            failwith "Unexpected rational probe operands."

    [<Benchmark>]
    member _.RecordCopy() = { unit with Hp = nextHp }

    [<Benchmark>]
    member _.MapLookup() = state.Units[unit.Id]

    [<Benchmark>]
    member _.StateAndUnitCopy() = { state with Units = Map.add unit.Id { unit with Hp = nextHp } state.Units }

    [<Benchmark(OperationsPerInvoke = 2)>]
    member _.ListQueueTwoPops() =
        match events with _ :: _ :: tail -> tail | _ -> failwith "Expected an event trace."

    [<Benchmark>]
    member _.ReverseTrace() = List.rev events

    [<Benchmark>]
    member _.RationalAddAndNormalize() = add.Invoke(fraction, rate)

    [<Benchmark>]
    member _.RationalCompare() = compare.Invoke(fraction, rate)

module Program =
    [<EntryPoint>]
    let main args =
        BenchmarkSwitcher.FromAssembly(typeof<RelayBenchmarks>.Assembly).Run(args) |> ignore
        0
