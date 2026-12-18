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

let private composeWith (amend: string -> string -> string) selection extra openerExtra situation =
    let documents =
        selection |> List.map (fun id ->
            let file,baseText = read (Path.Combine(pack, "units", id + ".battle"))
            let text = amend id baseText
            if id <> "maxwell" then file,text
            else
                let text = text.TrimEnd()
                file,text.Insert(text.Length-1, "\n" + fields + openerExtra))
    Dsl.loadMany ((("chain-open-definition.battle", opener) :: ("chain-fixture.battle", extra+situation) :: documents) @ statuses.Value)
    |> ok

let private compose = composeWith (fun _ text -> text)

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
        eq (false, Some AttackSkill, true, 0, 4)
            (chain.Base.Selectable, chain.Base.Classification, chain.Base.DamagePolicy.IsArea, chain.Base.ChainCost, chain.Levels.Length)
        match chain.Base.InputTargets with
        | IfTargets(EffectAst.Compare(EffectAst.TargetCount enemies, EffectAst.Greater, EffectAst.Number zero), NoInput, SelectTargets(fallback, 1)) ->
            eq (EffectAst.Enemies, LivingOnly, Rational.ofInt 0, enemies) (enemies.Source, enemies.Life, zero, fallback)
        | other -> failwithf "Expected living-enemy chain guard, found %A" other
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

[<TestCase(3, "g m r n", 3, 1)>]
[<TestCase(4, "g m r n", 4, 1)>]
[<TestCase(4, "m g r n", 4, 2)>]
let gnosisNellaChainExecutesGrowthWgAndOnlyFirstPositionExtraDamage growth order wg position =
    let extra = """
(unit d2-target (stats (speed 5) (max_hp 10000)) (skill wait (input_targets none)))
"""
    let scenario = $"""
(scenario (seed 4) (max_turns 1) (team_cp blue 50)
 (fighter m maxwell blue (gauge 100))
 (fighter g gnosis-nella blue (growth {growth}) (levels (chain-strike 1)))
 (fighter r rey blue (growth 3))
 (fighter n noa blue (growth 3))
 (fighter x d2-target red (weakness_gauge 30))
 (fighter y d2-target red (weakness_gauge 30))
 (act m chain-open {order}))
"""
    let result = compose ["maxwell";"gnosis-nella";"rey";"noa"] extra "" scenario |> Scenario.run |> ok
    let trace = members result |> List.find (fun t -> t.Action.ActorId = "g")
    eq position trace.Chain.Value.Position
    eq [("x",wg);("y",wg)] (gauges result "g")
    eq false (result.State.Units["g"].Statuses.ContainsKey "outerplane-chain-transcendent-wg")
    let additional =
        result.Events |> List.choose (function
            | DamageResolved damage when damage.Context.Profile.Kind = AdditionalDamage
                                         && (damage.Context.Origin |> Option.exists (fun a -> a.Id = trace.Id)) ->
                Some(damage.Context.TargetId, damage.HpLost)
            | _ -> None) |> List.sort
    eq (if position = 1 then [("x",800);("y",800)] else []) additional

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

[<TestCase(false)>]
[<TestCase(true)>]
let awakeMandalaUsesTheExistingPostChainTurnBoundary useCommon =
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
    let selection = ["maxwell";"mystic-sage-ame";"rey";"noa"]
    let scenario =
        if useCommon then
            let common = """
(chain_opener chain-open (chain_cost 50) (member_count 4) (member_skill chain-strike) (normal_turn_only true))
"""
            let enabled = source.Replace("(team_cp blue 50)", "(team_cp blue 50) (enable_chain chain-open (openers m) (members m a r n))")
            let documents = selection |> List.map (fun id -> read (Path.Combine(pack, "units", id + ".battle")))
            Dsl.loadMany (("common-opener.battle", common) :: ("chain-fixture.battle", idle+enabled) :: (documents @ statuses.Value))
            |> ok
        else compose selection idle "" source
    let result = Scenario.run scenario |> ok
    let traces = useTraces result
    eq ["time-of-enlightenment";"chain-open";"chain-strike";"chain-strike";"chain-strike";"chain-strike";"repent"]
        (traces |> List.map (fun t -> t.Action.Choice.SkillId))
    eq ["r";"a";"m";"n"] (members result |> List.map (fun t->t.Action.ActorId))
    eq Reaction traces[6].Action.Kind
    let boundaries =
        result.Events |> List.choose (function
            | ActionFinished action when action.Kind = ChainMember -> Some action.ActorId
            | ChainFinished _ -> Some "chain"
            | SkillUsed trace when trace.Action.Choice.SkillId = "repent" -> Some "repent"
            | _ -> None)
    eq ["r";"a";"m";"n";"chain";"repent"] boundaries

let private reviewTarget = """
(unit d2-review-target (element earth) (stats (speed 1) (max_hp 90000) (defense 0) (resilience 75))
 (skill wait (input_targets none)))
"""

let private testMarker id body =
    $"(status {id} (category unique) (dispellable false) {body})"

let private withFormerStrikeModifier slug id enabled =
    fun unit (text: string) ->
        if not enabled || unit <> slug then text
        else
            let at = text.IndexOf("   (effect chain-contact", System.StringComparison.Ordinal)
            text.Insert(at, $"   (effect review-former (targets self (apply {id})))\n")

let private hitsBy result actor =
    let trace = members result |> List.find (fun t -> t.Action.ActorId=actor)
    result.Events |> List.choose (function
        | AttackHit info when info.Result.Context.Origin |> Option.exists (fun t->t.Id=trace.Id) ->
            Some(info.TargetId, info.HpLost, info.Result.Context.Profile.IsCritical, info.ClipLandedHits)
        | _ -> None)

let private againstTwo slug pilotStats order =
    let growth = if slug="core-fusion-snow" then 5 else 3
    $"""
(scenario (seed 19) (max_turns 1) (team_cp blue 50)
 (fighter m maxwell blue (gauge 100))
 (fighter a {slug} blue (attack 100) (growth {growth}) {pilotStats})
 (fighter r rey blue)
 (fighter n noa blue)
 (fighter x d2-review-target red (weakness_gauge 30))
 (fighter y d2-review-target red (weakness_gauge 30))
 (act m chain-open {order}))
"""

[<TestCase("ais-wallenstein", "critical_damage", "30/100")>]
[<TestCase("vera", "critical_rate", "50/100")>]
let formerCritModifierDoesNotChangeFixedNormalStrikeDamage slug stat amount =
    let id="d2-old-crit"
    let unitIds=["maxwell";slug;"rey";"noa"]
    let source=againstTwo slug "(critical_rate 100%) (critical_damage 250%) (damage_increase 0%)" "r a m n"
    let bare=compose unitIds reviewTarget "" source |> Scenario.run |> ok
    let former=composeWith (withFormerStrikeModifier slug id true) unitIds
                   (reviewTarget + testMarker id $"(modifier {stat} flat {amount} always dynamic)") "" source
               |> Scenario.run |> ok
    // The test-only reconstruction retains the modifier so the effective stat can also be inspected.
    let statKey=if stat="critical_damage" then CriticalDamageStat else CriticalRateStat
    eq false (bare.State.Units["a"].Statuses.ContainsKey id)
    Assert.That(EffectiveStats.value former.State former.State.Units["a"] statKey,
        Is.Not.EqualTo(EffectiveStats.value bare.State bare.State.Units["a"] statKey))
    let comparison = hitsBy bare "a" |> List.sort
    eq 2 comparison.Length
    eq true (comparison |> List.forall (fun (_,hp,critical,clips) -> hp>0 && not critical && clips.IsSome))
    eq comparison (hitsBy former "a" |> List.sort)
    let hasCriticalRoll (result: ScenarioResult) =
        let action = members result |> List.find (fun t -> t.Action.ActorId="a")
        result.Events |> List.exists (function
            | RandomDecision trace when trace.ActionId=Some action.Id ->
                match trace.Outcome with
                | ChanceDecided(ClipCriticalChance _, _) -> true
                | _ -> false
            | _ -> false)
    eq false (hasCriticalRoll bare)
    eq false (hasCriticalRoll former)
    eq [("x",3);("y",3)] (gauges bare "a")
    eq (gauges bare "a") (gauges former "a")

[<TestCase("rin")>]
[<TestCase("core-fusion-snow")>]
let formerForcedAdvantageCannotQuantifyAnUnquantifiedChainStrike slug =
    let id="d2-old-element"
    let unitIds=["maxwell";slug;"rey";"noa"]
    let source=againstTwo slug "" "r a m n"
    let bare=compose unitIds reviewTarget "" source |> Scenario.run |> ok
    let former=composeWith (withFormerStrikeModifier slug id true) unitIds
                   (reviewTarget + testMarker id "(attack_element_advantage all)") "" source
               |> Scenario.run |> ok
    let contacts result =
        let at=members result |> List.find (fun t->t.Action.ActorId="a")
        result.Events |> List.choose (function UnquantifiedAttackHit(t,target,_) when t.Id=at.Id -> Some target | _ -> None) |> List.sort
    eq false (bare.State.Units["a"].Statuses.ContainsKey id)
    eq true (former.State.Units["a"].Statuses.ContainsKey id)
    eq ["x";"y"] (contacts bare)
    eq (contacts bare) (contacts former)
    eq [] (hitsBy bare "a")
    eq [] (hitsBy former "a")
    let wg = if slug="core-fusion-snow" then 4 else 3
    eq [("x",wg);("y",wg)] (gauges bare "a")
    eq (gauges bare "a") (gauges former "a")

[<TestCase("kate",false,false)>]
[<TestCase("hilde",true,false)>]
[<TestCase("hilde",false,true)>]
let verifiedEffectivenessIsProportionalAndPersistsForTwoOfEachHoldersTurns slug teamWide wrongPosition =
    let id="outerplane-chain-effectiveness-double"
    let withProbe unit (text:string) =
        if unit=slug then
            let t=text.TrimEnd()
            t.Insert(t.Length-1, "\n (skill d2-review-wait (input_targets none))")
        else text
    let order = if wrongPosition then "r m a n" else "r m n a"
    let sample turns =
        let actions = "\n" + String.replicate (turns-1) " (act a d2-review-wait)\n"
        let source = $"""
(scenario (seed 20) (max_turns {turns}) (team_cp blue 50)
 (fighter m maxwell blue (gauge 100) (speed 1) (effectiveness 80))
 (fighter a {slug} blue (gauge 99) (speed 1000) (effectiveness 137))
 (fighter r rey blue (speed 1) (effectiveness 41))
 (fighter n noa blue (speed 1) (effectiveness 103))
 (fighter x d2-review-target red)
 (act m chain-open {order}){actions})
"""
        composeWith withProbe ["maxwell";slug;"rey";"noa"] reviewTarget "" source |> Scenario.run |> ok
    for turns in [1;2;3] do
        let result=sample turns
        let hasRemaining actor =
            result.State.Units[actor].Statuses |> Map.tryFind id |> Option.bind (fun xs -> xs.Head.RemainingTurns)
        let stat actor=EffectiveStats.value result.State result.State.Units[actor] EffectivenessStat
        let selfHeld=turns<3 && not wrongPosition
        eq (if selfHeld then Some(3-turns) else None) (hasRemaining "a")
        eq (Rational.ofInt (if selfHeld then 274 else 137)) (stat "a")
        for actor,original in ["m",80;"r",41;"n",103] do
            eq (if teamWide then Some 2 else None) (hasRemaining actor)
            eq (Rational.ofInt (if teamWide then original*2 else original)) (stat actor)
        eq (Rational.ofInt 0) (stat "x")

[<TestCase(false,195)>]
[<TestCase(true,260)>]
let kanonKeepsHisVerifiedOwnStrikeDefenseContributionWithoutLeavingAChainEndBuff hasExternalDef hp =
    let marker="outerplane-chain-defense-rate-50"
    let inject unit (text:string) =
        if not hasExternalDef || unit<>"kanon" then text
        else
            let t=text.TrimEnd()
            t.Insert(t.Length-1, "\n (passive (trigger review-def entered_battle owner 1 (targets self (apply_for outerplane-defense-up 2))))")
    let result =
        composeWith inject ["maxwell";"kanon";"rey";"noa"] reviewTarget ""
            (againstTwo "kanon" "(defense 100) (element earth) (damage_increase 0%)" "a r m n")
        |> Scenario.run |> ok
    let actual = hitsBy result "a" |> List.map (fun (id,damage,_,_) -> id,damage) |> List.sort
    eq [("x",hp);("y",hp)] actual
    let unit=result.State.Units["a"]
    eq false (unit.Statuses.ContainsKey marker)
    eq (Rational.ofInt (if hasExternalDef then 150 else 100)) (EffectiveStats.value result.State unit DefenseStat)
    let last = result.Events |> List.findIndex (function ActionFinished a when a.Kind=ChainMember && a.ActorId="n" -> true | _ -> false)
    let clear = result.Events |> List.findIndex (function StatusRemoved("a",id,_,EndCondition) when id=marker -> true | _ -> false)
    let complete = result.Events |> List.findIndex (function ChainFinished _ -> true | _ -> false)
    eq true (last < clear && clear < complete)
