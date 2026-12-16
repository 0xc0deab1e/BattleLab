using System.Text.Json.Serialization;

namespace BattleLab.Outerplane;

public sealed record SpecPreviewGear(int DefinitionId, string? Name, string? Slot, int? Enhancement, int? Breakthrough);
public sealed record SpecPreviewRow(string Kind, string Status, bool Complete,
    IReadOnlyDictionary<string, string>? Stats, IReadOnlyList<SpecPreviewGear> Gear, IReadOnlyList<string> Diagnostics, SpecPreviewPower? DisplayPower)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpecPreviewEquipmentGrowth? Growth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpecPreviewCharacterGrowth? CharacterGrowth { get; init; }
}
public sealed record SpecPreviewEquipmentGrowth(bool BattleReady, string Slot,
    IReadOnlyList<SpecReforgeIncrement> Reforge, bool Activated);
public sealed record SpecPreviewCharacterGrowth(Progress Progress, Skills Skills);
public sealed record SpecGrowthEdit(ulong ItemId, SpecEquipmentGrowthRequest Growth);
public sealed record SpecGrowthCandidate(IReadOnlyList<SpecGrowthEdit> Edits);
public sealed record SpecPreviewPower(int Value, bool Complete);
public sealed record SpecPreviewResult(int Position, int DefinitionId, int EffectiveDefinitionId,
    IReadOnlyList<SpecLevelCap> LevelCaps, IReadOnlyList<SpecTranscendence> Ranks, IReadOnlyList<SpecPreviewRow> Rows)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SpecPreviewRow>? GrowthCandidates { get; init; }
}

/// <summary>A bounded comparison for one imported character. Not a solver or an operation that modifies the account.</summary>
public static class SpecPreview
{
    public static SpecPreviewResult Compare(StaticData tables, AccountState snapshot, int position,
        ulong? swapItemId = null, bool previewAscension = false, int? projectedEffectiveLevel = null, int? projectedRank = null,
        SpecEquipmentGrowthRequest? equipmentGrowth = null, IReadOnlyList<SpecGrowthCandidate>? growthCandidates = null,
        Skills? projectedSkills = null)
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
        else if (previewAscension || equipmentGrowth is not null)
            throw new ArgumentException("Select an equipment item for the growth comparison.");

        if (equipmentGrowth is not null && selected is not null)
            rows.Add(ProjectGear([new(selected.Id, equipmentGrowth)]));

        if (growthCandidates is { Count: > 32 })
            throw new ArgumentException("At most 32 equipment growth candidates can be compared.");

        SpecPreviewRow ProjectGear(IReadOnlyList<SpecGrowthEdit> edits)
        {
            if (edits.Count is < 1 or > 6 || edits.Select(x => x.ItemId).Distinct().Count() != edits.Count)
                throw new ArgumentException("A growth candidate requires one to six distinct items.");
            var diagnostics = new List<string>();
            var status = SpecConstraintStatus.ConformsToCheckedRules;
            var changed = new Dictionary<ulong, ItemInstance>();
            var slots = new List<string>();
            var unresolvedTierPassive = false;
            var activated = false;
            foreach (var edit in edits)
            {
                if (!snapshot.Items.TryGetValue(edit.ItemId, out var item) ||
                    item.Kind != ItemKind.Equipment || tables.FindEquipment(item.DefinitionId) is not { } identity)
                    throw new ArgumentException("Select known inventory equipment for the growth comparison.");
                slots.Add(identity.Slot);
                var transition = item.EquippedTo == actor.Id ? SpecEquipmentGrowth.Project(tables, item, edit.Growth)
                    : new SpecEquipmentTransition(SpecConstraintStatus.Undetermined, null, ["gear-growth-requires-currently-equipped-item"]);
                diagnostics.AddRange(transition.Reasons);
                if (transition.Status == SpecConstraintStatus.ViolatesCheckedRules ||
                    (status == SpecConstraintStatus.ConformsToCheckedRules && transition.Status == SpecConstraintStatus.Undetermined))
                    status = transition.Status;
                if (transition.Candidate is not { } grown) continue;
                changed.Add(item.Id, grown);
                activated |= grown.SingularityStep == 1 && item.SingularityStep == 0;
                unresolvedTierPassive |= grown.Breakthrough != item.Breakthrough &&
                    (tables.CombatPassives.Contains(identity.Id) ||
                     (tables.EquipmentPassives.TryGetValue(identity.Id, out var tiers) && tiers.Length == 0));
            }
            var after = original.Select(row => changed.GetValueOrDefault(row.Id, row)).ToArray();
            AssemblyResult? projected = null;
            var loadoutChecksComplete = false;
            if (changed.Count == edits.Count)
            {
                var rules = changed.Keys.ToDictionary(id => id, _ => SpecGearRules.OrdinaryReforge2026);
                var checkedInputs = SpecSpace.Validate(tables, actor, original, gearRules: rules);
                var checkedCandidate = SpecSpace.Validate(tables, actor, after, gearRules: rules);
                var loadoutDiagnostics = checkedInputs.Diagnostics.Concat(checkedCandidate.Diagnostics)
                    .Where(d => d.Code != "spec-acquisition-and-growth-not-proven").Select(d => d.Code).ToArray();
                diagnostics.AddRange(loadoutDiagnostics);
                if (checkedInputs.Feasibility == SpecFeasibility.RejectedByCheckedRules ||
                    checkedCandidate.Feasibility == SpecFeasibility.RejectedByCheckedRules)
                    status = SpecConstraintStatus.ViolatesCheckedRules;
                else
                {
                    loadoutChecksComplete = loadoutDiagnostics.Length == 0;
                    if (!loadoutChecksComplete) status = SpecConstraintStatus.Undetermined;
                    projected = SpecLoadout.Project(tables, snapshot, actor, after, includeDisplayPower: true);
                }
            }

            // Identical markers are insufficient for opaque tier-dependent effects.
            var effectsUnchanged = projected is not null && equipped.SnapshotProjection is { } before &&
                before.DeferredEffects.SequenceEqual(projected.DeferredEffects);
            if (projected is not null && !effectsUnchanged)
                diagnostics.Add("gear-growth-deferred-effects-changed");
            if (unresolvedTierPassive)
                diagnostics.Add("gear-growth-breakthrough-passive-not-resolved");
            var row = Row("equipment_growth", status == SpecConstraintStatus.ViolatesCheckedRules
                ? "RejectedByCheckedRules" : status.ToString(), projected, after, diagnostics);
            return row with { Growth = new(loadoutChecksComplete && !unresolvedTierPassive &&
                row.Complete && equipped.SnapshotProjection?.IsComplete == true && effectsUnchanged,
                string.Join(", ", slots), edits.Count == 1 ? edits[0].Growth.Reforge : [], activated) };
        }

        if (projectedEffectiveLevel.HasValue || projectedRank.HasValue || projectedSkills is not null)
        {
            var grown = actor with
            {
                Transcendence = projectedRank ?? actor.Transcendence,
                Skills = new(projectedSkills?.First ?? actor.Skills.First, projectedSkills?.Second ?? actor.Skills.Second,
                    projectedSkills?.Ultimate ?? actor.Skills.Ultimate, actor.Skills.ChainPassive)
            };
            var level = projectedEffectiveLevel is { } number ? new LevelOverride(number, "hypothetical spec comparison") : null;
            AddGrowth("growth", original);
            if (availableReplacement is not null) AddGrowth("growth_reassignment", availableReplacement);

            void AddGrowth(string kind, IReadOnlyList<ItemInstance> loadout)
            {
                var check = SpecSpace.Validate(tables, grown, loadout, level);
                var diagnostics = check.Diagnostics.Select(x => x.Code);
                var rejected = check.Feasibility == SpecFeasibility.RejectedByCheckedRules;
                var unknown = diagnostics.Any(x => x != "spec-acquisition-and-growth-not-proven");
                var projection = rejected || unknown ? null :
                    SpecLoadout.Project(tables, snapshot, grown, loadout, level, includeDisplayPower: true);
                rows.Add(Row(kind, rejected ? "RejectedByCheckedRules" : unknown ? "Undetermined" : "ConformsToCheckedRules",
                    projection, loadout, diagnostics) with { CharacterGrowth = projection?.Progress is { } progress
                        ? new(progress, grown.Skills) : null });
            }
        }
        return new(position, actor.DefinitionId, actor.EffectiveDefinitionId, profile?.LevelCaps ?? [],
            profile?.Ranks ?? [], rows.AsReadOnly())
        { GrowthCandidates = growthCandidates?.Select(row => ProjectGear(row.Edits)).ToArray() };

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
