namespace BattleLab.Outerplane;

public sealed record SpecReforgeIncrement(int Row, int Increments);
public sealed record SpecEquipmentGrowthRequest(int? Enhancement, int? Breakthrough, bool Activate,
    IReadOnlyList<SpecReforgeIncrement> Reforge);
public sealed record SpecEquipmentTransition(SpecConstraintStatus Status, ItemInstance? Candidate,
    IReadOnlyList<string> Reasons);
public sealed record SpecReforgeLimit(int Row, int Increments, string? IncreasingAxis);
public sealed record SpecGrowthLimits(IReadOnlyList<int> Enhancements, IReadOnlyList<int> Breakthroughs,
    int? RemainingReforges, IReadOnlyList<SpecReforgeLimit> ReforgeRows, SpecGrowthActivation? Activation,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Unresolved);
public sealed record SpecGrowthActivation(int Enhancement, int Reforges);

/// <summary>A single, finite conditional outcome from a captured item. This does not
/// predict roll probabilities, resources, newly opened lines, rerolls or actual ownership.</summary>
public static class SpecEquipmentGrowth
{
    private const int MaxBreakthrough = 4;
    private const int MaxReforgeIncrement = 5;

    // Probe transitions without assembling stats. These limits describe the
    // captured item only, and do not certify the resulting whole loadout.
    public static SpecGrowthLimits? SearchLimits(StaticData tables, ItemInstance source)
    {
        if (source.EquippedTo is null || GrowthProfile(tables, source) is not { } profile) return null;

        var unresolved = new Dictionary<string, IReadOnlyList<string>>();
        var enhancements = new List<int>();
        var breakthroughs = new List<int>();
        var reforgeRows = new List<SpecReforgeLimit>();
        ItemInstance? Probe(string mechanism, SpecEquipmentGrowthRequest request)
        {
            var result = Project(tables, source, request);
            if (result.Status == SpecConstraintStatus.Undetermined && result.Candidate is null)
                unresolved[mechanism] = unresolved.GetValueOrDefault(mechanism, []).Concat(result.Reasons).Distinct().ToArray();
            return result.Candidate;
        }

        var current = tables.EnhancementLevel(source);
        if (current is { } level && profile.OrdinaryMaxEnhance is { } max)
        {
            for (var target = level + 1; target <= Math.Min(15, max); target++)
                if (Probe("enhancement", new(target, null, false, [])) is not null) enhancements.Add(target);
        }
        else unresolved["enhancement"] = ["gear-growth-enhancement-source-or-curve-missing"];

        if (source.Breakthrough is { } breakthrough)
        {
            for (var target = Math.Max(0, breakthrough + 1); target <= MaxBreakthrough; target++)
                if (Probe("breakthrough", new(null, target, false, [])) is not null) breakthroughs.Add(target);
        }
        else unresolved["breakthrough"] = ["gear-growth-incomplete-source"];

        var remaining = RemainingReforges(profile, source, out var failure);
        if (failure?.Status == SpecConstraintStatus.Undetermined) unresolved["reforge"] = failure.Reasons;
        if (remaining > 0)
        {
            for (var row = 1; row <= Math.Min(4, source.SubOptions!.Count); row++)
            {
                if (source.SubOptions[row - 1].Id <= 0) continue;
                for (var step = 1; step <= Math.Min(remaining.Value, MaxReforgeIncrement); step++)
                {
                    if (Probe("reforge", new(null, null, false, [new(row, step)])) is null) break;
                    if (step == 1)
                    {
                        // Direction only. Final deltas depend on the assembled loadout.
                        var option = SpecGearSpace.DescribeOption(tables, source.SubOptions[row - 1].Id);
                        var axis = option is { Deferred: false, PerSegmentRaw: > 0 } ? option.AssemblyKey switch
                        {
                            "spd" or "spdPct" => "speed",
                            "hp" or "hpPct" => "max_hp",
                            "atk" or "atkPct" => "attack",
                            "def" or "defPct" => "defense",
                            _ => null
                        } : null;
                        reforgeRows.Add(new(row, step, axis));
                    }
                    else reforgeRows[^1] = reforgeRows[^1] with { Increments = step };
                }
            }
        }

        SpecGrowthActivation? activation = null;
        var prerequisites = SpecGearSpace.CheckAscensionPrerequisites(tables, source);
        if (source.SingularityStep == 0 && current is not null && prerequisites.RequiredEnhancement is { } required &&
            (required == current || enhancements.Contains(required)) && remaining is { } count &&
            failure is null && count <= reforgeRows.Sum(row => row.Increments))
        {
            var fill = new List<SpecReforgeIncrement>();
            var left = count;
            foreach (var row in reforgeRows)
            {
                if (left == 0) break;
                var step = Math.Min(left, row.Increments);
                fill.Add(new(row.Row, step));
                left -= step;
            }
            if (Probe("activate", new(required, null, true, fill)) is not null)
                activation = new(required, count);
        }
        else if (prerequisites.Status == SpecConstraintStatus.Undetermined ||
            source.SingularityStep == 0 && (current is null || prerequisites.RequiredEnhancement is null ||
                failure?.Status == SpecConstraintStatus.Undetermined || unresolved.ContainsKey("reforge") ||
                unresolved.ContainsKey("enhancement")))
            unresolved["activate"] = ["gear-growth-activation-prerequisites-incomplete"];

        return new(enhancements, breakthroughs, remaining, reforgeRows, activation, unresolved);
    }

    private static SpecGearProfile? GrowthProfile(StaticData tables, ItemInstance source)
    {
        var profile = SpecGearSpace.Describe(tables, source.DefinitionId);
        return source.Kind == ItemKind.Equipment && profile is { Identity: { Stars: 6, Grade: "unique" } }
            && SpecGearSpace.IsOrdinarySlot(profile.Identity.Slot) ? profile : null;
    }

    private static int? RemainingReforges(SpecGearProfile profile, ItemInstance source, out SpecEquipmentTransition? failure)
    {
        failure = null;
        if (source.SubOptions is null || source.Smelting is not { } used ||
            profile.BaseReforgeBudget is not { } baseBudget)
        {
            failure = new(SpecConstraintStatus.Undetermined, null, ["gear-growth-reforge-counter-or-table-missing"]);
            return null;
        }
        var budget = source.SingularityStep == 1 ? (long?)baseBudget + profile.ActivationReforgeBonus : baseBudget;
        if (budget is null)
        {
            failure = new(SpecConstraintStatus.Undetermined, null, ["gear-growth-reforge-activation-budget-missing"]);
            return null;
        }
        if (used < 0 || used > budget)
        {
            failure = new(SpecConstraintStatus.ViolatesCheckedRules, null, ["gear-growth-shared-reforge-budget-exceeded"]);
            return 0;
        }
        return (int)(Math.Min(budget.Value, int.MaxValue) - used);
    }

    public static SpecEquipmentTransition Project(StaticData tables, ItemInstance source, SpecEquipmentGrowthRequest request)
    {
        SpecEquipmentTransition Reject(params string[] reasons) =>
            new(SpecConstraintStatus.ViolatesCheckedRules, null, reasons);
        SpecEquipmentTransition Unknown(params string[] reasons) =>
            new(SpecConstraintStatus.Undetermined, null, reasons);
        if (GrowthProfile(tables, source) is not { } profile)
            return Unknown("gear-growth-outside-ordinary-legendary");
        if (tables.EnhancementLevel(source) is not { } current ||
            source.SingularityOption is null || source.Breakthrough is not { } breakthrough)
            return Unknown("gear-growth-incomplete-source");

        var candidate = source;
        if (request.Enhancement is { } enhancement && enhancement != current)
        {
            if (enhancement < current) return Reject("gear-growth-enhancement-decrease");
            if (source.SingularityStep != 0)
                return Unknown("gear-growth-post-activation-enhancement-not-modeled");
            if (profile.OrdinaryMaxEnhance is not { } max)
                return Unknown("gear-growth-enhancement-curve-missing");
            if (enhancement > max) return Reject("gear-growth-enhancement-above-curve");
            if (tables.ExperienceAtEnhancement(source, enhancement) is not { } xp)
                return Unknown("gear-growth-enhancement-threshold-missing");
            candidate = candidate with { Experience = xp };
        }
        if (request.Breakthrough is { } target && target != breakthrough)
        {
            if (target < breakthrough || target > MaxBreakthrough) return Reject("gear-growth-invalid-breakthrough-target");
            // Tables can assemble the requested tier, but do not establish the
            // item-specific transition or its resources. Do not certify it.
            candidate = candidate with { Breakthrough = target };
        }

        if (request.Reforge.Count > 0)
        {
            if (request.Reforge.Count > 4 || request.Reforge.Any(x => x.Row < 1 || x.Increments is < 1 or > MaxReforgeIncrement) ||
                request.Reforge.Select(x => x.Row).Distinct().Count() != request.Reforge.Count)
                return Reject("gear-growth-invalid-reforge-selection");
            var remaining = RemainingReforges(profile, source, out var failure);
            if (failure is not null) return failure;
            var increments = request.Reforge.Sum(x => x.Increments);
            if (increments > remaining)
                return Reject("gear-growth-shared-reforge-budget-exceeded");

            // Row numbers retain the captured SubOptionList order, including
            // zero placeholders. Do not use the sum of displayed levels as the counter.
            var lines = source.SubOptions!.ToArray();
            foreach (var change in request.Reforge)
            {
                if (change.Row > lines.Length || lines[change.Row - 1].Id <= 0)
                    return Unknown("gear-growth-new-option-line-not-modeled");
                var line = lines[change.Row - 1];
                if (tables.Gems.ContainsKey(line.Id) ||
                    SpecGearSpace.DescribeOption(tables, line.Id) is not { Deferred: false, PerSegmentRaw: not null } ||
                    line.Level is not { } level || line.BaseLevel is not { } initial)
                    return Unknown("gear-growth-reforge-option-unresolved");
                var next = (long)level + change.Increments;
                if (initial < 0 || level < initial || next > 5)
                    return Reject("gear-growth-reforge-option-cap-exceeded");
                lines[change.Row - 1] = line with { Level = (int)next };
            }
            // Opening lines would affect available outcomes and the interpretation
            // of the counter; this projection is limited to existing full rolls.
            if (lines.Count(line => line.Id > 0 && !tables.Gems.ContainsKey(line.Id)) != 4)
                return Unknown("gear-growth-reforge-requires-four-existing-lines");
            candidate = candidate with { SubOptions = lines, Smelting = source.Smelting!.Value + increments };
        }

        if (request.Activate)
        {
            var prerequisite = SpecGearSpace.CheckAscensionPrerequisites(tables, candidate);
            if (prerequisite.Status != SpecConstraintStatus.ConformsToCheckedRules)
                return new(prerequisite.Status, null, prerequisite.Reasons);
            if (profile.ActivationRawFactor is null)
                return Unknown("gear-growth-activation-factor-missing");
            if (source.SingularityOption != 0)
                return Unknown("gear-growth-activation-source-option-conflict");
            candidate = candidate with { SingularityStep = 1, SingularityLevel = 0 };
        }
        if (candidate == source) return Reject("gear-growth-no-change");
        return request.Breakthrough is { } step && step != breakthrough
            ? new(SpecConstraintStatus.Undetermined, candidate, ["gear-growth-breakthrough-transition-not-established"])
            : new(SpecConstraintStatus.ConformsToCheckedRules, candidate, []);
    }
}
