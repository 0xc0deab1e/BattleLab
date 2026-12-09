module BattleLab.Dsl.ProtectedContentTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private load path = path, File.ReadAllText path
let private statuses =
    lazy (Directory.EnumerateFiles(Path.Combine(root,"statuses"), "*.battle") |> Seq.map load |> Seq.toList)
let private foe = """
(unit observer (stats (speed 1) (max_hp 90000))
  (skill wait (input_targets none))
  (innate_immunity monad-iota-golden-curse)
  (passive (trigger counter attack_hit enemy (per_action 1) (target owner) (kind counter) (targets self (ap 1))))
  (passive (trigger revenge attack_hit enemy (per_action 1) (target owner) (kind revenge) (targets self (ap 2))))
  (passive (trigger swift attack_hit enemy (per_action 1) (target owner) (kind swift_response) (targets self (ap 4)))))
"""
let private run unitId skillId level config act =
    let input = sprintf "%s\n(scenario (seed 17) (max_turns 1)\n(fighter a %s blue (gauge 100) (levels (%s %d)) %s)\n(fighter b observer red) %s)" foe unitId skillId level config act
    let unitPath = Path.Combine(root, "units", unitId + ".battle")
    Dsl.loadMany (load unitPath :: ("probe.battle", input) :: statuses.Value) |> ok |> Scenario.run |> ok
let private hits (result: ScenarioResult) =
    result.Events |> List.choose (function AttackHit h -> Some h.Result.HpLost | _ -> None)

[<TestCase("akari","juzumaru-tsunetsugu",5,"","(act a juzumaru-tsunetsugu)",0)>]
[<TestCase("caren","refute-theory",5,"(growth 5) (ap 200)","(act a refute-theory (burst 3))",0)>]
[<TestCase("caren","refute-theory",5,"(growth 5) (ap 200)","(act a refute-theory (burst 2) b)",7)>]
[<TestCase("core-fusion-eternal","death-sentence",5,"(equipment core-fusion-eternal-ee-plus10)","(act a death-sentence b)",0)>]
[<TestCase("demiurge-lambda","cutting-laser",5,"(growth 5) (ap 200)","(act a cutting-laser (burst 3) b)",0)>]
[<TestCase("demiurge-lambda","cutting-laser",5,"(growth 4)","(act a cutting-laser b)",7)>]
[<TestCase("demiurge-luna","moonlight-heralding-dawn",5,"(equipment demiurge-luna-ee-plus10)","(act a moonlight-heralding-dawn b)",6)>]
[<TestCase("demiurge-saeran","carve-the-scar",5,"(growth 6)","(act a carve-the-scar b)",0)>]
[<TestCase("eliza","heart-seeker",5,"(equipment eliza-ee-plus10)","(act a heart-seeker b)",0)>]
[<TestCase("eliza","heart-seeker",5,"(equipment eliza-ee)","(act a heart-seeker b)",7)>]
[<TestCase("eris","brutal-performance-review",5,"(equipment eris-ee-plus10)","(act a brutal-performance-review b)",0)>]
[<TestCase("fran","dopamine-boost",5,"(equipment fran-ee)","(act a dopamine-boost b)",0)>]
[<TestCase("gnosis-beth","blood-punishment",5,"(equipment gnosis-beth-ee-plus10)","(act a blood-punishment)",0)>]
[<TestCase("gnosis-viella","cocoon-of-rebirth",5,"(growth 6)","(act a cocoon-of-rebirth)",0)>]
[<TestCase("kitsune-of-eternity-tamamo-no-mae","butterfly-bite",5,"(growth 5)","(act a butterfly-bite)",0)>]
[<TestCase("mystic-sage-ame","repent",5,"(growth 6)","(act a repent b)",0)>]
[<TestCase("mystic-sage-ame","sacred-paw",5,"(growth 6)","(act a sacred-paw)",0)>]
[<TestCase("monad-iota","code-ra",5,"(growth 6)","(act a code-ra)",0)>]
[<TestCase("monad-iota","code-ra",4,"(growth 6)","(act a code-ra)",7)>]
[<TestCase("resonance-eliza","heart-harvest",5,"(equipment resonance-eliza-ee-plus10)","(act a heart-harvest b)",0)>]
[<TestCase("resonance-hanbyul-lee","sparkling-spectrum",4,"","(act a sparkling-spectrum)",0)>]
let protectedContentKeepsDamageAndOnlyShieldsAuthoredResponses unitId skillId level config act expectedAp =
    let result = run unitId skillId level config act
    Assert.That(hits result |> List.sum, Is.GreaterThan(0))
    eq expectedAp result.State.Units["b"].ActionPoints

[<Test>]
let lambdaProtectionKeepsTheSameQuantifiedBurstClip () =
    let runAt growth = run "demiurge-lambda" "cutting-laser" 5 (sprintf "(growth %d) (ap 200)" growth) "(act a cutting-laser (burst 2) b)"
    // The defender has zero defense, so the 5★ penetration bonus cannot change the hit totals.
    let protectedResult, ordinaryResult = runAt 5, runAt 4
    eq (hits ordinaryResult) (hits protectedResult)
    eq 0 protectedResult.State.Units["b"].ActionPoints
    eq 7 ordinaryResult.State.Units["b"].ActionPoints
