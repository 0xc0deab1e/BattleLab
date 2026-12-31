module BattleLab.Content.Tests

open BattleLab.Content
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open NUnit.Framework

let eq (expected: 'T) (actual: 'T) = Assert.That<'T>(actual, Is.EqualTo(box expected))
let ok = function Ok x -> x | Error e -> failwithf "%A" e

[<Test>]
let ``configuration applies cumulative ordered patches independently per instance`` () =
    let hit n = ForTargets(Target.create Chosen, DealDamage(number n))
    let baseSkill = { Id = "cast"; Cooldown = 5; SetCooldownBeforeEffects = false; PreventsEnemyResponses = false; ChainCost = 0; InputTargets = Unrestricted; Selectable = true; SelectionCondition = None; ApplicationBonus = None; DamagePolicy = DamagePolicy.standard; DamagePolicyRules = []; Classification = None; Effects = ["hit",hit 10; "old",hit 1]; Triggers = []; Burst = [] }
    let definition =
        { Id = "unit"; GrowthRange = None; EquipmentMaxHp = Map.empty; EquipmentDefense = Map.empty; EquipmentFamilies = Map.empty; WeaknessBonuses = []; WeaknessModifiers = []; AllyGrowthMaxHp = Map.empty; Defaults = None; Element = None; BattleType = None; CombatTags = Set.empty; UltimateSkill = None; BasicSkill = None; AssistSkill = None; SkillSlots = Map.empty; InnateImmunities = Set.empty; LethalForm = None
          Skills =
            Map [ "cast",{ Base = baseSkill; Levels = [[SetSkillCooldown 3; PutEffect("hit",hit 20)];[RemoveEffect "old"]] }
                  "other",{ Base = { baseSkill with Id = "other" }; Levels = [] } ]
          Passive = []
          Unlocks =
            [ Growth 2,"cast",[PutEffect("growth",hit 3)]
              Equipment "gem","cast",[PutEffect("gem",hit 4)] ] }
    let configure id level growth equipment =
        Content.configure definition
            { Participant = { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = 0m }; Team = id; MaxHp = 100 ; BattleType = None}
              InitialHp = 100; InitialAp = 0; MaxAp = None; InitialWeaknessGauge = None; Attack = 10; Defense = 0
              Damage = DamageStats.defaults; Application = ApplicationProfile.defaults
              Growth = growth; AssembledStats = false; Affinity = None; BreakDamageBonusPermille = 0; RevengeSetTier = 0; PatienceSetTier = 0; SwiftnessSetTier = 0; FortificationCharges = 0; WeaknessDamageBonusPermille = 0; AugmentationDamageBonusPermille = 0
              LifestealPermille = 0
              CounterRatePermille = 0
              ExclusiveKillAp = 0; ExclusiveHitAp = 0; ArmorEntryAp = 0; ArmorEntryImmunity = false; ArmorDamageReductionPermille = 0
              TeamStatOptions = []; Equipment = equipment; EquipmentRanks = Map.empty; Levels = Map ["cast",level] }
    let a = configure "a" 3 2 Set.empty |> ok
    let b = configure "b" 2 1 (Set.singleton "gem") |> ok
    eq (3, ["hit",hit 20;"growth",hit 3]) (a.Skills["cast"].Cooldown,a.Skills["cast"].Effects)
    eq (3, ["hit",hit 20;"old",hit 1;"gem",hit 4]) (b.Skills["cast"].Cooldown,b.Skills["cast"].Effects)
    eq 5 a.Skills["other"].Cooldown
    eq "b" b.Input.Participant.Combatant.Id
    match configure "c" 4 0 Set.empty with
    | Error _ -> ()
    | Ok _ -> Assert.Fail "Expected invalid skill level"


[<TestCase("(effect)", true)>]
[<TestCase("(trigger)", false)>]
let ``configuration rejects absent patch removal`` label effect =
    let skill = { Id = "cast"; Cooldown = 0; SetCooldownBeforeEffects = false; PreventsEnemyResponses = false; ChainCost = 0; InputTargets = Unrestricted; Selectable = true; SelectionCondition = None; ApplicationBonus = None; DamagePolicy = DamagePolicy.standard; DamagePolicyRules = []; Classification = None; Effects = []; Triggers = []; Burst = [] }
    let patch = if effect then RemoveEffect "missing" else RemoveTrigger "missing"
    let definition =
        { Id = "unit"; GrowthRange = None; EquipmentMaxHp = Map.empty; EquipmentDefense = Map.empty; EquipmentFamilies = Map.empty; WeaknessBonuses = []; WeaknessModifiers = []; AllyGrowthMaxHp = Map.empty; Defaults = None; Element = None; BattleType = None; CombatTags = Set.empty; UltimateSkill = None; BasicSkill = None; AssistSkill = None; SkillSlots = Map.empty; InnateImmunities = Set.empty; LethalForm = None; Skills = Map ["cast",{ Base = skill; Levels = [[patch]] }]
          Passive = []; Unlocks = [] }
    let input =
        { Participant = { Combatant = { Id = "a"; Name = "a"; Speed = 10m; InitialGauge = 0m }; Team = "red"; MaxHp = 100 ; BattleType = None}
          InitialHp = 100; InitialAp = 0; MaxAp = None; InitialWeaknessGauge = None; Attack = 0; Defense = 0; Damage = DamageStats.defaults; Application = ApplicationProfile.defaults
          Growth = 0; AssembledStats = false; Affinity = None; BreakDamageBonusPermille = 0; RevengeSetTier = 0; PatienceSetTier = 0; SwiftnessSetTier = 0; FortificationCharges = 0; WeaknessDamageBonusPermille = 0; AugmentationDamageBonusPermille = 0
          LifestealPermille = 0
          CounterRatePermille = 0
          ExclusiveKillAp = 0; ExclusiveHitAp = 0; ArmorEntryAp = 0; ArmorEntryImmunity = false; ArmorDamageReductionPermille = 0
          TeamStatOptions = []; Equipment = Set.empty; EquipmentRanks = Map.empty; Levels = Map ["cast",2] }
    match Content.configure definition input with
    | Error message -> Assert.That(message, Does.Contain "missing")
    | Ok _ -> Assert.Fail $"Expected invalid removal {label}"
