namespace BattleLab.Outerplane;

public sealed record BattlePowerEstimate(int Value, IReadOnlyList<string> Omissions)
{
    public const string Model = "gear-solver-cformula-1.4.9";
    public bool IsComplete => Omissions.Count == 0;
    public IReadOnlyList<AffinityPowerHypothesis> AffinityHypotheses { get; init; } = [];
}

public sealed record AffinityPowerHypothesis(string Stat, int Amount, int Value);

public sealed record BattlePowerGear(int Enhancement, int Stars);
public sealed record PartyPowerEstimate(long Value, bool IsComplete);

/// <summary>Out-of-combat display-power model, not a damage or policy evaluation function.</summary>
public static class BattlePower
{
    /// <summary>
    /// Evaluate a complete set of formula inputs. The caller supplies the individual,
    /// out-of-combat sheet, including only that character's own equipment.
    /// </summary>
    public static int Calculate(StatSheet sheet, Progress progress, Skills skills, bool fused,
        BattlePowerGear? exclusive = null, BattlePowerGear? talisman = null)
    {
        if (new[] { skills.First, skills.Second, skills.Ultimate, skills.ChainPassive }.Any(x => x is not (>= 1 and <= StaticImport.MaxSkillLevel)))
            throw new ArgumentException("The four battle-power skill levels must be known.", nameof(skills));
        return Accumulate(sheet, progress, skills, fused, exclusive, talisman);
    }

    internal static BattlePowerEstimate? FromAssembly(StaticData tables, CharacterInstance character,
        IReadOnlyList<ItemInstance> equipped, AssemblyResult assembly, bool includeAffinityHypotheses)
    {
        if (assembly.Stats is not { } stats || assembly.Progress is not { } progress ||
            stats.MaxHp <= 0 || stats.Speed <= 0)
            return null;

        var missing = new List<string>();
        if (!assembly.IsComplete) missing.Add("partial-stat-assembly");
        if ((character.TrustExperience is > 0 || character.TrustResetLevel is > 0) &&
            !AffinityRules.HasPinnedReference(tables.Version.Resource))
            missing.Add("affinity-display-layer-unverified");
        if (equipped.Any(item => tables.FindEquipment(item.DefinitionId) is null))
            missing.Add("unknown-equipped-slot");

        var first = Skill(character.Skills.First, "skill-first");
        var second = Skill(character.Skills.Second, "skill-second");
        var ultimate = Skill(character.Skills.Ultimate, "skill-ultimate");
        var chain = Skill(character.Skills.ChainPassive, "skill-chain-passive");
        var exclusive = EquipmentBonus("exclusive-equipment", "exclusive");
        var talisman = EquipmentBonus("talisman", "ooparts", "talisman");

        var knownSkills = new Skills(first, second, ultimate, chain);
        int Power(StatSheet sheet) => Accumulate(sheet, progress, knownSkills,
            character.FusionDefinitionId.HasValue, exclusive, talisman);
        BattlePowerEstimate estimate;
        try { estimate = new(Power(stats), missing.ToArray()); }
        catch (OverflowException) { return null; }
        if (!includeAffinityHypotheses) return estimate;

        // These are separate, post-sheet sensitivity trials using one observed raw
        // OAT_ADD row each. Do not map them to real character ranks or combine them.
        var trials = new List<AffinityPowerHypothesis>();
        foreach (var (stat, amount) in tables.AffinityCandidates)
        {
            try
            {
                var trial = stat switch
                {
                    "ST_ATK" => stats with { Attack = checked(stats.Attack + amount) },
                    "ST_DEF" => stats with { Defense = checked(stats.Defense + amount) },
                    _ => stats with { MaxHp = checked(stats.MaxHp + amount) }
                };
                trials.Add(new(stat, amount, Power(trial)));
            }
            catch (OverflowException) { /* Baseline remains valid; this trial does not. */ }
        }
        return estimate with { AffinityHypotheses = trials.ToArray() };

        int Skill(int? level, string field)
        {
            if (level is >= 1 and <= StaticImport.MaxSkillLevel) return level.Value;
            // Only the known component is summed. Level 1 contributes no points;
            // a missing level is still reported, not classified as level 1.
            missing.Add(field);
            return 1;
        }

        BattlePowerGear? EquipmentBonus(string field, params string[] slots)
        {
            var candidates = equipped.Select(item => (Item: item, Definition: tables.FindEquipment(item.DefinitionId)))
                .Where(x => x.Definition is not null && slots.Contains(x.Definition.Slot, StringComparer.Ordinal))
                .ToArray();
            if (candidates.Length == 0) return null;
            if (candidates.Length == 1 && tables.EnhancementLevel(candidates[0].Item) is { } enhancement)
                return new(enhancement, candidates[0].Definition!.Stars);
            missing.Add(field);
            return null;
        }
    }

    /// <summary>Sum character estimates. No team buffs are recomposed or treated as real display evidence.</summary>
    public static PartyPowerEstimate? SumParty(IEnumerable<BattlePowerEstimate?> characters)
    {
        long total = 0;
        var any = false;
        var complete = true;
        foreach (var character in characters)
        {
            if (character is null) return null;
            any = true;
            total = checked(total + character.Value);
            complete &= character.IsComplete;
        }
        return any ? new(total, complete) : null;
    }

    private static int Accumulate(StatSheet sheet, Progress progress, Skills skills, bool fused,
        BattlePowerGear? exclusive, BattlePowerGear? talisman)
    {
        // Model provenance: docs/OUTERPLANE_BATTLE_POWER.md. Keep the individual
        // float32 assignments: evaluating as double and narrowing at the end
        // does not preserve the source model's integer result.
        static float GameRate(decimal value) => (float)decimal.Floor(value + 0.5m);
        var critical = MathF.Min(1000f, GameRate(sheet.CriticalChancePermille));
        var combinedDamage = GameRate(sheet.CriticalDamagePermille) + GameRate(sheet.DamageIncreasePermille);
        var offenseKnee = combinedDamage / 1000f;
        if (combinedDamage >= 2001f)
        {
            var remainder = 1f - MathF.Min(1f, (combinedDamage - 2000f) / 2500f);
            offenseKnee = 2.5f + 2f * (1f - remainder * remainder);
        }
        var hitWeight = (1000f + critical) * 0.001f;
        var piercingWeight = (1000f + 1.5f * GameRate(sheet.PenetrationPermille)) * 0.001f;
        var tempoWeight = 1f + sheet.Speed / 50f;
        var accuracyWeight = 1f + 1.7f * (sheet.Effectiveness / ((float)sheet.Effectiveness + 130f));
        var offensiveProduct = (float)sheet.Attack * hitWeight;
        offensiveProduct *= offenseKnee;
        offensiveProduct *= piercingWeight;
        offensiveProduct *= tempoWeight;
        offensiveProduct *= accuracyWeight;
        var offense = ((float)sheet.Attack + offensiveProduct) / 8f;

        var durability = (float)((long)sheet.MaxHp + sheet.Defense);
        var mitigation = GameRate(sheet.CriticalDamageReductionPermille) + GameRate(sheet.DamageReductionPermille);
        var defense = durability * (1.05f + 0.15f * (44000f / (durability + 44000f)));
        defense *= 1f + 0.25f * (mitigation / (mitigation + 200f));
        defense *= 1f + 0.25f * (sheet.Resistance / ((float)sheet.Resistance + 200f));

        var growth = progress.DisplayStars * 500L + progress.PlusSteps * 120L;
        var skillSteps = skills.First!.Value + skills.Second!.Value + skills.Ultimate!.Value + skills.ChainPassive!.Value - 4;
        var points = offense + defense;
        points += (float)growth + skillSteps * 100f;
        if (exclusive is { } ee) points += 100f * ee.Enhancement + 300f;
        if (talisman is { } charm) points += 100f * charm.Enhancement + 50f * charm.Stars;
        if (fused) points += 5000f;
        if (!float.IsFinite(points) || points < 0) throw new OverflowException("Score is outside its supported range.");
        return checked((int)MathF.Floor(points));
    }
}
