namespace BattleLab.Outerplane;

public sealed record SpecReforgeIncrement(int Row, int Increments);
public sealed record SpecEquipmentGrowthRequest(int? Enhancement, int? Breakthrough, bool Activate,
    IReadOnlyList<SpecReforgeIncrement> Reforge);
public sealed record SpecEquipmentTransition(SpecConstraintStatus Status, ItemInstance? Candidate,
    IReadOnlyList<string> Reasons);

/// <summary>A single, finite conditional outcome from a captured item. This does not
/// predict roll probabilities, resources, newly opened lines, rerolls or actual ownership.</summary>
public static class SpecEquipmentGrowth
{
    public static SpecEquipmentTransition Project(StaticData tables, ItemInstance source, SpecEquipmentGrowthRequest request)
    {
        SpecEquipmentTransition Reject(params string[] reasons) =>
            new(SpecConstraintStatus.ViolatesCheckedRules, null, reasons);
        SpecEquipmentTransition Unknown(params string[] reasons) =>
            new(SpecConstraintStatus.Undetermined, null, reasons);
        var profile = SpecGearSpace.Describe(tables, source.DefinitionId);
        if (source.Kind != ItemKind.Equipment ||
            profile is not { Identity: { Stars: 6, Grade: "unique" } } || !SpecGearSpace.IsOrdinarySlot(profile.Identity.Slot))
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
            if (target < breakthrough || target > 4) return Reject("gear-growth-invalid-breakthrough-target");
            // Tables can assemble the requested tier, but do not establish the
            // item-specific transition or its resources. Do not certify it.
            candidate = candidate with { Breakthrough = target };
        }

        if (request.Reforge.Count > 0)
        {
            if (request.Reforge.Count > 4 || request.Reforge.Any(x => x.Row < 1 || x.Increments is < 1 or > 5) ||
                request.Reforge.Select(x => x.Row).Distinct().Count() != request.Reforge.Count)
                return Reject("gear-growth-invalid-reforge-selection");
            if (source.SubOptions is null || source.Smelting is not { } used ||
                profile.BaseReforgeBudget is not { } baseBudget)
                return Unknown("gear-growth-reforge-counter-or-table-missing");
            var budget = source.SingularityStep == 1 ? (long?)baseBudget + profile.ActivationReforgeBonus : baseBudget;
            if (budget is null) return Unknown("gear-growth-reforge-activation-budget-missing");
            var total = used + (long)request.Reforge.Sum(x => x.Increments);
            if (used < 0 || total > budget || total > int.MaxValue)
                return Reject("gear-growth-shared-reforge-budget-exceeded");

            // Row numbers retain the captured SubOptionList order, including
            // zero placeholders. Do not use the sum of displayed levels as the counter.
            var lines = source.SubOptions.ToArray();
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
            candidate = candidate with { SubOptions = lines, Smelting = (int)total };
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
