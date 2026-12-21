module BattleLab.Dsl.GnosisViellaGv801Tests

open System.IO
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private docs =
    [ "units/gnosis-viella.battle"; "statuses/outerplane-ee-target-damage-plus10.battle"; "statuses/gnosis-viella-acid-focus-100.battle"; "statuses/gnosis-viella-acid-focus-75.battle"; "statuses/gnosis-viella-acid-poison.battle"; "statuses/gnosis-viella-equipment-pierce.battle"; "statuses/gnosis-viella-growth-defense.battle"; "statuses/gnosis-viella-growth-effectiveness.battle"; "statuses/gnosis-viella-venom-field-defense.battle"; "statuses/gnosis-viella-venom-field-mage.battle"; "statuses/gnosis-viella-venom-field-team.battle"; "statuses/outerplane-defense-down.battle"; "statuses/outerplane-stun.battle" ]
    |> List.map (fun p -> p, File.ReadAllText(Path.Combine(root,p)))
let private run src = BattleLab.Dsl.ChainPackFixtures.load (("focused.battle",src)::docs) |> ok |> Scenario.run |> ok

[<Test>]
let cocoonAppliesFieldToMageButNotStrikerAndGivesExtraTurn () =
    let result = run """

    (unit dummy (battle_type mage) (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (unit striker (battle_type striker) (stats (speed 1) (max_hp 90000)) (skill wait (input_targets none)))
    (scenario (seed 17) (max_turns 1)
      (fighter u gnosis-viella blue (gauge 100) (levels (cocoon-of-rebirth 4)))
      (fighter m dummy red) (fighter e striker red)
      (act u cocoon-of-rebirth))
    
    """
    eq (Some 2) result.State.Units["m"].Statuses["gnosis-viella-venom-field-mage"].Head.RemainingTurns
    eq false (Map.containsKey "gnosis-viella-venom-field-mage" result.State.Units["e"].Statuses)
    eq (Some 2) result.State.Units["u"].Statuses["gnosis-viella-venom-field-team"].Head.RemainingTurns

[<TestCase("integer_damage 1000 normal", 700, 250, 250, 100)>]
[<TestCase("scaled_damage (stat actor attack) 100% (critical never)", 700, 250, 0, 0)>]
let venomFieldAndWhiteNightProtectIndividualAreaTargets formula fieldOnly whiteOnly overlap stronger =
    // Real GV1.11.801 statuses on synthetic recipients isolate the formula from Viella's self DEF bonus.
    let white = "statuses/demiurge-luna-white-night.battle"
    let field = "statuses/gnosis-viella-venom-field-team.battle"
    let source = """
      (status duplicate-white (category unique) (modifier final_damage_reduction flat 3/4 always dynamic))
      (status stronger-reduction (category unique) (modifier final_damage_reduction flat 9/10 always dynamic))
      (unit probe (stats (speed 100) (max_hp 2000) (attack 1000))
        (skill strike (input_targets none) (damage_policy_patch (scope area))
          (effect hit (targets enemies (FORMULA)))))
      (unit dummy (stats (speed 1) (max_hp 2000)) (skill wait (input_targets none)))
      (unit guarded (stats (speed 1) (max_hp 2000)) (skill wait (input_targets none))
        (passive (trigger grant entered_battle owner 1 (each self STATUSES))))
      (scenario (seed 17) (max_turns 1)
        (fighter e probe red (gauge 100))
        (fighter plain dummy blue) (fighter protected guarded blue)
        (act e strike))
    """
    let amounts statuses =
        let source = source.Replace("FORMULA", formula).Replace("STATUSES", statuses)
        let content = [white; field] |> List.map (fun file -> file, File.ReadAllText(Path.Combine(root, file)))
        let result = BattleLab.Dsl.ChainPackFixtures.load (("recipient-reduction.battle", source)::content) |> ok |> Scenario.run |> ok
        result.Events |> List.choose (function
            | DamageResolved row -> Some(row.Context.TargetId, row.Context.Requested)
            | _ -> None) |> Map.ofList
    let fieldGrant = "(apply gnosis-viella-venom-field-team)"
    let whiteGrant = "(apply demiurge-luna-white-night)"
    let check expected statuses = eq (Map.ofList ["plain", 1000; "protected", expected]) (amounts statuses)
    check fieldOnly fieldGrant
    check whiteOnly whiteGrant
    check overlap (whiteGrant + fieldGrant)
    check overlap (whiteGrant + fieldGrant + "(apply duplicate-white)")
    check stronger ("(apply stronger-reduction)" + whiteGrant + fieldGrant)

[<TestCase(false, 1379, 389, 950)>]
[<TestCase(true, 965, 0, 925)>]
let integerReductionPrecedesClipSettlementAndReactions protectedTarget requested blocked hpLost =
    // Attack 1001, three 333‰ hits, mark 1150‰ and fire advantage 1200‰.
    // The reference requests 1379 or 965 with 30% reduction; the shield absorbs 40 before the HP cap of 950.
    let source = """
      (status shield (interceptor incoming 0 (shield)))
      (status cap (interceptor incoming 0 (turn_budget 47.5% hp_loss (cap attack) (consume attack))))
      (unit probe (stats (speed 100) (max_hp 2000) (attack 1001)) (element fire)
        (skill strike (input_targets enemies 1)
          (effect hit (targets chosen (integer_damage 1000 normal (marked) (hit 333 3 reuse))))))
      (unit target (stats (speed 1) (max_hp 2000)) (element earth) (skill wait (input_targets none))
        (passive (trigger grant entered_battle owner 1 (each self (apply shield 40) (apply cap) FIELD)))
        (passive (trigger counter attack_hit enemy (per_action 1) (target owner) (kind counter) (use_skill reply keep)))
        (skill reply (selectable false) (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter e probe red (gauge 100)) (fighter u target blue)
        (act e strike u))
    """
    let grant = if protectedTarget then "(apply gnosis-viella-venom-field-team)" else ""
    let result = run (source.Replace("FIELD", grant))
    let timeline =
        result.Events |> List.choose (function
            | DamageResolved row when row.Context.TargetId = "u" -> Some("resolved", row.Context.Requested, row.Blocked, row.HpLost)
            | ShieldAbsorbed(context, shield) when context.TargetId = "u" -> Some("shield", shield.Amount, 0, 0)
            | SkillUsed trace when trace.Action.Choice.SkillId = "reply" -> Some("reply", 0, 0, 0)
            | _ -> None)
    let expected = ["resolved", requested, blocked, hpLost; "shield", 40, 0, 0; "reply", 0, 0, 0]
    Assert.That(timeline, Is.EqualTo(box expected), sprintf "Damage and reaction timeline: %A" timeline)
