module BattleLab.Dsl.OmegaNadjaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/omega-nadja.battle"; "statuses/omega-nadja-barrier.battle"; "statuses/omega-nadja-ee-effectiveness.battle"; "statuses/omega-nadja-ee-effectiveness-plus10.battle"; "statuses/omega-nadja-ee-team-dot.battle"; "statuses/omega-nadja-growth-deep-infection.battle"; "statuses/omega-nadja-growth-effectiveness.battle"; "statuses/omega-nadja-growth-resilience.battle"; "statuses/omega-nadja-infection.battle"; "statuses/omega-nadja-infection-deep.battle"; "statuses/outerplane-speed-down.battle"; "statuses/outerplane-taunt.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = Dsl.loadMany (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let protoformUsesHpForTeamBarrierAndMarksFastest () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u omega-nadja blue (gauge 100) (max_hp 1000) (effectiveness 9999) (levels (end-of-protoform 5)))
      (fighter a dummy blue) (fighter e dummy red (speed 2)) (fighter f dummy red)
      (act u end-of-protoform))
    
    """
    eq (Rational.ofInt 200) result.State.Units["a"].Statuses["omega-nadja-barrier"].Head.Value
    eq (Some 2) result.State.Units["e"].Statuses["omega-nadja-infection"].Head.RemainingTurns
    eq false (Map.containsKey "omega-nadja-infection" result.State.Units["f"].Statuses)

[<Test>]
let infectedSelectedContactQueuesProtocol () =
    let result = run """
(unit dummy (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (unit light-dummy (element light) (stats (speed 2) (max_hp 70000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u omega-nadja blue (growth 4) (gauge 100) (effectiveness 9999))
      (fighter e light-dummy red (gauge 75)) (fighter f dummy red)
      (act u feeding-frenzy e))
    
    """
    let skills = result.Events |> List.choose (function SkillUsed x -> Some x.Action.Choice.SkillId | _ -> None)
    eq ["feeding-frenzy";"species-extinction-protocol"] skills
    eq (Rational.ofInt 25) result.State.Units["e"].Gauge
