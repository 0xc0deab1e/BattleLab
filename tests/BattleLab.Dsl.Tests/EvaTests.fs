module BattleLab.Dsl.EvaTests

open System.IO
open BattleLab.Engine
open BattleLab.Content
open BattleLab.Dsl
open BattleLab.Dsl.Tests
open NUnit.Framework

let private root = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private seal = "outerplane-extra-skill-seal"
let private s1 = "moving-clockwork"
let private s2 = "time-dilation"
let private s3 = "a-wish-for-you"
let private pack =
    [ yield "eva.battle", File.ReadAllText(Path.Combine(root, "units/monad-eva.battle"))
      for file in Directory.GetFiles(Path.Combine(root, "statuses"), "*.battle") do
          yield file, File.ReadAllText file ]

let private load source = BattleLab.Dsl.ChainPackFixtures.load (("eva-fixture.battle",source) :: pack) |> ok
let private run source = load source |> Scenario.run |> ok
let private skillEvents events = events |> List.choose (function SkillUsed trace -> Some trace | _ -> None)
let private uses id (events: BattleEvent list) = skillEvents events |> List.filter (fun trace -> trace.Action.Choice.SkillId = id)
let private has status (unit: BattleUnit) = Map.containsKey status unit.Statuses
let private duration status (unit: BattleUnit) = unit.Statuses[status].Head.RemainingTurns
let private cooldown id (unit: BattleUnit) = unit.Cooldowns |> Map.tryFind id |> Option.defaultValue 0

[<TestCase(false)>]
[<TestCase(true)>]
let sealCheckedAtReservationAndExecution sealedFirst =
    let result = run ("""
    (unit attacker (stats (speed 200) (max_hp 1000))
      (skill hit (input_targets enemies 1)
        BEFORE
        (effect hit (targets chosen (attack_contact)))
        AFTER))
    (unit defender (stats (speed 100) (max_hp 1000))
      (skill counter (selectable false) (input_targets enemies 1) (cooldown 4)
        (effect reward (targets self (ap 40))))
      (passive (trigger counter-on-hit attack_contact enemy unlimited (target owner) (kind counter)
        (targets (role event_source)) (use_skill counter effect)))
      (passive (trigger ordinary attack_contact enemy unlimited (target owner)
        (sequence (targets self (ap 11)) (targets self (gauge 10%p))))))
    (scenario (seed 1) (max_turns 1)
      (fighter a attacker blue (gauge 100)) (fighter b defender red (ap 20))
      (act a hit b))
    """.Replace("BEFORE", if sealedFirst then "(effect seal (targets chosen (apply outerplane-extra-skill-seal)))" else "")
       .Replace("AFTER", if sealedFirst then "" else "(effect seal (targets chosen (apply outerplane-extra-skill-seal)))"))
    eq [] (uses "counter" result.Events)
    eq 31 result.State.Units["b"].ActionPoints
    eq (Rational.ofInt 10) result.State.Units["b"].Gauge
    eq 0 (cooldown "counter" result.State.Units["b"])
    eq (not sealedFirst) (result.Events |> List.exists (function ActionCancelled action -> action.Choice.SkillId = "counter" | _ -> false))

[<Test>]
let sealedActorCanChooseOnItsNormalAndExtraTurns () =
    let result = run """
    (status long-seal (category debuff) (duration owner_turn_end 3) (blocks_reaction_skills true))
    (unit runner (stats (speed 100) (max_hp 1000))
      (passive (trigger seal entered_battle owner 1 (targets self (apply long-seal))))
      (skill first (input_targets none) (effect extra (targets self (extra_turn))))
      (skill second (input_targets none) (effect gain (targets self (ap 25)))))
    (scenario (seed 1) (max_turns 2)
      (fighter a runner blue (gauge 100)) (fighter b runner red)
      (act a first) (act a second))
    """
    eq [(Selected,"first"); (Selected,"second")] (skillEvents result.Events |> List.map (fun trace -> trace.Action.Kind, trace.Action.Choice.SkillId))
    eq 25 result.State.Units["a"].ActionPoints

[<TestCase("attack_contact", false, true, true)>]
[<TestCase("attack_contact", true, true, false)>]
[<TestCase("attack_contact prevent_counter", false, false, false)>]
[<TestCase("attack_contact prevent_responses", false, false, false)>]
let counterCanCauseMandalaAndOpposingSwiftResponse contact sealedSwift counterExpected swiftExpected =
    let result = run ("""
    (unit initiator (stats (speed 220) (max_hp 1000))
      (skill hit (input_targets enemies 1)
        (effect prepare (when SEALED (targets self (apply outerplane-extra-skill-seal))))
        (effect attack (targets chosen (CONTACT))))
      (skill react (selectable false) (input_targets none) (cooldown 3)
        (effect gain (targets self (ap 9))))
      (passive (trigger swift attack_contact enemy unlimited (target owner) (kind swift_response)
        (when (event_action_kind counter)) (use_skill react effect)))
      (passive (trigger ordinary attack_contact enemy unlimited (target owner)
        (when (event_action_kind counter)) (targets self (ap 2)))))
    (unit countering (stats (speed 170) (max_hp 1000))
      (skill reply (input_targets enemies 1) (effect hit (targets chosen (attack_contact))))
      (passive (trigger reply-on-hit attack_contact enemy 1 (target owner) (kind counter)
        (targets (role event_source)) (use_skill reply effect))))
    (unit sage (stats (speed 140) (max_hp 1000))
      (skill repent (input_targets enemies 1) (effect hit (targets chosen (attack_contact))))
      (passive (trigger mandala entered_battle owner 1 (targets self (apply mystic-sage-ame-mandala)))))
    (scenario (seed 1) (max_turns 1)
      (fighter a initiator blue (gauge 100)) (fighter b countering red) (fighter ame sage red)
      (act a hit b))
    """.Replace("CONTACT", contact).Replace("SEALED", if sealedSwift then "(= 1 1)" else "(= 0 1)"))
    let replies, swift, mandala = uses "reply" result.Events, uses "react" result.Events, uses "repent" result.Events
    eq counterExpected (not replies.IsEmpty)
    eq swiftExpected (not swift.IsEmpty)
    eq counterExpected (not mandala.IsEmpty)
    if counterExpected then
        let reply = List.exactlyOne replies
        eq (Some (List.exactlyOne (uses "hit" result.Events)).Id) reply.ParentAction
        eq (Some reply.Id) (List.exactlyOne mandala).ParentAction
        eq (Some "ame-mandala-counter") (List.exactlyOne mandala).TriggerId
        if swiftExpected then eq (Some reply.Id) (List.exactlyOne swift).ParentAction
    eq 1L result.State.TurnsConsumed
    eq 0L result.State.Units["b"].TurnsConsumed
    eq (if swiftExpected then 2 else 0) (cooldown "react" result.State.Units["a"])
    eq ((if counterExpected then 2 else 0) + (if swiftExpected then 9 else 0)) result.State.Units["a"].ActionPoints

[<Test>]
let infiniteCounterChainReachesExistingLimit () =
    let source = """
    (unit cycler (stats (speed 100) (max_hp 1000))
      (skill strike (input_targets enemies 1) (effect hit (targets chosen (attack_contact))))
      (passive (trigger reply attack_contact enemy unlimited (target owner) (kind counter)
        (targets (role event_source)) (use_skill strike effect))))
    (scenario (seed 1) (max_turns 1) (fighter a cycler blue (gauge 100)) (fighter b cycler red) (act a strike b))
    """
    match load source |> Scenario.runDetailed with
    | Error(ScenarioRunError.Engine(PendingActionLimitExceeded(_,1024))) -> ()
    | _ -> Assert.Fail("Expected the pending action limit to terminate the chain.")

[<TestCase(4, 0, 1, 5)>]
[<TestCase(5, 0, 2, 13)>]
[<TestCase(5, 1, 2, 13)>]
[<TestCase(5, 2, 2, 13)>]
[<TestCase(5, 3, 2, 13)>]
let evaAssistBurstAndHealing growth burst assistants rate =
    let burstChoice = if burst = 0 then "" else $"(burst {burst})"
    let level = if growth = 4 then 1 else 5
    let result = run $"""
    (status bruise (category debuff) (duration owner_turn_end 3))
    (unit helper (stats (speed 80) (max_hp 1000))
      (skill decoy (slot 3) (input_targets none))
      (skill basic (slot 1) (input_targets enemies 1)
        (effect contact (targets chosen (attack_contact)))))
    (unit foe (stats (speed 1) (max_hp 1000))
      (passive (trigger entry entered_battle owner 1 (targets enemies (apply bruise))))
      (skill wait (input_targets none)))
    (scenario (seed 3) (max_turns 1)
      (fighter eva monad-eva blue (growth {growth}) (gauge 100) (max_hp 1000) (hp 850) (ap 200) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
        (levels (moving-clockwork {level})))
      (fighter b helper blue (hp 420) (attack 300) (gauge 30)) (fighter c helper blue (hp 100) (attack 100))
      (fighter d helper blue (hp 600) (attack 150)) (fighter e foe red)
      (act eva moving-clockwork {burstChoice} e))
    """
    let assisted = uses "basic" result.Events
    eq assistants assisted.Length
    eq (if assistants = 1 then ["b"] else ["b"; "d"]) (assisted |> List.map _.Action.ActorId)
    for trace in assisted do
        eq Assist trace.Action.Kind
        eq ["e"] trace.Action.Choice.Targets
        eq (Some (List.exactlyOne (uses s1 result.Events)).Id) trace.ParentAction
        eq 0L result.State.Units[trace.Action.ActorId].TurnsConsumed
    eq (Rational.ofInt 30) result.State.Units["b"].Gauge
    eq (120 + 1200 * rate / 100) result.State.Units["c"].Hp
    eq (504 + (if burst > 0 then 1200 * rate / 100 else 0)) result.State.Units["b"].Hp
    eq (if burst >= 2 then 70 else 0) result.State.Units["b"].ActionPoints
    eq (200 - [0;70;105;140][burst]) result.State.Units["eva"].ActionPoints
    eq (burst = 3) (result.Events |> List.exists (function AttackVariantDeclared(_, "enhanced") -> true | _ -> false))
    eq (burst <> 3) (has "bruise" result.State.Units["b"])
    if burst = 3 then eq (Some 2) (duration "outerplane-revival" result.State.Units["b"])

[<TestCase(1,0,5)>]
[<TestCase(1,1,5)>]
[<TestCase(1,2,5)>]
[<TestCase(1,3,5)>]
[<TestCase(2,0,5)>]
[<TestCase(2,1,5)>]
[<TestCase(2,2,5)>]
[<TestCase(2,3,5)>]
[<TestCase(3,0,7)>]
[<TestCase(3,1,7)>]
[<TestCase(3,2,7)>]
[<TestCase(3,3,7)>]
[<TestCase(4,0,10)>]
[<TestCase(4,1,10)>]
[<TestCase(4,2,10)>]
[<TestCase(4,3,10)>]
[<TestCase(5,0,13)>]
[<TestCase(5,1,13)>]
[<TestCase(5,2,13)>]
[<TestCase(5,3,13)>]
let s1UsesCasterHpAtEachRankAndBurst level burst rate =
    let burstChoice = if burst = 0 then "" else $"(burst {burst})"
    let result = run $"""
    (unit helper (stats (speed 80) (max_hp 2000)) (skill wait (input_targets none)))
    (scenario (seed 19) (max_turns 1)
      (fighter eva monad-eva blue (growth 5) (gauge 100) (max_hp 1000) (ap 200) (attack 10)
        (levels (moving-clockwork {level})))
      (fighter a helper blue (hp 100))
      (fighter b helper blue (hp 500))
      (fighter e helper red)
      (act eva moving-clockwork {burstChoice} e))
    """
    // Manual 5-star team growth increases the helpers' HP by 20%; Eva heals from her 1200.
    eq (120 + 12 * rate) result.State.Units["a"].Hp
    eq (600 + (if burst > 0 then 12 * rate else 0)) result.State.Units["b"].Hp

[<TestCase("prevent_counter", true)>]
[<TestCase("prevent_responses", false)>]
let responseProtectionKeepsCounterAndSwiftScopesSeparate protection swiftExpected =
    let result = run $"""
    (unit source (stats (speed 200) (max_hp 1000))
      (skill hit (input_targets enemies 1) (effect hit (targets chosen (attack_contact {protection})))))
    (unit receiver (stats (speed 80) (max_hp 1000))
      (skill reply (input_targets none))
      (passive (trigger counter attack_contact enemy 1 (target owner) (kind counter) (use_skill reply keep)))
      (passive (trigger swift attack_contact enemy 1 (target owner) (kind swift_response) (use_skill reply keep))))
    (scenario (seed 4) (max_turns 1)
      (fighter source source blue (gauge 100)) (fighter receiver receiver red)
      (act source hit receiver))
    """
    eq (if swiftExpected then [SwiftResponse] else []) (uses "reply" result.Events |> List.map _.Action.Kind)

[<Test>]
let unavailableAssistSkipsWhileAnotherParticipantRuns () =
    let result = run """
    (status long-seal (category debuff) (duration owner_turn_end 4) (blocks_reaction_skills true))
    (unit helper (stats (speed 50) (max_hp 1000))
      (skill basic (slot 1) (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
    (unit sealer (stats (speed 1) (max_hp 1000))
      (skill wait (input_targets none))
      (passive (trigger before entered_battle owner 1 (targets (highest enemies attack) (apply long-seal)))))
    (scenario (seed 6) (max_turns 1)
      (fighter eva monad-eva blue (growth 5) (gauge 100) (attack 1))
      (fighter blocked helper blue (attack 300) (gauge 30))
      (fighter ready helper blue (attack 200) (gauge 15))
      (fighter enemy sealer red)
      (act eva moving-clockwork enemy))
    """
    eq ["ready"] (uses "basic" result.Events |> List.map _.Action.ActorId)
    eq (Some 3) (duration "long-seal" result.State.Units["blocked"])
    eq (Rational.ofInt 30) result.State.Units["blocked"].Gauge
    eq (Rational.ofInt 15) result.State.Units["ready"].Gauge

[<Test>]
let assistDoesNotSubstituteForAnUnavailableBasicSkill () =
    let result = run """
    (unit helper (stats (speed 50) (max_hp 1000))
      (skill basic (slot 1) (selectable false) (input_targets enemies 1))
      (skill other (slot 2) (input_targets enemies 1) (effect contact (targets chosen (attack_contact)))))
    (scenario (seed 6) (max_turns 1)
      (fighter eva monad-eva blue (gauge 100)) (fighter ally helper blue) (fighter enemy helper red)
      (act eva moving-clockwork enemy))
    """
    eq [s1] (skillEvents result.Events |> List.map _.Action.Choice.SkillId)

[<Test>]
let evaSwiftResponseShortensDebuffsAndProtectsItsOwnEffects () =
    let result = run """
    (status bruise (category debuff) (duration owner_turn_end 3) (dispellable false))
    (status short (category debuff) (duration owner_turn_end 2))
    (unit enemy (stats (speed 250) (max_hp 1000))
      (skill afflict (input_targets none) (effect apply (each enemies (apply bruise) (apply short))))
      (passive (trigger answer debuff_applied enemy unlimited (target owner) (kind swift_response)
        (targets self (ap 99)))))
    (unit helper (stats (speed 30) (max_hp 1000)) (skill rest (input_targets none)))
    (scenario (seed 7) (max_turns 1)
      (fighter e enemy red (gauge 100) (resilience 999))
      (fighter immune enemy red (immunity debuff))
      (fighter eva monad-eva blue (hp 600) (max_hp 1000) (equipment monad-eva-ee monad-eva-ee-plus10)
        (levels (time-dilation 5)))
      (fighter ally helper blue (hp 600))
      (act e afflict))
    """
    let response = uses s2 result.Events |> List.exactlyOne
    eq SwiftResponse response.Action.Kind
    eq (Some "eva-time-dilation") response.TriggerId
    eq 2 (cooldown s2 result.State.Units["eva"])
    for id in ["eva";"ally"] do
        let unit = result.State.Units[id]
        eq (Some 1) (duration "bruise" unit)
        eq false (has "short" unit)
        eq 750 unit.Hp
    eq true (result.Events |> List.exists (function StatusRemoved("ally","short",_,Expired) -> true | _ -> false))
    eq true (result.Events |> List.exists (function StatusDurationReduced("ally","bruise",_,_) -> true | _ -> false))
    eq (Some 1) (duration seal result.State.Units["e"])
    eq false (has seal result.State.Units["immune"])
    eq 0 result.State.Units["e"].ActionPoints

[<TestCase(false)>]
[<TestCase(true)>]
let evaOnlyRespondsToAppliedDebuffs sourceSealed =
    let operation =
        if sourceSealed then "(apply outerplane-extra-skill-seal)"
        else "(attempt outerplane-freeze skip ignore check (apply outerplane-freeze)) (attempt outerplane-silence skip ignore check (apply outerplane-silence)) (attempt minor skip normal check (apply minor))"
    let result = run $"""
    (status minor (category debuff))
    (unit enemy (stats (speed 250) (max_hp 1000))
      (skill afflict (input_targets none) (effect apply (each enemies {operation}))))
    (scenario (seed 7) (max_turns 1)
      (fighter e enemy red (gauge 100)) (fighter eva monad-eva blue (resilience 1000000))
      (act e afflict))
    """
    eq [] (uses s2 result.Events)
    eq 0 (cooldown s2 result.State.Units["eva"])
    eq sourceSealed (has seal result.State.Units["eva"])
    eq false (has "outerplane-freeze" result.State.Units["eva"])
    eq false (has "outerplane-silence" result.State.Units["eva"])
    if not sourceSealed then
        eq true (result.Events |> List.exists (function EffectResisted _ -> true | _ -> false))

[<TestCase(1, 10, 5, 0, 1)>]
[<TestCase(2, 10, 4, 0, 1)>]
[<TestCase(3, 20, 4, 0, 1)>]
[<TestCase(4, 30, 4, 0, 1)>]
[<TestCase(5, 30, 4, 1, 2)>]
let evaUltimateLevels level heal ct invincibility speed =
    let result = run $"""
    (unit helper (stats (speed 50) (max_hp 1000)) (skill rest (input_targets none)))
    (scenario (seed 3) (max_turns 1)
      (fighter eva monad-eva blue (gauge 100) (max_hp 1000) (hp 100) (levels (a-wish-for-you {level})))
      (fighter ally helper blue (hp 200)) (fighter enemy helper red)
      (act eva a-wish-for-you))
    """
    eq (ct - 1) (cooldown s3 result.State.Units["eva"])
    for id, initial in ["eva",100;"ally",200] do
        let unit = result.State.Units[id]
        eq (initial + 10 * heal) unit.Hp
        if invincibility = 0 then eq false (has "outerplane-invincibility" unit)
        else eq (Some invincibility) (duration "outerplane-invincibility" unit)
        eq (Some speed) (duration "outerplane-speed-up" unit)

[<TestCase(false, 1200, 240)>]
[<TestCase(true, 1000, 200)>]
let evaGrowthAndEquipmentDoNotReapplyAssembledStats assembled expectedHp expectedDef =
    let fields =
        if assembled then
            "(stat_source assembled) (speed 120) (attack 150) (effectiveness 30) (resilience 20) (critical_rate 5%) (critical_damage 150%) (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0)"
        else ""
    let source = $"""
    (unit helper (stats (speed 50) (max_hp 1000)) (skill rest (input_targets none)))
    (scenario (seed 3) (max_turns 1)
      (fighter eva monad-eva blue (growth 6) (max_hp 1000) (defense 200) (equipment monad-eva-ee-plus10) {fields})
      (fighter ally helper blue) (fighter enemy helper red (resilience 999))
      (fighter immune helper red (immunity debuff)))
    """
    let state = (load source |> Scenario.prepare |> ok).State
    eq expectedHp state.Units["eva"].MaxHp
    eq (Rational.ofInt expectedDef) (EffectiveStats.value state state.Units["eva"] DefenseStat)
    eq 1200 state.Units["ally"].MaxHp
    eq 25 state.Units["eva"].ActionPoints
    eq true (has seal state.Units["enemy"])
    eq false (has seal state.Units["immune"])

[<TestCase(1,168)>]
[<TestCase(2,178)>]
[<TestCase(3,178)>]
[<TestCase(4,178)>]
[<TestCase(5,178)>]
let basicAttackUsesPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a monad-eva blue (gauge 100) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (moving-clockwork {level})))
      (fighter d coefficient-dummy red) (act a moving-clockwork d))"""
    eq (10000-damage) result.State.Units["d"].Hp

[<TestCase(1,226)>]
[<TestCase(2,236)>]
[<TestCase(3,236)>]
[<TestCase(4,236)>]
[<TestCase(5,236)>]
let enhancedAttackUsesItsOwnPublishedCoefficient (level:int) (damage:int) =
    let result = run $"""
    (unit coefficient-dummy (stats (speed 1) (max_hp 10000)) (element light)
      (skill wait (input_targets none)))
    (scenario (seed 89) (max_turns 1)
      (fighter a monad-eva blue (gauge 100) (growth 5) (ap 140) (attack 100) (critical_rate 0%%) (damage_increase 0%%)
         (levels (moving-clockwork {level})))
      (fighter d coefficient-dummy red) (act a moving-clockwork (burst 3) d))"""
    eq (10000-damage) result.State.Units["d"].Hp
