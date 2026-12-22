module BattleLab.Dsl.GnosisDomineGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/gnosis-domine.battle"; "statuses/gnosis-domine-damage-stacks.battle"; "statuses/gnosis-domine-defense-stacks.battle"; "statuses/gnosis-domine-growth-effectiveness.battle"; "statuses/gnosis-domine-growth-gauge-efficiency.battle"; "statuses/gnosis-domine-spatial-distortion-enemy.battle"; "statuses/gnosis-domine-speed-target-damage.battle"; "statuses/outerplane-defense-down.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private loadFocused src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok
let private run src = loadFocused src |> Scenario.run |> ok

[<Test>]
let originAppliesRankFiveFixedDamageAndDistortion () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u gnosis-domine blue (gauge 100) (defense 0) (levels (return-to-origin 5)))
      (fighter e dummy red (max_hp 10000) (penetration 50%))
      (act u return-to-origin))
    
    """
    let fixedDamage = result.Events |> List.choose (function DamageResolved row when row.Context.Profile.Kind = AdditionalDamage -> Some row.HpLost | _ -> None)
    eq [500] fixedDamage
    eq (Some 2) result.State.Units["e"].Statuses["gnosis-domine-spatial-distortion-enemy"].Head.RemainingTurns

// Synthetic 4/7 patch-note fixture (#549), using the shipped GV1.11.801 Domine.
let private buffs = """
(status first (category buff) (duration owner_turn_end 4))
(status second (category buff) (duration owner_turn_end 4))
(status locked (category buff) (dispellable false) (immunity buff_dispel))
(status blocked (category unique) (block_buffs new))
(unit donor (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none))
  (passive (trigger setup entered_battle owner 1 (each self (apply first 7) (apply second) (apply locked)))))
(unit idle (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
"""

let private removed events =
    events |> List.choose (function StatusRemoved(holder, id, _, Transferred) -> Some(holder, id) | _ -> None)

let private exact skill burst src =
    let metric (view: EvaluationContext) =
        ["first"; "second"] |> List.filter (fun id -> Map.containsKey id view.State.Units["e"].Statuses) |> List.length |> decimal
    let options =
        { Settings = SearchSettings.Default
          Mode = ExactMode.Single(fun view ->
              view.Choices |> Seq.tryFind (fun choice -> choice.SkillId = skill && choice.BurstLevel = burst &&
                                                         (skill <> "fading-light" || choice.Targets = ["e"])))
          Limits = { MaxDepth = 1; MaxNodes = None }
          Budget = { MaxAttempts = None; MaxSplits = None }
          Metric = metric
          Goal = { Scope = EvaluationScope.Final; InWindow = (fun _ -> true); Predicate = (fun _ -> true) }
          Constraints = []; RetainLeaves = true }
    ExactAnalysis.run options (loadFocused src) |> ok

let private fading level burst =
    let burstArg = if burst > 0 then $"(burst {burst})" else ""
    $"""{buffs}
(scenario (seed 17) (max_turns 1)
  (fighter u gnosis-domine blue (gauge 100) (critical_rate 0%%) (growth 5) (ap 200) (levels (fading-light {level})))
  (fighter ally idle blue)
  (fighter e donor red)
  (act u fading-light {burstArg} e))
"""

[<TestCase(1, 0, 3, 5)>]
[<TestCase(2, 0, 3, 5)>]
[<TestCase(3, 0, 4, 5)>]
[<TestCase(4, 0, 1, 1)>]
[<TestCase(5, 0, 1, 1)>]
[<TestCase(3, 1, 4, 5)>]
[<TestCase(5, 2, 1, 1)>]
[<TestCase(5, 3, 1, 1)>]
let fadingLightTransfersAtSkillRateWithOneExtraBuffForEveryBurst level burst numerator denominator =
    let source = fading level burst
    let report = exact "fading-light" burst source
    let probability = Rational.tryCreate (bigint (numerator: int)) (bigint (denominator: int)) |> Option.get
    let count = if burst > 0 then 2 else 1
    let transferred =
        report.Leaves |> List.filter (fun leaf ->
            let transfers = leaf.History.Value.Checkpoints |> List.collect _.Events |> removed
            Assert.That(transfers.Length, Is.EqualTo(0).Or.EqualTo(count))
            eq transfers (List.distinct transfers)
            not transfers.IsEmpty)
    eq (Some probability) (report.Summary.Value.Distribution |> List.tryPick (fun (remaining, mass) ->
        if remaining = decimal (2 - count) then Some mass else None))
    let recipients =
        transferred |> List.collect (fun leaf -> leaf.History.Value.Checkpoints |> List.collect _.Events)
        |> List.choose (function StatusApplied(id, ("first" | "second"), _) when id <> "e" -> Some id | _ -> None)
    eq (set ["u"; "ally"]) (Set.ofList recipients)
    let seeded = run source
    eq (if burst = 3 then Some "u" else None) seeded.State.ExtraTurn
    let gauge = if burst > 0 then 0 else if level < 4 then 10 else 20
    eq (Rational.ofInt gauge) seeded.State.Units["u"].Gauge

[<Test>]
let fadingLightBurstThreeStillResetsOriginAndGrantsTheNextTurn () =
    let result = run $"""{buffs}
(scenario (seed 17) (max_turns 2)
  (fighter u gnosis-domine blue (gauge 100) (growth 5) (ap 200))
  (fighter e donor red)
  (act u return-to-origin)
  (act u fading-light (burst 3) e))
"""
    eq 0 (Map.tryFind "return-to-origin" result.State.Units["u"].Cooldowns |> Option.defaultValue 0)
    eq (Some "u") result.State.ExtraTurn

[<Test>]
let originFinishesAllDamageThenTransfersBeforeSpatialDistortion () =
    let result = run $"""{buffs}
(scenario (seed 17) (max_turns 1)
  (fighter u gnosis-domine blue (gauge 100) (levels (return-to-origin 5)))
  (fighter e donor red (resilience 1000))
  (fighter f donor red)
  (fighter empty idle red)
  (fighter defeated donor red (hp 1))
  (act u return-to-origin))
"""
    eq [("e", "first"); ("e", "second"); ("f", "first"); ("f", "second"); ("defeated", "first"); ("defeated", "second")]
        (removed result.Events)
    for holder in ["e"; "f"] do
        eq true (Map.containsKey "locked" result.State.Units[holder].Statuses)
    let firstRemoval = result.Events |> List.findIndex (function StatusRemoved(_, _, _, Transferred) -> true | _ -> false)
    let lastRemoval = result.Events |> List.findIndexBack (function StatusRemoved(_, _, _, Transferred) -> true | _ -> false)
    let lastDamage = result.Events |> List.findIndexBack (function DamageResolved _ -> true | _ -> false)
    let firstSpatial = result.Events |> List.findIndex (function StatusApplied(_, "gnosis-domine-spatial-distortion-enemy", _) -> true | _ -> false)
    let death = result.Events |> List.findIndex (function Died "defeated" -> true | _ -> false)
    Assert.That(lastDamage, Is.LessThan(firstRemoval))
    Assert.That(lastRemoval, Is.LessThan(firstSpatial))
    Assert.That(firstSpatial, Is.LessThan(death))
    // Rank five sets four turns, then the existing end-of-turn decrement applies.
    eq 3 result.State.Units["u"].Cooldowns["return-to-origin"]
    eq (Some 2) result.State.Units["empty"].Statuses["gnosis-domine-spatial-distortion-enemy"].Head.RemainingTurns

[<Test>]
let originStillRemovesBuffsWhenTheOnlyRecipientIsBlocked () =
    let result = run $"""{buffs}
(unit seal (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none))
  (passive (trigger seal entered_battle owner 1 (targets enemies (apply blocked)))))
(scenario (seed 17) (max_turns 1)
  (fighter u gnosis-domine blue (gauge 100))
  (fighter e donor red) (fighter s seal red)
  (act u return-to-origin))
"""
    eq [("e", "first"); ("e", "second")] (removed result.Events)
    eq false (Map.containsKey "first" result.State.Units["u"].Statuses)
    eq false (Map.containsKey "second" result.State.Units["u"].Statuses)
    let blocked =
        result.Events |> List.choose (function
            | EffectApplicationChecked trace when trace.TargetId = "u" ->
                match trace.Result, trace.Kind with
                | RestrictedApplication(BuffApplicationBlocked NewBuff), StatusEffect id -> Some id
                | _ -> None
            | _ -> None)
    eq ["first"; "second"] blocked

[<TestCase(2, 3, "e", 7)>]
[<TestCase(5, 4, "stock", 9)>]
[<TestCase(4, 3, "stock", 9)>]
let originKeepsTheLongestBuffAndRetainsTheRecipientOnATie prior duration source value =
    let result = run $"""{buffs}
(unit stock (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none))
  (passive (trigger stock entered_battle owner 1 (each enemies (apply_for first {prior} 9)))))
(scenario (seed 17) (max_turns 1)
  (fighter u gnosis-domine blue (gauge 100))
  (fighter e donor red) (fighter stock stock red)
  (act u return-to-origin))
"""
    eq [("e", "first"); ("e", "second")] (removed result.Events)
    let kept = result.State.Units["u"].Statuses["first"].Head
    eq (Some duration) kept.RemainingTurns
    eq source kept.SourceId
    eq (Rational.ofInt value) kept.Value
