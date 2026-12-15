namespace BattleLab.Outerplane;

public sealed record SpecPreviewGear(int DefinitionId, string? Name, string? Slot, int? Enhancement, int? Breakthrough);
public sealed record SpecPreviewRow(string Kind, string Status, bool Complete,
    IReadOnlyDictionary<string, string>? Stats, IReadOnlyList<SpecPreviewGear> Gear, IReadOnlyList<string> Diagnostics, SpecPreviewPower? DisplayPower);
public sealed record SpecPreviewPower(int Value, bool Complete);
public sealed record SpecPreviewResult(int Position, int DefinitionId, int EffectiveDefinitionId,
    IReadOnlyList<SpecLevelCap> LevelCaps, IReadOnlyList<SpecTranscendence> Ranks, IReadOnlyList<SpecPreviewRow> Rows);

/// <summary>A bounded comparison for one imported character. Not a solver or an operation that modifies the account.</summary>
public static class SpecPreview
{
    public static SpecPreviewResult Compare(StaticData tables, AccountState snapshot, int position,
        ulong? swapItemId = null, bool previewAscension = false, int? projectedEffectiveLevel = null, int? projectedRank = null)
    {
        if (position < 1 || position > snapshot.Characters.Count)
            throw new ArgumentException("Spec comparison requires an imported character position.");
        var actor = snapshot.Characters.Values.ElementAt(position - 1);
        var profile = SpecCharacterSpace.Describe(tables, actor.EffectiveDefinitionId);
        var original = snapshot.Items.Values.Where(item => item.EquippedTo == actor.Id).OrderBy(item => item.Id).ToArray();
        var equipped = SpecLoadout.Assess(tables, actor, original, snapshot, includeDisplayPower: true);
        var rows = new List<SpecPreviewRow> { Witness("equipped", equipped, original) };

        ItemInstance? selected = null;
        ItemInstance[]? availableReplacement = null;
        if (swapItemId is { } uid)
        {
            if (!snapshot.Items.TryGetValue(uid, out selected) || selected.Kind != ItemKind.Equipment ||
                tables.FindEquipment(selected.DefinitionId) is not { } item)
                throw new ArgumentException("Select a known inventory equipment item.");
            var replacement = original.Where(row =>
                    SpecGearSpace.SlotKey(tables.FindEquipment(row.DefinitionId)?.Slot) != SpecGearSpace.SlotKey(item.Slot))
                .Append(selected).ToArray();
            var reassignment = SpecLoadout.Assess(tables, actor, replacement, snapshot, includeDisplayPower: true);
            rows.Add(Witness("reassignment", reassignment, replacement));
            if (selected.EquippedTo is null && SpecGearSpace.IsOrdinarySlot(item.Slot)
                && reassignment.Status == SpecLoadoutStatus.SnapshotInventory)
                availableReplacement = replacement;

            if (previewAscension)
            {
                var prerequisite = SpecGearSpace.CheckAscensionPrerequisites(tables, selected);
                var ascended = selected with { SingularityStep = 1, SingularityLevel = 0, SingularityOption = null };
                var after = replacement.Select(row => row.Id == ascended.Id ? ascended : row).ToArray();
                if (prerequisite.Status != SpecConstraintStatus.ConformsToCheckedRules ||
                    reassignment.Status is not (SpecLoadoutStatus.SnapshotInventory or SpecLoadoutStatus.SnapshotEquipped))
                    rows.Add(Row("ascension", prerequisite.Status == SpecConstraintStatus.ViolatesCheckedRules ||
                        reassignment.Status == SpecLoadoutStatus.RejectedByCheckedRules
                            ? "RejectedByCheckedRules" : "Undetermined",
                        null, after, prerequisite.Reasons.Concat(reassignment.Validation.Diagnostics.Select(x => x.Code))));
                else
                    rows.Add(Row("ascension", "CheckedGrowthProjection", SpecLoadout.Project(tables, snapshot, actor, after, includeDisplayPower: true),
                        after, ["spec-ascension-cost-not-verified"]));
            }
        }
        else if (previewAscension) throw new ArgumentException("Select an equipment item for the ascension comparison.");

        if (projectedEffectiveLevel.HasValue || projectedRank.HasValue)
        {
            var grown = actor with { Transcendence = projectedRank ?? actor.Transcendence };
            var level = projectedEffectiveLevel is { } number ? new LevelOverride(number, "hypothetical spec comparison") : null;
            AddGrowth("growth", original);
            if (availableReplacement is not null) AddGrowth("growth_reassignment", availableReplacement);

            void AddGrowth(string kind, IReadOnlyList<ItemInstance> loadout)
            {
                var check = SpecSpace.Validate(tables, grown, loadout, level);
                var diagnostics = check.Diagnostics.Select(x => x.Code);
                var rejected = check.Feasibility == SpecFeasibility.RejectedByCheckedRules;
                var unknown = diagnostics.Any(x => x != "spec-acquisition-and-growth-not-proven");
                rows.Add(Row(kind, rejected ? "RejectedByCheckedRules" : unknown ? "Undetermined" : "ConformsToCheckedRules",
                    rejected || unknown ? null : SpecLoadout.Project(tables, snapshot, grown, loadout, level, includeDisplayPower: true), loadout, diagnostics));
            }
        }
        return new(position, actor.DefinitionId, actor.EffectiveDefinitionId, profile?.LevelCaps ?? [],
            profile?.Ranks ?? [], rows.AsReadOnly());

        SpecPreviewRow Witness(string kind, SpecLoadoutAssessment evidence, IReadOnlyList<ItemInstance> loadout) =>
            Row(kind, evidence.Status.ToString(), evidence.SnapshotProjection, loadout,
                evidence.Validation.Diagnostics.Where(x => x.Code != "spec-acquisition-and-growth-not-proven").Select(x => x.Code));

        SpecPreviewRow Row(string kind, string status, AssemblyResult? projection,
            IReadOnlyList<ItemInstance> loadout, IEnumerable<string> diagnostics)
        {
            var stats = projection is null ? null : BattleStatInput.FromAssembly(projection, true);
            return new(kind, status, projection?.IsComplete == true && stats is not null, stats?.ToDslFields(),
                Array.AsReadOnly(loadout.Select(row =>
                {
                    var definition = tables.FindEquipment(row.DefinitionId);
                    return new SpecPreviewGear(row.DefinitionId, definition?.Name, definition?.Slot,
                        tables.EnhancementLevel(row), row.Breakthrough);
                }).ToArray()),
                Array.AsReadOnly(diagnostics.Concat(projection?.Diagnostics.Select(x => x.Code) ?? []).Distinct().ToArray()),
                projection?.DisplayPower is { } power ? new(power.Value, power.IsComplete) : null);
        }
    }
}
