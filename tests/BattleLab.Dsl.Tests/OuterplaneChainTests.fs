module BattleLab.Dsl.OuterplaneChainTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private repo = Path.Combine(__SOURCE_DIRECTORY__, "../..")
let private pack = Path.Combine(repo, "content/packs/outerplane")
let private read path = path, File.ReadAllText path
let private fromPack folder = Directory.GetFiles(Path.Combine(pack,folder), "*.battle") |> Array.sort |> Array.map read |> Array.toList
let private statuses = lazy (fromPack "statuses")
let private units = ["rey"; "maxwell"; "noa"; "demiurge-delta"]
let private marker = "outerplane-chain-open-normal"

let private opener, fields =
    let source = File.ReadAllText(Path.Combine(repo, "scripts/outerplane-chain-opener.battle.in")).Replace("\r\n", "\n")
    let parts = source.Split([|";; @UNIT_FIELDS@\n"|], System.StringSplitOptions.None)
    if parts.Length <> 2 then failwith "Invalid chain opener template"
    parts[0], parts[1].Replace("@MARKER@", marker).Replace("@COST@", "50")

let private compose selection extra openerExtra situation =
    let documents =
        selection |> List.map (fun id ->
            let file,text = read (Path.Combine(pack, "units", id + ".battle"))
            if id <> "maxwell" then file,text
            else
                let text = text.TrimEnd()
                file,text.Insert(text.Length-1, "\n" + fields + openerExtra))
    Dsl.loadMany ((("chain-open-definition.battle", opener) :: ("chain-fixture.battle", extra+situation) :: documents) @ statuses.Value)
    |> ok

let private dummy = """
(unit d2-target
 (stats (speed 5) (max_hp 90000))
 (element earth)
 (skill bite (slot 1) (input_targets enemies 1) (skill_class attack)
   (effect one (targets chosen (attack_contact))))
 (passive (trigger reply attack_contact enemy (per_battle 1)
   (target owner) (when (event_action_kind chain_member)) (counter_basic))))
"""
let private seededCooldown = """
 (passive (trigger seeded entered_battle owner 1 (targets self (set_cooldown mana-converter 4))))
"""
let private basic order cp growth rank initialWg =
    let source = $"""
(scenario (seed 4) (max_turns 1)
 (team_cp blue {cp})
 (fighter m maxwell blue (gauge 100) (ap 4) (growth 3))
 (fighter r rey blue (attack 100) (damage_increase 0%%) (growth {growth}) (levels (chain-strike {rank})))
 (fighter d demiurge-delta blue (growth 3))
 (fighter n noa blue (growth 3))
 (fighter x d2-target red (weakness_gauge {initialWg}))
 (fighter y d2-target red (weakness_gauge {initialWg}))
 (act m chain-open {order}))
"""
    compose units dummy seededCooldown source

let private useTraces (result: ScenarioResult) =
    result.Events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
let private members = useTraces >> List.filter (fun t -> t.Action.Kind=ChainMember)
let private changes result =
    result.Events |> List.choose (function WeaknessGaugeChanged(id,before,after,origin) -> Some(id,before-after,origin) | _ -> None)
let private gauges result actor =
    let origin = (members result |> List.find (fun t -> t.Action.ActorId=actor)).Id
    changes result |> List.choose (fun (id,n,p) -> if p=Some origin then Some(id,n) else None) |> List.sort

[<Test>]
let allRosterParticipantsCompileAndAreHiddenWithoutAnOpener () =
    let roster = Dsl.loadCatalog (fromPack "units" @ statuses.Value) |> ok
    let all = roster.Units |> List.map fst |> List.filter (fun u -> u.Skills.ContainsKey "chain-strike")
    eq 132 all.Length
    for unit in all do
        let chain = unit.Skills["chain-strike"]
        eq (false, NoInput, Some AttackSkill, true, 0, 4)
            (chain.Base.Selectable, chain.Base.InputTargets, chain.Base.Classification, chain.Base.DamagePolicy.IsArea, chain.Base.ChainCost, chain.Levels.Length)
        eq false (unit.Skills.ContainsKey "chain-open")

[<TestCase("r m d n", 2, 25, "d", 3)>]
[<TestCase("d r n m", 3, 0, "", 3)>]
[<TestCase("m n r d", 3, 0, "n", 8)>]
let realRolesPayOneCostAndUseExplicitPositionNotTheOpenerOrRoleOrder order cooldown finalCp next receiverWg =
    let result = basic order 50 3 1 30 |> Scenario.run |> ok
    let traces = useTraces result
    let chosen = (order:string).Split(' ') |> Array.toList
    eq ("m",Selected,None,false) (traces[0].Action.ActorId,traces[0].Action.Kind,traces[0].SkillClassification,traces[0].IsArea)
    let strikes = members result
    eq chosen (strikes |> List.map (fun t->t.Action.ActorId))
    eq [1;2;3;4] (strikes |> List.map (fun t->t.Chain.Value.Position))
    eq true (strikes |> List.forall (fun t -> t.IsArea && t.ParentAction=Some traces[0].Id))
    eq 1L result.State.TurnsConsumed
    eq [Counter;Counter] ((traces |> List.skip 5) |> List.map (fun a -> a.Action.Kind))
    eq cooldown result.State.Units["m"].Cooldowns["mana-converter"]
    eq 29 result.State.Units["m"].ActionPoints
    for actor in ["r";"d";"n"] do
        eq (if actor=next then 25 else 0) result.State.Units[actor].ActionPoints
    eq finalCp (result.State.TeamChainPoints |> Map.tryFind "blue" |> Option.defaultValue 0)
    eq [("x",receiverWg);("y",receiverWg)] (gauges result "d")
    let ledger = result.Events |> List.choose (function ChainPointsChanged("blue",before,after) -> Some(before,after) | _ -> None)
    eq (if finalCp=0 then [50,0] else [50,0;0,25]) ledger

[<TestCase(3,1,3,100)>]
[<TestCase(4,1,4,100)>]
[<TestCase(4,5,6,120)>]
let rawReyClipIsQuantifiedAndGrowthAndRankAreSettledOncePerTarget growth rank wg hp =
    let result = basic "r m d n" 50 growth rank 30 |> Scenario.run |> ok
    eq [("x",wg);("y",wg)] (gauges result "r")
    let ray = (members result).Head.Id
    let hits =
        result.Events |> List.choose (function
            | AttackHit info when info.Result.Context.Origin |> Option.exists (fun t->t.Id=ray) ->
                Some(info.Result.Context.TargetId,info.HpLost,info.ClipLandedHits)
            | _ -> None)
    eq [("x",hp,Some 11L);("y",hp,Some 11L)] (List.sort hits)
    // The source-backed trans WG marker is scoped to its chain skill.
    eq false (result.State.Units["r"].Statuses.ContainsKey "outerplane-chain-transcendent-wg")

[<Test>]
let realChainStillUsesTheExistingBreakTransition () =
    let result = basic "r m d n" 50 3 1 3 |> Scenario.run |> ok
    eq ["x";"y"] (result.Events |> List.choose (function BreakEntered id -> Some id | _ -> None) |> List.sort)
    eq ["x",3;"y",3] (gauges result "r")

[<Test>]
let noasUnresolvedOrdinaryClipStaysContactOnlyButLastUsesTheSourceFinishClip () =
    let source finish =
        basic (if finish then "r m d n" else "n m r d") 50 3 1 30 |> Scenario.run |> ok
    for finish in [false;true] do
        let result=source finish
        let trace = members result |> List.find (fun t->t.Action.ActorId="n")
        let clips =
            result.Events |> List.choose (function
                | AttackHit info when info.Result.Context.Origin |> Option.exists (fun a->a.Id=trace.Id) -> info.ClipLandedHits
                | _ -> None)
        eq (if finish then [2L;2L] else []) clips
        if not finish then
            eq 2 (result.Events |> List.filter (function UnquantifiedAttackHit(a,_,_) when a.Id=trace.Id -> true | _ -> false) |> List.length)

[<Test>]
let openingUsesExistingCPGateAndOnlyAPaidOrdinaryTurn () =
    let scenarios = [basic "r m d n" 49 3 1 30, false; basic "r m d n" 50 3 1 30, true]
    for scenario, expected in scenarios do
        let start = Scenario.prepare scenario |> ok
        let step, _ = Scenario.advanceUntilInput start |> ok
        match step with
        | InputRequired input ->
            let choices = Battle.enumerateChoices input.Action |> Seq.toList
            eq expected (choices |> List.exists (fun a -> a.SkillId="chain-open"))
            eq false (choices |> List.exists (fun a -> a.SkillId="chain-strike"))
        | other -> Assert.Fail(sprintf "Expected initial choice; got %A" other)

[<TestCase("",400)>]
[<TestCase("(equipment gnosis-nella-ee)",500)>]
[<TestCase("(equipment gnosis-nella-ee-plus10)",500)>]
let gnosisNellaChainReusesItsHpBasisAndOnlyConfirmedBossEquipmentBonus equipment expected =
    let extra = """
(unit d2-boss (stats (speed 5) (max_hp 90000)) (combat_tags boss) (skill wait (input_targets none)))
(unit d2-regular (stats (speed 5) (max_hp 90000)) (skill wait (input_targets none)))
"""
    let scenario = $"""
(scenario (seed 4) (max_turns 1) (team_cp blue 50)
 (fighter m maxwell blue (gauge 100))
 (fighter g gnosis-nella blue (max_hp 1000) (attack 1) (growth 3) {equipment})
 (fighter r rey blue (growth 3))
 (fighter n noa blue (growth 3))
 (fighter x d2-boss red)
 (fighter y d2-regular red)
 (act m chain-open g m r n))
"""
    let result = compose ["maxwell";"gnosis-nella";"rey";"noa"] extra "" scenario |> Scenario.run |> ok
    let trace = (members result).Head
    let hits =
        result.Events |> List.choose (function
            | AttackHit info when info.Result.Context.Origin |> Option.exists (fun t->t.Id=trace.Id) ->
                Some(info.Result.Context.TargetId,info.HpLost,info.ClipLandedHits)
            | _ -> None)
    eq [("x",expected,Some 7L);("y",400,Some 7L)] (List.sort hits)

[<TestCase(false)>]
[<TestCase(true)>]
let openerIsHiddenOnTheFollowingExtraTurnOrAfterLosingAnAlly deadAlly =
    let extra = """
 (skill d2-extra (input_targets none) (effect turn (targets self (extra_turn))))
 (passive (trigger d2-condition entered_battle owner 1
   (targets (where allies (battle_type target healer)) (damage 99999))))
"""
    let actions = if deadAlly then extra else extra.Substring(0,extra.IndexOf(" (passive"))
    let source = """
(scenario (seed 4) (max_turns 2)
 (team_cp blue 50)
 (fighter m maxwell blue (gauge 100))
 (fighter r rey blue)
 (fighter d demiurge-delta blue)
 (fighter n noa blue)
 (fighter x d2-target red))
"""
    let start = compose units dummy actions source |> Scenario.prepare |> ok
    let nextInput scenario =
        let result, _ = Scenario.advanceUntilInput scenario |> ok
        match result with
        | InputRequired request -> request
        | _ -> failwith "Expected an action choice."
    let hasOpen (request: SimulationDecision) =
        Battle.enumerateChoices request.Action |> Seq.exists (fun a -> a.SkillId="chain-open")
    let normal = nextInput start
    eq (not deadAlly) (hasOpen normal)
    if not deadAlly then
        let output = Scenario.submit {SkillId="d2-extra";BurstLevel=0;Targets=[]} normal |> ok
        let next =
            match output with
            | TurnAdvanced (next, _) -> next
            | _ -> failwith "Expected an extra turn."
        eq false (nextInput next |> hasOpen)

[<Test>]
let awakeMandalaUsesTheExistingPostChainTurnBoundary () =
    let idle = """
(unit d2-quiet (stats (speed 5) (max_hp 90000)) (skill wait (input_targets none)))
"""
    let source = """
(scenario (seed 19) (max_turns 2)
 (team_cp blue 50)
 (fighter m maxwell blue (gauge 99))
 (fighter a mystic-sage-ame blue (gauge 100))
 (fighter r rey blue)
 (fighter n noa blue)
 (fighter x d2-quiet red)
 (fighter y d2-quiet red)
 (act a time-of-enlightenment)
 (act m chain-open r a m n))
"""
    let result = compose ["maxwell";"mystic-sage-ame";"rey";"noa"] idle "" source |> Scenario.run |> ok
    let traces = useTraces result
    eq ["time-of-enlightenment";"chain-open";"chain-strike";"chain-strike";"chain-strike";"chain-strike";"repent"]
        (traces |> List.map (fun t -> t.Action.Choice.SkillId))
    eq ["r";"a";"m";"n"] (members result |> List.map (fun t->t.Action.ActorId))
    eq Reaction traces[6].Action.Kind
