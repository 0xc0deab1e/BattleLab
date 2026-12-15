module BattleLab.Dsl.OuterplaneAssistTests

open System.IO
open System.Text.Json.Nodes
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs (slug:string) =
    // Follow registered file paths, including equipment and transitive dependencies.
    let entries =
        Directory.GetFiles(Path.Combine(root, "registrations"), "*.json")
        |> Array.collect (fun path ->
            let reg = JsonNode.Parse(File.ReadAllText(path))
            match reg["entries"] with
            | null -> [||]
            | rows ->
                [| for row in rows.AsArray() do
                       yield "outerplane/" + row["id"].GetValue<string>(), row |])
        |> Map.ofArray
    let visited = System.Collections.Generic.HashSet<string>()
    let files = System.Collections.Generic.HashSet<string>()
    let rec resolve id =
        [ if visited.Add(id) then
              let row = entries[id]
              match row["dependencies"] with
              | null -> ()
              | deps ->
                  for dependency in deps.AsArray() do
                      yield! resolve (dependency.GetValue<string>())
              let path = row["file"].GetValue<string>()
              if files.Add(path) then
                  yield path, File.ReadAllText(Path.Combine(root, path)) ]
    resolve ("outerplane/" + slug)
let private attackAmounts id (r:ScenarioResult) =
    r.Events |> List.choose (function
        | DamageResolved row when row.Context.SourceId = id && row.Context.Profile.IsAttackHit ->
            match row.Context.Origin with
            | Some trace when trace.Action.Kind = Assist -> Some row.Context.Requested
            | _ -> None
        | _ -> None)
let private auxiliaries = """
(unit lead (stats (speed 500) (max_hp 1000))
 (skill call (input_targets enemies 1) (effect invite (targets other_allies (assist)))))
(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
(unit helper (stats (speed 1) (max_hp 1000) (attack 100))
 (skill basic (slot 1) (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
"""
let private play slug scenario = BattleLab.Dsl.ChainPackFixtures.load (("assist-fixture",auxiliaries+scenario)::docs slug) |> ok |> Scenario.run |> ok

[<TestCase("luna", "", 100, 0, 150, 0)>]
[<TestCase("demiurge-luna", "(levels (cooperative-strike 5))", 120, 20, 0, 0)>]
[<TestCase("santa-sweetheart-luna", "", 140, 10, 0, 3)>]
[<TestCase("monad-iota", "", 100, 20, 0, 0)>]
let dedicatedAssistUsesItsOwnClipAndSideEffects (slug:string) (rank:string) damage gauge shield gifts =
    let r = play slug $"""
(scenario (seed 17) (max_turns 1) (fighter lead lead blue (gauge 100))
 (fighter h {slug} blue (max_hp 1000) (attack 100) (critical_rate 0%%) (damage_increase 0%%) {rank})
 (fighter e dummy red) (act lead call e))
"""
    eq ["cooperative-strike"] (r.Events |> List.choose (function SkillUsed tr when tr.Action.ActorId = "h" && tr.Action.Kind = Assist -> Some tr.Action.Choice.SkillId | _ -> None))
    eq [damage] (attackAmounts "h" r)
    if slug = "luna" then
        eq (Rational.ofInt shield) r.State.Units["h"].Statuses["luna-barrier"].Head.Value
        eq (Some 1) r.State.Units["h"].Statuses["luna-barrier"].Head.RemainingTurns
    if slug = "santa-sweetheart-luna" then eq gifts r.State.Units["h"].Statuses["santa-luna-gift-boxes"].Head.Stacks
    eq (Rational.ofInt gauge) r.State.Units["h"].Gauge
    eq 0L r.State.Units["h"].TurnsConsumed

[<Test>]
let iotaBoostsOnlyTheDarkHelper () =
    let r = play "monad-iota" """
(scenario (seed 17) (max_turns 1)
 (fighter i monad-iota blue (gauge 100) (growth 5) (levels (eradicate-creation 5)))
 (fighter d helper blue (element dark)) (fighter l helper blue (element light))
 (fighter e dummy red) (act i eradicate-creation e))
"""
    eq [150] (attackAmounts "d" r)
    eq [100] (attackAmounts "l" r)

[<TestCase("regina", 100, 30, 0)>]
[<TestCase("bryn", 100, 0, 30)>]
[<TestCase("fran", 100, 20, 0)>]
[<TestCase("iota", 100, 0, 0)>]
[<TestCase("fortuna", 100, 0, 0)>]
[<TestCase("omega-nadja", 220, 0, 0)>]
[<TestCase("vlada", 100, 0, 0)>]
[<TestCase("gnosis-viella", 275, 0, 0)>]
[<TestCase("gnosis-domine", 130, 0, 0)>]
[<TestCase("anarky", 130, 0, 0)>]
[<TestCase("bleu", 99, 0, 0)>]
let confirmedAssistClipsAvoidTheBasicSkill (slug:string) damage gauge shield =
    let r = play slug $"""
(scenario (seed 17) (max_turns 1) (fighter lead lead blue (gauge 100))
 (fighter h {slug} blue (max_hp 1100) (attack 100) (defense 100) (critical_rate 0%%) (damage_increase 0%%) (effectiveness 1000))
 (fighter e dummy red (gauge 30) (resilience 0)) (act lead call e))
"""
    eq ["cooperative-strike"] (r.Events |> List.choose (function SkillUsed tr when tr.Action.ActorId = "h" && tr.Action.Kind = Assist -> Some tr.Action.Choice.SkillId | _ -> None))
    eq [damage] (attackAmounts "h" r)
    eq (Rational.ofInt gauge) r.State.Units["h"].Gauge
    if slug = "bryn" then
        eq (Rational.ofInt shield) r.State.Units["h"].Statuses["bryn-barrier"].Head.Value
        eq (Some 1) r.State.Units["h"].Statuses["bryn-barrier"].Head.RemainingTurns
    if slug = "gnosis-domine" then
        let extra = r.Events |> List.choose (function DamageResolved row when row.Context.SourceId = "h" && row.Context.Profile.Kind = AdditionalDamage -> Some row.Context.Requested | _ -> None)
        eq [200] extra
    if slug = "gnosis-viella" then
        eq (Some 2) r.State.Units["e"].Statuses["gnosis-viella-acid-poison"].Head.RemainingTurns
    if slug = "iota" then
        eq (Rational.ofInt 10) r.State.Units["e"].Gauge
        eq 1100 r.State.Units["h"].Hp
    eq 0L r.State.Units["h"].TurnsConsumed
