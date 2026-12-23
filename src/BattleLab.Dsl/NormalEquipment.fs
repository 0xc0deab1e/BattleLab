namespace BattleLab.Dsl

open BattleLab.Content
open BattleLab.Engine
open BattleLab.Engine.EffectAst
open BattleLab.Outerplane

module internal NormalEquipment =
    let private number = Rational.ofInt >> Number
    let private enemy = OpposingTeams(Actor, CurrentTarget)

    let private contribution id (definition: NormalEquipmentPassive) =
        let tiers =
            definition.TierPermille |> Seq.mapi (fun tier permille ->
                let rank = { Stars = None; Enhancement = None; Breakthrough = Some tier }
                Some(EquipmentAtLeast(id, rank, None)), permille)
            |> Seq.toList
        let damage condition =
            tiers |> List.map (fun (gate, amount) ->
                gate, "passive", (OwnDamageRate, { Condition = And(enemy, condition); Amount = number amount }))
        let passives, damageRates =
            match definition.Effect with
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
            | effect -> invalidOp $"Unhandled normal equipment effect {effect}"
        { Passives = passives; DamageRateModifiers = damageRates
          AdvantageAttackStartAp = []; AdvantageAttackStartCp = []; WeaknessBonuses = []
          WeaknessModifiers = []; DamagePolicyRules = [] }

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
