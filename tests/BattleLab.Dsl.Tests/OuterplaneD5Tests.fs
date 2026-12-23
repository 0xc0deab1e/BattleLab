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
    eq (10 - amount) result.State.Units["x"].WeaknessGauge.Value.Current
    eq 10 result.State.Units["y"].WeaknessGauge.Value.Current
    eq (health > 1) (result.State.Units["a"].Hp > 0)
    eq (250 - [0; 100; 150; 200][burst]) (ap "a" result.State)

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
      (status test-poison (category debuff) (duration permanent) (stacking refresh_duration)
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
