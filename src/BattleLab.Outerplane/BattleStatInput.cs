using System.Globalization;

namespace BattleLab.Outerplane;

public sealed record BattleStatInput(int MaxHp, int Attack, int Defense, int Speed, int Effectiveness, int Resistance,
    decimal CriticalChance, decimal CriticalDamage, decimal Penetration, decimal DamageIncrease,
    decimal DamageReduction, decimal CriticalDamageReduction)
{
    public int BreakDamageBonusPermille { get; init; }
    public int RevengeSetTier { get; init; }
    public int PatienceSetTier { get; init; }
    public int SwiftnessSetTier { get; init; }
    public int FortificationCharges { get; init; }
    public int WeaknessDamageBonusPermille { get; init; }
    public int AugmentationDamageBonusPermille { get; init; }
    public int ArmorEntryAp { get; init; }
    public int ExclusiveKillAp { get; init; }
    public int ExclusiveHitAp { get; init; }
    public bool ArmorEntryImmunity { get; init; }
    public int LifestealPermille { get; init; }
    public int CounterRatePermille { get; init; }
    public int ArmorDamageReductionPermille { get; init; }
    public int AffinityAttackDelta { get; init; }
    public int AffinityDefenseDelta { get; init; }
    public int AffinityHpDelta { get; init; }
    public int DailyGiftEligibilityPermille { get; init; }
    public IReadOnlyList<TalismanTeamOption> TeamTalismanOptions { get; init; } = [];

    public static BattleStatInput? FromAssembly(AssemblyResult result, bool allowPartial = false) =>
        FromSheet(result, result.PersonalBattleStats ?? result.Stats, allowPartial, result.TeamTalismanOptions) is { } stats
            ? stats with
            {
                AffinityAttackDelta = result.AffinityAttackDelta,
                AffinityDefenseDelta = result.AffinityDefenseDelta,
                AffinityHpDelta = result.AffinityHpDelta,
                DailyGiftEligibilityPermille = result.Version.Resource == "1.11.903" &&
                    result.Affinity?.DailyGiftInfusionPermille is (200 or 400) and var gift
                    ? gift : 0
            }
            : null;

    public static BattleStatInput? FromDisplayAssembly(AssemblyResult result) =>
        FromSheet(result, result.Stats, true, []);

    private static BattleStatInput? FromSheet(AssemblyResult result, StatSheet? sheet, bool allowPartial,
        IReadOnlyList<TalismanTeamOption> teamOptions)
    {
        if (sheet is not { MaxHp: > 0, Speed: > 0 } s || (!allowPartial && !result.IsComplete)) return null;
        return new(s.MaxHp, s.Attack, s.Defense, s.Speed, s.Effectiveness, s.Resistance,
            s.CriticalChancePermille / 1000, s.CriticalDamagePermille / 1000, s.PenetrationPermille / 1000,
            s.DamageIncreasePermille / 1000, s.DamageReductionPermille / 1000, s.CriticalDamageReductionPermille / 1000)
        {
            RevengeSetTier = result.RevengeSetTier,
            PatienceSetTier = result.PatienceSetTier,
            SwiftnessSetTier = result.SwiftnessSetTier,
            FortificationCharges = result.FortificationCharges,
            WeaknessDamageBonusPermille = result.WeaknessDamageBonusPermille,
            AugmentationDamageBonusPermille = result.AugmentationDamageBonusPermille,
            BreakDamageBonusPermille = result.BreakDamageBonusPermille, TeamTalismanOptions = teamOptions,
            ArmorEntryAp = result.ArmorEntryAp, ArmorEntryImmunity = result.ArmorEntryImmunity,
            ExclusiveKillAp = result.ExclusiveKillAp, ExclusiveHitAp = result.ExclusiveHitAp,
            LifestealPermille = result.LifestealPermille,
            CounterRatePermille = result.CounterRatePermille,
            ArmorDamageReductionPermille = result.ArmorDamageReductionPermille
        };
    }

    public IReadOnlyDictionary<string, string> ToDslFields()
    {
        (string Key, decimal Value)[] fields = [
            ("max_hp", MaxHp), ("attack", Attack), ("defense", Defense), ("speed", Speed), ("effectiveness", Effectiveness),
            ("resilience", Resistance), ("critical_rate", CriticalChance), ("critical_damage", CriticalDamage),
            ("penetration", Penetration), ("damage_increase", DamageIncrease), ("damage_reduction", DamageReduction),
            ("critical_damage_reduction", CriticalDamageReduction)
        ];
        var result = fields.ToDictionary(x => x.Key, x => x.Value.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
        if (RevengeSetTier != 0)
            result.Add("revenge_set_tier", RevengeSetTier.ToString(CultureInfo.InvariantCulture));
        if (PatienceSetTier != 0)
            result.Add("patience_set_tier", PatienceSetTier.ToString(CultureInfo.InvariantCulture));
        if (SwiftnessSetTier != 0)
            result.Add("swiftness_set_tier", SwiftnessSetTier.ToString(CultureInfo.InvariantCulture));
        if (FortificationCharges != 0)
            result.Add("fortification_charges", FortificationCharges.ToString(CultureInfo.InvariantCulture));
        if (WeaknessDamageBonusPermille != 0)
            result.Add("weakness_damage_bonus", WeaknessDamageBonusPermille.ToString(CultureInfo.InvariantCulture));
        if (AugmentationDamageBonusPermille != 0)
            result.Add("augmentation_damage_bonus", AugmentationDamageBonusPermille.ToString(CultureInfo.InvariantCulture));
        if (BreakDamageBonusPermille != 0)
            result.Add("break_damage_bonus", BreakDamageBonusPermille.ToString(CultureInfo.InvariantCulture));
        if (ExclusiveKillAp != 0)
            result.Add("exclusive_kill_ap", ExclusiveKillAp.ToString(CultureInfo.InvariantCulture));
        if (ExclusiveHitAp != 0)
            result.Add("exclusive_hit_ap", ExclusiveHitAp.ToString(CultureInfo.InvariantCulture));
        if (ArmorEntryAp != 0)
            result.Add("armor_entry_ap", ArmorEntryAp.ToString(CultureInfo.InvariantCulture));
        if (ArmorEntryImmunity)
            result.Add("armor_entry_immunity", "1");
        if (LifestealPermille != 0)
            result.Add("lifesteal", LifestealPermille.ToString(CultureInfo.InvariantCulture));
        if (CounterRatePermille != 0)
            result.Add("counter_rate", CounterRatePermille.ToString(CultureInfo.InvariantCulture));
        if (ArmorDamageReductionPermille != 0)
            result.Add("armor_damage_reduction", ArmorDamageReductionPermille.ToString(CultureInfo.InvariantCulture));
        if (AffinityAttackDelta != 0)
            result.Add("affinity_attack", AffinityAttackDelta.ToString(CultureInfo.InvariantCulture));
        if (AffinityDefenseDelta != 0)
            result.Add("affinity_defense", AffinityDefenseDelta.ToString(CultureInfo.InvariantCulture));
        if (AffinityHpDelta != 0)
            result.Add("affinity_hp", AffinityHpDelta.ToString(CultureInfo.InvariantCulture));
        if (DailyGiftEligibilityPermille != 0)
            result.Add("daily_gift_eligible", DailyGiftEligibilityPermille.ToString(CultureInfo.InvariantCulture));
        if (TeamTalismanOptions.Count != 0)
            result.Add("team_talisman", string.Join(" ", TeamTalismanOptions
                .Select(option => FormattableString.Invariant($"({option.Stat} {option.OptionId} {option.Permille})"))));
        return result;
    }

    public string ToDslStats() => string.Join(" ", ToDslFields().Select(x => $"({x.Key} {x.Value})"));
}
