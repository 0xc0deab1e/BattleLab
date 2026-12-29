module BattleLab.Dsl.LunaTests

open System.IO
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs")
let private white = "demiurge-luna-white-night"
let private polar = "demiurge-luna-polar-night"
let private attackUp = "outerplane-attack-up"
let private criticalUp = "outerplane-critical-up"
let private invincibility = "outerplane-invincibility"
let private immortality = "outerplane-immortality"
let private s1, s2, s3 = "heavens-fall", "abraxas", "moonlight-heralding-dawn"

let private lab = """
(status lab-buff (category buff) (duration owner_turn_start 3))
(status lab-unique (category unique) (duration owner_turn_start 3))
(status lab-debuff (category debuff) (duration owner_turn_start 3))
(status lab-forever (category buff) (duration permanent))
(status lab-until (category buff) (duration until holder_died))
(unit lab (stats (speed 1) (max_hp 100))
 (skill hold (input_targets none))
 (skill grant (input_targets allies 1)
  (effect statuses (each chosen (apply lab-buff) (apply lab-unique) (apply lab-debuff) (apply lab-forever) (apply lab-until))))
 (skill strike (input_targets enemies 1) (effect hit (targets chosen (damage 10))))
 (skill fixed (input_targets enemies 1) (effect hit (targets chosen (additional_damage 10))))
 (skill contact (input_targets enemies 1) (effect hit (targets chosen (attack_contact))))
 (skill cooperate (input_targets enemies 1)
  (effect assist (targets (where other_allies (has_status target demiurge-luna-polar-night))
     (follow_up heavens-fall chosen))))
 (skill ap-test (input_targets allies 1)
  (effect ap (each chosen (ap 10) (ap -100)))))
(unit witness (stats (speed 1) (max_hp 100))
 (skill hold (input_targets none))
 (skill counter-hit (input_targets enemies 1) (effect hit (targets chosen (damage 1))))
 (passive (trigger counter-next attack_contact enemy (per_action 1) (target owner) (kind counter)
   (targets (role event_source)) (use_skill counter-hit keep)))
 (passive (trigger revenge-next attack_contact enemy (per_action 1) (target owner) (kind revenge) (targets self (ap 2))))
 (passive (trigger swift-next attack_contact enemy (per_action 1) (target owner) (kind swift_response) (targets self (ap 4))))
 (passive (trigger observe-hit attack_contact enemy (per_action 1) (target owner) (targets self (gauge 2%p)))))
"""

let private fromPack id =
    let baseDir = Path.Combine(root,"outerplane")
    [ yield Path.Combine(baseDir,"units",id + ".battle")
      yield! Directory.EnumerateFiles(Path.Combine(baseDir,"statuses"), id + "-*.battle") |> Seq.sort ]
    |> List.map (fun file -> file, File.ReadAllText file)

let private lunaDocs =
    fromPack "demiurge-luna" @
    ([ "immortality"; "invincibility"; "attack-up"; "critical-up" ] |> List.map (fun id ->
        let file = Path.Combine(root, "outerplane/statuses", "outerplane-" + id + ".battle")
        file, File.ReadAllText file))


let private runCoefficient scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, "units/demiurge-luna.battle")
    let gearPath = Path.Combine(packRoot, "equipment/demiurge-luna-ee.battle")
    let gear = if File.Exists gearPath then [gearPath, File.ReadAllText gearPath] else []
    let content = (unitPath,File.ReadAllText unitPath)::(gear @ [for path in statuses -> path,File.ReadAllText path])
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

[<Test>]
let sharedImmortalityRefreshesAcrossSources () =
    let source = """
      (unit giver (stats (max_hp 100) (speed 100))
        (skill grant (input_targets allies 1) (effect shield (targets chosen (apply outerplane-immortality)))))
      (unit receiver (stats (max_hp 100) (speed 1)) (skill wait (input_targets none)))
      (scenario (seed 1) (max_turns 2)
        (fighter a giver blue (gauge 100))
        (fighter b giver blue (gauge 99))
        (fighter c receiver blue)
        (fighter enemy receiver red)
        (act a grant c)
        (act b grant c))
    """
    let result = BattleLab.Dsl.ChainPackFixtures.load (lunaDocs @ ["shared.battle", source]) |> ok |> Scenario.run |> ok
    let statuses = result.State.Units["c"].Statuses["outerplane-immortality"]
    eq 1 statuses.Length
    eq (Some 1) statuses.Head.RemainingTurns
let private scenario turns fighters actions =
    let fighters = (string fighters).Replace("demiurge-luna blue", "demiurge-luna blue (attack 10) (critical_rate 0)")
    let text = sprintf "(scenario (seed 99) (max_turns %d) %s %s)" turns fighters actions
    BattleLab.Dsl.ChainPackFixtures.load (lunaDocs @ ["luna-fixture.battle",lab + text]) |> ok

let private decision sim =
    match Scenario.advance sim |> ok with
    | InputRequired value -> value
    | step -> failwithf "Expected action decision: %A" step

let private choice skill level targets = { SkillId = skill; BurstLevel = level; Targets = targets }
let private submit skill level targets input =
    match Scenario.submit (choice skill level targets) input |> ok with
    | TurnAdvanced(next,events) -> next,events
    | step -> failwithf "Expected completed turn: %A" step

let private run skill targets = decision >> submit skill 0 targets
let private unit id (sim: Simulation) = sim.State.Units[id]
let private has id status sim = (unit id sim).Statuses.ContainsKey status
let private ct id skill sim = (unit id sim).Cooldowns |> Map.tryFind skill |> Option.defaultValue 0
let private gauge id sim = (unit id sim).Gauge
let private contacts events =
    events |> List.choose (function UnquantifiedAttackHit(trace,id,blocked) -> Some(trace.Action.Choice.SkillId,id,blocked) | DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> row.Context.Origin |> Option.map (fun trace -> trace.Action.Choice.SkillId,row.Context.TargetId,false) | _ -> None)
let private spells events =
    events |> List.choose (function SkillUsed trace -> Some(trace.Action.Kind, trace.Action.Choice.SkillId) | _ -> None)
let private setup(extra: string) = "(fighter luna demiurge-luna blue (gauge 100) " + extra + ") (fighter e lab red)"

[<Test>]
let whiteNightReductionIsRemovedAndRestoredByAbraxas () =
    // GV1.11.801 2000119_2_2 gives White Night 750 permille incoming reduction.
    let source = """
      (unit probe (stats (speed 100) (max_hp 90000) (attack 1000))
        (skill strike (input_targets enemies 1)
          (effect hit (targets chosen (integer_damage 1000 normal))))
        (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 10)
        (fighter u demiurge-luna blue (speed 100) (gauge 99) (attack 10) (defense 0)
          (critical_rate 0) (levels (abraxas 5)))
        (fighter e probe red (gauge 100))
        (act e strike u)
        (act u abraxas)
        (act u heavens-fall e)
        (act e strike u)
        (act u heavens-fall e)
        (act e wait)
        (act u abraxas)
        (act u heavens-fall e)
        (act u heavens-fall e)
        (act e strike u))
    """
    let result = BattleLab.Dsl.ChainPackFixtures.load (lunaDocs @ ["white-night-reduction.battle", source]) |> ok |> Scenario.run |> ok
    let hits =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = "u" -> Some(row.Context.Requested, row.HpLost)
            | _ -> None)
    eq [250, 250; 1000, 1000; 250, 250] hits
    let s1Clips = result.Events |> List.choose (function
        | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun t -> t.Action.ActorId="u" && t.Action.Choice.SkillId=s1) -> Some hit.ClipLandedHits
        | _ -> None)
    eq [Some 9L;Some 9L;Some 13L;Some 13L] s1Clips

[<TestCase(1,4,0)>]
[<TestCase(2,3,0)>]
[<TestCase(3,3,25)>]
[<TestCase(4,2,25)>]
[<TestCase(5,2,25)>]
let abraxasChangesOnceAndSharesCooldown level cooldown ap =
    let simulation = scenario 8 (setup (sprintf "(levels (abraxas %d))" level)) "" |> Scenario.prepare |> ok
    eq 0L simulation.State.TurnsConsumed
    eq true (has "luna" white simulation)
    eq false (has "luna" polar simulation)
    let next,_ = simulation |> run s2 []
    eq false (has "luna" white next)
    eq true (has "luna" polar next)
    eq (Some "luna") next.State.ExtraTurn
    eq cooldown (ct "luna" s2 next)
    eq ap (unit "luna" next).ActionPoints
    let rec cool current =
        if ct "luna" s2 current = 0 then current
        else
            let input = decision current
            eq "luna" input.Action.Turn.ActorId
            submit s1 0 ["e"] input |> fst |> cool
    let returned,_ = next |> cool |> run s2 []
    eq true (has "luna" white returned)
    eq false (has "luna" polar returned)

[<TestCase(1)>]
[<TestCase(2)>]
[<TestCase(4)>]
let polarUsesCapturedTargetsAndKeepsOneSkillId count =
    let enemies = [1..count] |> List.map (sprintf "(fighter e%d lab red)") |> String.concat " "
    let start = scenario 3 ("(fighter luna demiurge-luna blue (gauge 100)) " + enemies) "" |> Scenario.prepare |> ok
    let whiteInput = decision start
    eq (Some (Some 1, [for i in 1..count -> "e" + string i])) (whiteInput.Action.TargetCandidates(s3,0))
    let changed,_ = submit s2 0 [] whiteInput
    let polarInput = decision changed
    eq Extra polarInput.Action.Turn.Source
    eq (Some(Some 0,[])) (polarInput.Action.TargetCandidates(s3,0))
    match Scenario.submit (choice s3 0 ["e1"]) polarInput with
    | Error(InvalidActionTargets _) -> ()
    | other -> failwithf "Unexpected target submission: %A" other
    let finished,events = submit s3 0 [] polarInput
    eq count (contacts events |> List.length)
    eq (Rational.ofInt (25*count)) (gauge "luna" finished)
    eq (5-count) (ct "luna" s3 finished)
    eq 3 (ct "luna" s2 finished)
    eq [(Selected,s3)] (spells events)

[<TestCase("dark",true)>]
[<TestCase("light",false)>]
let whiteChecksElementAndAppliesQuantifiedDamage element expected =
    let fighters = sprintf "(fighter luna demiurge-luna blue (gauge 100)) (fighter e lab red (element %s) (speed 100) (gauge 99))" element
    let start = scenario 2 fighters "" |> Scenario.prepare |> ok
    let after,events = start |> run s3 ["e"]
    eq [(s3,"e",false)] (contacts events)
    eq expected (has "luna" invincibility after)
    eq (if expected then 64 else 70) (unit "e" after).Hp
    if expected then
        let active = events |> List.findIndex (function StatusApplied("luna", "outerplane-invincibility", _) -> true | _ -> false)
        let damage = events |> List.findIndex (function DamageResolved row when row.Context.TargetId = "e" -> true | _ -> false)
        eq true (active < damage)
    eq true (events |> List.exists (function DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> true | _ -> false))
    let final,_ = after |> run "strike" ["luna"]
    eq ((unit "luna" after).Hp - (if expected then 0 else 10)) (unit "luna" final).Hp

[<Test>]
let extendsTimedBuffsButNeverExtendsFormsOrOtherCategories () =
    let fighters = "(fighter ally lab blue (speed 200) (gauge 100)) (fighter luna demiurge-luna blue (gauge 100) (levels (abraxas 5))) (fighter e lab red)"
    let sim = scenario 2 fighters "" |> Scenario.prepare |> ok
    let afterGrant,_ = sim |> run "grant" ["luna"]
    let shifted,events = afterGrant |> run s2 []
    let dur id = (unit "luna" shifted).Statuses[id].Head.RemainingTurns
    eq (Some 3) (dur "lab-buff")
    eq (Some 2) (dur "lab-unique")
    eq (Some 2) (dur "lab-debuff")
    for id in [polar; "lab-forever"; "lab-until"] do eq None (dur id)
    eq ["lab-buff"] (events |> List.choose (function StatusDurationExtended(_,id,_,_) -> Some id | _ -> None))

[<TestCase(0,0)>]
[<TestCase(1,100)>]
[<TestCase(2,150)>]
[<TestCase(3,200)>]
let burstSpendsOnlyTheChosenCostAndUsesCumulativeEffects level cost =
    let fighters = setup "(growth 5) (ap 190)" + " (fighter f lab red)"
    let sim = scenario 1 fighters "" |> Scenario.prepare |> ok
    let input = decision sim
    let targets = if level = 3 then [] else ["e"]
    let final,events = submit s1 level targets input
    eq (215-cost) (unit "luna" final).ActionPoints
    eq 215 (unit "luna" sim).ActionPoints
    eq 0 (ct "luna" s1 final)
    eq true (has "luna" white final)
    eq (level >= 1) (has "luna" attackUp final)
    eq (level >= 2) (has "luna" criticalUp final)
    eq (level >= 3) (has "luna" immortality final)
    eq (Rational.ofInt 20) (gauge "luna" final)
    eq (if level = 3 then [(s1,"e",false);(s1,"f",false)] else [(s1,"e",false)]) (contacts events)
    if level >= 2 then
        let index predicate = events |> List.findIndex predicate
        let buff = index (function StatusApplied(_,id,_) when id = criticalUp -> true | _ -> false)
        let hit = index (function DamageResolved row when row.Context.Profile.Kind = AttackDamageKind -> true | _ -> false)
        eq true (buff < hit)

[<TestCase(3,200,2,3)>]
[<TestCase(5,99,0,1)>]
[<TestCase(5,149,1,2)>]
[<TestCase(5,199,2,3)>]
let rejectsUnaffordableOrLockedStages growth ap available invalid =
    let startingAp = if growth >= 5 then ap - 25 else ap
    let sim = scenario 1 (setup (sprintf "(growth %d) (ap %d)" growth startingAp)) "" |> Scenario.prepare |> ok
    let input = decision sim
    let choices = input.Options |> List.filter (fun option -> option.SkillId = s1 && option.Available)
    eq [0..available] (choices |> List.map _.BurstLevel)
    match Scenario.submit (choice s1 invalid (if invalid = 3 then [] else ["e"])) input with
    | Error(UnavailableBurst _) -> ()
    | other -> failwithf "Unexpected burst submission: %A" other
    eq ap input.Action.State.Units["luna"].ActionPoints
    let accepted,_ = submit s1 0 ["e"] input
    eq ap (unit "luna" accepted).ActionPoints

[<Test>]
let steppedAndBatchReplaySamePolarBurst () =
    let source = scenario 2 (setup "(growth 5) (ap 175)") "(act luna abraxas) (act luna heavens-fall (burst 3))"
    let batch = Scenario.run source |> ok
    let initial = Scenario.prepare source |> ok
    let afterShift,a = initial |> run s2 []
    let final,b = afterShift |> decision |> submit s1 3 []
    eq (initial.InitialEvents @ a @ b) batch.Events
    eq final.State batch.State
    eq true (has "luna" polar final)
    eq true (has "luna" attackUp final)
    eq (Rational.ofInt 20) (gauge "luna" final)

[<TestCase("", "strike", 0)>]
[<TestCase("(equipment demiurge-luna-ee)", "fixed", 0)>]
[<TestCase("(equipment demiurge-luna-ee)", "strike", 50)>]
[<TestCase("(equipment demiurge-luna-ee-plus10)", "contact", 50)>]
let equipmentUsesAttackContactsOnly equipment skill expected =
    let sim = scenario 1 (sprintf "(fighter luna demiurge-luna blue %s) (fighter e lab red (gauge 100))" equipment) "" |> Scenario.prepare |> ok
    let final,_ = sim |> run skill ["luna"]
    eq (Rational.ofInt expected) (gauge "luna" final)

[<Test>]
let equipmentReopensFourOwnerTurnsAfterFirstContact () =
    let sim = scenario 14 "(fighter luna demiurge-luna blue (speed 100) (equipment demiurge-luna-ee demiurge-luna-ee-plus10)) (fighter e lab red (speed 100) (gauge 100) (max_hp 1000))" "" |> Scenario.prepare |> ok
    let rec loop hits current =
        match Scenario.advance current |> ok with
        | TurnLimitReached _ -> List.rev hits
        | InputRequired input ->
            let next,events =
                if input.Action.Turn.ActorId = "e" then submit "contact" 0 ["luna"] input
                else submit s1 0 ["e"] input
            let fired = events |> List.exists (function EffectActivated trace -> trace.Action.Choice.SkillId = "luna-equipment-hit" | _ -> false)
            loop (if fired then (unit "luna" next).TurnsConsumed :: hits else hits) next
        | other -> failwithf "Unexpected step %A" other
    let activations = loop [] sim
    eq 0L activations.Head
    eq true (activations.Length >= 2)
    eq true (activations |> List.pairwise |> List.forall (fun (a,b) -> b-a >= 4L))

[<TestCase(false,false,true)>]
[<TestCase(true,false,false)>]
[<TestCase(true,true,true)>]
let gearOnlyBlocksCountersAgainstItsS3 geared useS1 counters =
    let equipment = if geared then "(equipment demiurge-luna-ee-plus10)" else ""
    let fighters = sprintf "(fighter luna demiurge-luna blue (gauge 100) %s) (fighter e witness red)" equipment
    let sim = scenario 1 fighters "" |> Scenario.prepare |> ok
    let final,events = sim |> run (if useS1 then s1 else s3) ["e"]
    eq counters (spells events |> List.contains (Counter,"counter-hit"))
    eq (Rational.ofInt 2) (gauge "e" final)
    eq 6 (unit "e" final).ActionPoints

let private s3Witness = """
(status s3-area-guard (category unique) (duration permanent)
  (interceptor incoming 0 (scale 50%) (kind attack) (area true)))
(unit area-witness (stats (speed 1) (max_hp 10000))
  (skill wait (input_targets none))
  (passive (trigger area-guard-entry entered_battle owner 1 (targets self (apply s3-area-guard))))
  (skill counter-hit (input_targets enemies 1) (effect hit (targets chosen (damage 1))))
  (passive (trigger s3-counter attack_hit enemy (per_action 1) (target owner) (kind counter)
    (targets (role event_source)) (use_skill counter-hit keep)))
  (passive (trigger s3-revenge attack_hit enemy (per_action 1) (target owner) (kind revenge) (targets self (ap 2))))
  (passive (trigger s3-swift attack_hit enemy (per_action 1) (target owner) (kind swift_response) (targets self (ap 4))))
  (passive (trigger area-action skill_used enemy (per_action 1) (when (event_area)) (targets self (ap 8))))
  (passive (trigger area-hit attack_hit enemy (per_action 1) (target owner) (when (event_area)) (targets self (ap 16)))))
"""

let private runS3WithWitness polarNight equipped (level: int) enemyCount (talisman: (string * int) option) =
    let equipment =
        [ if equipped = 1 then "demiurge-luna-ee"
          if equipped = 2 || equipped = 4 then "demiurge-luna-ee-plus10"
          if equipped >= 3 then $"(demiurge-luna-ee (enhancement {if equipped = 5 then 9 else 10}))"
          match talisman with
          | Some (id, enhancement) -> $"({id} (stars 6) (enhancement {enhancement}))"
          | _ -> () ]
        |> function [] -> "" | ids -> "(equipment " + String.concat " " ids + ")"
    let gearDocs =
        match talisman with
        | Some (id, _) ->
            let file = Path.Combine(root, "outerplane", "equipment", id + ".battle")
            [file, File.ReadAllText file]
        | None -> []
    let actions = if polarNight then $"(act l {s2}) (act l {s3})" else $"(act l {s3} first)"
    let second = if enemyCount = 2 then "(fighter second area-witness red (weakness_gauge 10))" else ""
    let fixture = $"""
    (scenario (seed 41) (max_turns {if polarNight then 2 else 1})
      (fighter l demiurge-luna blue (growth 3) (gauge 100) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels ({s3} {level})) {equipment})
      (fighter first area-witness red (weakness_gauge 10))
      {second}
      {actions})"""
    let scenario = BattleLab.Dsl.ChainPackFixtures.load (lunaDocs @ gearDocs @ ["s3-witness.battle", s3Witness + fixture]) |> ok
    let cast = scenario.Units |> List.find (fun configured -> configured.Definition.Id = "demiurge-luna")
    let attack = cast.Skills[s3].Effects |> List.find (fst >> (=) "attack") |> snd
    let polarFactor = [| 1790; 1890; 2040; 2190; 2390 |][level - 1]
    let whiteFactor = [| 3000; 3100; 3250; 3400; 3600 |][level - 1]
    let checkClip targetSource factor hits = function
        | EffectAst.ForTargets(target, EffectAst.DealScaledDamage damage) ->
            eq targetSource target.Source
            eq (EffectAst.Number (Rational.ofInt factor)) damage.Factor
            eq hits (damage.Hits |> List.map (fun (value, count, _) -> value, count))
        | _ -> Assert.Fail("Expected quantified S3 damage")
    match attack with
    | EffectAst.Choose(_, polar, white) ->
        checkClip EffectAst.Enemies polarFactor [(50, 1); (50, 1); (50, 1); (50, 1); (50, 1); (50, 15)] polar
        checkClip EffectAst.Chosen whiteFactor [(50, 6); (200, 1); (50, 10)] white
    | _ -> Assert.Fail("Expected form-dependent S3 damage")
    scenario |> Scenario.run |> ok

let private s3TraceAndHits (result: ScenarioResult) =
    let trace = result.Events |> List.pick (function SkillUsed trace when trace.Action.Choice.SkillId = s3 -> Some trace | _ -> None)
    let hits =
        result.Events |> List.choose (function
            | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun origin -> origin.Id = trace.Id) ->
                Some(hit.TargetId, hit.Result.Context.Requested, hit.Result.Context.Profile.Policy)
            | _ -> None)
        |> List.sortBy (fun (target, _, _) -> target)
    trace, hits

[<TestCase(false, 1, 300, 0, 2)>]
[<TestCase(false, 1, 300, 1, 2)>]
[<TestCase(false, 5, 360, 2, 2)>]
[<TestCase(true, 1, 179, 0, 2)>]
[<TestCase(true, 1, 179, 1, 2)>]
[<TestCase(true, 2, 189, 0, 2)>]
[<TestCase(true, 3, 204, 0, 2)>]
[<TestCase(true, 4, 219, 0, 2)>]
[<TestCase(true, 5, 239, 2, 2)>]
[<TestCase(true, 1, 179, 0, 1)>]
[<TestCase(true, 1, 179, 2, 1)>]
[<TestCase(false, 5, 360, 3, 2)>]
[<TestCase(false, 5, 360, 4, 2)>]
[<TestCase(true, 5, 239, 3, 2)>]
[<TestCase(true, 5, 239, 4, 2)>]
[<TestCase(true, 5, 239, 5, 2)>]
let s3KeepsFormTargetsAndDamageAndOnlySuppressesCounter polarNight level damage equipped enemyCount =
    let result = runS3WithWitness polarNight equipped level enemyCount None
    let trace, hits = s3TraceAndHits result
    let enemies = if enemyCount = 2 then ["first"; "second"] else ["first"]
    let targets = if polarNight then enemies else ["first"]
    eq (if polarNight then [] else ["first"]) trace.Action.Choice.Targets
    eq (List.map (fun target -> target, damage) targets) (hits |> List.map (fun (target, requested, _) -> target, requested))
    let mask = if equipped >= 2 && equipped <> 5 then Set.singleton SuppressCounter else Set.empty
    eq polarNight trace.IsArea
    hits |> List.iter (fun (_, _, policy) ->
        eq polarNight policy.IsArea
        eq false policy.PreventsRevival
        eq mask policy.SuppressedResponses)
    for target in enemies do
        let hit = List.contains target targets
        eq ((if polarNight then 8 else 0) + (if hit then 6 + (if polarNight then 16 else 0) else 0)) result.State.Units[target].ActionPoints
        eq (10000 - (if not hit then 0 elif polarNight then damage / 2 else damage)) result.State.Units[target].Hp
    let counters = result.Events |> List.choose (function SkillUsed t when t.Action.Kind = Counter -> Some t.Action.ActorId | _ -> None)
    eq (if equipped >= 2 && equipped <> 5 then [] else targets) (List.sort counters)
    eq (if polarNight then 5 - enemyCount else 5) result.State.Units["l"].Cooldowns[s3]

[<TestCase(false, 0, 0)>]
[<TestCase(true, 0, 30)>]
[<TestCase(true, 10, 39)>]
let s3MageAndExclusiveEquipmentUseActualActionScope polarNight enhancement gainedAp =
    let result = runS3WithWitness polarNight 2 1 1 (Some ("talisman-mages-charm", enhancement))
    eq gainedAp result.State.Units["l"].ActionPoints

[<TestCase(false, 7)>]
[<TestCase(true, 8)>]
let s3ProphetAndExclusiveEquipmentNeverApplySingleBonusToPolarNight polarNight remainingWg =
    let result = runS3WithWitness polarNight 2 1 1 (Some ("talisman-prophets-charm", 10))
    eq remainingWg result.State.Units["first"].WeaknessGauge.Value.Current
    eq 16 result.State.TeamChainPoints["blue"]

[<TestCase(false, 0, false)>]
[<TestCase(false, 1, false)>]
[<TestCase(false, 2, false)>]
[<TestCase(false, 3, true)>]
[<TestCase(true, 3, true)>]
let heavensFallBurstAreaPolicyFollowsPublishedAttackVariants polarNight burst isArea =
    let turns, transform = if polarNight then 2, "(act l abraxas)" else 1, ""
    let attack = if burst = 0 then "(act l heavens-fall first)" elif burst = 3 then "(act l heavens-fall (burst 3))" else $"(act l heavens-fall (burst {burst}) first)"
    let fixture = $"""
    (scenario (seed 41) (max_turns {turns})
      (fighter l demiurge-luna blue (growth 5) (gauge 100) (attack 100) (ap 200))
      (fighter first area-witness red) (fighter second area-witness red)
      {transform} {attack})"""
    let result =
        BattleLab.Dsl.ChainPackFixtures.load (lunaDocs @ ["burst-witness.battle", s3Witness + fixture]) |> ok
        |> Scenario.run |> ok
    let trace = result.Events |> List.pick (function SkillUsed t when t.Action.Choice.SkillId = s1 -> Some t | _ -> None)
    eq isArea trace.IsArea
    let hits = result.Events |> List.choose (function
        | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun origin -> origin.Id = trace.Id) ->
            Some(hit.TargetId, hit.Result.Context.Profile.Policy.IsArea)
        | _ -> None) |> List.sort
    eq (if isArea then ["first", true; "second", true] else ["first", false]) hits

[<TestCase(3, 0)>]
[<TestCase(4, 6)>]
let growthCriticalBonusAppliesToOtherAllies (growth: int) (points: int) =
    let sim =
        scenario 1 $"(fighter luna demiurge-luna blue (growth {growth})) (fighter ally lab blue (critical_rate 15%%)) (fighter foe lab red)" ""
        |> Scenario.prepare |> ok
    let critical id = EffectiveStats.value sim.State (unit id sim) CriticalRateStat
    eq (Rational.ofDecimal (decimal (15 + points) / 100m)) (critical "ally")
    eq (EffectiveStats.baseValue (unit "luna" sim) CriticalRateStat) (critical "luna")
    eq (EffectiveStats.baseValue (unit "foe" sim) CriticalRateStat) (critical "foe")

[<Test>]
let allyFollowUpUsesCurrentFormAndApEffectsClampAtZero () =
    let sim = scenario 4 "(fighter luna demiurge-luna blue (gauge 100)) (fighter ally lab blue (speed 90) (gauge 99)) (fighter e lab red)" "" |> Scenario.prepare |> ok
    let polar,_ = sim |> run s2 []
    let afterExtra,_ = polar |> run s3 []
    let afterAssist,events = afterExtra |> run "cooperate" ["e"]
    eq true (spells events |> List.contains (FollowUp,s1))
    eq true (has "luna" attackUp afterAssist)
    let apSource = scenario 1 "(fighter ally lab blue (gauge 100)) (fighter luna demiurge-luna blue) (fighter e lab red)" "" |> Scenario.prepare |> ok
    let after,changes = apSource |> run "ap-test" ["luna"]
    eq 0 (unit "luna" after).ActionPoints
    eq [(0,10);(10,0)] (changes |> List.choose (function ActionPointsChanged("luna",a,b) -> Some(a,b) | _ -> None))


[<TestCase(3,0,4)>]
[<TestCase(4,0,3)>]
[<TestCase(5,50,3)>]
let ameAndLunaShareTheSameTurnAndEntryContracts growth initialAp lunaCooldown =
    let outer = Path.Combine(root,"outerplane")
    let ame = fromPack "mystic-sage-ame"
    let stun = Path.Combine(outer,"statuses/outerplane-stun.battle")
    let shared = ["defense-down"] |> List.map (fun id -> Path.Combine(outer,"statuses/outerplane-" + id + ".battle")) |> List.map (fun file -> file, File.ReadAllText file)
    let sources = lunaDocs @ ame @ shared |> List.distinctBy fst
    let source = sprintf """
    (scenario (seed 36) (max_turns 4)
      (fighter ame mystic-sage-ame blue (speed 100) (attack 20) (gauge 100)
        (growth %d) (levels (time-of-enlightenment 5)) (equipment mystic-sage-ame-ee-plus10))
      (fighter luna demiurge-luna blue (speed 80) (attack 200) (gauge 75) (ap 175) (growth 5))
      (fighter foe lab red (max_hp 1000)))""" growth
    let initial = BattleLab.Dsl.ChainPackFixtures.load (sources @ [stun,File.ReadAllText stun; "joint.battle",lab + source]) |> ok |> Scenario.prepare |> ok
    eq initialAp (unit "ame" initial).ActionPoints
    eq 200 (unit "luna" initial).ActionPoints
    eq true (has "ame" "outerplane-immortality" initial)
    let first,_ = initial |> run "time-of-enlightenment" []
    eq (Rational.ofInt 100) (gauge "luna" first)
    let input = decision first
    eq "luna" input.Action.Turn.ActorId
    let second,events = submit s2 0 [] input
    eq lunaCooldown (ct "luna" s2 second)
    eq (Rational.ofInt 25) (gauge "luna" second)
    eq (Some "luna") second.State.ExtraTurn
    eq [(Selected,s2); (Reaction,"repent")] (spells events)
    let third,_ = second |> decision |> submit s1 3 []
    eq 0 (unit "luna" third).ActionPoints
    eq true (has "luna" polar third)

[<Test>]
let unsuccessfulBurstLeavesTheOriginalDecisionReusable () =
    let source = """
    (unit tester (stats (speed 100) (max_hp 100))
      (skill test (input_targets none) (cooldown 3)
        (burst 1 100 0 (effect invalid (targets self (ap 1/2))))))
    (scenario (seed 9) (max_turns 1) (fighter a tester blue (gauge 100) (ap 100)) (fighter b tester red))
    """
    let simulation = Dsl.load "invalid-burst.battle" source |> ok |> Scenario.prepare |> ok
    let input = decision simulation
    match Scenario.submit (choice "test" 1 []) input with
    | Error(EffectFailed _) -> ()
    | other -> failwithf "Fractional AP should reject the action: %A" other
    eq 100 input.Action.State.Units["a"].ActionPoints
    let final,_ = submit "test" 0 [] input
    eq 100 (unit "a" final).ActionPoints
    eq 2 (ct "a" "test" final)

[<TestCase(1,0,150)>]
[<TestCase(2,0,160)>]
[<TestCase(3,0,175)>]
[<TestCase(4,0,190)>]
[<TestCase(5,0,210)>]
[<TestCase(1,1,150)>]
[<TestCase(5,1,210)>]
[<TestCase(1,2,225)>]
[<TestCase(5,2,315)>]
[<TestCase(1,3,202)>]
[<TestCase(5,3,262)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (true && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-luna blue (gauge 100) (growth 5) (ap 300) (attack 100)
        (critical_rate 0%%) (critical_damage 100%%) (damage_increase 0%%) (levels (heavens-fall {level})))
      (fighter enemy coefficient-dummy red )
       (act actor heavens-fall {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

// GV903 explicitly binds the two forms to different S1 clips.
[<TestCase(false,0,13)>]
[<TestCase(false,1,13)>]
[<TestCase(false,2,13)>]
[<TestCase(false,3,15)>]
[<TestCase(true,0,9)>]
[<TestCase(true,1,9)>]
[<TestCase(true,2,9)>]
[<TestCase(true,3,15)>]
let heavensFallFormSpecificClip polarNight (tier:int) (hitCount:int) =
    for level in 1..5 do
        let turns, transform = if polarNight then 2, "(act actor abraxas)" else 1, ""
        let target = if tier=3 then "" else " enemy"
        let burst = if tier=0 then "" else $" (burst {tier})"
        let result = runCoefficient $"""
          (unit coefficient-dummy (stats (speed 1) (max_hp 100000)) (element light)
            (skill hold (input_targets none)))
          (scenario (seed 89) (max_turns {turns})
            (fighter actor demiurge-luna blue (gauge 100) (growth 5) (ap 300) (attack 1000)
              (critical_rate 0%%) (critical_damage 100%%) (damage_increase 0%%) (levels (heavens-fall {level})))
            (fighter enemy coefficient-dummy red (weakness_gauge 30))
            {transform} (act actor heavens-fall {burst}{target}))"""
        let trace = result.Events |> List.pick (function SkillUsed t when t.Action.Choice.SkillId=s1 -> Some t | _ -> None)
        let hit = result.Events |> List.pick (function AttackHit h when h.Result.Context.Origin |> Option.exists (fun t -> t.Id=trace.Id) -> Some h | _ -> None)
        eq (Some (int64 hitCount)) hit.ClipLandedHits
        let factors = if tier=3 then [2025;2125;2275;2425;2625] else [1500;1600;1750;1900;2100]
        let expected = (factors[level-1] * (if tier=2 then 1500 else 1000)) / 1000
        eq expected hit.HpLost
        eq (if level=1 then 29 else 28) result.State.Units["enemy"].WeaknessGauge.Value.Current

[<TestCase(1,0,300)>]
[<TestCase(2,0,310)>]
[<TestCase(3,0,325)>]
[<TestCase(4,0,340)>]
[<TestCase(5,0,360)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" || (false && tier=3) then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor demiurge-luna blue (gauge 100) (growth 3) (ap 300) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%) (levels (moonlight-heralding-dawn {level})))
      (fighter enemy coefficient-dummy red )
       (act actor moonlight-heralding-dawn {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(false,300)>]
[<TestCase(true,0)>]
let auditOnlyWhiteNightPiercesWithFormSpecificPublishedAttack polar (pierce:int) =
    let actions = if polar then "(act l abraxas) (act l moonlight-heralding-dawn)" else "(act l moonlight-heralding-dawn e)"
    let result = runCoefficient $"""
    (unit actor-dummy (stats (speed 1) (max_hp 10000) (defense 900)) (element light) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns {if polar then 2 else 1})
      (fighter l demiurge-luna blue (gauge 100) (growth 3) (attack 100)
        (critical_rate 0%%) (damage_increase 0%%))
      (fighter e actor-dummy red) {actions})
    """
    let expected =
        QuantifiedDamage.calculate
            { AttackStat = 100I; SkillFactor = (if polar then 1790I else 3000I); HitFactor = 1000I; Defense = 900I
              PiercePowerRate = bigint pierce; FlatPiercePower = 0I; DamageRate = 1000I
              ElementRate = 1000I; FinalReductions = []; Marked = false; Outcome = NormalHit }
    eq expected (bigint (10000-result.State.Units["e"].Hp))
    eq false (result.State.Units["l"].Statuses.ContainsKey "demiurge-luna-white-action-pierce")

[<TestCase(-1, 0)>]
[<TestCase(0, 170)>]
[<TestCase(1, 175)>]
[<TestCase(2, 180)>]
[<TestCase(3, 185)>]
[<TestCase(4, 191)>]
[<TestCase(5, 197)>]
[<TestCase(6, 203)>]
[<TestCase(7, 209)>]
[<TestCase(8, 216)>]
[<TestCase(9, 223)>]
[<TestCase(10, 230)>]
[<TestCase(11, 230)>]
[<TestCase(12, 230)>]
[<TestCase(13, 230)>]
let kingsWisdomAffectsOnlyDarkTargetsAcrossForms rank bonus =
    let gear =
        match rank with
        | -1 -> ""
        | 0 -> "(equipment demiurge-luna-ee)"
        | 11 -> "(equipment demiurge-luna-ee-plus10)"
        | 12 -> "(equipment (demiurge-luna-ee (enhancement 10)) demiurge-luna-ee-plus10)"
        | 13 -> "(equipment (demiurge-luna-ee (enhancement 9)) demiurge-luna-ee-plus10)"
        | n -> $"(equipment (demiurge-luna-ee (enhancement {n})))"
    let assembled =
        """(stat_source assembled) (max_hp 7597) (speed 124) (defense 1224)
           (effectiveness 0) (resilience 0) (penetration 0%) (critical_damage 150%)
           (damage_reduction 0%) (critical_damage_reduction 0%)"""
    for stats in [""; assembled] do
        for isPolar in [false; true] do
            let acts =
                if isPolar then $"(act a {s2}) (act a {s3})"
                else $"(act a {s3} d)"
            let result = runCoefficient $"""
            (unit kings-wisdom-witness (stats (speed 1) (defense 0) (max_hp 100000))
              (skill hold (input_targets none)))
            (scenario (seed 41) (max_turns {if isPolar then 2 else 1})
              (fighter a demiurge-luna blue (growth 3) (gauge 100) (attack 10000)
                (critical_rate 0%%) (damage_increase 0%%) {gear} {stats})
              (fighter d kings-wisdom-witness red (element dark))
              (fighter l kings-wisdom-witness red (element light))
              {acts})"""
            // Lv1 S3 uses 1790‰ in Polar Night and 3000‰ in White Night. Light has 1.2× advantage over dark.
            let basis = if isPolar then 17900L else 30000L
            let dark = int (basis * int64 (1000 + bonus) * 1200L / 1000000L)
            eq (100000 - dark) result.State.Units["d"].Hp
            eq (100000 - (if isPolar then 17900 else 0)) result.State.Units["l"].Hp
            eq 7597 result.State.Units["a"].MaxHp
