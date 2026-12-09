module BattleLab.Dsl.OuterplaneExtraDamagePolicyTests

open System.IO
open System.Text.Json
open BattleLab.Content
open BattleLab.Engine
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file =
    let path = Path.Combine(root, file)
    path, File.ReadAllText path

let private run (slug: string) source =
    use manifest = JsonDocument.Parse(snd (read ($"registrations/{slug}.json")))
    let unit = manifest.RootElement.GetProperty("entries").EnumerateArray()
               |> Seq.find (fun row -> row.GetProperty("id").GetString() = slug)
    let dependencies = unit.GetProperty("dependencies").EnumerateArray()
                       |> Seq.map (fun row -> read ($"statuses/{row.GetString().Split('/')[1]}.battle"))
                       |> Seq.toList
    let documents = [ "d4-extra.battle", source
                      read ($"units/{slug}.battle")
                      read "equipment/talisman-mages-charm.battle" ] @ dependencies
    BattleLab.Dsl.ChainPackFixtures.load documents |> ok |> Scenario.run |> ok

let private targets = """
(unit watcher (stats (speed 1) (max_hp 10000) (defense 0))
 (skill answer (input_targets none) (selectable false))
 (skill hold (input_targets none))
 (passive (trigger c attack_contact enemy (per_action 1) (target owner) (kind counter) (use_skill answer keep)))
 (passive (trigger r attack_contact enemy (per_action 1) (target owner) (kind revenge) (use_skill answer keep)))
 (passive (trigger s attack_contact enemy (per_action 1) (target owner) (kind swift_response) (use_skill answer keep))))
"""

let private traces source result =
    result.Events |> List.choose (function SkillUsed t when t.Action.ActorId = source -> Some t | _ -> None)

let private hits source result =
    result.Events |> List.choose (function
      | DamageResolved row when row.Context.Profile.IsAttackHit && row.Context.SourceId = source -> Some row
      | _ -> None)

let private responseKinds result =
    traces "e" result |> List.map (fun t -> t.Action.Kind) |> Set.ofList

let private allResponses = Set.ofList [Counter; Revenge; SwiftResponse]
let private suppressResponses = Set.ofList [SuppressCounter; SuppressRevenge; SuppressSwiftResponse]

[<TestCase(0)>]
[<TestCase(1)>]
[<TestCase(2)>]
[<TestCase(3)>]
let vladaBurstThreeUsesAreaPolicyOnBothSelectedAndRaptor burst =
    let arg = if burst = 3 then "" else "e"
    let result = run "demiurge-vlada" (targets + $"""
(scenario (seed 17) (max_turns 1)
 (fighter hero demiurge-vlada blue (gauge 100) (growth 5) (ap 70) (attack 100) (critical_rate 0%%)
   (equipment (talisman-mages-charm (stars 6) (enhancement 0)))
   (levels (twin-mega-cannon 5) (crush-gear 5)))
 (fighter e watcher red (weakness_gauge 12))
 (act hero twin-mega-cannon (burst {burst}) {arg}))
    """)
    let area = burst = 3
    eq (if area then [("twin-mega-cannon", true); ("crush-gear", true)] else [("twin-mega-cannon", false)])
      (traces "hero" result |> List.map (fun t -> t.Action.Choice.SkillId, t.IsArea))
    eq (if area then [true; true] else [false])
      (hits "hero" result |> List.map (fun d -> d.Context.Profile.Policy.IsArea))
    // A sole foe does not affect action scope. Mage awards the selected B3 only, not the Raptor.
    let cost = [0;50;75;100][burst]
    eq (120 - cost + (if area then 30 else 0)) result.State.Units["hero"].ActionPoints

[<Test>]
let vladaPunishmentSuppressesOnlyIndependentRaptorRequest () =
    let result = run "demiurge-vlada" (targets + """
(status purgeable (category buff))
(unit buffer (stats (speed 1) (max_hp 10000))
 (skill idle (input_targets none))
 (passive (trigger buffs entered_battle owner 1 (targets self (apply purgeable)))))
(scenario (seed 17) (max_turns 1)
 (fighter hero demiurge-vlada blue (gauge 100) (growth 3) (attack 100) (critical_rate 0%)
   (levels (destruction-blade 5) (crush-gear 5)))
 (fighter e watcher red (weakness_gauge 12))
 (fighter e2 buffer red (weakness_gauge 12))
 (act hero destruction-blade))
    """)
    let actions = traces "hero" result
    eq [("destruction-blade", Selected, true); ("crush-gear", FollowUp, true)]
      (actions |> List.map (fun t -> t.Action.Choice.SkillId, t.Action.Kind, t.IsArea))
    eq allResponses (responseKinds result)
    let damage = hits "hero" result
    eq 4 damage.Length
    let damageBySkill skill =
        damage |> List.filter (fun row -> row.Context.Origin |> Option.exists (fun trace -> trace.Action.Choice.SkillId = skill))
    let blade = damageBySkill "destruction-blade"
    let raptor = damageBySkill "crush-gear"
    eq ["e"; "e2"] (blade |> List.map (fun row -> row.Context.TargetId))
    eq ["e"; "e2"] (raptor |> List.map (fun row -> row.Context.TargetId))
    eq true (blade |> List.forall (fun row -> row.HpLost > 0 && row.Context.Profile.Policy.IsArea && Set.isEmpty row.Context.Profile.Policy.SuppressedResponses))
    eq true (raptor |> List.forall (fun row ->
        let p = row.Context.Profile.Policy
        row.HpLost > 0 && p.IsArea && not p.PreventsRevival && p.SuppressedResponses = suppressResponses))
    let enemyResponses = traces "e" result
    eq 3 enemyResponses.Length
    eq true (enemyResponses |> List.forall (fun trace -> trace.ParentAction = Some actions.Head.Id))
    eq 7 result.State.Units["e"].WeaknessGauge.Value.Current

[<TestCase(3)>]
[<TestCase(5)>]
let skadiRushChangesProtectionNotTheHpScalingOrHitComposition growth =
    let result = run "midnight-rush-skadi" (targets+ $"""
(scenario (seed 17) (max_turns 1)
 (fighter hero midnight-rush-skadi blue (gauge 100) (growth {growth}) (max_hp 400) (attack 777) (ap 200)
   (critical_rate 0%%) (damage_increase 0%%) (levels (hit-and-hit 5)))
 (fighter e watcher red (gauge 95))
 (act hero hit-and-hit e))
    """)
    let hit = hits "hero" result |> List.exactlyOne
    // 400 HP × 250‰ replaces attack; coefficient 1650‰ and a 1000‰ clip yield 165.
    eq 165 hit.HpLost
    eq [Some 10L] (result.Events |> List.choose (function
        | AttackHit info when info.Result.Context.SourceId = "hero" -> Some info.ClipLandedHits
        | _ -> None))
    eq (if growth = 5 then suppressResponses else Set.empty) hit.Context.Profile.Policy.SuppressedResponses
    eq (if growth = 5 then Set.empty else allResponses) (responseKinds result)
    eq (Rational.ofInt 75) result.State.Units["e"].Gauge

[<TestCase(4,0)>]
[<TestCase(4,1)>]
[<TestCase(4,2)>]
[<TestCase(5,0)>]
[<TestCase(5,1)>]
[<TestCase(5,2)>]
[<TestCase(5,3)>]
let tamamoGrowthProtectionComposesWithEveryBurstScope growth burst =
    let arg = if burst = 3 then "" else "e"
    let result = run "kitsune-of-eternity-tamamo-no-mae" (targets + $"""
(scenario (seed 17) (max_turns 1)
 (fighter hero kitsune-of-eternity-tamamo-no-mae blue (growth {growth}) (gauge 100) (ap 200)
   (attack 100) (critical_rate 0%%))
 (fighter e watcher red (weakness_gauge 12))
 (fighter e2 watcher red (weakness_gauge 12))
 (act hero foxfire-in-bloom (burst {burst}) {arg}))
    """)
    let area = burst = 3
    let rows = hits "hero" result
    eq area (traces "hero" result |> List.exactlyOne).IsArea
    eq (if area then ["e";"e2"] else ["e"]) (rows |> List.map (fun row -> row.Context.TargetId))
    eq true (rows |> List.forall (fun row ->
        row.HpLost > 0 && row.Context.Profile.Policy.IsArea = area &&
        row.Context.Profile.Policy.SuppressedResponses = (if growth >= 5 then suppressResponses else Set.empty)))
    eq (if growth >= 5 then Set.empty else allResponses) (responseKinds result)
    eq (200 - [0;100;150;200][burst]) result.State.Units["hero"].ActionPoints

[<Test>]
let tamamoFiveStarDoesNotSealOnActualAssist () =
    let result = run "kitsune-of-eternity-tamamo-no-mae" (targets + """
(unit lead (stats (speed 500) (max_hp 1000))
 (skill call (input_targets enemies 1) (effect invite (targets other_allies (assist)))))
(scenario (seed 17) (max_turns 1)
 (fighter lead lead blue (gauge 100))
 (fighter hero kitsune-of-eternity-tamamo-no-mae blue (growth 5) (attack 100) (critical_rate 0%))
 (fighter e watcher red)
 (act lead call e))
    """)
    let trace = traces "hero" result |> List.exactlyOne
    eq (Assist, "foxfire-in-bloom", false) (trace.Action.Kind, trace.Action.Choice.SkillId, trace.IsArea)
    let hit = hits "hero" result |> List.exactlyOne
    eq true (hit.HpLost > 0 && Set.isEmpty hit.Context.Profile.Policy.SuppressedResponses)
    eq allResponses (responseKinds result)

[<TestCase(5,0,0,56)>]
[<TestCase(6,0,30,66)>]
[<TestCase(5,2,30,96)>]
[<TestCase(6,2,60,117)>]
[<TestCase(6,3,60,117)>]
let skadiRushPenetrationAddsToBurstAndAffectsDamage growth burst pierce hpLost =
    let result = run "midnight-rush-skadi" $"""
    (unit armor (stats (speed 1) (max_hp 10000) (defense 1000)) (skill hold (input_targets none)))
    (scenario (seed 17) (max_turns 1)
     (fighter hero midnight-rush-skadi blue (gauge 100) (growth {growth}) (max_hp 400) (attack 777) (ap 200)
       (critical_rate 0%%) (penetration 0%%) (damage_increase 0%%))
     (fighter e armor red)
     (act hero sweetie-driver (burst {burst})))
    """
    let hit = hits "hero" result |> List.exactlyOne
    eq (Rational.ofDecimal(decimal pierce / 100m)) hit.Context.Profile.Policy.PenetrationBonus
    // Lv.1 uses 100 effective attack, 1130‰ factor and 1000 DEF.
    // B2/B3 add 450‰ damage before the hit clip reconciliation.
    eq hpLost hit.HpLost

[<Test>]
let skadiUltimateGrantsRushTooLateForItsOwnStartButFollowUpReadsIt () =
    let result = run "midnight-rush-skadi" """
    (unit preparation (stats (speed 500) (max_hp 1000))
      (skill clear (input_targets none) (effect clear-rush (targets other_allies (force_remove midnight-skadi-rush)))))
    (unit armor (stats (speed 1) (max_hp 10000) (defense 1000)) (skill hold (input_targets none)))
    (scenario (seed 17) (max_turns 2)
      (fighter lead preparation blue (gauge 100))
      (fighter hero midnight-rush-skadi blue (gauge 99) (growth 6) (max_hp 400)
       (critical_rate 0%) (penetration 0%) (damage_increase 0%))
      (fighter e armor red)
      (act lead clear)
      (act hero catch-me-if-you-can e))
    """
    let rows = hits "hero" result
    eq ["catch-me-if-you-can"; "hit-and-hit"] (rows |> List.map (fun row -> row.Context.Origin.Value.Action.Choice.SkillId))
    eq [Rational.ofInt 0; Rational.ofDecimal 0.30m] (rows |> List.map (fun row -> row.Context.Profile.Policy.PenetrationBonus))
    eq [270; 67] (rows |> List.map (fun row -> row.HpLost))

[<Test>]
let tamamoFiveStarDoesNotSealOnActualChainMember () =
    let result = run "kitsune-of-eternity-tamamo-no-mae" (targets + """
    (unit lead (stats (speed 500) (max_hp 1000))
     (skill start (input_targets none) (chain_cost 50)
      (effect own (targets self (chain_member join)))
      (effect others (targets other_allies (chain_member chain-strike))))
     (skill join (selectable false) (input_targets none)))
    (scenario (seed 17) (max_turns 1) (team_cp blue 50)
     (fighter lead lead blue (gauge 100))
     (fighter hero kitsune-of-eternity-tamamo-no-mae blue (growth 5) (attack 100) (critical_rate 0%))
     (fighter e watcher red (weakness_gauge 20))
     (act lead start))
    """)
    let trace = traces "hero" result |> List.exactlyOne
    eq (ChainMember, "chain-strike", true) (trace.Action.Kind, trace.Action.Choice.SkillId, trace.IsArea)
    let hit = hits "hero" result |> List.exactlyOne
    eq true (hit.HpLost > 0 && hit.Context.Profile.Policy.IsArea && Set.isEmpty hit.Context.Profile.Policy.SuppressedResponses)
    eq allResponses (responseKinds result)
