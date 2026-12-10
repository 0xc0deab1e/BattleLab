module BattleLab.Dsl.HanbyulLeeTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private dependencies =
    [ "units/hanbyul-lee.battle"; "statuses/hanbyul-self-counter.battle"; "statuses/hanbyul-granted-counter.battle"; "statuses/hanbyul-growth-resilience.battle"
      "statuses/outerplane-defense-up.battle"; "statuses/outerplane-debuff-immunity.battle"; "statuses/outerplane-taunt.battle" ]

let private run source =
    let root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let documents = dependencies |> List.map (fun file -> file, File.ReadAllText(Path.Combine(root, file)))
    BattleLab.Dsl.ChainPackFixtures.load (("fixture.battle", source) :: documents) |> ok |> Scenario.run |> ok


let private runCharacter (slug: string) scenario =
    let packRoot = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
    let statuses = Path.Combine(packRoot, "statuses") |> fun path -> Directory.GetFiles(path, "*.battle")
    let unitPath = Path.Combine(packRoot, ($"units/{slug}.battle"))
    let content = (unitPath,File.ReadAllText unitPath)::[for path in statuses -> path,File.ReadAllText path]
    BattleLab.Dsl.ChainPackFixtures.load (("coefficient-fixture.battle",scenario)::content) |> ok |> Scenario.run |> ok

let private runCoefficient = runCharacter "hanbyul-lee"

[<TestCase(1, 2, false, 5)>]
[<TestCase(2, 2, true, 5)>]
[<TestCase(3, 2, true, 4)>]
[<TestCase(4, 3, true, 4)>]
[<TestCase(5, 3, true, 3)>]
let splashDefenseAndCounter level duration counters cooldown =
    let result =
        [ "(unit attacker (stats (speed 100) (max_hp 1000)) (skill hit (input_targets enemies 1) (effect x (targets chosen (attack_contact)))))"
          "(scenario (seed 17) (max_turns 2)"
          $" (fighter h hanbyul-lee blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (growth 3) (gauge 100) (levels (max-heart-catch 5) (splash-star {level})))"
          " (fighter e attacker red (gauge 99))"
          " (act h splash-star) (act e hit h))" ] |> String.concat "\n" |> run
    let owner = result.State.Units["h"]
    eq cooldown owner.Cooldowns["splash-star"]
    eq (Some duration) owner.Statuses["outerplane-defense-up"].Head.RemainingTurns
    eq counters (owner.Statuses.ContainsKey "hanbyul-self-counter")
    let strikes =
        result.Events |> List.choose (function SkillUsed trace when trace.Action.Choice.SkillId = "max-heart-catch" -> Some trace.Action.Kind | _ -> None)
    eq (if counters then [Counter] else []) strikes

[<Test>]
let splashBurstExtendsAndGrantsExtraTurn () =
    let result =
        [ "(unit target (stats (speed 100) (max_hp 1000)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 2)"
          " (fighter h hanbyul-lee blue (attack 100) (critical_rate 0%) (damage_increase 0%) (growth 5) (hp 500) (max_hp 1000) (gauge 100) (ap 140) (levels (max-heart-catch 5) (splash-star 5)))"
          " (fighter a target blue (gauge 25)) (fighter e target red)"
          " (act h splash-star (burst 3)) (act h max-heart-catch e))" ] |> String.concat "\n" |> run
    let owner = result.State.Units["h"]
    eq 650 owner.Hp
    eq 0 owner.ActionPoints
    eq (Some 3) owner.Statuses["hanbyul-self-counter"].Head.RemainingTurns
    eq (Rational.ofInt 28) result.State.Units["a"].Gauge

[<TestCase(1, 4, false)>]
[<TestCase(2, 4, true)>]
[<TestCase(5, 3, true)>]
let twinkleCooldownAndImmunity level cooldown immunity =
    let result =
        [ "(unit target (stats (speed 100) (max_hp 1000)) (skill wait (input_targets none)))"
          "(scenario (seed 17) (max_turns 1)"
          $" (fighter h hanbyul-lee blue (attack 100) (critical_rate 0%%) (damage_increase 0%%) (gauge 100) (levels (twinkle-twinkle {level})))"
          " (fighter e target red) (act h twinkle-twinkle))" ] |> String.concat "\n" |> run
    let owner = result.State.Units["h"]
    eq cooldown owner.Cooldowns["twinkle-twinkle"]
    eq immunity (owner.Statuses.ContainsKey "outerplane-debuff-immunity")

[<Test>]
let bothOwnersWithCounterDoNotRecurse () =
    let result =
        [ "(scenario (seed 17) (max_turns 3)"
          " (fighter h hanbyul-lee blue (attack 100) (critical_rate 0%) (damage_increase 0%) (growth 3) (speed 200) (gauge 100) (levels (max-heart-catch 5) (splash-star 5)))"
          " (fighter e hanbyul-lee red (attack 100) (critical_rate 0%) (growth 3) (speed 100) (gauge 99) (levels (max-heart-catch 5) (splash-star 5)))"
          " (act h splash-star) (act e splash-star) (act h max-heart-catch e))" ] |> String.concat "\n" |> run
    let kinds =
        result.Events |> List.choose (function SkillUsed trace when trace.Action.Choice.SkillId = "max-heart-catch" -> Some trace.Action.Kind | _ -> None)
    eq [Selected; Counter] kinds

[<TestCase(1,0,120)>]
[<TestCase(2,0,132)>]
[<TestCase(3,0,144)>]
[<TestCase(4,0,156)>]
[<TestCase(5,0,156)>]
let publishedDamageSlot1 (level:int) (tier:int) (damage:int) =
    let target = if "enemy"="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor hanbyul-lee blue (gauge 100) (growth 3) (ap 300) (attack 100) (defense 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (max-heart-catch {level})))
      (fighter enemy coefficient-dummy red )
       (act actor max-heart-catch {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,0,129)>]
[<TestCase(2,0,129)>]
[<TestCase(3,0,129)>]
[<TestCase(4,0,141)>]
[<TestCase(5,0,165)>]
let publishedDamageSlot3 (level:int) (tier:int) (damage:int) =
    let target = if ""="" then "" else " enemy"
    let burst = if tier=0 then "" else $" (burst {tier})"
    let scenario = $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element earth)
      (skill tap (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
    
    (scenario (seed 89) (max_turns 1)
      (fighter actor hanbyul-lee blue (gauge 100) (growth 3) (ap 300) (attack 100) (defense 1000)
        (critical_rate 0%%) (damage_increase 0%%) (levels (twinkle-twinkle {level})))
      (fighter enemy coefficient-dummy red )
       (act actor twinkle-twinkle {burst}{target}))"""
    let result = runCoefficient scenario
    eq (10000 - damage) result.State.Units["enemy"].Hp

[<TestCase(1,60,false)>]
[<TestCase(2,100,true)>]
let auditGrantedCounterIsAlliedBasicAgainstTheAttacker burst cost enabled =
    let result = run $"""
    (unit ally (stats (speed 60) (max_hp 1000) (attack 1000))
      (skill ally-hit (slot 1) (input_targets enemies 1)
        (effect touch (targets chosen (attack_contact)))))
    (unit foe (stats (speed 1) (max_hp 1000))
      (skill foe-hit (slot 1) (input_targets enemies 1)
        (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 17) (max_turns 2)
      (fighter h hanbyul-lee blue (gauge 100) (growth 3) (attack 100) (ap {cost}))
      (fighter a ally blue)
      (fighter e foe red (gauge 100))
      (act h splash-star (burst {burst}))
      (act e foe-hit a))
    """
    let traces =
        result.Events |> List.choose (function
            | SkillUsed t when t.Action.Kind = Counter -> Some(t.Action.ActorId,t.Action.Choice.SkillId,t.Action.Choice.Targets)
            | _ -> None)
    eq (if enabled then ["a","ally-hit",["e"]] else []) traces
    eq enabled (result.State.Units["a"].Statuses.ContainsKey "hanbyul-granted-counter")
    eq false (result.State.Units["h"].Statuses.ContainsKey "hanbyul-granted-counter")

[<Test>]
let auditOwnAndGrantedCounterDoNotDoubleStrike () =
    let result = run """
    (unit foe (stats (speed 1) (max_hp 10000))
      (skill foe-hit (slot 1) (input_targets enemies 1)
        (effect touch (targets chosen (attack_contact)))))
    (scenario (seed 17) (max_turns 2)
      (fighter h hanbyul-lee blue (gauge 100) (growth 3) (attack 100) (ap 100)
        (levels (splash-star 2)))
      (fighter e foe red (gauge 100))
      (act h splash-star (burst 2))
      (act e foe-hit h))
    """
    let traces =
        result.Events |> List.choose (function
            | SkillUsed t when t.Action.Kind = Counter -> Some(t.Action.ActorId,t.Action.Choice.SkillId,t.Action.Choice.Targets)
            | _ -> None)
    eq ["h","max-heart-catch",["e"]] traces


[<TestCase("hanbyul-lee", "", 0, 60)>]
[<TestCase("hanbyul-lee", "(equipment hanbyul-lee-ee)", 10, 60)>]
[<TestCase("hanbyul-lee", "(equipment (hanbyul-lee-ee (enhancement 0)))", 10, 60)>]
[<TestCase("hanbyul-lee", "(equipment (hanbyul-lee-ee (enhancement 9)))", 10, 60)>]
[<TestCase("hanbyul-lee", "(equipment (hanbyul-lee-ee (enhancement 10)))", 15, 60)>]
[<TestCase("hanbyul-lee", "(equipment hanbyul-lee-ee-plus10)", 15, 60)>]
[<TestCase("hanbyul-lee", "(equipment (hanbyul-lee-ee (enhancement 10)) hanbyul-lee-ee-plus10)", 15, 60)>]
[<TestCase("resonance-hanbyul-lee", "", 0, 60)>]
[<TestCase("resonance-hanbyul-lee", "(equipment (resonance-hanbyul-lee-ee (enhancement 9)))", 40, 60)>]
[<TestCase("resonance-hanbyul-lee", "(equipment (resonance-hanbyul-lee-ee (enhancement 10)))", 40, 50)>]
[<TestCase("resonance-hanbyul-lee", "(equipment resonance-hanbyul-lee-ee-plus10)", 40, 50)>]
[<TestCase("resonance-hanbyul-lee", "(equipment (resonance-hanbyul-lee-ee (enhancement 10)) resonance-hanbyul-lee-ee-plus10)", 40, 50)>]
let authoredEquipmentRankAndLegacyAliasAgree (slug: string) (equipment: string) ownerGauge otherEnemyGauge =
    let result = runCharacter slug $"""
      (unit foe (stats (speed 100) (max_hp 1000))
        (skill hit (input_targets enemies 1)
          (effect damage (targets chosen (integer_damage 1000 normal (hit 500 2 reuse)))))
        (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter h {slug} blue (stat_source assembled) (growth 3) (speed 100) (max_hp 1000)
          (attack 100) (defense 0) (effectiveness 0) (resilience 0)
          (critical_rate 0%%) (critical_damage 150%%) (penetration 0%%)
          (damage_increase 0%%) (damage_reduction 0%%) (critical_damage_reduction 0%%) {equipment})
        (fighter e foe red (gauge 100))
        (fighter witness foe red (gauge 60))
        (act e hit h))"""
    eq (Rational.ofInt ownerGauge) result.State.Units["h"].Gauge
    eq (Rational.ofInt otherEnemyGauge) result.State.Units["witness"].Gauge

[<TestCase(1, 0)>]
[<TestCase(5, 1)>]
[<TestCase(5, 2)>]
[<TestCase(1, 3)>]
[<TestCase(5, 3)>]
let resonanceStarShineLowersEarthUltimatesOnlyAtBurstThree level burst =
    let variant = if burst = 0 then "" else $" (burst {burst})"
    let result = runCharacter "resonance-hanbyul-lee" $"""
(unit earth-ally (element earth) (ultimate comet) (stats (speed 1) (max_hp 90000))
  (skill basic (slot 1) (input_targets none))
  (skill comet (slot 2) (input_targets none)))
(unit water-ally (element water) (ultimate nova) (stats (speed 1) (max_hp 90000))
  (skill basic (slot 1) (input_targets none))
  (skill nova (slot 3) (input_targets none)))
(unit earth-bare (element earth) (stats (speed 1) (max_hp 90000))
  (skill basic (slot 1) (input_targets none)))
(unit primer (element earth) (ultimate meteor) (stats (speed 1) (max_hp 90000))
  (skill meteor (slot 3) (input_targets none))
  (skill prime (input_targets none)
    (effect mark (sequence
      (targets enemies (set_cooldown (equipped_ultimate) 4))
      (targets enemies (set_cooldown (skill_slot 1) 7))
      (targets self (set_cooldown (equipped_ultimate) 4))))))
(scenario (seed 17) (max_turns 2)
  (fighter h resonance-hanbyul-lee blue (growth 5) (ap 140) (gauge 99) (levels (star-shine {level})))
  (fighter a earth-ally blue) (fighter w water-ally blue)
  (fighter b earth-bare blue) (fighter e primer red (gauge 100))
  (act e prime) (act h star-shine{variant}))"""
    let cooldowns id = result.State.Units[id].Cooldowns
    let reduction = if burst = 3 then 1 else 0
    eq (3 - reduction) (cooldowns "h").["sparkling-spectrum"]
    eq 6 (cooldowns "h").["angel-attack"]
    eq (Map ["basic", 7; "comet", 4 - reduction]) (cooldowns "a")
    eq (Map ["basic", 7; "nova", 4]) (cooldowns "w")
    eq (Map ["basic", 7]) (cooldowns "b")
    eq (Map ["meteor", 3]) (cooldowns "e")
