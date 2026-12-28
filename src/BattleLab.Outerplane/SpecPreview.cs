using System.Text.Json.Serialization;

namespace BattleLab.Outerplane;

public sealed record SpecPreviewGear(int DefinitionId, string? Name, string? Slot, int? Enhancement, int? Breakthrough, int? Singularity);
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
public sealed record SpecPreviewCharacterGrowth(Progress Progress, Skills Skills, bool BattleReady, int? FusionLevel);
public sealed record SpecGrowthEdit(ulong ItemId, SpecEquipmentGrowthRequest Growth);
public sealed record SpecGrowthCandidate(IReadOnlyList<SpecGrowthEdit> Edits);
public sealed record SpecPreviewPower(int Value, bool Complete);
public sealed record SpecPreviewResult(int Position, int DefinitionId, int EffectiveDefinitionId,
    IReadOnlyList<SpecLevelCap> LevelCaps, IReadOnlyList<SpecTranscendence> Ranks, IReadOnlyList<SpecPreviewRow> Rows)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SpecPreviewRow>? GrowthCandidates { get; init; }
    public IReadOnlyList<int> FusionStatRows { get; init; } = [];
}

/// <summary>A bounded comparison for one imported character. Not a solver or an operation that modifies the account.</summary>
public static class SpecPreview
{
    public static SpecPreviewResult Compare(StaticData tables, AccountState snapshot, int position,
        ulong? swapItemId = null, bool previewAscension = false, int? projectedEffectiveLevel = null, int? projectedRank = null,
        SpecEquipmentGrowthRequest? equipmentGrowth = null, IReadOnlyList<SpecGrowthCandidate>? growthCandidates = null,
        Skills? projectedSkills = null, int? projectedFusionLevel = null,
        int? projectedExclusiveEnhancement = null, int? projectedTalismanEnhancement = null)
    {
        if (position < 1 || position > snapshot.Characters.Count)
            throw new ArgumentException("Spec comparison requires an imported character position.");
        var actor = snapshot.Characters.Values.ElementAt(position - 1);
        var profile = SpecCharacterSpace.Describe(tables, actor.EffectiveDefinitionId);
        var original = snapshot.Items.Values.Where(item => item.EquippedTo == actor.Id).OrderBy(item => item.Id).ToArray();
        var equipped = SpecLoadout.Assess(tables, actor, original, snapshot, includeDisplayPower: true);
        var rows = new List<SpecPreviewRow> { Witness("equipped", equipped, original) };

        bool HasOpaquePassive(ItemInstance item) =>
            (tables.FindEquipment(item.DefinitionId) is { } identity &&
             GearAssembly.UnresolvedMultiTierPassive(tables, actor, identity, tables.EnhancementLevel(item)) is not null) ||
            (tables.EquipmentPassives.TryGetValue(item.DefinitionId, out var tiers) && tiers.Length == 0 &&
             !NormalEquipmentPassives.Supports(tables.FindEquipment(item.DefinitionId)?.Slot ?? "",
                 item.DefinitionId, item.Breakthrough));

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
                unresolvedTierPassive |= grown.Breakthrough != item.Breakthrough && HasOpaquePassive(grown);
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

        if (projectedEffectiveLevel.HasValue || projectedRank.HasValue || projectedSkills is not null ||
            projectedFusionLevel.HasValue || projectedExclusiveEnhancement.HasValue || projectedTalismanEnhancement.HasValue)
        {
            var grown = actor with
            {
                Transcendence = projectedRank ?? actor.Transcendence,
                FusionLevel = projectedFusionLevel ?? actor.FusionLevel,
                Skills = new(projectedSkills?.First ?? actor.Skills.First, projectedSkills?.Second ?? actor.Skills.Second,
                    projectedSkills?.Ultimate ?? actor.Skills.Ultimate, actor.Skills.ChainPassive)
            };
            var level = projectedEffectiveLevel is { } number ? new LevelOverride(number, "hypothetical spec comparison") : null;
            var fusionChanged = grown.FusionLevel != actor.FusionLevel;
            var fusionRows = actor.FusionDefinitionId.HasValue ? profile?.FusionStatRows ?? [] : [];
            AddGrowth("growth", original);
            if (availableReplacement is not null) AddGrowth("growth_reassignment", availableReplacement);

            void AddGrowth(string kind, IReadOnlyList<ItemInstance> loadout)
            {
                var inputDiagnostics = new List<string>();
                var projectedItems = loadout.ToArray();
                var changedSpecial = new List<int>();
                var unresolved = false;
                var rejected = false;
                ApplyEnhancement("exclusive", projectedExclusiveEnhancement);
                ApplyEnhancement("talisman", projectedTalismanEnhancement);
                if (projectedFusionLevel is { } fusion)
                {
                    if (!actor.FusionDefinitionId.HasValue || actor.FusionLevel is not { } current || fusion < current)
                    {
                        inputDiagnostics.Add("growth-fusion-requires-owned-form-and-forward-stage");
                        rejected = true;
                    }
                    else if (!fusionRows.Contains(fusion))
                    {
                        inputDiagnostics.Add("growth-fusion-stat-row-not-mapped");
                        unresolved = true;
                    }
                }
                var check = SpecSpace.Validate(tables, grown, projectedItems, level);
                inputDiagnostics.AddRange(check.Diagnostics.Select(x => x.Code));
                rejected |= check.Feasibility == SpecFeasibility.RejectedByCheckedRules;
                unresolved |= check.Diagnostics.Any(x => x.Code != "spec-acquisition-and-growth-not-proven");
                var projection = rejected || unresolved ? null :
                    SpecLoadout.Project(tables, snapshot, grown, projectedItems, level, includeDisplayPower: true);
                var effects = new List<string>();
                if (fusionChanged)
                    effects.Add("growth-fusion-stage-combat-effects-not-verified");
                if (projection is not null && equipped.SnapshotProjection is { } before &&
                    !before.DeferredEffects.SequenceEqual(projection.DeferredEffects))
                    effects.Add("growth-deferred-effects-changed");
                var beforeIds = original.Select(x => x.DefinitionId).ToHashSet();
                var afterIds = projectedItems.Select(x => x.DefinitionId).ToHashSet();
                var changedItems = original.Where(x => !afterIds.Contains(x.DefinitionId))
                    .Concat(projectedItems.Where(x => !beforeIds.Contains(x.DefinitionId) || changedSpecial.Contains(x.DefinitionId)));
                if (changedItems.Any(HasOpaquePassive))
                    effects.Add("growth-opaque-equipment-effects");
                var row = Row(kind, rejected ? "RejectedByCheckedRules" : unresolved ? "Undetermined" : "ConformsToCheckedRules",
                    projection, projectedItems, inputDiagnostics.Concat(effects));
                rows.Add(row with { CharacterGrowth = projection?.Progress is { } progress
                    ? new(progress, grown.Skills, row.Complete && equipped.SnapshotProjection?.IsComplete == true &&
                        effects.Count == 0, grown.FusionLevel) : null });

                void ApplyEnhancement(string slot, int? requested)
                {
                    if (requested is not { } target) return;
                    // Static OP tables call the talisman slot "ooparts".
                    var indices = Enumerable.Range(0, projectedItems.Length).Where(index =>
                        SpecGearSpace.SlotKey(tables.FindEquipment(projectedItems[index].DefinitionId)?.Slot) ==
                        SpecGearSpace.SlotKey(slot)).ToArray();
                    if (indices.Length != 1 || projectedItems[indices[0]].EquippedTo != actor.Id ||
                        target is < 0 or > 10)
                    {
                        inputDiagnostics.Add("growth-special-requires-one-equipped-item-and-valid-stage");
                        rejected = true;
                        return;
                    }
                    var index = indices[0];
                    var item = projectedItems[index];
                    var identity = tables.FindEquipment(item.DefinitionId)!;
                    var curve = tables.Enhance.Curves.GetValueOrDefault($"{identity.Slot}|{identity.Grade}|{identity.Stars}");
                    if (tables.EnhancementLevel(item) is not { } current || target < current ||
                        (target > current && (curve is null || target >= curve.Length || curve[target] <= 0 ||
                            curve[target] <= curve[target - 1])) ||
                        tables.ExperienceAtEnhancement(item, target) is not { } xp)
                    {
                        inputDiagnostics.Add("growth-special-enhancement-not-representable");
                        unresolved = true;
                        return;
                    }
                    if (target != current)
                    {
                        projectedItems[index] = item with { Experience = xp };
                        changedSpecial.Add(item.DefinitionId);
                    }
                }
            }
        }
        return new(position, actor.DefinitionId, actor.EffectiveDefinitionId, profile?.LevelCaps ?? [],
            profile?.Ranks ?? [], rows.AsReadOnly())
        {
            GrowthCandidates = growthCandidates?.Select(row => ProjectGear(row.Edits)).ToArray(),
            FusionStatRows = actor.FusionDefinitionId.HasValue ? profile?.FusionStatRows ?? [] : []
        };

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
                        tables.EnhancementLevel(row), row.Breakthrough, row.SingularityLevel);
                }).ToArray()),
                Array.AsReadOnly(diagnostics.Concat(projection?.Diagnostics.Select(x => x.Code) ?? []).Distinct().ToArray()),
                projection?.DisplayPower is { } power ? new(power.Value, power.IsComplete) : null);
        }
    }
}
