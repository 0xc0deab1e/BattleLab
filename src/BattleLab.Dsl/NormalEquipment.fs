namespace BattleLab.Dsl

open BattleLab.Content
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Outerplane

module internal NormalEquipment =
    let private number = Rational.ofInt >> Number
    let private enemy = OpposingTeams(Actor, CurrentTarget)

    // For the explicit "when hit" family, fully prevented zero-damage contacts do not
    // trigger the equipment effect. HP or shield loss counts, including a glancing
    // missed clip that still deals positive reduced damage.
    // Do not read EventClipHits: fixed/manual damage does not carry clip information.
    let private landed =
        Or(Compare(EventHpLost, Greater, number 0), Compare(EventAbsorbedDamage, Greater, number 0))
    let private burst = Compare(EventBurstLevel, Greater, number 0)
    let private skill = Or(EventSkillClassifiedAs AttackSkill, EventSkillClassifiedAs NonAttackSkill)
    let private chance amount = Number(Rational.ofDecimal(decimal amount / 1000m))
    let private apply target status turns =
        ForTargets(Target.create target, ApplyDefinedFor(status, number 0, number turns))
    let private statusProc status turns condition amount =
        let policy =
            { ApplicationPolicy.create (StatusEffect status) with
                Activation = Some(chance amount); ResistanceBonus = Some(number 0) }
        let effect = ForEachTarget(Target.create (RoleTarget EventTarget),
                        Attempt(policy, Execute(ApplyDefinedFor(status, number 0, number turns))))
        { Trigger.create "passive" OnAttackContact effect with
            Source = Owner; Target = Enemy
            Condition = Some condition; Limit = PerActionTarget 1 }
    let private buffProc event source target condition limit amount effect =
        { Trigger.create "passive" event effect with
            Source = source; Target = target; Condition = condition; Limit = limit
            Probability = Some(chance amount) }
    let private fraction permille = Rational.ofDecimal (decimal permille / 1000m)
    let private stackPrefix = "outerplane-normal-stack-"
    let isReservedStackStatus (id: string) = id.StartsWith(stackPrefix, System.StringComparison.Ordinal)

    // The status amount is constant for a family/stage and the existing engine
    // scales its modifier by the AddStacks count. Equivalent equipment IDs all
    // refer to the same family/stage status, not equipment-specific duplicates.
    let private statusSpec effect tier permille =
        let stack slug maximum stat amount event source target condition probability =
            let statusId = stackPrefix + slug + "-" + string amount
            let modifierAmount = if stat = AttackStat || stat = ResilienceStat then Rate(fraction amount) else Flat(fraction amount)
            let definition =
                { Policy =
                    { StatusPolicy.create statusId with
                        Category = Unique; Duration = Permanent; Dispellable = false
                        EndsOnHolderDeath = true; StackPolicy = AddStacks maximum
                        Modifiers = [{ Stat = stat; Amount = modifierAmount; Condition = ModifierCondition.Always }] }
                  Triggers = []; DamageRateModifiers = [] }
            let belowCap = Compare(StatusStacksOf(EffectOwner, statusId), Less, number maximum)
            let condition = condition |> Option.map (fun test -> And(test, belowCap)) |> Option.defaultValue belowCap
            let payload = ForTargets(Target.create Self, ApplyDefined(statusId, number 0))
            let trigger =
                { Trigger.create "passive" event payload with
                    Source = source; Target = target
                    Limit = if event = OnTurnStarted then Unlimited else PerAction 1
                    Condition = Some condition; Probability = probability |> Option.map (fraction >> Number)
                    Eligibility = { ReactionEligibility.standard with RequiresAction = false; RequiresCooldown = false } }
            Some(definition, trigger)
        let lostHp slug stat basis =
            let statusId = stackPrefix + "lost-hp-" + slug + "-" + string permille
            let modifier = LostHpRate(fraction permille, Rational.ofInt 1, basis)
            let definition =
                { Policy =
                    { StatusPolicy.create statusId with
                        Category = Unique; Duration = Permanent; Dispellable = false
                        EndsOnHolderDeath = false
                        Modifiers = [{ Stat = stat; Amount = modifier; Condition = ModifierCondition.Always }] }
                  Triggers = []; DamageRateModifiers = [] }
            let payload = ForTargets(Target.create Self, ApplyDefined(statusId, number 0))
            Some(definition, { Trigger.create "passive" OnEnteredBattle payload with Source = Owner })
        match effect with
        | NormalEquipmentEffect.Solidarity ->
            let statusId = stackPrefix + "solidarity-" + string permille
            let definition =
                { Policy =
                    { StatusPolicy.create statusId with
                        Category = Unique; Duration = Permanent; Dispellable = false
                        EndsOnHolderDeath = true; EndsOnSourceDeath = true
                        Interceptors = [{ Scope = OtherAllyIncoming; Condition = AnyDamage; Priority = 0
                                          Intervention = ShareDamageByMaxHp(fraction permille) }] }
                  Triggers = []; DamageRateModifiers = [] }
            let payload = ForTargets(Target.create Self, ApplyDefined(statusId, number 0))
            // The common entry hook supplies a passive status; no re-grant on revival.
            Some(definition, { Trigger.create "passive" OnEnteredBattle payload with Source = Owner; Limit = PerBattle 1 })
        | NormalEquipmentEffect.Caution -> lostHp "critical-damage" CriticalDamageStat PercentagePointBasis
        | NormalEquipmentEffect.Preservation -> lostHp "damage-reduction" DamageReductionStat PercentagePointBasis
        | NormalEquipmentEffect.LostHpSpeed -> lostHp "speed" SpeedStat BaseStat
        | NormalEquipmentEffect.LostHpEffectiveness -> lostHp "effectiveness" EffectivenessStat BaseStat
        | NormalEquipmentEffect.MindsEye ->
            stack "minds-eye" 5 CriticalRateStat permille OnSkillUsed Owner AnySubject None None
        | NormalEquipmentEffect.SwordDance ->
            stack "sword-dance" 5 CriticalDamageStat 100 OnAttackContact Owner Enemy (Some EventWasCritical) (Some permille)
        | NormalEquipmentEffect.Revenge ->
            stack "revenge" 7 PenetrationStat permille OnAttackContact Enemy Owner None None
        | NormalEquipmentEffect.Organization ->
            let probability = [|500; 625; 750; 875; 1000|][tier]
            stack "organization" 5 CriticalRateStat permille OnTurnStarted Owner AnySubject None (Some probability)
        | NormalEquipmentEffect.Maturation ->
            stack "maturation" 5 AttackStat permille OnTurnStarted Owner AnySubject None None
        | NormalEquipmentEffect.IrregularInspection ->
            stack "irregular-inspection" 5 CriticalRateStat permille OnTurnStarted Owner AnySubject None None
        | NormalEquipmentEffect.BladeSharpening ->
            stack "blade-sharpening" 8 AttackStat permille OnTurnStarted Owner AnySubject None None
        | NormalEquipmentEffect.ShiningBarrel ->
            stack "shining-barrel" 5 ResilienceStat permille OnSkillUsed Owner AnySubject None None
        | _ -> None

    // Supply inactive definitions even before a candidate equips them:
    // GearProtocol and OpponentSpecProtocol reconfigure a compiled Scenario
    // without reparsing definitions.
    let stackStatuses =
        NormalEquipmentPassives.Definitions
        |> Seq.collect (fun definition ->
            definition.TierPermille |> Seq.mapi (statusSpec definition.Effect) |> Seq.choose (Option.map fst))
        |> Seq.distinctBy (fun definition -> definition.Policy.Id)
        |> Seq.toList

    let private contribution id (definition: NormalEquipmentPassive) =
        let tiers =
            definition.TierPermille |> Seq.mapi (fun tier permille ->
                let rank = { Stars = None; Enhancement = None; Breakthrough = Some tier }
                Some(EquipmentAtLeast(id, rank, None)), permille)
            |> Seq.toList
        let dynamicDamageFor scope condition expression =
            tiers |> List.map (fun (gate, amount) ->
                gate, "passive", (scope, { Condition = condition; Amount = expression amount }))
        let damageFor scope condition = dynamicDamageFor scope condition number
        let damage condition = damageFor OwnDamageRate (And(enemy, condition))
        let recoveryPassive (makeTrigger: int -> Trigger) =
            tiers |> List.map (fun (gate, amount) -> gate, makeTrigger amount), []
        let ratioPermille amount = Number(Rational.ofDecimal (decimal amount / 1000m))
        let scaledStat role stat amount = Multiply(StatOf(role, stat), ratioPermille amount)
        // A scaled clip may publish AttackHit even when no HP/shield damage is settled.
        // Count positive HP loss or shield absorption (including glancing damage).
        let self = Target.create Self
        let gaugeTo targets amount =
            ForTargets(targets, ChangeGauge(Number(Rational.ofDecimal (decimal amount / 10m))))
        let gauge = gaugeTo self
        let gaugeTrigger event source target condition limit amount =
            { Trigger.create "passive" event (gauge amount) with
                Source = source; Target = target; Condition = condition; Limit = limit
                Eligibility = { ReactionEligibility.standard with RequiresAction = false; RequiresCooldown = false } }
        let onceEachTurn = PerTurns(AllTurns, 1, 1)
        let finishGauge targets condition amount =
            { Trigger.create "passive" OnActionFinished (gaugeTo targets amount) with
                Source = Owner; Condition = Some condition; Limit = PerAction 1
                Eligibility = { ReactionEligibility.standard with RequiresAction = false; RequiresCooldown = false } }
        let lowestHpAlly = { Target.create Allies with RankBy = Some(HpRatioStat, Lowest); Limit = Some 1 }
        let passives, damageRates =
            match definition.Effect with
            | NormalEquipmentEffect.Preservation ->
                let passives =
                    tiers |> List.collect (fun (gate, amount) ->
                        let _, entry = statusSpec definition.Effect 0 amount |> Option.get
                        let lost = Subtract(number 1, HpRatio EffectOwner)
                        let counter =
                            { Trigger.equipmentCounter "counter" with
                                Source = Enemy; Target = Owner; Limit = PerAction 1
                                Probability = Some(Multiply(lost, ratioPermille amount)) }
                        [gate, entry; gate, counter])
                passives, []
            | NormalEquipmentEffect.Punishment ->
                recoveryPassive (fun amount ->
                    { Trigger.equipmentCounter "counter" with
                        Source = Enemy; Target = OtherAlly; Limit = PerAction 1
                        Probability = Some(chance amount) })
            | NormalEquipmentEffect.EventActionCritical
            | NormalEquipmentEffect.EventBurstCriticalDamage ->
                // Both crit-rate rows specify SKT_ALL despite 630's translated "after attacking".
                let status, condition =
                    if definition.Effect = NormalEquipmentEffect.EventActionCritical then "outerplane-critical-up", None
                    else "outerplane-critical-damage-up", Some(And(burst, Compare(EventBurstLevel, LessOrEqual, number 3)))
                recoveryPassive (fun amount ->
                    // SkillUsed identifies genuine skills even when classification is absent;
                    // equipment effects cannot recursively satisfy it. Reactions execute after
                    // the originating body; roll on application there, not at reservation time.
                    let policy = { ApplicationPolicy.create (StatusEffect status) with Activation = Some(chance amount) }
                    let effect = ForEachTarget(self, Attempt(policy, Execute(ApplyDefinedFor(status, number 0, number 1))))
                    { Trigger.create "passive" OnSkillUsed effect with Source = Owner; Condition = condition; Limit = PerAction 1 })
            | NormalEquipmentEffect.EventBeforeAttackDown
            | NormalEquipmentEffect.EventAfterDefenseDown ->
                let event, status =
                    if definition.Effect = NormalEquipmentEffect.EventBeforeAttackDown then OnBeforeSkillEffects, "outerplane-attack-down"
                    else OnActionFinished, "outerplane-defense-down"
                let allowedType = Not(Or(EventChainOpener, Or(EventActionKindIs ChainMember, EventActionKindIs Assist)))
                let condition = And(EventActionIsAttack, allowedType)
                // Every actual enemy target has its own application roll; never a shared roll
                // and never repeated for each clip.
                let targets = { Target.create EventActionTargets with Filters = [enemy] }
                recoveryPassive (fun amount ->
                    let policy =
                        { ApplicationPolicy.create (StatusEffect status) with
                            Activation = Some(chance amount); ResistanceBonus = Some(number 0) }
                    let effect = ForEachTarget(targets, Attempt(policy, Execute(ApplyDefinedFor(status, number 0, number 1))))
                    { Trigger.create "passive" event effect with Source = Owner; Condition = Some condition; Limit = PerAction 1 })
            | NormalEquipmentEffect.EventRandomBleed
            | NormalEquipmentEffect.EventRandomPoison
            | NormalEquipmentEffect.EventSingleLightning ->
                let status, turns, targets, condition =
                    match definition.Effect with
                    | NormalEquipmentEffect.EventRandomBleed ->
                        "outerplane-bleed", 1, { Target.create Enemies with RandomOrder = true; Limit = Some 1 }, EventActionIsAttack
                    | NormalEquipmentEffect.EventRandomPoison ->
                        "core-fusion-notia-poison", 1, { Target.create Enemies with RandomOrder = true; Limit = Some 1 }, EventActionIsAttack
                    | _ ->
                        "sigma-shock", 2, { Target.create EventActionTargets with Filters = [enemy] },
                        And(EventActionIsAttack, EventActionHasSingleTarget)
                recoveryPassive (fun amount ->
                    let policy =
                        { ApplicationPolicy.create (StatusEffect status) with
                            Activation = Some(chance amount); ResistanceBonus = Some(number 0) }
                    let effect = ForEachTarget(targets, Attempt(policy, Execute(ApplyDefinedFor(status, number 0, number turns))))
                    { Trigger.create "passive" OnActionFinished effect with Source = Owner; Condition = Some condition; Limit = PerAction 1 })
            | NormalEquipmentEffect.EventBurstDamage ->
                [], damage (And(Compare(BurstLevel, GreaterOrEqual, number 1), Compare(BurstLevel, LessOrEqual, number 3)))
            | NormalEquipmentEffect.EventOwnerBuffDamage ->
                [], damage (Compare(StatusCount(EffectOwner, Buff), Greater, number 0))
            | NormalEquipmentEffect.EventTargetUnbuffedDamage ->
                [], damage (Compare(StatusCount(CurrentTarget, Buff), Equal, number 0))
            | NormalEquipmentEffect.EventFrozenDamage ->
                [], damage (HasStatus(CurrentTarget, "outerplane-freeze"))
            | NormalEquipmentEffect.EventPoisonedDamage ->
                // GV802 TARGET_HAS_BUFF=4 means ordinary poison, not the acid-poison
                // variant even though both use the same periodic-damage family.
                let ordinaryPoison =
                    [ "laine-poison"; "core-fusion-notia-poison"; "shichifuja-poison" ]
                    |> List.map (fun id -> HasStatus(CurrentTarget, id))
                    |> List.reduce (fun a b -> Or(a, b))
                [], damage ordinaryPoison
            | NormalEquipmentEffect.EventBreakDamage ->
                [], damage (IsBreakActive CurrentTarget)
            | NormalEquipmentEffect.Devotion | NormalEquipmentEffect.Encumbrance -> [], []
            | NormalEquipmentEffect.RecklessnessMystery -> [], damage ActionIsArea
            | NormalEquipmentEffect.WrathDetermination -> [], damage (ActionKindIs Counter)
            | NormalEquipmentEffect.Payoff -> [], damage (BattleModeIs PvP)
            | NormalEquipmentEffect.VanityAggression -> [], damage (HasCombatTag(CurrentTarget, Irregular))
            | NormalEquipmentEffect.Daring -> [], damageFor OtherAlliesDamageRate (And(enemy, HasCombatTag(CurrentTarget, Boss)))
            | NormalEquipmentEffect.AmbitionPrecision ->
                // User-adopted provisional wearer stat (see #741 source conflict).
                [], dynamicDamageFor OwnDamageRate enemy (fun amount ->
                    let bonus = scaledStat EffectOwner Effectiveness amount
                    let cap = number 1000
                    IfValue(Compare(bonus, Greater, cap), cap, bonus))
            | NormalEquipmentEffect.Blitz ->
                [], dynamicDamageFor OwnDamageRate enemy (fun amount ->
                    let bonus = scaledStat CurrentTarget Attack amount
                    let cap = number 1000
                    IfValue(Compare(bonus, Greater, cap), cap, bonus))
            | NormalEquipmentEffect.Infraction -> [], damageFor OwnNonCriticalDamageRate enemy
            | NormalEquipmentEffect.PowerfulStrength ->
                [], dynamicDamageFor OwnDamageRate enemy (fun amount ->
                    Multiply(number amount, Subtract(number 1, HpRatio EffectOwner)))
            | NormalEquipmentEffect.VanityPrecision ->
                [], dynamicDamageFor OwnDamageRate enemy (fun amount ->
                    Multiply(number amount, StatusCount(EffectOwner, Buff)))
            | NormalEquipmentEffect.Militarism ->
                // This coefficient maps current defense to a per-mille damage-rate
                // contribution (e.g. T4 1000 * 50 / 1000 = 50‰).
                [], dynamicDamageFor OtherAlliesDamageRate enemy (fun amount ->
                    scaledStat EffectOwner Defense amount)
            | NormalEquipmentEffect.Reliability ->
                let basic = And(ActionIsBasicSkill, Not(Or(ActionKindIs Assist, ActionKindIs ChainMember)))
                [], damage basic
            | NormalEquipmentEffect.Assurance ->
                let threshold = Number(Rational.ofDecimal 0.7m)
                [], damage (Compare(HpRatio Actor, GreaterOrEqual, threshold))
            | NormalEquipmentEffect.Momentum ->
                let condition = And(EventActionKindIs Selected, And(EventHasSingleTarget, Not EventChainOpener))
                let passives =
                    tiers |> List.map (fun (gate, permille) ->
                        let gaugePoints = Number(Rational.ofDecimal (decimal permille / 10m))
                        let effect = ForTargets(Target.create Self, ChangeGauge gaugePoints)
                        gate, { Trigger.create "passive" OnSkillUsed effect with
                                    Source = Owner; Condition = Some condition; Limit = PerAction 1 })
                passives, []
            | NormalEquipmentEffect.Recuperation ->
                let basic = And(EventIsBasicSkill, Not(Or(EventActionKindIs Assist, EventActionKindIs ChainMember)))
                let condition = And(basic, And(Not EventChainOpener, Compare(EventBurstLevel, Equal, number 0)))
                let effect = ForTargets(Target.create Self, LowerAllCooldowns(number 1))
                tiers |> List.map (fun (gate, amount) ->
                    let probability = Number(Rational.ofDecimal (decimal amount / 1000m))
                    gate, { Trigger.create "passive" OnSkillUsed effect with
                                Source = Owner; Condition = Some condition; Probability = Some probability
                                Limit = PerAction 1 }), []
            | NormalEquipmentEffect.Cycle ->
                // The existing death signal attributes the defeat to its source.
                let effect = ForTargets(Target.create Self, ChangeSlotCooldown(UltimateSlot, LowerSlotCooldown(number 1)))
                tiers |> List.map (fun (gate, amount) ->
                    let probability = Number(Rational.ofDecimal (decimal amount / 1000m))
                    gate, { Trigger.create "passive" OnDeath effect with
                                Source = Owner; Target = Enemy; Probability = Some probability; Limit = PerAction 1 }), []
            | NormalEquipmentEffect.Alacrity ->
                let condition = And(EventActionKindIs Selected, And(EventHasSingleTarget, Not EventChainOpener))
                let effect = ForTargets(Target.create Self, ExtraTurn)
                tiers |> List.map (fun (gate, amount) ->
                    let probability = Number(Rational.ofDecimal (decimal amount / 1000m))
                    gate, { Trigger.create "passive" OnSkillUsed effect with
                                Source = Owner; Condition = Some condition; Probability = Some probability
                                Limit = PerAction 1 }), []
            | NormalEquipmentEffect.WrathBlessing ->
                let condition = And(EventActionKindIs Selected, And(EventSkillClassifiedAs NonAttackSkill, Not EventChainOpener))
                tiers |> List.map (fun (gate, amount) ->
                    let effect = gauge amount
                    gate, { Trigger.create "passive" OnSkillUsed effect with
                                Source = Owner; Condition = Some condition; Limit = PerTurns(OwnerTurns, 2, 1) }), []
            | NormalEquipmentEffect.Harvest ->
                recoveryPassive (gaugeTrigger OnDeath Owner Enemy None Unlimited)
            | NormalEquipmentEffect.Chill ->
                recoveryPassive (fun probability ->
                    { gaugeTrigger OnAttackHit Enemy Owner (Some landed) onceEachTurn 100 with
                        Probability = Some(chance probability) })
            | NormalEquipmentEffect.Resolution ->
                recoveryPassive (gaugeTrigger OnDebuffApplied Owner Enemy (Some OwnerIsTurnActor) (Activation.perTurns 2 1))
            | NormalEquipmentEffect.DefenseDownActionGauge ->
                let defenseDown =
                    Or(HasStatus(CurrentTarget, "outerplane-defense-down"),
                       HasStatus(CurrentTarget, "tamamo-defense-down-short"))
                // Lethal damage has committed HP, but death settlement follows this boundary.
                let positiveHp = Compare(StatOf(CurrentTarget, Hp), Greater, number 0)
                let targets = { Target.create EventActionTargets with Filters = [enemy; positiveHp; defenseDown] }
                recoveryPassive (finishGauge self (And(EventActionIsAttack, Not(IsEmpty targets))))
            | NormalEquipmentEffect.CleanseActionGauge ->
                let dispelled = EventActionDispelled(Debuff, { Target.create Allies with Life = AnyLifeState })
                recoveryPassive (finishGauge (Target.create OtherAllies) dispelled)
            | NormalEquipmentEffect.AmbitionMystery ->
                recoveryPassive (gaugeTrigger OnAttackContact Owner Enemy (Some EventWasCritical) onceEachTurn)
            | NormalEquipmentEffect.AmbitionDetermination
            | NormalEquipmentEffect.WarmUp ->
                let condition = And(EventActionKindIs Selected,
                                    And(EventWasArea, And(EventSkillClassifiedAs AttackSkill, Not EventChainOpener)))
                tiers |> List.map (fun (gate, amount) ->
                    let effect = gauge amount
                    gate, { Trigger.create "passive" OnSkillUsed effect with
                                Source = OtherAlly; Condition = Some condition; Limit = PerTurns(OwnerTurns, 2, 1) }), []
            | NormalEquipmentEffect.Derision ->
                let allowedType =
                    Not(Or(EventChainOpener, Or(EventActionKindIs ChainMember, EventActionKindIs Assist)))
                let condition = And(EventActionIsAttack, allowedType)
                let targets = Target.create EventActionTargets
                recoveryPassive (fun amount ->
                    let policy =
                        { ApplicationPolicy.create ActionPointReduction with
                            Activation = Some(chance amount); ResistanceBonus = Some(number 0) }
                    let effect = ForEachTarget(targets, Attempt(policy, Execute(ChangeActionPoints(number -30))))
                    { Trigger.create "passive" OnBeforeSkillEffects effect with Source = Owner; Condition = Some condition })
            | NormalEquipmentEffect.RecklessnessAggression ->
                recoveryPassive (fun amount ->
                    buffProc OnBeforeSkillEffects Owner AnySubject (Some EventActionHasSingleTarget)
                        (PerTurns(OwnerTurns, 2, 1)) amount (apply Self "outerplane-defense-up" 1))
            | NormalEquipmentEffect.RecklessnessPrecision ->
                let targets = Target.create EventActionTargets
                let allEnemies = Compare(TargetCount targets, Equal, TargetCount(Target.create Enemies))
                let condition = And(EventActionIsAttack, And(EventActionIsArea, And(Not(IsEmpty targets), allEnemies)))
                recoveryPassive (fun amount ->
                    buffProc OnBeforeSkillEffects Owner AnySubject (Some condition) Unlimited amount
                        (apply Self "outerplane-effectiveness-up" 1))
            | NormalEquipmentEffect.IrritationInducer | NormalEquipmentEffect.Shock ->
                let status =
                    if definition.Effect = NormalEquipmentEffect.Shock then "outerplane-stun" else "outerplane-taunt"
                let targets = Target.create EventActionTargets
                let condition = And(EventActionIsAttack, And(EventActionHasSingleTarget, Not(IsEmpty targets)))
                recoveryPassive (fun amount ->
                    let policy =
                        { ApplicationPolicy.create (StatusEffect status) with
                            Activation = Some(chance amount); ResistanceBonus = Some(number 0) }
                    let effect = ForEachTarget(targets, Attempt(policy, Execute(ApplyDefinedFor(status, number 0, number 1))))
                    { Trigger.create "passive" OnActionFinished effect with Source = Owner; Condition = Some condition })
            | NormalEquipmentEffect.Scorching ->
                tiers |> List.map (fun (gate, amount) -> gate, statusProc "outerplane-burn" 2 EventHasSingleTarget amount), []
            | NormalEquipmentEffect.Hunt ->
                tiers |> List.map (fun (gate, amount) -> gate, statusProc "outerplane-chain-marked" 1 EventHasSingleTarget amount), []
            | NormalEquipmentEffect.Incision ->
                tiers |> List.map (fun (gate, amount) -> gate, statusProc "outerplane-bleed" 1 EventWasArea amount), []
            | NormalEquipmentEffect.Invigoration ->
                tiers |> List.map (fun (gate, amount) ->
                    gate, buffProc OnActionFinished Owner AnySubject (Some burst) (PerAction 1) amount
                        (apply Allies "outerplane-defense-up" 1)), []
            | NormalEquipmentEffect.Celerity ->
                tiers |> List.map (fun (gate, amount) ->
                    gate, buffProc OnActionFinished Owner AnySubject (Some(EventSkillClassifiedAs NonAttackSkill)) (PerAction 1) amount
                        (apply Self "outerplane-speed-up" 1)), []
            | NormalEquipmentEffect.WrathAggression ->
                let effects = Sequence [apply Self "outerplane-attack-up" 1; apply Self "outerplane-debuff-immunity" 1]
                tiers |> List.map (fun (gate, amount) ->
                    gate, buffProc OnDeath Owner Enemy None Unlimited amount effects), []
            | NormalEquipmentEffect.WrathMystery ->
                tiers |> List.map (fun (gate, amount) ->
                    // The existing canonical resistance status ticks on the grant turn.
                    // Settle this one-turn post-burst grant after the holder's turn boundary.
                    gate, { buffProc OnActionFinished Owner AnySubject (Some burst) (PerAction 1) amount
                                (apply Self "outerplane-effect-resistance" 1) with Boundary = AfterTurnSettlement }), []
            | NormalEquipmentEffect.Indomitable ->
                let weakened = Compare(StatusCount(Actor, Debuff), Greater, number 0)
                tiers |> List.map (fun (gate, amount) ->
                    gate, buffProc OnTurnStarted Owner AnySubject (Some weakened) Unlimited amount
                        (apply Self "outerplane-critical-damage-up" 1)), []
            | NormalEquipmentEffect.VanityBlessing ->
                tiers |> List.map (fun (gate, amount) ->
                    gate, buffProc OnActionFinished Owner AnySubject (Some burst) (PerAction 1) amount
                        (apply Allies "outerplane-effectiveness-up" 1)), []
            | NormalEquipmentEffect.ActionPenetration ->
                tiers |> List.map (fun (gate, amount) ->
                    gate, buffProc OnActionFinished Owner AnySubject (Some skill) (PerAction 1) amount
                        (apply Self "outerplane-penetration-up" 1)), []
            | NormalEquipmentEffect.HitPenetration ->
                tiers |> List.map (fun (gate, amount) ->
                    gate, buffProc OnAttackHit Enemy Owner (Some landed) (PerAction 1) amount
                        (apply Self "outerplane-penetration-up" 1)), []
            | NormalEquipmentEffect.VanityDetermination
            | NormalEquipmentEffect.ArchmonidesExpansion ->
                // These families share a trigger boundary, not a status. GV802 raw
                // keys for 1652 and 1799 specify effectiveness and defense respectively.
                let status =
                    if definition.Effect = NormalEquipmentEffect.ArchmonidesExpansion then "outerplane-effectiveness-up"
                    else "outerplane-defense-up"
                tiers |> List.map (fun (gate, interval) ->
                    gate, { Trigger.create "passive" OnAttackHit (apply Self status 1) with
                                Source = Enemy; Target = Owner; Condition = Some(And(landed, EventWasArea))
                                Limit = Activation.perTurns interval 1 }), []
            | NormalEquipmentEffect.CalmMind
            | NormalEquipmentEffect.Scorn ->
                // One battle-entry trigger, but one application attempt per effect
                // and recipient. Only the enemy weakening checks resistance.
                let attempt target status resist amount =
                    let policy =
                        { ApplicationPolicy.create (StatusEffect status) with
                            Activation = Some(chance amount)
                            ResistanceBonus = if resist then Some(number 0) else None }
                    ForEachTarget(Target.create target,
                        Attempt(policy, Execute(ApplyDefinedFor(status, number 0, number 1))))
                recoveryPassive (fun amount ->
                    let effects =
                        if definition.Effect = NormalEquipmentEffect.CalmMind then
                            Sequence [attempt Self "outerplane-critical-up" false amount
                                      attempt Self "outerplane-effectiveness-up" false amount]
                        else attempt Enemies "outerplane-critical-damage-down" true amount
                    { Trigger.create "passive" OnEnteredBattle effects with Source = Owner; Limit = PerBattle 1 })
            | NormalEquipmentEffect.Protection ->
                recoveryPassive (fun amount ->
                    let barrier = ForTargets(self, ApplyDefined("outerplane-normal-gear-protection", scaledStat Actor Attack amount))
                    { Trigger.create "passive" OnAttackHit barrier with Source = Enemy; Target = Owner; Condition = Some landed; Limit = PerTurns(AllTurns, 1, 1) })
            | NormalEquipmentEffect.Solidity ->
                recoveryPassive (fun amount ->
                    let barrier = ForTargets(self, ApplyDefined("outerplane-normal-gear-solidity", scaledStat Actor MaxHp amount))
                    { Trigger.create "passive" OnSkillUsed barrier with Source = Owner; Limit = PerAction 1 })
            | NormalEquipmentEffect.Uplift ->
                recoveryPassive (fun amount ->
                    let buff = ForTargets(self, ApplyDefinedFor("outerplane-attack-up", number 0, number 1))
                    { Trigger.create "passive" OnEnteredBattle buff with Source = Owner; Probability = Some(ratioPermille amount); Limit = PerBattle 1 })
            | NormalEquipmentEffect.Splendor ->
                recoveryPassive (fun amount ->
                    let barrier = ForTargets(self, ApplyDefined("outerplane-normal-gear-splendor", scaledStat Actor MaxHp 250))
                    { Trigger.create "passive" OnEnteredBattle barrier with
                        Source = Owner; Probability = Some(chance amount); Limit = PerBattle 1 })
            | NormalEquipmentEffect.Reincarnation ->
                tiers |> List.mapi (fun tier (gate, amount) ->
                    let hp = scaledStat Actor MaxHp amount
                    let revive = ForTargets({ self with Life = DeadOnly },
                                            Resurrect(IfValue(Compare(hp, Less, number 1), number 1, hp)))
                    // Same dead-owner eligibility / successful once-per-battle
                    // activation contract as Leo's exclusive equipment.
                    gate, { Trigger.create "passive" OnDeath revive with
                                Target = Owner; Kind = DeathReaction; Limit = PerBattle 1
                                Probability = Some(chance ([|500; 625; 750; 875; 1000|][tier]))
                                Eligibility = { Life = DeadOnly; RequiresAction = false; RequiresCooldown = false
                                                RequiresRevivalAllowed = true } }), []
            | NormalEquipmentEffect.MomentFrozenInTime ->
                recoveryPassive (fun amount ->
                    let heal = ForTargets(self, RestoreHp(scaledStat Actor MaxHp amount))
                    { Trigger.create "passive" OnAttackHit heal with Source = Owner; Target = Enemy; Condition = Some(And(EventWasCritical, landed)); Probability = Some(ratioPermille 200) })
            | NormalEquipmentEffect.Rescue ->
                recoveryPassive (fun amount ->
                    let heal = ForTargets(lowestHpAlly, RestoreHp(scaledStat CurrentTarget MaxHp amount))
                    { Trigger.create "passive" OnSkillUsed heal with Source = Owner; Condition = Some(Compare(EventBurstLevel, Greater, number 0)); Limit = PerAction 1 })
            | NormalEquipmentEffect.Consecration ->
                recoveryPassive (fun amount ->
                    let heal = ForTargets(self, RestoreHp(scaledStat Actor MaxHp 200))
                    { Trigger.create "passive" OnCounterSkillFinished heal with Source = Enemy; Probability = Some(ratioPermille amount); Limit = PerAction 1 })
            | NormalEquipmentEffect.Maneuver ->
                recoveryPassive (fun amount ->
                    let heal = ForTargets(self, RestoreHp(scaledStat Actor MaxHp amount))
                    { Trigger.create "passive" OnAttackHit heal with Source = Enemy; Target = Owner; Condition = Some landed; Limit = PerTurns(AllTurns, 2, 1) })
            | NormalEquipmentEffect.Sublimation ->
                recoveryPassive (fun amount ->
                    let cleanse = ForTargets(self, ClearDebuffs(Some 1))
                    { Trigger.create "passive" OnSkillUsed cleanse with Source = Owner; Probability = Some(ratioPermille amount); Limit = PerAction 1 })
            | NormalEquipmentEffect.Blessing ->
                recoveryPassive (fun amount ->
                    let cleanse = ForTargets(self, ClearDebuffs(Some 1))
                    { Trigger.create "passive" OnTurnStarted cleanse with Source = Owner; Probability = Some(ratioPermille amount); Limit = PerTurns(OwnerTurns, 1, 1) })
            | NormalEquipmentEffect.Courage ->
                recoveryPassive (fun amount ->
                    let shortened = ForTargets(self, ShortenDebuffs(number 1))
                    let weakened = Compare(StatusCount(EffectOwner, Debuff), Greater, number 0)
                    { Trigger.create "passive" OnTurnEnded shortened with
                        Source = Enemy; Condition = Some weakened; Probability = Some(chance amount)
                        Limit = Activation.perTurns 1 1
                        // A passive duration reduction does not require the wearer to be able to act.
                        Eligibility = { ReactionEligibility.standard with RequiresAction = false; RequiresCooldown = false } })
            | NormalEquipmentEffect.RecklessnessBlessing ->
                recoveryPassive (fun interval ->
                    let stealth = ForTargets(lowestHpAlly, ApplyDefinedFor("fatal-stealth", number 0, number 1))
                    let burst123 = And(burst, Compare(EventBurstLevel, LessOrEqual, number 3))
                    { Trigger.create "passive" OnActionFinished stealth with
                        Source = Owner; Condition = Some burst123
                        Limit = Activation.perTurns interval 1 })
            | NormalEquipmentEffect.Resonance ->
                recoveryPassive (fun amount ->
                    let barrier = ForTargets(lowestHpAlly, ApplyDefined("outerplane-normal-gear-resonance", scaledStat CurrentTarget MaxHp amount))
                    { Trigger.create "passive" OnActionFinished barrier with
                        Source = Owner
                        Condition = Some(And(EventHasSingleTarget, EventSkillClassifiedAs AttackSkill))
                        Limit = PerAction 1 })
            | NormalEquipmentEffect.VeronicaSpecialTraining ->
                recoveryPassive (gaugeTrigger OnCounterSkillFinished Owner AnySubject None (Activation.perTurns 1 1))
            | NormalEquipmentEffect.Vanguard ->
                recoveryPassive (fun amount ->
                    let barrier = ForTargets(self, ApplyDefined("outerplane-normal-gear-vanguard", scaledStat Actor Attack amount))
                    { Trigger.create "passive" OnCounterSkillFinished barrier with Source = Owner; Limit = Activation.perTurns 1 1 })
            | NormalEquipmentEffect.WrathPrecision ->
                // Tier entries are owner-turn intervals, not per mille.
                recoveryPassive (fun interval ->
                    let extend = ForTargets(self, ExtendBuffs(number 1))
                    { Trigger.create "passive" OnActionFinished extend with
                        Source = Owner
                        Condition = Some(And(EventWasArea, EventSkillClassifiedAs AttackSkill))
                        Limit = Activation.perTurns interval 1 })
            | effect ->
                let passives =
                    tiers |> List.mapi (fun tier (gate, permille) ->
                        match statusSpec effect tier permille with
                        | Some(_, trigger) -> gate, trigger
                        | None -> invalidOp $"Unhandled normal equipment effect {effect}")
                passives, []
        { Passives = passives; DamageRateModifiers = damageRates
          TeamReceivedHealing =
            if definition.Effect = NormalEquipmentEffect.Devotion then
                tiers |> List.choose (fun (gate, amount) -> gate |> Option.map (fun unlock -> unlock, amount))
            else []
          EnemyAttackReduction =
            if definition.Effect = NormalEquipmentEffect.Encumbrance then
                tiers |> List.choose (fun (gate, amount) -> gate |> Option.map (fun unlock -> unlock, amount))
            else []
          AdvantageAttackStartAp = []; AdvantageAttackStartCp = []; WeaknessBonuses = []
          WeaknessModifiers = []; DamagePolicyRules = [] }

    // Same shield interceptor as existing outerplane barriers. Keep independent
    // family IDs so weapon/accessory shields can both be represented.
    let recoveryStatuses =
        let barrier id turns =
            { Policy = { StatusPolicy.create id with
                            Category = Buff; Duration = OwnerTurnEnd turns
                            DurationTick = SkipHolderGrantTurn; StackPolicy = Replace
                            Interceptors = [{ DamageInterceptor.incoming AbsorbWithStatusValue with Priority = 10 }] }
              Triggers = []; DamageRateModifiers = [] }
        [ barrier "outerplane-normal-gear-protection" 1
          barrier "outerplane-normal-gear-solidity" 2
          barrier "outerplane-normal-gear-resonance" 1
          barrier "outerplane-normal-gear-vanguard" 1
          barrier "outerplane-normal-gear-splendor" 1 ]

    let definitions =
        NormalEquipmentPassives.Definitions |> Seq.collect (fun definition ->
            definition.DefinitionIds |> Seq.map (fun definitionId ->
                let id = NormalEquipmentPassives.EquipmentId(definition.Slot, definitionId)
                id, { Id = id; DisplayName = None; Contribution = contribution id definition }))
        |> Map.ofSeq

    let slot (id: string) =
        ["weapon"; "accessory"] |> List.tryFind (fun slot ->
            let prefix = NormalEquipmentPassives.EquipmentId(slot, 0).TrimEnd('0')
            if not (id.StartsWith(prefix, System.StringComparison.Ordinal)) then false
            else
                match System.Int32.TryParse(id[prefix.Length..]) with
                | true, definitionId when definitionId > 0 -> id = NormalEquipmentPassives.EquipmentId(slot, definitionId)
                | _ -> false)

    // Ordinary status policies are authored in the OUTERPLANE pack. Embed the same source
    // documents so an imported or manually equipped item works without unrelated unit dependencies.
    // Existing explicit documents take precedence at scenario compile.
    let canonicalStatusDocuments =
        ["outerplane-burn"; "outerplane-chain-marked"; "outerplane-bleed"; "outerplane-defense-up"
         "outerplane-speed-up"; "outerplane-attack-up"; "outerplane-debuff-immunity"; "outerplane-effect-resistance"
         "outerplane-critical-damage-up"; "outerplane-critical-up"; "outerplane-critical-damage-down"
         "outerplane-effectiveness-up"; "outerplane-penetration-up"; "outerplane-taunt"; "outerplane-stun"; "fatal-stealth"
         "outerplane-attack-down"; "outerplane-defense-down"; "core-fusion-notia-poison"; "sigma-shock"]
        |> List.map (fun id ->
            let resource = $"BattleLab.NormalEquipment.{id}.battle"
            use stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            if isNull stream then invalidOp $"Missing canonical normal equipment status {id}"
            use reader = new System.IO.StreamReader(stream)
            id, reader.ReadToEnd())
