module BattleLab.Dsl.ChimeraTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private read file = file, File.ReadAllText(Path.Combine(pack, file))
let private definitionFiles =
    // Include the registered boss's own dependencies; each test uses the production DSL.
    let registry = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(pack, "registrations/pve-opening-models.json")))
    let unit = registry.RootElement.GetProperty("entries").EnumerateArray()
               |> Seq.find (fun e -> e.GetProperty("id").GetString() = "unidentified-chimera-13")
    [ yield read "units/unidentified-chimera-13.battle"
      for dep in unit.GetProperty("dependencies").EnumerateArray() do
          yield read ("statuses/" + dep.GetString().Split('/')[1] + ".battle") ]

let private run scenario = Dsl.loadMany (definitionFiles @ [ "chimera-test.battle", scenario ]) |> ok |> Scenario.run |> ok
let private applications status (r: ScenarioResult) =
    r.Events |> List.choose (function EffectApplicationChecked e when e.Kind = StatusEffect status -> Some e | _ -> None)
let private attackResults (r: ScenarioResult) =
    r.Events |> List.choose (function
        | AttackHit hit when hit.Result.Context.SourceId = "boss" -> Some hit
        | _ -> None)
let private bySkill skill r =
    r |> attackResults |> List.filter (fun hit -> hit.Result.Context.Origin.Value.Action.Choice.SkillId = skill)
let private duration unit status (r: ScenarioResult) =
    r.State.Units[unit].Statuses |> Map.tryFind status |> Option.defaultValue [] |> List.map _.RemainingTurns
let private targetResult r = bySkill "where-am-i" r
let private bossStats = "(speed 1000) (gauge 100) (max_hp 10000) (attack 1000) (defense 1000) (critical_rate 0%) (damage_increase 0%) (effectiveness 10000)"
let private targets = """
(unit plain (element earth) (stats (speed 1) (max_hp 50000) (defense 0))
  (skill wait (input_targets none)))
(status probe-burn (category debuff) (duration owner_turn_end 5)
 (periodic_damage burn owner_turn_start source_attack 500 dynamic once))
(unit burned (element earth) (stats (speed 1) (max_hp 50000) (defense 0))
  (passive (trigger setup-burn entered_battle owner 1 (targets self (apply probe-burn))))
  (skill wait (input_targets none)))
(unit support (element earth) (stats (speed 1) (max_hp 50000))
  (passive (trigger setup-defense entered_battle owner 1 (targets allies (apply_for outerplane-defense-up 5))))
  (skill wait (input_targets none)))
"""

[<TestCase(false, 1320)>]
[<TestCase(true, 1380)>]
let stage13S1UsesTwoTargetsOrDynamicAreaAndStunsOnlyBurnedContacts defended expected =
    let ally = if defended then "(fighter helper support blue)" else ""
    let choice = if defended then "" else "burned plain"
    let result = run $"""
    {targets}
    (scenario (seed 12) (max_turns 1)
      (fighter boss unidentified-chimera-13 blue {bossStats} (weakness_gauge 63))
      {ally}
      (fighter burned burned red (weakness_gauge 15))
      (fighter plain plain red (weakness_gauge 15))
      (fighter immune-burned burned red (immunity outerplane-stun) (weakness_gauge 15))
      (act boss where-am-i {choice}))
    """
    let hits = targetResult result
    eq (if defended then ["burned"; "plain"; "immune-burned"] else ["burned"; "plain"]) (hits |> List.map _.TargetId)
    eq (if defended then 3 else 2) hits.Length
    eq true (hits |> List.forall (fun hit -> hit.Damage = expected && hit.Result.Context.Profile.Policy.IsArea = defended && hit.ClipLandedHits = Some 1L))
    eq [Some 2] (duration "burned" "outerplane-stun" result)
    eq [] (duration "plain" "outerplane-stun" result)
    eq [] (duration "immune-burned" "outerplane-stun" result)
    let checks = applications "outerplane-stun" result
    eq (if defended then 2 else 1) checks.Length
    eq true (checks |> List.forall _.ChecksResistance)
    eq [15; 15; 15] (["burned"; "plain"; "immune-burned"] |> List.map (fun id -> result.State.Units[id].WeaknessGauge.Value.Current))

[<Test>]
let stage13StartsWithSourceCooldownsAndS2AppliesIndependentBurnsAfterDamage () =
    let source = $"""
    {targets}
    (scenario (seed 12) (max_turns 3)
      (fighter boss unidentified-chimera-13 blue {bossStats})
      (fighter high plain red (resilience 100000) (weakness_gauge 15))
      (fighter normal plain red (weakness_gauge 15))
      (fighter immune plain red (immunity outerplane-burn) (weakness_gauge 15))
      (act boss where-am-i high normal)
      (act boss where-am-i high normal)
      (act boss who-are-you))
    """
    let scenario = Dsl.loadMany (definitionFiles @ ["chimera-s2.battle",source]) |> ok
    let prepared = Scenario.prepare scenario |> ok
    eq (Map.ofList ["who-are-you",2; "thank-you-for-this-meal",1]) prepared.State.Units["boss"].Cooldowns
    let result = Scenario.run scenario |> ok
    let hits = bySkill "who-are-you" result
    eq ["high"; "normal"; "immune"] (hits |> List.map _.TargetId)
    eq true (hits |> List.forall (fun hit -> hit.Damage = 1500 && hit.Result.Context.Profile.Policy.IsArea && hit.ClipLandedHits = Some 1L))
    eq [Some 5] (duration "high" "outerplane-burn" result)
    eq [Some 5] (duration "normal" "outerplane-burn" result)
    eq [] (duration "immune" "outerplane-burn" result)
    eq [Some 5] (duration "boss" "outerplane-defense-up" result)
    // The engine consumes the skill use turn at its end: configured CT5 -> 4 remaining.
    eq 4 result.State.Units["boss"].Cooldowns["who-are-you"]
    let checks = applications "outerplane-burn" result
    eq 3 checks.Length
    eq true (checks |> List.forall (fun c -> not c.ChecksResistance && not c.IgnoresImmunity))
    eq [15;15;15] (["high";"normal";"immune"] |> List.map (fun id -> result.State.Units[id].WeaknessGauge.Value.Current))
    let applied = result.Events |> List.choose (function
        | StatusApplied(holder, "outerplane-burn", row) -> Some(holder,row.SourceId,row.RemainingTurns)
        | _ -> None)
    eq ["high","boss",Some 5; "normal","boss",Some 5] applied

[<TestCase(10000, 1800)>]
[<TestCase(5000, 1935)>]
let stage13S3UsesOnlyLostHpDamageBonusAndGrantsFiveTurnSelfShieldAndSpeed hp expected =
    let result = run $"""
    {targets}
    (scenario (seed 12) (max_turns 2)
      (fighter boss unidentified-chimera-13 blue {bossStats} (hp {hp}))
      (fighter a plain red (weakness_gauge 15))
      (fighter b plain red (weakness_gauge 15))
      (act boss where-am-i a b)
      (act boss thank-you-for-this-meal))
    """
    let hits = bySkill "thank-you-for-this-meal" result
    eq ["a";"b"] (hits |> List.map _.TargetId)
    eq true (hits |> List.forall (fun hit -> hit.Damage = expected && hit.Result.Context.Profile.Policy.IsArea && hit.ClipLandedHits = Some 1L))
    eq [1320;1320] (targetResult result |> List.map _.Damage)
    eq [15;15] (["a";"b"] |> List.map (fun id -> result.State.Units[id].WeaknessGauge.Value.Current))
    eq [Some 5] (duration "boss" "chimera-13-shield" result)
    eq [Some 5] (duration "boss" "outerplane-speed-up" result)
    eq (Rational.ofInt 1000) result.State.Units["boss"].Statuses["chimera-13-shield"].Head.Value
    // The engine consumes this use turn: configured CT4 -> 3 remaining.
    eq 3 result.State.Units["boss"].Cooldowns["thank-you-for-this-meal"]
    eq 0 (duration "a" "chimera-13-shield" result).Length

[<Test>]
let stage13S3ShieldAbsorbsSubsequentDamageUsingTheCommonContract () =
    let result = run $"""
    {targets}
    (unit hitter (element earth) (stats (speed 600) (max_hp 50000))
      (skill hit (input_targets enemies 1) (effect damage (targets chosen (damage 800)))))
    (scenario (seed 12) (max_turns 3)
      (fighter boss unidentified-chimera-13 blue {bossStats})
      (fighter a hitter red)
      (fighter b plain red)
      (act boss where-am-i a b)
      (act boss thank-you-for-this-meal)
      (act a hit boss))
    """
    let damage = result.Events |> List.choose (function
        | DamageResolved r when r.Context.TargetId = "boss" && r.Context.SourceId = "a" -> Some(r.Absorbed,r.HpLost)
        | _ -> None)
    eq [800,0] damage
    eq (Rational.ofInt 200) result.State.Units["boss"].Statuses["chimera-13-shield"].Head.Value
    eq 10000 result.State.Units["boss"].Hp

let private criticalStacks = "chimera-13-critical-stacks"
let private stackCount (r: ScenarioResult) =
    r.State.Units["boss"].Statuses |> Map.tryFind criticalStacks
    |> Option.defaultValue [] |> List.sumBy _.Stacks
let private critRate (r: ScenarioResult) =
    EffectiveStats.value r.State r.State.Units["boss"] CriticalRateStat
let private cp team (r: ScenarioResult) = Map.tryFind team r.State.TeamChainPoints |> Option.defaultValue 0
let private cpChanges (r: ScenarioResult) =
    r.Events |> List.choose (function ChainPointsChanged(team, before, after) -> Some(team,before,after) | _ -> None)

[<TestCase(0, 0)>]
[<TestCase(1, 1)>]
[<TestCase(2, 2)>]
[<TestCase(3, 2)>]
let stage13TurnStartClearsAtMostTwoDispellableDebuffs count expected =
    let effects = [for id in 1..count -> $"(targets enemies (apply removable-{id}))"] |> String.concat " "
    let result = run $"""
    {targets}
    (status removable-1 (category debuff) (duration permanent))
    (status removable-2 (category debuff) (duration permanent))
    (status removable-3 (category debuff) (duration permanent))
    (status locked (category debuff) (duration permanent) (dispellable false))
    (status friendly (category buff) (duration permanent))
    (unit source (stats (speed 2000) (max_hp 50000))
      (skill setup (input_targets none)
        (effect debuffs (sequence (targets enemies (apply locked)) (targets enemies (apply friendly)) {effects}))))
    (scenario (seed 12) (max_turns 2)
      (fighter boss unidentified-chimera-13 blue {bossStats})
      (fighter caster source red (gauge 110))
      (fighter a plain red)
      (act caster setup)
      (act boss where-am-i caster a))
    """
    let removed = result.Events |> List.choose (function
        | StatusRemoved("boss", id, _, Dispelled) -> Some id
        | _ -> None)
    eq [for id in 1..expected -> $"removable-{id}"] removed
    let actual = result.State.Units["boss"].Statuses
    eq true (actual.ContainsKey "locked")
    eq true (actual.ContainsKey "friendly")
    eq true (actual.ContainsKey criticalStacks)
    for id in 1..count do
        eq (id > expected) (actual.ContainsKey $"removable-{id}")

[<TestCase(1, 1, 13)>]
[<TestCase(2, 2, 16)>]
[<TestCase(31, 30, 100)>]
let stage13OwnTurnCriticalStacksArePermanentAdditiveAndCapped turns stacks rate =
    let actions = List.replicate turns "(act boss where-am-i a b)" |> String.concat "\n"
    let result = run $"""
    {targets}
    (scenario (seed 12) (max_turns {turns})
      (fighter boss unidentified-chimera-13 blue (speed 1000) (gauge 100) (attack 1) (defense 0))
      (fighter a plain red) (fighter b plain red)
      {actions})
    """
    eq stacks (stackCount result)
    eq (Rational.ofDecimal(decimal rate / 100m)) (critRate result)
    let instance = result.State.Units["boss"].Statuses[criticalStacks].Head
    eq None instance.RemainingTurns
    eq false instance.Definition.Dispellable
    eq [for _ in 1..turns -> "boss"] (result.Events |> List.choose (function TurnStarted turn -> Some turn.ActorId | _ -> None))
    // Enemy-side critical environment is still separate and not incremented.
    for id in ["a"; "b"] do
        let enemy = result.State.Units[id]
        eq false (enemy.Statuses.ContainsKey criticalStacks)
        eq (Rational.ofInt 1) (EffectiveStats.value result.State enemy CriticalRateStat)

[<TestCase(0, 0)>]
[<TestCase(10, 0)>]
[<TestCase(15, 0)>]
[<TestCase(50, 35)>]
let stage13DrainsOpposingTeamCpOncePerCompletedSkill initial remaining =
    let result = run $"""
    {targets}
    (scenario (seed 12) (max_turns 1)
      (team_cp blue 40) (team_cp red {initial})
      (fighter boss unidentified-chimera-13 blue {bossStats})
      (fighter a plain red) (fighter b plain red) (fighter c plain red)
      (act boss where-am-i a b))
    """
    eq remaining (cp "red" result)
    eq 40 (cp "blue" result)
    eq (if initial = remaining then [] else ["red", initial, remaining]) (cpChanges result)
    eq 2 (targetResult result).Length

[<Test>]
let stage13AreaAndInitialTurnEffectsNeverDrainPerTargetOrRecurse () =
    let result = run $"""
    {targets}
    (scenario (seed 12) (max_turns 3)
      (team_cp blue 40) (team_cp red 50)
      (fighter boss unidentified-chimera-13 blue {bossStats})
      (fighter a plain red) (fighter b plain red) (fighter c plain red)
      (act boss where-am-i a b)
      (act boss thank-you-for-this-meal)
      (act boss who-are-you))
    """
    eq ["red",50,35; "red",35,20; "red",20,5] (cpChanges result)
    eq [2;3;3] (["where-am-i";"thank-you-for-this-meal";"who-are-you"] |> List.map (fun skill -> (bySkill skill result).Length))
    eq 3 (stackCount result)

[<TestCase(true)>]
[<TestCase(false)>]
let stage13OwnTurnPassiveCanCleanseBeforeActionAndDoesNotSpendCpOnSkip locked =
    let acts = if locked then "" else "(act boss where-am-i caster a)"
    let dispellable = if locked then "false" else "true"
    let result = run $"""
    {targets}
    (status blocked (category debuff) (duration permanent) (blocks_action true) (dispellable {dispellable}))
    (unit source (stats (speed 2000) (max_hp 50000))
      (skill setup (input_targets none) (effect debuff (targets enemies (apply blocked)))))
    (scenario (seed 12) (max_turns 2)
      (team_cp red 50)
      (fighter boss unidentified-chimera-13 blue {bossStats})
      (fighter caster source red (gauge 110)) (fighter a plain red)
      (act caster setup)
      {acts})
    """
    eq 1 (stackCount result)
    eq locked (result.State.Units["boss"].Statuses.ContainsKey "blocked")
    eq locked (result.Events |> List.exists (function ActionSkipped(t,ActionBlocked) when t.ActorId="boss" -> true | _ -> false))
    eq (if locked then 50 else 35) (cp "red" result)

[<Test>]
let stage13EnemyAttackGaugeReactionAndInvokedSkillHaveDifferentBoundaries () =
    let result = run $"""
    {targets}
    (unit helper (stats (speed 1000) (max_hp 50000))
      (skill call (input_targets none) (effect call (targets other_allies (invoke where-am-i (limit enemies 2))))))
    (unit enemy (element earth) (stats (speed 2000) (max_hp 50000) (attack 10))
      (skill poke (input_targets enemies 1) (effect hit (targets chosen (scaled_damage 1000 normal)))))
    (scenario (seed 12) (max_turns 2)
      (team_cp blue 40) (team_cp red 50)
      (fighter boss unidentified-chimera-13 blue (gauge 5) (speed 1))
      (fighter caller helper blue (gauge 100))
      (fighter caster enemy red (gauge 110)) (fighter a plain red)
      (act caster poke boss)
      (act caller call))
    """
    eq 0 (stackCount result)
    eq (Rational.ofInt 15) result.State.Units["boss"].Gauge
    eq ["red",50,35] (cpChanges result)
    eq [(Invoked, "where-am-i")] (result.Events |> List.choose (function
        | SkillUsed trace when trace.Action.ActorId="boss" -> Some(trace.Action.Kind, trace.Action.Choice.SkillId)
        | _ -> None))

[<TestCase(false, 35)>]
[<TestCase(true, 50)>]
let stage13CpDrainUsesOneLivingOpponentEvenWhenSelectedTargetsDefeated allDefeated expected =
    let other = if allDefeated then "" else "(fighter c plain red)"
    let result = run $"""
    {targets}
    (scenario (seed 12) (max_turns 1)
      (team_cp red 50)
      (fighter boss unidentified-chimera-13 blue {bossStats})
      (fighter a plain red (hp 1)) (fighter b plain red (hp 1)) {other}
      (act boss where-am-i a b))
    """
    eq true result.State.Units["a"].IsDead
    eq true result.State.Units["b"].IsDead
    eq expected (cp "red" result)
    eq (if allDefeated then [] else ["red",50,35]) (cpChanges result)
    eq false (result.Events |> List.exists (function
        | RandomDecision { Outcome = TargetSelected _ } -> true
        | _ -> false))
