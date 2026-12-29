module BattleLab.Dsl.OuterplaneD5Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs")
let private outerplane = Path.Combine(root, "outerplane")
let private document path = path, File.ReadAllText path
let private compile units gear text =
    [ yield document (Path.Combine(outerplane, "rules/class-ap-gv1.11.801.battle"))
      yield document (Path.Combine(outerplane, "rules/pve-observed-cp-gv1.11.801.battle"))
      if not (List.isEmpty units) then
          yield! Directory.GetFiles(Path.Combine(outerplane, "statuses"), "*.battle")
                 |> Array.sort |> Array.map document
      for id in units do yield document (Path.Combine(outerplane, "units", id + ".battle"))
      for id in gear do yield document (Path.Combine(outerplane, "equipment", id + ".battle"))
      yield document (Path.Combine(root, "synthetic/units/reserve.battle"))
      yield "d5-case.battle", text ]
    |> Dsl.loadMany |> ok

let private run units gear text = compile units gear text |> Scenario.run |> ok
let private ap (id: string) (state: BattleState) = state.Units[id].ActionPoints
let private cp team (state: BattleState) = state.TeamChainPoints |> Map.tryFind team |> Option.defaultValue 0

[<TestCase("unidentified-chimera-13", true)>]
[<TestCase("glicys-13", false)>]
let bossAilmentImmunityMatchesDeclaredGroups boss blocksBleed =
    let result = run [boss] [] $"""
      (status novel-poison (semantic_group ordinary-poison) (category debuff))
      (status novel-bleed (semantic_group ordinary-bleed) (category debuff))
      (status damage-only (category debuff) (periodic_damage poison owner_turn_start source_attack 10 dynamic once))
      (unit tester (stats (speed 100) (max_hp 1000)) (skill probe (input_targets enemies 1)
        (effect probe (each chosen
          (attempt novel-poison skip ignore check (apply novel-poison))
          (attempt novel-bleed skip ignore check (apply novel-bleed))
          (attempt laine-poison skip ignore check (apply laine-poison))
          (attempt core-fusion-notia-poison skip ignore check (apply core-fusion-notia-poison))
          (attempt shichifuja-poison skip ignore check (apply shichifuja-poison))
          (attempt outerplane-bleed skip ignore check (apply outerplane-bleed))
          (attempt gnosis-viella-acid-poison skip ignore check (apply gnosis-viella-acid-poison))
          (attempt gnosis-beth-everlasting-bleed skip ignore check (apply gnosis-beth-everlasting-bleed))
          (attempt damage-only skip ignore check (apply damage-only))
          (attempt outerplane-defense-down skip ignore check (apply outerplane-defense-down))))))
      (scenario (seed 7) (max_turns 1)
        (fighter a tester blue (gauge 100)) (fighter x {boss} red)
        (act a probe x))"""
    let statuses = result.State.Units["x"].Statuses
    for id in ["novel-poison"; "laine-poison"; "core-fusion-notia-poison"; "shichifuja-poison"; "gnosis-viella-acid-poison"] do
        eq false (statuses.ContainsKey id)
    for id in ["novel-bleed"; "outerplane-bleed"] do
        eq (not blocksBleed) (statuses.ContainsKey id)
    for id in ["gnosis-beth-everlasting-bleed"; "damage-only"; "outerplane-defense-down"] do
        eq true (statuses.ContainsKey id)

[<TestCase("50% normal check", false)>]
[<TestCase("skip ignore ignore", true)>]
let semanticGroupImmunityPrecedesRngAndRespectsBypass profile passes =
    let result = run [] [] $"""
      (status novel-poison (semantic_group ordinary-poison) (category debuff))
      (unit tester (stats (speed 100) (max_hp 1000))
        (skill probe (input_targets enemies 1)
          (effect probe (each chosen (attempt novel-poison {profile} (apply novel-poison))))))
      (unit subject (stats (speed 1) (max_hp 1000))
        (innate_immunity (group ordinary-poison)) (skill idle (input_targets none)))
      (scenario (seed 7) (max_turns 1)
        (fighter a tester blue (gauge 100)) (fighter x subject red)
        (act a probe x))"""
    eq (if passes then [PassedApplication] else [ImmuneApplication])
        (result.Events |> List.choose (function
            | EffectApplicationChecked trace when trace.Kind = StatusEffect "novel-poison" -> Some trace.Result
            | _ -> None))
    eq 0I result.State.Random.DrawCount
    eq passes (result.State.Units["x"].Statuses.ContainsKey "novel-poison")

[<TestCase("higashiyama-master")>]
[<TestCase("miasmic-restriction")>]
let shichifujaUsesOrdinaryPoisonInsteadOfPeriodicFamily skill =
    let turns, prefix =
        if skill = "miasmic-restriction" then 2, "(act a higashiyama-master)"
        else 1, ""
    let result = run ["shichifuja-very-hard"] [] $"""
      (status novel-poison (semantic_group ordinary-poison) (category debuff))
      (unit ordinary (stats (speed 1) (max_hp 1000000))
        (passive (trigger entry entered_battle owner 1 (targets self (apply novel-poison))))
        (skill wait (input_targets none)))
      (unit acid (stats (speed 1) (max_hp 1000000))
        (passive (trigger entry entered_battle owner 1 (targets self (apply gnosis-viella-acid-poison))))
        (skill wait (input_targets none)))
      (scenario (seed 7) (max_turns {turns})
        (fighter a shichifuja-very-hard blue (gauge 100))
        (fighter ordinary ordinary red) (fighter acid acid red)
        {prefix} (act a {skill}))"""
    if skill = "higashiyama-master" then
        for id in ["outerplane-defense-down"; "outerplane-speed-down"] do
            eq true (result.State.Units["ordinary"].Statuses.ContainsKey id)
            eq false (result.State.Units["acid"].Statuses.ContainsKey id)
    else
        let rates = result.Events |> List.choose (function
            | DamageCalculated trace when trace.SourceId = "a" -> Some(trace.TargetId, trace.ReferenceInput.DamageRate)
            | _ -> None) |> Map.ofList
        eq 1000I (rates["ordinary"] - rates["acid"])

[<TestCase("strike", "", 4, 0, 2, 4)>]
[<TestCase("strike", "", 3, 0, 1, 3)>]
[<TestCase("strike", "", 4, 2, 3, 6)>]
[<TestCase("strike", "(burst 1)", 4, 0, 4, 4)>]
[<TestCase("call", "boss", 4, 0, 4, 4)>]
[<TestCase("chain", "", 4, 0, 4, 4)>]
[<TestCase("open-chain", "", 4, 0, 4, 4)>]
let shichifujaScalesIncomingOrdinaryWgPerTarget skill burst baseWg supplied expectedBoss expectedOther =
    let result = run ["shichifuja-very-hard"] [] $"""
      (unit mage (battle_type mage) (stats (speed 100) (max_hp 10000))
        (wg_modifier self (flat {supplied}))
        (skill strike (input_targets none) (damage_policy area allow_revival)
          (effect wg (targets enemies (wg_damage {baseWg})))
          (burst 1 10 0))
        (skill call (input_targets enemies 1) (effect join (targets other_allies (assist))))
        (skill chain (input_targets none) (effect join (targets other_allies (chain_member join))))
        (skill open-chain (input_targets none) (effect wg (targets enemies (wg_damage {baseWg})))
          (effect join (targets other_allies (chain_member wait)))))
      (unit helper (stats (speed 80) (max_hp 10000)) (assist_skill basic)
        (skill basic (slot 1) (input_targets enemies 1) (damage_policy area allow_revival)
          (effect wg (targets enemies (wg_damage 4))))
        (skill join (input_targets none) (damage_policy area allow_revival)
          (effect wg (targets enemies (wg_damage 4))))
        (skill wait (input_targets none)))
      (unit control (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
      (scenario (seed 2) (max_turns 1)
        (fighter mage mage blue (gauge 100) (ap 10))
        (fighter helper helper blue)
        (fighter boss shichifuja-very-hard red (weakness_gauge 60 4))
        (fighter control control red (weakness_gauge 60 10))
        (act mage {skill} {burst}))"""
    eq (4 - expectedBoss) result.State.Units["boss"].WeaknessGauge.Value.Current
    eq (10 - expectedOther) result.State.Units["control"].WeaknessGauge.Value.Current
    let priority = if (skill = "strike" && burst = "") || skill = "call" then 20 else 0
    eq (Rational.ofInt priority) result.State.Units["boss"].Gauge
    eq (expectedBoss = 4) (result.Events |> List.exists (function BreakEntered "boss" -> true | _ -> false))

[<TestCase("defender", 5)>]
[<TestCase("attacker", 5)>]
[<TestCase("striker", 5)>]
[<TestCase("mage", 5)>]
[<TestCase("healer", 5)>]
[<TestCase("ranger", 20)>]
[<TestCase("speed", 20)>]
[<TestCase("unknown", 0)>]
let normalAndExtraTurnApUseKnownClassAliasesWithoutStacking kind amount =
    let result = run [] [] $"""
      (unit candidate (battle_type {kind}) (stats (speed 100) (max_hp 1000))
        (skill extra (input_targets none) (effect gain (targets self (extra_turn))))
        (skill wait (input_targets none) (burst 1 5 0)))
      (scenario (seed 7) (max_turns 2)
        (enable_rule outerplane-natural-turn-ap (team blue))
        (enable_rule outerplane-ranger-natural-turn-ap (team blue))
        (fighter a candidate blue (gauge 100) (ap 301))
        (fighter b reserve red)
        (act a extra) (act a wait (burst 1)))"""
    eq (296 + 2 * amount) (ap "a" result.State)

[<TestCase(false, 0)>]
[<TestCase(true, 25)>]
let exactKnownStrikerSlotPaysAfterOrdinarySelectedAction enabled expected =
    let rules =
        if enabled then "(enable_rule outerplane-natural-turn-ap (team blue)) (enable_rule outerplane-striker-basic-finish-ap (team blue))"
        else ""
    let result = run ["delta"] [] $"""
      (scenario (seed 19) (max_turns 1)
        {rules}
        (fighter a delta blue (growth 3) (gauge 100) (attack 10) (critical_rate 0%%))
        (fighter x reserve red (max_hp 10000) (weakness_gauge 10))
        (act a delta-burst x))"""
    eq expected (ap "a" result.State)
    eq 9 result.State.Units["x"].WeaknessGauge.Value.Current

[<TestCase("attacker", true, false, 0, 0, 20)>]
[<TestCase("striker", true, false, 0, 7, 27)>]
[<TestCase("attacker", true, false, 295, 0, 300)>]
[<TestCase("mage", true, false, 0, 0, 0)>]
[<TestCase("attacker", false, false, 0, 7, 7)>]
[<TestCase("attacker", true, true, 0, 7, 7)>]
let onlyOptedInAttackerBasicAssistReceivesClassAp kind enabled dedicated initial ownAp expected =
    let rules = if enabled then "(enable_rule outerplane-striker-basic-finish-ap (team blue))" else ""
    let assist = if dedicated then "(assist_skill clip)" else ""
    let result = run [] [] $"""
      (unit caller (stats (speed 200) (max_hp 1000))
        (skill call (input_targets enemies 1) (effect invite (targets other_allies (assist)))))
      (unit helper (battle_type {kind}) {assist} (stats (speed 1) (attack 10) (max_hp 1000))
        (skill basic (slot 1) (input_targets enemies 1) (skill_class attack)
          (effect hit (targets chosen (integer_damage 1000 normal (hit 500 2 reuse))))
          (effect own-ap (targets self (ap {ownAp}))))
        (skill clip (input_targets enemies 1) (skill_class attack)
          (effect hit (targets chosen (integer_damage 1000 normal)))
          (effect own-ap (targets self (ap {ownAp})))))
      (scenario (seed 19) (max_turns 1) {rules}
        (fighter a caller blue (gauge 100)) (fighter h helper blue (ap {initial}) (max_ap 300))
        (fighter x reserve red (weakness_gauge 10)) (act a call x))"""
    eq expected (ap "h" result.State)
    let awards = result.Events |> List.choose (function ActionPointsChanged("h", b, a) -> Some(a - b) | _ -> None)
    let classAp = expected - initial - ownAp
    eq ((if ownAp > 0 then [ownAp] else []) @ (if classAp > 0 then [classAp] else [])) awards
    eq [if dedicated then "clip" else "basic"]
        (result.Events |> List.choose (function SkillUsed t when t.Action.Kind = Assist -> Some t.Action.Choice.SkillId | _ -> None))
    eq 0 (cp "blue" result.State)
    eq 10 result.State.Units["x"].WeaknessGauge.Value.Current

[<TestCase(true, 35, 25)>]
[<TestCase(false, 0, 0)>]
let defenderAndHealerSettlePositiveAreaDamageOnlyOnce enabled def heal =
    let rules =
        if enabled then "(enable_rule outerplane-defender-hit-ap (team blue)) (enable_rule outerplane-healer-ally-hit-ap (team blue))"
        else ""
    let result = run [] [] $"""
      (unit attacker (stats (speed 100) (attack 10) (max_hp 1000))
        (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
          (effect first (targets enemies (integer_damage 1000 normal (hit 500 2 reuse))))
          (effect repeat (targets enemies (integer_damage 1000 normal)))))
      (unit defender (battle_type defender) (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (unit healer (battle_type healer) (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 7) (max_turns 1)
       {rules}
       (fighter a attacker red (gauge 100))
       (fighter d defender blue) (fighter h healer blue) (fighter b reserve blue)
       (act a area))"""
    eq def (ap "d" result.State)
    eq heal (ap "h" result.State)
    eq 980 result.State.Units["d"].Hp
    eq 980 result.State.Units["h"].Hp

[<TestCase("water", true, 4)>]
[<TestCase("water", false, 0)>]
[<TestCase("fire", true, 0)>]
let observedMixedPveCpUsesActingColorRatherThanTeamRepresentative actor enabled expected =
    let rules = if enabled then "(enable_rule outerplane-pve-observed-isolated-color-cp (team blue))" else ""
    let result = run [] [] $"""
      (unit fire (element fire) (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (unit water (element water) (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
      (scenario (seed 7) (max_turns 1) {rules}
       (fighter anchor fire blue)
       (fighter acting {actor} blue (gauge 100))
       (fighter same-as-anchor fire blue)
       (fighter b reserve red)
       (act acting wait))"""
    eq expected (cp "blue" result.State)
    eq 0 (cp "red" result.State)
    let awards = result.Events |> List.choose (function ChainPointsChanged("blue",before,after) -> Some(after-before) | _ -> None)
    eq (if expected=0 then [] else [expected]) awards

[<TestCase(1, 4)>]
[<TestCase(2, 6)>]
[<TestCase(3, 7)>]
[<TestCase(4, 8)>]
let affinityHypothesisCanAwardAfterTurnWithAnOptionalZeroCap count award =
    let team = List.init (count - 1) (fun index -> $"(fighter ally{index} water blue)") |> String.concat " "
    let runWith mode = run [] [] $"""
      (rule affinity-example (scope team)
        (passive (trigger award turn_ended ally unlimited
          (targets (life (role owner) any)
            (cp (if (>= (target_count (where allies (same_element turn_actor target))) 4) 8
                 (if (= (target_count (where allies (same_element turn_actor target))) 3) 7
                  (if (= (target_count (where allies (same_element turn_actor target))) 2) 6 4))))))))
      (unit water (element water) (stats (speed 100) (max_hp 1000))
        (skill wait (input_targets none) (burst 1 5 0)
          (effect drains (targets enemies (wg_damage 8)))))
      (scenario (seed 7) (max_turns 1) (enable_rule affinity-example (team blue)) {mode}
        (fighter a water blue (gauge 100) (ap 310)) {team} (fighter b reserve red)
        (act a wait (burst 1)))"""
    let pve = runWith ""
    eq award (cp "blue" pve.State)
    eq ["turn"; "cp"] (pve.Events |> List.choose (function
        | TurnEnded _ -> Some "turn" | ChainPointsChanged _ -> Some "cp" | _ -> None))
    let pvpResources = runWith "(team_cp blue 0 0)"
    eq 0 (cp "blue" pvpResources.State)
    eq 305 (ap "a" pvpResources.State)
    eq [] (pvpResources.Events |> List.choose (function WeaknessGaugeChanged _ | BreakEntered _ -> Some () | _ -> None))

[<Test>]
let innateRangerTwentyAndMageCharmAllowActualAmeSecondBurstOnTheExtraTurn () =
    let script = Path.Combine(__SOURCE_DIRECTORY__, "../../examples/recipes/d5-ame-class-ap.battle")
    let result = run ["mystic-sage-ame"] ["talisman-mages-charm"] (File.ReadAllText script)
    let apTimeline = result.Events |> List.choose (function ActionPointsChanged("a",before,after) -> Some(before,after) | _ -> None)
    eq [(70,90); (90,120); (120,140); (140,20)] apTimeline
    eq [("sacred-paw",0); ("time-of-enlightenment",2)]
       (result.Events |> List.choose (function
        | SkillUsed t when t.Action.ActorId = "a" && t.Action.Kind = Selected -> Some(t.Action.Choice.SkillId,t.Action.Choice.BurstLevel)
        | _ -> None))
    eq 20 (ap "a" result.State)

[<Test>]
let classRuleAndActualParentBurstEchoArePreservedAcrossSearchSweepSeedAndExact () =
    let scenario = compile ["sterope"] [] """
      ; A synthetic entry buff avoids consuming an unrelated turn on setup.
      (rule echo-fixture (scope unit)
        (passive (trigger buff entered_battle owner 1 (targets self (apply outerplane-defense-up)))))
      (scenario (seed 7) (max_turns 1)
        (enable_rule outerplane-natural-turn-ap (team blue))
        (enable_rule echo-fixture (team blue))
        (fighter a sterope blue (growth 4) (gauge 100) (attack 10) (critical_rate 0%) (ap 60))
        (fighter x reserve red (max_hp 10000) (weakness_gauge 10)))"""
    let wg (state: BattleState) = state.Units["x"].WeaknessGauge.Value.Current
    let limits = { MaxDepth=1; MaxNodes=None }
    let choice = ActionPolicy.Fixed { SkillId="shatter"; BurstLevel=1; Targets=["x"] }
    let policies = [{ Scope=PolicyScope.Actor "a"; Policy=choice }]
    let settings = { SearchSettings.Default with Policies=policies }
    let goal =
        { Scope=EvaluationScope.Final; InWindow=(fun _ -> true); Predicate=(fun view -> ap "a" view.State=5 && wg view.State=8) }
    let metric (view: EvaluationContext) = decimal (wg view.State)
    let objective = { Metric=metric; Direction=OptimizationDirection.Minimize }
    let search = Scenario.prepare scenario |> ok |> SearchStart.Simulation |> Search.runWith settings limits |> ok
    eq [(5,8)] (search.Paths |> List.map (fun path -> ap "a" path.FinalState, wg path.FinalState))
    let sweep =
        { Variables=[{ ActorId="a"; Field=InputField.Stat SpeedStat; Values=InputValues.Discrete [100m;101m] }]
          MaxCombinations=None; Limits=limits; Window=None; Constraints=[]; Goal=Some goal; Objective=objective }
    eq [Verdict.Yes;Verdict.Yes] ((Sweep.runWith policies sweep scenario |> ok).Combinations |> List.map (fun row -> (row.Evaluation |> ok).Exists))
    let seeded =
        { Seeds=SeedSet.Explicit [17UL;29UL]; MaxSeeds=None; Mode=SeedMode.Paths; Policies=policies
          Window=None; Limits=limits; Goal=goal; Constraints=[]; Objective=objective; Quantiles=[] }
    eq (Some 1.0) (SeedAnalysis.run seeded scenario |> ok).All.Value
    let exact =
        { Settings=settings; Mode=ExactMode.Single(fun context -> Seq.tryHead context.Choices); Limits=limits
          Budget={ MaxAttempts=None; MaxSplits=None }; Goal=goal; Constraints=[]; Metric=metric; RetainLeaves=false }
    eq [(8m,Rational.ofInt 1)] (ExactAnalysis.run exact scenario |> ok).Summary.Value.Distribution

[<TestCase(1, 1)>]
[<TestCase(2, 2)>]
let carenHiddenS2UsesItsOwnRawWeaknessGaugeOnlyOnContact level amount =
    let result = run ["caren"] [] $"""
      (unit caller (stats (speed 200) (attack 10) (max_hp 1000))
        (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
          (effect attack (targets enemies (integer_damage 1000 normal)))))
      (scenario (seed 7) (max_turns 1)
        (fighter a caller blue (gauge 100))
        (fighter c caren blue (growth 3) (levels (disassembly-analysis {level})) (attack 50))
        (fighter x reserve red (max_hp 10000) (weakness_gauge 10))
        (fighter y reserve red (max_hp 9000) (weakness_gauge 10))
        (act a area))"""
    let trace = result.Events |> List.choose (function SkillUsed t when t.Action.ActorId="c" -> Some t | _ -> None)
    eq ["disassembly-analysis"] (trace |> List.map (fun t -> t.Action.Choice.SkillId))
    eq (10 - amount) result.State.Units["x"].WeaknessGauge.Value.Current
    eq 10 result.State.Units["y"].WeaknessGauge.Value.Current

[<TestCase(0, 1, 4000, 1)>]
[<TestCase(1, 1, 4000, 1)>]
[<TestCase(1, 5, 4000, 2)>]
[<TestCase(2, 3, 4000, 2)>]
[<TestCase(2, 5, 4000, 3)>]
[<TestCase(3, 1, 4000, 1)>]
[<TestCase(3, 2, 4000, 2)>]
[<TestCase(3, 3, 4000, 2)>]
[<TestCase(3, 4, 4000, 3)>]
[<TestCase(3, 5, 4000, 3)>]
[<TestCase(3, 5, 1, 0)>]
let preTransformationSaeranUsesDistinctS1BurstWeaknessRows burst level health amount =
    let burstArg = if burst = 0 then "" else $"(burst {burst})"
    let result = run ["demiurge-saeran"] [] $"""
      (scenario (seed 7) (max_turns 1)
        (fighter a demiurge-saeran blue (growth 5) (levels (carve-the-scar {level})) (attack 50) (hp {health}) (gauge 100) (ap 200))
        (fighter x reserve red (max_hp 10000) (weakness_gauge 10))
        (fighter y reserve red (max_hp 10000) (weakness_gauge 10))
        (act a carve-the-scar {burstArg} x))"""
    let entryWg = if health = 1 then 1 else 0
    eq (10 - amount - entryWg) result.State.Units["x"].WeaknessGauge.Value.Current
    eq (10 - entryWg) result.State.Units["y"].WeaknessGauge.Value.Current
    eq (if health = 1 then Some "demon-god" else None) result.State.Units["a"].Form
    eq (if health = 1 then 250 else 250 - [0; 100; 150; 200][burst]) (ap "a" result.State)

let private saeranProbe = """
 (status test-lock (category debuff) (dispellable false))
 (unit attacker (stats (speed 1000) (max_hp 100000) (attack 100))
   (passive (trigger prepare entered_battle owner 1
      (sequence (targets self (apply outerplane-attack-up))
                (targets enemies (apply test-lock)))))
   (skill lethal (input_targets enemies 1) (effect hit (each chosen
     (force_remove outerplane-immortality) (damage 100000))))
   (skill wait (input_targets none)))
 (unit immune (innate_immunity demiurge-saeran-punishment demiurge-saeran-boss-punishment
        demiurge-saeran-permanent-punishment) (stats (speed 1) (max_hp 100000) (resilience 1000))
   (skill wait (input_targets none)))
 (unit support (element dark) (stats (speed 1) (max_hp 10000))
   (skill charge (cooldown 5) (input_targets none))
   (skill lead (input_targets none)
     (effect chain (sequence (targets self (chain_member lead-chain)) (targets other_allies (chain_member chain-strike)))))
   (skill lead-chain (selectable false) (input_targets none)))
 (unit boss (combat_tags boss) (stats (speed 1) (max_hp 100000) (resilience 1000))
   (skill wait (input_targets none)))
"""

let private saeran turns fighters actions =
    run ["demiurge-saeran"] [] (saeranProbe + $"""
      (scenario (seed 7) (max_turns {turns}) {fighters} {actions})""")

[<TestCase(false)>]
[<TestCase(true)>]
let saeranLethalDamageTransitionsWithoutDeathOrRevival self =
    let gauge = if self then 100 else 0
    let foeGauge = if self then 0 else 100
    let fighters = $"""
      (fighter a demiurge-saeran blue (growth 4) (equipment demiurge-saeran-ee) (gauge {gauge})
        (hp 500) (max_hp 1000) (attack 100) (ap 40))
      (fighter b immune red) (fighter e attacker red (gauge {foeGauge}))
    """
    let result = saeran 1 fighters (if self then "(act a authority-of-pain)" else "(act e lethal a)")
    let unit = result.State.Units["a"]
    eq (Some "demon-god", 1000, 90, 0L, false) (unit.Form, unit.Hp, unit.ActionPoints, unit.DeathCount, unit.IsDead)
    eq (Rational.ofInt 130) (EffectiveStats.value result.State unit AttackStat)
    for id in ["demiurge-saeran-sin"; "test-lock"] do eq false (unit.Statuses.ContainsKey id)
    eq true (unit.Statuses.ContainsKey "outerplane-immortality")
    eq true (result.State.Units["e"].Statuses.ContainsKey "outerplane-attack-down")
    let punishment = result.State.Units["b"].Statuses["demiurge-saeran-permanent-punishment"].Head
    eq ("a", None, false) (punishment.SourceId, punishment.RemainingTurns, punishment.Definition.Dispellable)
    let deaths = result.Events |> List.choose (function Died id | Revived id -> Some id | _ -> None)
    eq [] deaths
    let entries = result.Events |> List.choose (function
        | FormChanged(id, form) -> Some(id, form)
        | SkillUsed trace when trace.Action.Kind = FollowUp -> Some(trace.Action.ActorId, trace.Action.Choice.SkillId)
        | _ -> None)
    eq [("a","demon-god"); ("a","demon-god-descent")] entries

[<Test>]
let saeranSecondLethalHitKillsAndRemovesSourcePunishment () =
    let fighters = """
      (fighter a demiurge-saeran blue (growth 3) (speed 1))
      (fighter e attacker red (gauge 100)) (fighter b immune red)
    """
    let result = saeran 2 fighters "(act e lethal a) (act e lethal a)"
    let unit = result.State.Units["a"]
    eq (Some "demon-god", true, 1L) (unit.Form, unit.IsDead, unit.DeathCount)
    eq false (result.State.Units["b"].Statuses.ContainsKey "demiurge-saeran-permanent-punishment")
    let expired = result.Events |> List.choose (function
        | StatusRemoved(id, "demiurge-saeran-permanent-punishment", _, SourceDeath) -> Some id
        | _ -> None)
    eq ["b"; "e"] (List.sort expired)

[<Test>]
let queuedFormEntryCannotExecuteAfterEarlierEntryKillsItsActor () =
    // Two actors on opposite teams convert in the same damage settlement.
    // The first entry kills the second before it can execute its reserved entry.
    let result = run [] [] """
      (unit form-user (stats (speed 1) (max_hp 1000))
        (lethal_form changed arrive (replace arrive changed-arrive))
        (skill arrive (selectable false) (input_targets none))
        (skill changed-arrive (selectable false) (input_targets none)
          (effect strike (targets enemies (damage 2000))))
        (skill wait (input_targets none)))
      (unit trigger (stats (speed 100) (max_hp 1000))
        (skill both (input_targets none) (effect strike (sequence
          (targets other_allies (damage 2000))
          (targets enemies (damage 2000))))))
      (scenario (seed 7) (max_turns 1)
        (fighter t trigger blue (gauge 100))
        (fighter a form-user blue) (fighter b form-user red)
        (act t both))"""
    let changed = result.Events |> List.choose (function FormChanged(id, _) -> Some id | _ -> None)
    let entries = result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.Kind = FollowUp && trace.Action.Choice.SkillId = "arrive" -> Some trace.Action.ActorId
        | _ -> None)
    let cancelled = result.Events |> List.choose (function
        | ActionCancelled action when action.Choice.SkillId = "arrive" -> Some action.ActorId
        | _ -> None)
    eq ["a"; "b"] changed
    eq ["a"] entries
    eq ["b"] cancelled
    eq (Some "changed", true, 1L) (result.State.Units["b"].Form, result.State.Units["b"].IsDead, result.State.Units["b"].DeathCount)
    eq false result.State.Units["a"].IsDead

[<TestCase(1, 1150, 700, 2230, 1550, 5)>]
[<TestCase(2, 1250, 800, 2330, 1650, 5)>]
[<TestCase(3, 1350, 900, 2330, 1750, 4)>]
[<TestCase(4, 1450, 1000, 2480, 1850, 4)>]
[<TestCase(5, 1550, 1200, 2680, 1950, 4)>]
let saeranFormResolvesSlotLevelClipsAndSpeedRate level (basic: int) (entry: int) (ultimate: int) (burst: int) cooldown =
    let fighters = $"""
      (fighter a demiurge-saeran blue (growth 5) (max_hp 1000) (speed 100) (gauge 99) (ap 200)
        (attack 100) (damage_increase 0%%) (critical_rate 0%%)
        (levels (carve-the-scar {level}) (demon-god-descent {level}) (authority-of-pain {level})))
      (fighter e attacker red (gauge 100) (speed 1)) (fighter b immune red)
    """
    for skill, argument, factor, hits in
        ["carve-the-scar", "", basic, [1;4;3]
         "carve-the-scar", "(burst 3)", burst, [1;1;4]
         "authority-of-pain", "", ultimate, [5;1]] do
        let result = saeran 2 fighters $"(act e lethal a) (act a {skill} {argument})"
        let traceFor id =
            let id = result.Events |> List.pick (function
                | SkillUsed trace when trace.Action.ActorId = "a" && trace.Action.Choice.SkillId = id -> Some trace.Id
                | _ -> None)
            result.Events |> List.pick (function
                | DamageCalculated trace when trace.ActionId = Some id && trace.TargetId = "b" -> Some trace
                | _ -> None)
        let auto = traceFor "demon-god-descent"
        eq (bigint entry, [4;3], 1250I)
            (auto.ReferenceInput.SkillFactor, List.map snd auto.Clip.HitRuns, auto.ReferenceInput.DamageRate)
        // Permanent punishment is one existing debuff on the immune target.
        let active = traceFor skill
        let attackRate = if argument = "" then 1450I else 1950I
        eq (bigint factor, hits, attackRate)
            (active.ReferenceInput.SkillFactor, List.map snd active.Clip.HitRuns, active.ReferenceInput.DamageRate)
        if skill = "authority-of-pain" then
            eq (Some (cooldown - 1)) (Map.tryFind skill result.State.Units["a"].Cooldowns)

[<TestCase(1, 3)>]
[<TestCase(5, 4)>]
let saeranUltimateAppliesExtraBossPunishmentAndShortensOnlyOtherDarkSkills level turns =
    let fighters = $"""
      (fighter a demiurge-saeran blue (growth 3) (gauge 98) (speed 100) (levels (authority-of-pain {level})))
      (fighter d support blue (gauge 102)) (fighter p support blue (element light) (gauge 101))
      (fighter e attacker red (gauge 100) (speed 1))
      (fighter b boss red)
    """
    let result = saeran 4 fighters "(act d charge) (act p charge) (act e lethal a) (act a authority-of-pain)"
    for id, status in ["b", "demiurge-saeran-punishment"; "b", "demiurge-saeran-boss-punishment"; "e", "demiurge-saeran-punishment"] do
        eq (Some turns) result.State.Units[id].Statuses[status].Head.RemainingTurns
    eq false (result.State.Units["e"].Statuses.ContainsKey "demiurge-saeran-boss-punishment")
    eq 1 (result.State.Units["p"].Cooldowns["charge"] - result.State.Units["d"].Cooldowns["charge"])

[<TestCase(false)>]
[<TestCase(true)>]
let saeranPlusTenAppliesTimedPunishmentToFastestAtTurnStart equipped =
    let gear = if equipped then "(equipment demiurge-saeran-ee-plus10)" else ""
    let result = saeran 2
                    $"(fighter a demiurge-saeran blue (growth 3) (gauge 99) {gear}) (fighter e attacker red (gauge 100) (speed 2)) (fighter b boss red)"
                    "(act e lethal a) (act a carve-the-scar)"
    let timed =
        result.Events
        |> List.takeWhile (function SkillUsed trace when trace.Action.Kind = Selected && trace.Action.ActorId = "a" -> false | _ -> true)
        |> List.choose (function
            | StatusApplied(id, "demiurge-saeran-punishment", instance) -> Some(id, instance.RemainingTurns)
            | _ -> None)
    eq (if equipped then ["e", Some 2] else []) timed

[<Test>]
let saeranTransformedChainKeepsRoleDamageAndGrowthWeakness () =
    let fighters = """
      (fighter a demiurge-saeran blue (growth 4) (speed 1) (levels (chain-strike 5)))
      (fighter d support blue (gauge 99))
      (fighter e attacker red (gauge 100) (speed 1) (weakness_gauge 20))
    """
    let result = saeran 2 fighters "(act e lethal a) (act d lead)"
    let id = result.Events |> List.pick (function
        | SkillUsed trace when trace.Action.Kind = ChainMember && trace.Action.ActorId = "a" -> Some trace.Id
        | _ -> None)
    let clip = result.Events |> List.pick (function
        | DamageCalculated trace when trace.ActionId = Some id -> Some trace
        | _ -> None)
    eq (1200I, [2;2;4]) (clip.ReferenceInput.SkillFactor, List.map snd clip.Clip.HitRuns)
    let roleDamage = result.Events |> List.choose (function
        | DamageResolved hit when hit.Context.Profile.Kind = AdditionalDamage
            && (hit.Context.Origin |> Option.exists (fun trace -> trace.Id = id)) -> Some hit.HpLost
        | _ -> None)
    eq [5000] roleDamage
    eq 13 result.State.Units["e"].WeaknessGauge.Value.Current

[<TestCase("mage", "55", 60)>]
[<TestCase("non-mage", "55", 60)>]
[<TestCase("mage", "48", 54)>]
[<TestCase("non-mage", "48", 60)>]
let shichifujaBasicUsesFirstDeployedPositionRatherThanIdSpeedOrAnyMage left startWg expectedWg =
    let _, registered = document (Path.Combine(outerplane, $"scenarios/shichifuja-very-hard-left-{left}.battle"))
    let scenario = registered.Replace("(weakness_gauge 60 55)", $"(weakness_gauge 60 {startWg})")
    let result = run ["shichifuja-very-hard"; "aer"; "eternal"] [] scenario
    let contacts = result.Events |> List.choose (function
        | AttackHit h when h.Result.Context.SourceId = "shichifuja" -> Some h.TargetId
        | _ -> None)
    let expectedOrder = if left = "mage" then ["z-mage"; "attacker"] else ["attacker"; "z-mage"]
    eq expectedOrder contacts
    eq expectedWg result.State.Units["shichifuja"].WeaknessGauge.Value.Current

[<Test>]
let shichifujaOrdinarySkillPriorityComposesBeforeBossTurnStartRecovery () =
    let scenario limit next = run ["shichifuja-very-hard"] [] $"""
      (unit mage (battle_type mage) (stats (speed 100) (max_hp 10000))
        (skill ordinary (input_targets none)))
      (scenario (seed 12) (max_turns {limit})
        (fighter a mage blue (gauge 160))
        (fighter b mage blue (gauge 150))
        (fighter boss shichifuja-very-hard red (gauge 70) (weakness_gauge 60 40))
        (act a ordinary) (act b ordinary) {next})"""
    let prior = scenario 2 ""
    eq (Rational.ofInt 110) prior.State.Units["boss"].Gauge
    eq 40 prior.State.Units["boss"].WeaknessGauge.Value.Current
    let result = scenario 3 "(act boss creeping-toxin)"
    eq [(40, 46)] (result.Events |> List.choose (function WeaknessGaugeChanged("boss", before, after, _) -> Some(before, after) | _ -> None))
    eq 46 result.State.Units["boss"].WeaknessGauge.Value.Current

[<Test>]
let shichifujaFirstSkillPoisonBypassesImmunityAndEnablesSecondSkill () =
    let result = run ["shichifuja-very-hard"] [] """
      (unit mage (battle_type mage) (stats (speed 1) (max_hp 100000) (resilience 1000))
        (innate_immunity shichifuja-poison outerplane-defense-down outerplane-speed-down)
        (skill wait (input_targets none)))
      (scenario (seed 12) (max_turns 2)
        (fighter a mage blue)
        (fighter boss shichifuja-very-hard red (gauge 100) (weakness_gauge 60 50))
        (act boss creeping-toxin) (act boss higashiyama-master))"""
    let statuses = result.Events |> List.choose (function
        | StatusApplied("a", id, status) when id = "shichifuja-poison" || id = "outerplane-defense-down" || id = "outerplane-speed-down" ->
            Some(id, status.SourceId, status.RemainingTurns)
        | _ -> None)
    eq [("shichifuja-poison", "boss", Some 3); ("outerplane-defense-down", "boss", Some 5); ("outerplane-speed-down", "boss", Some 5)] statuses
    eq [(50, 56); (56, 60)] (result.Events |> List.choose (function WeaknessGaugeChanged("boss", before, after, _) -> Some(before, after) | _ -> None))
    eq true (result.State.Units["a"].Hp < 100000)

[<Test>]
let shichifujaSecondSkillWeakensOnlyPoisonedContacts () =
    let _, scenario = document (Path.Combine(outerplane, "scenarios/shichifuja-very-hard-poison-guard.battle"))
    let result = run ["shichifuja-very-hard"; "aer"] [] scenario
    let debuffs =
        result.Events
        |> List.choose (function
            | StatusApplied(target, id, status)
              when id = "outerplane-defense-down" || id = "outerplane-speed-down" ->
                Some(target, id, status.SourceId, status.RemainingTurns)
            | _ -> None)
    eq [("poisoned", "outerplane-defense-down", "boss", Some 5)
        ("poisoned", "outerplane-speed-down", "boss", Some 5)] debuffs
    let contacts =
        result.Events
        |> List.choose (function AttackHit h when h.Result.Context.SourceId = "boss" -> Some h.TargetId | _ -> None)
    eq (set ["poisoned"; "control"]) (Set.ofList contacts)
    eq 60 result.State.Units["boss"].WeaknessGauge.Value.Current

[<TestCase("mage", 7056)>]
[<TestCase("striker", 1056)>]
let shichifujaMageVulnerabilityMatchesRawRate kind expected =
    let result = run ["shichifuja-very-hard"] [] $"""
      (unit attacker (battle_type {kind}) (element light) (stats (speed 100) (max_hp 100000) (attack 10000) (critical_rate 0%%))
        (skill test (input_targets none) (damage_policy area allow_revival)
          (effect hit (targets enemies (scaled_damage 1000 normal)))))
      (unit control (element dark) (combat_tags boss) (stats (speed 1) (max_hp 2000000) (defense 0) (damage_reduction 12%%))
        (skill wait (input_targets none)))
      (scenario (seed 12) (max_turns 1)
        (fighter a attacker blue (gauge 100))
        (fighter boss shichifuja-very-hard red)
        (fighter control control red)
        (act a test))"""
    let damage = result.Events |> List.choose (function AttackHit h when h.Result.Context.SourceId = "a" -> Some(h.TargetId, h.HpLost) | _ -> None) |> Map.ofList
    // Effective ATK 1000, Light/Dark rate 1200‰; ordinary reduction 120‰
    // subtracts from damage rate, hence 1000 × 1.2 × (1 - .12 + 5).
    eq 1056 damage["control"]
    eq expected damage["boss"]

[<TestCase(false)>]
[<TestCase(true)>]
let shichifujaPoisonTicksAndEndsOnCasterDeath kill =
    let action = if kill then "(act a kill boss)" else "(act a wait) (act boss creeping-toxin)"
    let result = run ["shichifuja-very-hard"] [] $"""
      (unit probe (battle_type mage) (stats (speed 150) (max_hp 100000) (attack 10000000) (resilience 1000))
        (innate_immunity shichifuja-poison)
        (skill wait (input_targets none))
        (skill kill (input_targets enemies 1) (effect defeat (targets chosen (scaled_damage 1000 normal)))))
      (scenario (seed 12) (max_turns 3)
        (fighter a probe blue (gauge 99))
        (fighter boss shichifuja-very-hard red (gauge 100))
        (act boss creeping-toxin) {action})"""
    let ticks = result.Events |> List.choose (function DamageResolved row when row.Context.Profile.Kind = PeriodicDamage -> Some row.Context.Requested | _ -> None)
    eq [3775] ticks
    eq (not kill) (Map.containsKey "shichifuja-poison" result.State.Units["a"].Statuses)
    if kill then
        eq true (result.Events |> List.exists (function StatusRemoved("a", "shichifuja-poison", _, SourceDeath) -> true | _ -> false))

[<Test>]
let shichifujaUltimateRateIsTargetScopedAndGrowsAfterUse () =
    let result = run ["shichifuja-very-hard"] [] """
      (status test-poison (category debuff) (semantic_group ordinary-poison) (duration permanent) (stacking refresh_duration)
        (periodic_damage poison owner_turn_start source_attack 1 dynamic once))
      (unit probe (element dark) (stats (max_hp 1000000) (speed 1)) (skill wait (input_targets none)))
      (unit poisoned (element dark) (stats (max_hp 1000000) (speed 1))
        (passive (trigger initial entered_battle owner 1 (targets self (apply test-poison))))
        (skill wait (input_targets none)))
      (scenario (seed 12) (max_turns 7)
        (fighter a probe blue)
        (fighter b poisoned blue)
        (fighter boss shichifuja-very-hard red (gauge 100) (critical_rate 0%) (damage_increase 0%))
        (act boss higashiyama-master) (act boss miasmic-restriction)
        (act boss creeping-toxin) (act boss creeping-toxin)
        (act boss creeping-toxin) (act boss creeping-toxin) (act boss miasmic-restriction))"""
    let hits = result.Events |> List.choose (function AttackHit h when h.Result.Context.SourceId = "boss" -> Some h.Result.Context.Requested | _ -> None)
    // ATK 5000, neutral element, zero DEF. S2 1200‰, S3 1500‰ with
    // +1000‰ for poisoned and +200‰ after the first S3 only.
    eq [6000; 6000; 7500; 15000; 5000; 5000; 5000; 5000; 5000; 5000; 5000; 5000; 16500; 16500] hits
    eq 2 result.State.Units["boss"].Statuses["shichifuja-ultimate-growth"].Head.Stacks

[<Test>]
let santaSelectedBurstDepletesWgBeforeBreakAndExtraTurnUsesClassApNotPveCp () =
    // Actual Santa and Rogue +10 definitions, synthetic neutral opponent. Changing
    // its starting WG alone keeps the first selected attack and random draw fixed.
    let scenario wg =
        run ["santa-sweetheart-luna"]
            ["talisman-rogues-charm"; "santa-sweetheart-luna-ee"] $"""
        (unit dummy (element earth) (stats (speed 1) (max_hp 20000) (defense 0))
          (skill wait (input_targets none)))
        (scenario (seed 17) (max_turns 2)
          (enable_rule outerplane-natural-turn-ap (team blue))
          (enable_rule outerplane-striker-basic-finish-ap (team blue))
          (enable_rule outerplane-pve-observed-isolated-color-cp (team blue))
          (fighter a santa-sweetheart-luna blue (growth 5) (gauge 100) (ap 145)
            (attack 100) (critical_rate 0%%) (damage_increase 0%%)
            (equipment (talisman-rogues-charm (stars 6) (enhancement 10))))
          (fighter x dummy red (weakness_gauge {wg}))
          (act a santa-cannon (burst 3) x) (act a gifty-holiday x))"""
    let damage (result: ScenarioResult) =
        result.Events |> List.choose (function AttackHit h when h.TargetId = "x" -> Some h.HpLost | _ -> None)
    let broken = scenario 2
    let unbroken = scenario 10
    let beforeBreak, afterBreak = damage broken |> function [first;second] -> first, second | xs -> failwithf "Expected two contacts, got %A" xs
    let controlFirst, controlSecond = damage unbroken |> function [first;second] -> first, second | xs -> failwithf "Expected two contacts, got %A" xs
    eq controlFirst beforeBreak
    eq true (afterBreak > controlSecond)
    eq [(145,195);(195,200);(200,0);(0,5);(5,25)]
        (broken.Events |> List.choose (function ActionPointsChanged("a",before,after) -> Some(before,after) | _ -> None))
    eq [4] (broken.Events |> List.choose (function ChainPointsChanged("blue",before,after) -> Some(after-before) | _ -> None))
    eq ["WG 0";"turn end";"Break";"extra turn";"ultimate"]
        (broken.Events |> List.choose (function
            | WeaknessGaugeChanged("x",2,0,_) -> Some "WG 0"
            | TurnEnded turn when turn.Source = Normal -> Some "turn end"
            | BreakEntered "x" -> Some "Break"
            | TurnAcquired turn when turn.Source = Extra -> Some "extra turn"
            | SkillUsed trace when trace.Action.Choice.SkillId = "gifty-holiday" -> Some "ultimate"
            | _ -> None))

let private deltaCounterEquipment rank action =
    let equipment =
        if rank < 0 then "" else $"(equipment (delta-ee (enhancement {rank})))"
    let delta = $"(fighter d delta blue (growth 3) (max_hp 4000) (attack 1000) (critical_rate 0%%) {equipment}"
    let enemy = "(fighter x stimulus red (max_hp 100000) (defense 0) (weakness_gauge 20)"
    let fighters, turns, moves =
        match action with
        | Counter -> delta + " (gauge 101)) " + enemy + " (gauge 100))", 2,
                     "(act d forbidden-technique x) (act x touch d)"
        | Selected -> delta + " (gauge 100)) " + enemy + ")", 1, "(act d delta-burst x)"
        | Assist -> delta + ") " + enemy + ") (fighter a stimulus blue (gauge 100))", 1, "(act a request x)"
        | Revenge -> delta + ") " + enemy + " (gauge 100)) (fighter a stimulus blue)", 1, "(act x mark a)"
        | _ -> failwith "unexpected control action"
    let scenario = $"""
      (status stimulus-mark (category debuff) (duration owner_turn_end 1))
      (unit stimulus (stats (speed 1) (max_hp 10000))
        (skill touch (input_targets enemies 1) (effect hit (targets chosen (attack_contact))))
        (skill request (input_targets enemies 1)
          (effect hit (targets chosen (attack_contact))) (effect join (targets other_allies (assist))))
        (skill mark (input_targets enemies 1)
          (effect mark (targets chosen (apply stimulus-mark)))))
      (scenario (seed 19) (max_turns {turns}) {fighters} {moves})"""
    let result =
        [ yield document (Path.Combine(outerplane, "units/delta.battle"))
          yield document (Path.Combine(outerplane, "equipment/delta-ee.battle"))
          for id in ["delta-action-pierce"; "delta-team-def-four"; "delta-team-def-six"] do
              yield document (Path.Combine(outerplane, "statuses", id + ".battle"))
          yield "delta-counter-equipment.battle", scenario ]
        |> BattleLab.Dsl.ChainPackFixtures.load |> ok |> Scenario.run |> ok
    let hits =
        result.Events
        |> List.choose (function
            | DamageResolved row when row.Context.SourceId = "d" && row.Context.TargetId = "x" ->
                match row.Context.Origin with
                | Some trace when trace.Action.Kind = action -> Some(trace.Action.Choice.SkillId, row.HpLost)
                | _ -> None
            | _ -> None)
    hits, result.State.Units["x"].WeaknessGauge.Value.Current

[<Test>]
let deltaGleipnirRankTenIncreasesOnlyCounterDamage () =
    let baseHits, baseWg = deltaCounterEquipment -1 Counter
    eq ["delta-burst", 1560] baseHits
    eq (baseHits, baseWg) (deltaCounterEquipment 0 Counter)
    eq (baseHits, baseWg) (deltaCounterEquipment 9 Counter)
    let poweredHits, poweredWg = deltaCounterEquipment 10 Counter
    eq baseWg poweredWg
    eq ["delta-burst", 2340] poweredHits

[<TestCase("selected")>]
[<TestCase("assist")>]
[<TestCase("revenge")>]
let deltaGleipnirDoesNotIncreaseDamageFromOtherActions kind =
    let action = match kind with "selected" -> Selected | "assist" -> Assist | _ -> Revenge
    let hits, wg = deltaCounterEquipment -1 action
    eq true (not (List.isEmpty hits))
    eq (hits, wg) (deltaCounterEquipment 10 action)

[<TestCase(0, 0, 500)>]
[<TestCase(75, 30, 250)>]
[<TestCase(30, 75, 250)>]
[<TestCase(30, 30, 500)>]
let saeranSinUsesLargestFinalReductionAndLeavesSpecialDamageAtExistingStages baseRate statusRate expected =
    let result = run ["demiurge-saeran"] [] $"""
      (status reduction (modifier final_damage_reduction flat {statusRate}/100 always dynamic))
      (status cap (interceptor incoming 0 (request_cap 200)))
      (unit probe (stats (speed 100) (attack 1000) (max_hp 10000))
        (skill hit (input_targets enemies 1)
          (effect hit (each chosen
            (apply reduction)
            (integer_damage 1000 normal)
            (additional_damage 1000)
            (dot_damage 1000 1000)
            (apply cap)
            (integer_damage 1000 normal)))))
      (scenario (seed 7) (max_turns 1)
        (fighter e probe red (gauge 100))
        (fighter a demiurge-saeran blue (max_hp 10000) (defense 0) (final_damage_reduction {baseRate}%%))
        (act e hit a))"""
    let damage = result.Events |> List.choose (function
        | DamageResolved row when row.Context.TargetId = "a" -> Some(row.Context.Requested, row.HpLost)
        | _ -> None)
    eq [(expected, expected); (1000, 1000); (1000, 1000); (expected, 200)] damage

[<TestCase(false)>]
[<TestCase(true)>]
let saeranSinRejectsSurvivalEffectsUntilFormChange transformed =
    let phase = if transformed then "(act e lethal a)" else ""
    let gauge = if transformed then 100 else 0
    let turns = if transformed then 2 else 1
    let result = run ["demiurge-saeran"] [] $"""
      (status alias-wall (category buff) (interceptor incoming 0 (block) (attack_hit true)))
      (status alias-floor (interceptor incoming 0 (retain_hp 1)))
      (status alias-shield (category buff) (interceptor incoming 0 (shield)))
      (status alias-recovery (lethal_recovery 40%%))
      (unit support (stats (speed 500) (max_hp 20000))
        (skill bless (input_targets allies 1)
          (effect bless (each chosen
            (force_remove outerplane-immortality)
            (additional_damage 100)
            (heal 40)
            (apply alias-shield 50)
            (attempt alias-wall skip ignore ignore (apply alias-wall))
            (apply alias-floor)
            (apply alias-recovery)
            (apply outerplane-immortality)
            (apply outerplane-invincibility)
            (apply outerplane-revival)
            (apply outerplane-attack-up)
            (ap 12) (cp 3)))))
      (unit enemy (stats (speed 1000) (max_hp 100000))
        (skill lethal (input_targets enemies 1) (effect hit (targets chosen (damage 2000)))))
      (scenario (seed 7) (max_turns {turns}) (team_cp blue 0 20)
        (fighter a demiurge-saeran blue (speed 1) (max_hp 1000))
        (fighter s support blue (gauge 99))
        (fighter e enemy red (gauge {gauge}))
        {phase} (act s bless a))"""
    let target = result.State.Units["a"]
    eq (if transformed then 940 else 900) target.Hp
    for id in ["alias-wall"; "alias-floor"; "alias-shield"; "alias-recovery";
               "outerplane-immortality"; "outerplane-invincibility"; "outerplane-revival"] do
        eq transformed (target.Statuses.ContainsKey id)
    eq (not transformed) (target.Statuses.ContainsKey "demiurge-saeran-sin")
    eq true (target.Statuses.ContainsKey "outerplane-attack-up")
    eq 12 (ap "a" result.State)
    eq 3 (cp "blue" result.State)
    let healing = result.Events |> List.choose (function Healed row -> Some row.TargetId | _ -> None)
    eq (if transformed then ["a"] else []) healing

[<TestCase(false)>]
[<TestCase(true)>]
let saeranSinBlocksDirectRevivalWhileStillInNormalForm transformed =
    let phase = if transformed then "(act e lethal a)" else ""
    let turns = if transformed then 2 else 1
    let result = run ["demiurge-saeran"] [] $"""
      (unit enemy (stats (speed 1000) (max_hp 100000))
        (skill lethal (input_targets enemies 1) (effect hit (targets chosen (damage 2000))))
        (skill probe (input_targets enemies 1) (effect probe (sequence
          (targets chosen (defeat fixture))
          (targets (life chosen dead) (revive 100))))))
      (scenario (seed 7) (max_turns {turns})
        (fighter e enemy red (gauge 100))
        (fighter a demiurge-saeran blue (speed 1) (max_hp 1000))
        {phase} (act e probe a))"""
    let target = result.State.Units["a"]
    eq (not transformed) target.IsDead
    eq (if transformed then 100 else 0) target.Hp
    let results = result.Events |> List.choose (function
        | Revived "a" -> Some "revived"
        | RevivalAttemptBlocked("a", _) -> Some "blocked"
        | _ -> None)
    eq [if transformed then "revived" else "blocked"] results

[<TestCase("carve-the-scar", " e", 20, 21)>]
[<TestCase("authority-of-pain", "", 990, 991)>]
let saeranRecoilKeepsSinThroughNonlethalDamageAndRemovesItOnFormChange skill target recoil startHp =
    let runWith hp =
        saeran 1 $"""
          (fighter a demiurge-saeran blue (gauge 100) (max_hp 1000) (hp {hp}))
          (fighter e boss red)""" $"(act a {skill}{target})"
    for isLethal in [false; true] do
        let result = runWith (if isLethal then startHp - 1 else startHp)
        let shooter = result.State.Units["a"]
        eq (if isLethal then Some "demon-god" else None) shooter.Form
        eq (if isLethal then 1000 else 1) shooter.Hp
        eq 0L shooter.DeathCount
        eq (not isLethal) (shooter.Statuses.ContainsKey "demiurge-saeran-sin")
        eq [recoil] (result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = "a" && row.Context.SourceId = "a" -> Some row.HpLost
            | _ -> None))
        eq (if isLethal then 1 else 0) (result.Events |> List.filter (function
            | StatusRemoved("a", "demiurge-saeran-sin", _, _) -> true
            | _ -> false) |> List.length)

[<TestCase(false, 400, false)>]
[<TestCase(true, 0, true)>]
let survivalReceptionChecksAlreadyActiveStatusEffectsAtSettlement blocked expectedHp expectedDead =
    let restriction = if blocked then "(apply restriction)" else ""
    let result = run [] [] $"""
      (status restriction (blocks_survival_effects true))
      (status existing-shield (category buff) (interceptor incoming 0 (shield)))
      (status existing-floor (interceptor incoming 0 (retain_hp 1)))
      (status existing-recovery (lethal_recovery 40%%))
      (unit target (stats (speed 1) (max_hp 1000))
        (skill wait (input_targets none))
        (passive (trigger entry entered_battle owner 1 (each self
          (apply existing-shield 300) (apply existing-floor) (apply existing-recovery) {restriction}))))
      (unit probe (stats (speed 100) (max_hp 1000))
        (skill hit (input_targets enemies 1) (effect hit (each chosen
          (when (has_shield target) (ap (shield_remaining target)))
          (damage 1500) (force_remove existing-floor) (damage 1500)))))
      (scenario (seed 7) (max_turns 1)
        (fighter e probe red (gauge 100)) (fighter a target blue (max_ap 1000))
        (act e hit a))"""
    let target = result.State.Units["a"]
    eq (expectedHp, expectedDead) (target.Hp, target.IsDead)
    eq (if blocked then 0 else 300) (ap "a" result.State)
    let absorbed = result.Events |> List.choose (function ShieldAbsorbed(_, shield) -> Some shield.Amount | _ -> None)
    eq (if blocked then [] else [300]) absorbed
