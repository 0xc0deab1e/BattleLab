namespace BattleLab.Outerplane;

public enum SpecOrigin { Unspecified, OrdinaryDrop, GuaranteedLegendaryCraft, PrecisionCraft,
    LegendaryTransistoneAll, LegendaryTransistoneIndividual, DimensionalSupplyPickupBest,
    June2026IrregularAccessoryReward }
public enum SpecConstraintStatus { ConformsToCheckedRules, ViolatesCheckedRules, Undetermined }

public sealed record SpecAffixProfile(SpecOrigin Origin, IReadOnlyList<int>? OrderedUpperBound,
    IReadOnlyList<int>? DocumentedVector, string EvidenceKey);
public sealed record SpecAffixLine(int Initial, int Final);
public sealed record SpecAffixCheck(SpecConstraintStatus Status, IReadOnlyList<string> Reasons,
    int? Increments, int? SharedBudget);
public sealed record SpecAscensionPrerequisites(SpecConstraintStatus Status, IReadOnlyList<string> Reasons,
    int? EnhancementLevel, int? RequiredEnhancement, int? ReforgesUsed, int? RequiredReforges);
public sealed record SpecGearProfile(TableVersion Version, EquipmentIdentity Identity, string? ClassLimit, int? OrdinaryMaxEnhance,
    int? SingularityLevelsInTable, int? BaseReforgeBudget, int? ActivationReforgeBonus,
    int? MaxSegmentsPerAffixInTable, decimal? ActivationRawFactor, string Evidence);
public sealed record SpecOptionAxis(int OptionId, string SourceStat, string ApplyingType,
    string? AssemblyKey, bool? IsRate, decimal? PerSegmentRaw, bool Deferred);
public sealed record SpecSetTier(int Level, IReadOnlyList<int> Breakthroughs, SpecSetEffect? Two,
    SpecSetEffect? Four, bool IgnoreLowSet, IReadOnlyList<string> TwoCombat, IReadOnlyList<string> FourCombat);
public sealed record SpecSetEffect(string SourceStat, string ApplyingType, string? AssemblyKey, bool? IsRate,
    decimal? RawValue, bool Deferred);

/// <summary>Small projections and necessary constraints, not a generator of acquired gear.</summary>
public static class SpecGearSpace
{
    internal static string SlotKey(string? slot) => slot == "ooparts" ? "talisman" : slot ?? "";

    internal static bool IsOrdinarySlot(string slot) =>
        slot is "weapon" or "accessory" or "helmet" or "armor" or "gloves" or "boots";

    // Official Transistone (All) result types, mapped to BattleLab's existing assembly axes.
    // Not a pool for other acquisition routes or for retained rows of a partial reroll.
    public static IReadOnlyList<string> TransistoneAllAxes { get; } = Array.AsReadOnly(new[]
        { "atk", "atkPct", "def", "defPct", "dmgInc", "dmgRed", "hp", "hpPct", "chc", "chd", "effRate", "resRate", "spd" });

    internal static bool IsTransistoneAllAxis(string key) =>
        TransistoneAllAxes.Contains(key, StringComparer.Ordinal);

    private static IReadOnlyList<int> Vector(params int[] ranks) => Array.AsReadOnly(ranks);

    /// <summary>Source-specific rules for ordinary 6-star Legendary equipment only.
    /// A documented reward vector is not a bound on all rewards or on other pickup routes.</summary>
    public static SpecAffixProfile Affixes(SpecOrigin origin) => origin switch
    {
        SpecOrigin.OrdinaryDrop or SpecOrigin.GuaranteedLegendaryCraft or SpecOrigin.PrecisionCraft =>
            new(origin, Vector(4, 3, 3, 3), null, "ordinary-initial"),
        SpecOrigin.LegendaryTransistoneAll => new(origin, Vector(4, 3, 3, 3), null, "transistone-initial"),
        SpecOrigin.LegendaryTransistoneIndividual => new(origin, null, null, "transistone-initial"),
        SpecOrigin.DimensionalSupplyPickupBest => new(origin, null, Vector(4, 4, 3, 2), "dimensional-pickup-best"),
        SpecOrigin.June2026IrregularAccessoryReward => new(origin, null, Vector(4, 4, 3, 3), "irregular-gift-june"),
        _ => new(origin, null, null, "unknown-origin")
    };

    public static SpecGearProfile? Describe(StaticData tables, int definitionId)
    {
        if (!tables.Equipment.TryGetValue(definitionId, out var equipment)) return null;
        var gear = equipment.Identity;
        var ordinary = IsOrdinarySlot(gear.Slot);
        var curve = tables.Enhance.Curves.GetValueOrDefault($"{gear.Slot}|{gear.Grade}|{gear.Stars}");
        return new(tables.Version, gear, equipment.ClassLimit, curve is { Length: > 0 } ? curve.Length - 1 : null,
            ordinary && gear is { Stars: 6, Grade: "unique" } && tables.Enhance.SingularitySteps.Length > 0
                ? tables.Enhance.SingularitySteps.Length : null,
            ordinary && tables.ReforgeByStar.TryGetValue(gear.Stars, out var budget) ? budget : null,
            ordinary && gear is { Stars: 6, Grade: "unique" } ? tables.ReforgeAscendedBonus : null,
            ordinary ? tables.MaxReforgeSegments : null,
            ordinary && gear is { Stars: 6, Grade: "unique" } && tables.Enhance.SingularityActivation is { } factor
                ? (decimal)factor : null, "derived-table/not-live-verified");
    }

    /// <summary>Check the two documented preconditions on the pre-activation record of an
    /// ordinary six-star Legendary item. This does not check resources or predict the +15 effect.</summary>
    public static SpecAscensionPrerequisites CheckAscensionPrerequisites(StaticData tables, ItemInstance item)
    {
        var profile = Describe(tables, item.DefinitionId);
        if (item.Kind != ItemKind.Equipment ||
            profile is not { Identity: { Grade: "unique", Stars: 6 } } || !IsOrdinarySlot(profile.Identity.Slot))
            return new(SpecConstraintStatus.Undetermined, ["ascension-item-outside-documented-scope"],
                null, null, item.Smelting, null);

        var expectedLevel = tables.Enhance.Limit == profile.OrdinaryMaxEnhance ? tables.Enhance.Limit : null;
        var level = tables.EnhancementLevel(item);
        var budget = profile.BaseReforgeBudget;
        SpecAscensionPrerequisites Report(SpecConstraintStatus status, params string[] reasons) =>
            new(status, Array.AsReadOnly(reasons), level, expectedLevel, item.Smelting, budget);

        if (item.SingularityStep == 1)
            return Report(SpecConstraintStatus.ViolatesCheckedRules, "ascension-already-activated");
        if (item.SingularityStep != 0)
            return Report(SpecConstraintStatus.Undetermined, "ascension-missing-preactivation-record");
        if (item.SingularityLevel > 0)
            return Report(SpecConstraintStatus.ViolatesCheckedRules, "ascension-inactive-with-level");

        var failures = new List<string>();
        if (expectedLevel.HasValue && level.HasValue && level != expectedLevel)
            failures.Add("ascension-first-requires-max-enhancement");
        if (item.Smelting is < 0 || (budget.HasValue && item.Smelting.HasValue && item.Smelting != budget))
            failures.Add("ascension-first-requires-max-reforge");
        if (failures.Count > 0)
            return Report(SpecConstraintStatus.ViolatesCheckedRules, failures.ToArray());

        // The captured SmeltingCount is the pre-activation counter. Do not substitute
        // sums of displayed substat levels or infer this prerequisite from activated gear.
        if (expectedLevel is null || level is null || budget is null || item.Smelting is null)
            return Report(SpecConstraintStatus.Undetermined, "ascension-prerequisites-incomplete");
        return Report(SpecConstraintStatus.ConformsToCheckedRules);
    }

    /// <summary>Returns known stat/units for caller-supplied option IDs, not an item-specific roll pool.</summary>
    public static SpecOptionAxis? DescribeOption(StaticData tables, int optionId)
    {
        if (!tables.Options.TryGetValue(optionId, out var option)) return null;
        var axis = Axis(tables, option);
        return new(optionId, option.Stat, option.Apply, axis.AssemblyKey, axis.IsRate, axis.RawValue, axis.Deferred);
    }

    /// <summary>Projects one supplied main-option value, without making a claim about its slot pool.</summary>
    public static SpecOptionAxis? ProjectMain(StaticData tables, int definitionId, int optionId,
        int normalEnhancement, int breakthrough, int? singularitySteps = null)
    {
        var gear = Describe(tables, definitionId);
        var axis = DescribeOption(tables, optionId);
        if (gear?.OrdinaryMaxEnhance is not { } cap || axis?.PerSegmentRaw is not { } raw ||
            normalEnhancement < 0 || normalEnhancement > cap || breakthrough is < 0 or > 4)
            return null;
        if (singularitySteps is { } steps &&
            (steps < 0 || gear.SingularityLevelsInTable is not { } max || steps > max ||
                normalEnhancement != tables.Enhance.Limit))
            return null;
        return axis with { PerSegmentRaw = tables.Enhance.ScaleMain(raw, gear.Identity.Slot,
            normalEnhancement, breakthrough, singularitySteps.HasValue, singularitySteps ?? 0) };
    }

    /// <summary>Query the supplied derived gem-slot table. Unknown is not zero.</summary>
    public static int? GemSlotsAt(StaticData tables, int definitionId, int enhancement)
    {
        var gear = Describe(tables, definitionId);
        if (gear?.OrdinaryMaxEnhance is not { } cap || enhancement < 0 || enhancement > cap ||
            !tables.GemBaseByGrade.TryGetValue(gear.Identity.Grade, out var sockets) ||
            !tables.GemUnlocksBySlot.TryGetValue(gear.Identity.Slot, out var unlocks))
            return null;
        var total = sockets + unlocks.Where(x => x.Enhancement <= enhancement).Sum(x => (long)x.Added);
        return total <= int.MaxValue ? (int)total : null;
    }

    /// <summary>Describes source set tiers, not the active tier of a concrete build.</summary>
    public static IReadOnlyList<SpecSetTier> DescribeSet(StaticData tables, string setId) =>
        !tables.Sets.TryGetValue(setId, out var tiers) ? [] :
        Array.AsReadOnly(tiers.OrderBy(t => t.Level).Select(t => new SpecSetTier(t.Level,
            Array.AsReadOnly(t.Breakthroughs), t.Two is null ? null : Axis(tables, t.Two),
            t.Four is null ? null : Axis(tables, t.Four), t.IgnoreLowSet,
            Array.AsReadOnly(t.TwoCombat.Select(x => x.Key).ToArray()), Array.AsReadOnly(t.FourCombat.Select(x => x.Key).ToArray()))).ToArray());

    private static SpecSetEffect Axis(StaticData tables, Option option)
    {
        var resolved = tables.StatKeys.TryGetValue((option.Stat, option.Apply), out var axis);
        var deferred = !resolved || option.CombatOnly || option.Buff is not null ||
            option.Stat is "ST_HIT_AP" or "ST_KILL_AP" or "ST_ENTER_AP" ||
            !(StaticImport.Axes.Contains(axis.Key) || StaticImport.HasRateBucket(axis.Key)) ||
            axis.Percent != StaticImport.IsPercent(axis.Key);
        return new(option.Stat, option.Apply, resolved ? axis.Key : null,
            resolved ? axis.Percent : null, deferred ? null : option.Value, deferred);
    }

    /// <summary>Checks a complete four-line starting tuple and matched final positions against a shared
    /// budget. Ranks are visible 1..6. All lines are assumed present initially; this does not infer
    /// an equality between raw SmeltingCount and the sum of increases or recover a transform history.</summary>
    public static SpecAffixCheck Check(SpecOrigin origin, IReadOnlyList<SpecAffixLine> lines, int? sharedBudget)
    {
        var profile = Affixes(origin);
        if (lines.Count > 4 || sharedBudget is < 0)
            return new(SpecConstraintStatus.ViolatesCheckedRules, ["line-count-or-budget-out-of-range"], null, sharedBudget);
        if (lines.Any(l => l.Initial < 1 || l.Initial > 6 || l.Final < l.Initial || l.Final > 6))
            return new(SpecConstraintStatus.ViolatesCheckedRules, ["line-rank-out-of-range"], null, sharedBudget);
        if (lines.Count != 4)
            return new(SpecConstraintStatus.Undetermined, ["opening-or-missing-lines-not-modeled"], null, sharedBudget);

        var initial = lines.Select(l => l.Initial).OrderByDescending(l => l).ToArray();
        var spent = lines.Sum(l => l.Final - l.Initial);
        if (sharedBudget.HasValue && spent > sharedBudget)
            return new(SpecConstraintStatus.ViolatesCheckedRules, ["shared-reforge-budget-exceeded"], spent, sharedBudget);
        if (profile.OrderedUpperBound is { } cap && initial.Where((v, i) => v > cap[i]).Any())
            return new(SpecConstraintStatus.ViolatesCheckedRules, ["origin-initial-cap-exceeded"], spent, sharedBudget);
        if (profile.DocumentedVector is { } documented && !initial.SequenceEqual(documented))
            return new(SpecConstraintStatus.ViolatesCheckedRules, ["named-reward-vector-mismatch"], spent, sharedBudget);
        if (sharedBudget is null || profile is { OrderedUpperBound: null, DocumentedVector: null })
            return new(SpecConstraintStatus.Undetermined, ["origin-or-budget-not-established"], spent, sharedBudget);
        return new(SpecConstraintStatus.ConformsToCheckedRules, [], spent, sharedBudget);
    }

    /// <summary>Compares explicitly matched rows. An overflowing retained delta and an unmatched
    /// row cannot be validated without the actual transform/clamping rules.</summary>
    public static SpecAffixCheck CheckTransistone(IReadOnlyList<SpecAffixLine> before,
        IReadOnlyList<SpecAffixLine> after, int? budget, int? changedRow = null)
    {
        if (changedRow is < 0 or > 3)
            return new(SpecConstraintStatus.ViolatesCheckedRules, ["transistone-row-out-of-range"], null, budget);
        var starting = Check(SpecOrigin.Unspecified, before, budget);
        if (starting.Status == SpecConstraintStatus.ViolatesCheckedRules) return starting;
        var shape = Check(changedRow.HasValue ? SpecOrigin.LegendaryTransistoneIndividual :
            SpecOrigin.LegendaryTransistoneAll, after, budget);
        if (shape.Status == SpecConstraintStatus.ViolatesCheckedRules) return shape;
        if (before.Count != 4 || after.Count != 4)
            return new(SpecConstraintStatus.Undetermined, ["transistone-requires-matched-rows"], null, budget);
        if (changedRow is { } selected)
        {
            if (after[selected].Initial > 4)
                return new(SpecConstraintStatus.ViolatesCheckedRules, ["individual-transistone-ineligible-rank"], shape.Increments, budget);
            if (after[selected].Initial == 4 && after.Where((_, i) => i != selected).Any(l => l.Initial >= 4))
                return before[selected].Initial == 4
                    ? new(SpecConstraintStatus.Undetermined, ["transistone-existing-reward-rank4-not-modeled"], shape.Increments, budget)
                    : new(SpecConstraintStatus.ViolatesCheckedRules, ["individual-transistone-added-ineligible-rank4"], shape.Increments, budget);
        }
        var unverifiedOverflow = false;
        for (var i = 0; i < 4; i++)
        {
            if (changedRow is { } only && i != only && before[i] != after[i])
                return new(SpecConstraintStatus.ViolatesCheckedRules, ["individual-transistone-modifies-other-row"], shape.Increments, budget);
            var priorDelta = before[i].Final - before[i].Initial;
            if (after[i].Initial + priorDelta > 6) unverifiedOverflow = true;
            else if (after[i].Final - after[i].Initial != priorDelta)
                return new(SpecConstraintStatus.ViolatesCheckedRules, ["transistone-reforge-delta-not-retained"], shape.Increments, budget);
        }
        return unverifiedOverflow
            ? new(SpecConstraintStatus.Undetermined, ["transistone-cap-overflow-not-modeled"], shape.Increments, budget)
            : changedRow.HasValue && budget.HasValue
                ? new(SpecConstraintStatus.ConformsToCheckedRules, [], shape.Increments, budget) : shape;
    }

    /// <summary>Reference enumeration with labeled affix rows, at most 6^4 tuples. This is not a
    /// drop/transition probability model; every yielded tuple passes Check for the selected abstraction.</summary>
    public static IEnumerable<IReadOnlyList<SpecAffixLine>> EnumerateFinals(SpecOrigin origin,
        IReadOnlyList<int> initial, int sharedBudget)
    {
        var zero = initial.Select(rank => new SpecAffixLine(rank, rank)).ToArray();
        if (Check(origin, zero, sharedBudget).Status != SpecConstraintStatus.ConformsToCheckedRules)
            yield break;
        foreach (var item in Visit(0, sharedBudget)) yield return item;
        IEnumerable<IReadOnlyList<SpecAffixLine>> Visit(int i, int remaining)
        {
            if (i == zero.Length) { yield return Array.AsReadOnly((SpecAffixLine[])zero.Clone()); yield break; }
            var baseRank = zero[i].Initial;
            for (var final = baseRank; final <= 6 && final - baseRank <= remaining; final++)
            {
                zero[i] = new(baseRank, final);
                foreach (var item in Visit(i + 1, remaining - (final - baseRank))) yield return item;
            }
        }
    }
}
