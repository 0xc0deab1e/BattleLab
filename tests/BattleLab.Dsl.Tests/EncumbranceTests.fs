module BattleLab.Dsl.EncumbranceTests

open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open BattleLab.Engine
open BattleLab.Outerplane
open NUnit.Framework

let private fixture = """
(status power (category buff) (modifier attack rate 30% always dynamic))
(status weakness (category debuff) (modifier attack rate -20% always dynamic))
(unit fighter (stats (speed 100) (max_hp 20000) (attack 1000) (defense 0))
 (skill hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal))))
 (skill weaken (input_targets enemies 1)
  (effect apply (targets chosen (apply weakness))))
 (skill defeat (input_targets enemies 1)
  (effect defeat (targets chosen (defeat fixture))))
 (skill raise (input_targets none)
  (effect raise (targets (life enemies dead) (revive 1000))))
 (skill wait (input_targets none)))
(unit boosted (stats (speed 100) (max_hp 20000) (attack 1000) (defense 0))
 (passive (trigger entry entered_battle owner 1 (targets self (apply power))))
 (skill wait (input_targets none)))
(unit immune (stats (speed 1) (max_hp 20000) (attack 1000) (defense 0))
 (skill wait (input_targets none)))
"""
let private gear id tier = $"(equipment (outerplane-accessory-{id} (breakthrough {tier})))"
let private run fighters action =
    Dsl.load "encumbrance.battle" (fixture + $"""
      (scenario (seed 7) (max_turns 1) {fighters} {action})""")
    |> ok |> Scenario.run |> ok
let private attack (state: BattleState) id =
    EffectiveStats.value state state.Units[id] AttackStat

[<TestCase(0, 925)>]
[<TestCase(1, 905)>]
[<TestCase(2, 885)>]
[<TestCase(3, 865)>]
[<TestCase(4, 850)>]
let encumbranceUsesEverySourceIdAndTier tier expected =
    for id in [1037; 1187; 1337; 1487; 1637; 1787; 93211; 93212; 93213] do
        eq true (NormalEquipmentPassives.Supports("accessory", id, System.Nullable tier))
        let result = run
                         $"(fighter a fighter blue (gauge 100)) (fighter e fighter red {gear id tier}) (fighter f immune blue (immunity debuff))"
                         "(act a hit e)"
        eq (Rational.ofInt expected) (attack result.State "a")
        eq (Rational.ofInt expected) (attack result.State "f")
        eq (Rational.ofInt 1000) (attack result.State "e")
        eq (20000 - expected) result.State.Units["e"].Hp
        eq Map.empty result.State.Units["f"].Statuses

[<Test>]
let encumbranceSumsLivingEnemyProvidersAndOtherAttackRates () =
    let blue = $"(fighter a fighter blue (gauge 100) {gear 1037 4}) (fighter b boosted blue {gear 1187 0})"
    let red = $"(fighter e fighter red {gear 1037 4}) (fighter f fighter red {gear 93211 1})"
    let result = run (blue + red) "(act a weaken f)"
    eq (Rational.ofInt 755) (attack result.State "a")
    eq (Rational.ofInt 1055) (attack result.State "b")
    eq (Rational.ofInt 775) (attack result.State "e")
    eq (Rational.ofInt 575) (attack result.State "f")
    let baseline = run "(fighter a fighter blue (gauge 100)) (fighter e fighter red)" "(act a hit e)"
    eq 19000 baseline.State.Units["e"].Hp

[<Test>]
let encumbranceStopsOnDefeatAndReturnsOnRevival () =
    let fighters = $"(fighter a fighter blue (gauge 100)) (fighter e fighter red {gear 1037 4}) (fighter f immune red)"
    let defeated = run fighters "(act a defeat e)"
    eq true defeated.State.Units["e"].IsDead
    eq (Rational.ofInt 1000) (attack defeated.State "a")
    let result =
        Dsl.load "encumbrance-revive.battle" (fixture + $"""
         (scenario (seed 7) (max_turns 2)
          (fighter a fighter blue (gauge 100) (speed 1000))
          (fighter e fighter red {gear 1037 4} (speed 1)) (fighter f immune red)
          (act a defeat e) (act a raise))""")
        |> ok |> Scenario.run |> ok
    eq false result.State.Units["e"].IsDead
    eq (Rational.ofInt 850) (attack result.State "a")
