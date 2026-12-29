module BattleLab.Dsl.OuterplaneD6LunaTests

open System.IO
open BattleLab.Content
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

[<TestCase(false,1,200,3)>]
[<TestCase(false,2,210,4)>]
[<TestCase(false,3,220,4)>]
[<TestCase(false,4,230,4)>]
[<TestCase(false,5,240,5)>]
[<TestCase(true,1,260,3)>]
[<TestCase(true,2,273,4)>]
[<TestCase(true,3,286,4)>]
[<TestCase(true,4,299,4)>]
[<TestCase(true,5,312,5)>]
let demiurgeLunaWhiteAndPolarNightUseRespectiveConfirmedChainClips polar (level:int) (loss:int) (wg:int) =
    let path = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let read file = (file,File.ReadAllText(file))
    let setup = if polar then "(act l abraxas) (act l heavens-fall x)" else ""
    let turns = if polar then 3 else 1
    let openerGauge = if polar then 99 else 100
    let lunaGauge = if polar then 100 else 0
    let fixture = $"""
      (chain_opener luna-fixture-chain
        (chain_cost 50) (member_count 4) (member_skill chain-strike) (normal_turn_only true))
      (unit ally (stats (speed 100) (max_hp 1000))
        (skill chain-strike (selectable false) (input_targets none)))
      (unit dummy (stats (speed 1) (max_hp 90000)) (element light)
        (skill wait (input_targets none)))
      (scenario (seed 51) (max_turns {turns}) (team_cp blue 50)
        (enable_chain luna-fixture-chain (openers m) (members m l a b))
        (fighter m ally blue (gauge {openerGauge}))
        (fighter l demiurge-luna blue (growth 3) (gauge {lunaGauge}) (attack 200)
          (levels (chain-strike {level})))
        (fighter a ally blue) (fighter b ally blue)
        (fighter x dummy red (weakness_gauge 30))
        (fighter y dummy red (weakness_gauge 30))
        {setup}
        (act m luna-fixture-chain m l a b))"""
    let statuses =
        ["demiurge-luna-white-night";"demiurge-luna-polar-night";"outerplane-attack-up"
         "outerplane-critical-up";"outerplane-invincibility";"outerplane-immortality"
         "demiurge-luna-growth-critical";"demiurge-luna-white-action-pierce"
         "outerplane-chain-transcendent-wg";"demiurge-luna-ee-dark-equipped";"demiurge-luna-ee-dark-legacy"]
    let documents =
        [ for id in statuses do yield read (Path.Combine(path,"statuses",id+".battle"))
          yield read (Path.Combine(path,"units/demiurge-luna.battle"))
          yield "luna-d6-fixture.battle",fixture ]
    let result = BattleLab.Dsl.Dsl.loadMany documents |> ok |> Scenario.run |> ok
    let chain =
        result.Events |> List.pick (function
            | SkillUsed t when t.Action.Kind = ChainMember && t.Action.ActorId = "l" -> Some t
            | _ -> None)
    let quantified =
        result.Events |> List.choose (function
           | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun t -> t.Id = chain.Id) ->
               Some (hit.TargetId,hit.HpLost,hit.ClipLandedHits)
           | _ -> None) |> List.sort
    let contactOnly =
        result.Events |> List.choose (function
           | UnquantifiedAttackHit(t,target,_) when t.Id = chain.Id -> Some target
           | _ -> None) |> List.sort
    let count = if polar then 4L else 2L
    eq ["x",loss,Some count;"y",loss,Some count] quantified
    eq [] contactOnly
    eq (90000-loss) result.State.Units["y"].Hp
    eq (30-wg) result.State.Units["y"].WeaknessGauge.Value.Current
    eq 25 result.State.Units["l"].ActionPoints
    eq 25 result.State.Units["a"].ActionPoints

[<TestCase(1,1000,4)>]
[<TestCase(2,1050,5)>]
[<TestCase(3,1100,5)>]
[<TestCase(4,1150,5)>]
[<TestCase(5,1200,6)>]
let demiurgeSaeranBaseFormUsesThreeHitChainAndKeepsRoleDamageAndWg (level:int) (loss:int) (wg:int) =
    let path = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let fixture = $"""
      (chain_opener saeran-fixture-chain
        (chain_cost 50) (member_count 4) (member_skill chain-strike) (normal_turn_only true))
      (unit ally (stats (speed 100) (max_hp 1000))
        (skill chain-strike (selectable false) (input_targets none)))
      (unit dummy (stats (speed 1) (max_hp 90000)) (element fire)
        (skill wait (input_targets none)))
      (scenario (seed 51) (max_turns 1) (team_cp blue 50)
        (enable_chain saeran-fixture-chain (openers m) (members m s a b))
        (fighter m ally blue (gauge 100))
        (fighter s demiurge-saeran blue (growth 4) (attack 1000) (damage_increase 0%%)
          (levels (chain-strike {level})))
        (fighter a ally blue) (fighter b ally blue)
        (fighter x dummy red (weakness_gauge 30))
        (fighter y dummy red (weakness_gauge 30))
        (act m saeran-fixture-chain m s a b))"""
    let statuses =
        ["demiurge-saeran-sin";"demiurge-saeran-ee-attack";"demiurge-saeran-growth-boss"
         "demiurge-saeran-growth-debuff";"demiurge-saeran-growth-pierce";"demiurge-saeran-protected"
         "demiurge-saeran-protected-assembled";"outerplane-attack-up";"outerplane-critical-damage-up"
         "demiurge-saeran-punishment"; "demiurge-saeran-permanent-punishment"; "demiurge-saeran-boss-punishment"
         "outerplane-attack-down"; "outerplane-defense-down"; "outerplane-speed-up"
         "outerplane-speed-down"; "outerplane-critical-up"; "outerplane-critical-down"; "outerplane-critical-damage-down"
         "outerplane-defense-up";"outerplane-immortality";"outerplane-invincibility"
         "outerplane-chain-transcendent-wg";"demiurge-luna-ee-dark-equipped";"demiurge-luna-ee-dark-legacy"]
    let read file = file, File.ReadAllText(file)
    let documents =
        [ for id in statuses do yield read (Path.Combine(path,"statuses",id+".battle"))
          yield read (Path.Combine(path,"units/demiurge-saeran.battle"))
          yield "saeran-d8-fixture.battle",fixture ]
    let scenario = BattleLab.Dsl.Dsl.loadMany documents |> ok
    let saeran = scenario.Units |> List.find (fun configured -> configured.Definition.Id = "demiurge-saeran")
    let strike = saeran.Skills["chain-strike"].Effects |> List.find (fst >> (=) "chain-contact") |> snd
    match strike with
    | EffectAst.ForTargets(target, EffectAst.DealScaledDamage damage) ->
        eq EffectAst.Enemies target.Source
        eq (EffectAst.Number (Rational.ofInt loss)) damage.Factor
        eq [(333, 2); (334, 1)] (damage.Hits |> List.map (fun (factor, count, _) -> factor, count))
    | _ -> Assert.Fail("Expected pre-transformation chain clip")
    let result = scenario |> Scenario.run |> ok
    let chain =
        result.Events |> List.pick (function
            | SkillUsed t when t.Action.Kind = ChainMember && t.Action.ActorId = "s" -> Some t
            | _ -> None)
    let quantified =
        result.Events |> List.choose (function
           | AttackHit hit when hit.Result.Context.Origin |> Option.exists (fun t -> t.Id = chain.Id) ->
               Some (hit.TargetId,hit.HpLost,hit.ClipLandedHits,hit.Result.Context.Profile.Policy.IsArea)
           | _ -> None) |> List.sort
    eq ["x",loss,Some 3L,true;"y",loss,Some 3L,true] quantified
    for target in ["x";"y"] do
        let defender = result.State.Units[target]
        eq (90000-loss-4500) defender.Hp
        eq (30-wg) defender.WeaknessGauge.Value.Current
