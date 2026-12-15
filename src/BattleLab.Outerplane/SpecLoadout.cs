namespace BattleLab.Outerplane;

public enum SpecLoadoutStatus
{
    SnapshotEquipped,
    SnapshotInventory,
    ConformsToCheckedRules,
    RejectedByCheckedRules,
    Undetermined
}

public sealed record SpecLoadoutAssessment(SpecLoadoutStatus Status, SpecValidation Validation,
    IReadOnlyList<ulong> SnapshotItemIds, AssemblyResult? SnapshotProjection);

/// <summary>Evidence for a concrete candidate, not a solver, a live inventory query, or proof of reachable growth.</summary>
public static class SpecLoadout
{
    /// <summary>Use one imported account as a witness for an unchanged character and unchanged item rows.
    /// Reassignment assumes the selected items are available to this character, not to two builds at once.
    /// For unowned or future states only report the result of partial rule checks.</summary>
    public static SpecLoadoutAssessment Assess(StaticData tables, CharacterInstance character,
        IEnumerable<ItemInstance> gear, AccountState? snapshot = null,
        IReadOnlyDictionary<ulong, SpecGearRules>? gearRules = null,
        IReadOnlyDictionary<ulong, SpecOrigin>? origins = null,
        bool projectSnapshot = true, bool includeDisplayPower = false)
    {
        var candidate = gear.ToArray();
        var rules = SpecSpace.Validate(tables, character, candidate, gearRules: gearRules, origins: origins);
        SpecLoadoutAssessment NoWitness(SpecLoadoutStatus status) => new(status, rules, [], null);
        if (rules.Feasibility == SpecFeasibility.RejectedByCheckedRules)
            return NoWitness(SpecLoadoutStatus.RejectedByCheckedRules);

        if (snapshot is not null && snapshot.Characters.TryGetValue(character.Id, out var current) &&
            character == current && tables.FindCharacter(character.EffectiveDefinitionId) is not null &&
            candidate.All(row => row.Kind == ItemKind.Equipment && tables.FindEquipment(row.DefinitionId) is not null &&
                snapshot.Items.TryGetValue(row.Id, out var existing) && SameItem(row, existing)))
        {
            // Special owner restrictions are not proven by a template's slot alone.
            // Keep already-worn special items, but do not call a new assignment proven.
            if (candidate.Any(row => snapshot.Items[row.Id].EquippedTo != character.Id &&
                !SpecGearSpace.IsOrdinarySlot(tables.FindEquipment(row.DefinitionId)!.Slot)))
                return NoWitnessWith("spec-snapshot-special-reassignment-not-established");
            if (rules.Diagnostics.Any(d => d.Code == "spec-equipment-class-not-mapped") &&
                candidate.Any(row => snapshot.Items[row.Id].EquippedTo != character.Id))
                return NoWitnessWith("spec-snapshot-class-reassignment-not-established");

            var chosen = candidate.Select(x => x.Id).ToHashSet();
            var previous = snapshot.Items.Values.Where(x => x.EquippedTo == character.Id).Select(x => x.Id);
            var currentLoadout = chosen.SetEquals(previous);
            // Keep shared growth, synchro, and import diagnostics. Never mutate the caller's inventory.
            var projection = projectSnapshot ? Project(tables, snapshot, character, candidate, includeDisplayPower: includeDisplayPower) : null;
            return new(currentLoadout ? SpecLoadoutStatus.SnapshotEquipped : SpecLoadoutStatus.SnapshotInventory,
                rules, Array.AsReadOnly(chosen.Order().ToArray()), projection);
        }

        return NoWitness(rules.Diagnostics.Any(x => x.Code != "spec-acquisition-and-growth-not-proven")
            ? SpecLoadoutStatus.Undetermined : SpecLoadoutStatus.ConformsToCheckedRules);
        SpecLoadoutAssessment NoWitnessWith(string code) => new(SpecLoadoutStatus.Undetermined,
            rules with { Diagnostics = Array.AsReadOnly(rules.Diagnostics.Append(new Diagnostic(code, "build", Impact.Incomplete)).ToArray()) },
            [], null);

    }

    internal static AssemblyResult Project(StaticData tables, AccountState snapshot, CharacterInstance character,
        IReadOnlyList<ItemInstance> gear, LevelOverride? level = null, bool includeDisplayPower = false)
    {
        var items = snapshot.Items.ToDictionary(entry => entry.Key, entry => entry.Value.EquippedTo == character.Id
            ? entry.Value.WithOwner(null) : entry.Value);
        foreach (var item in gear) items[item.Id] = item.WithOwner(character.Id);
        var actors = snapshot.Characters.ToDictionary();
        actors[character.Id] = character;
        return StatAssembly.Compose(tables, snapshot with { Characters = actors, Items = items }, character.Id,
            new AssemblyOptions(EffectiveLevel: level), includeDisplayPower);
    }

    private static bool SameItem(ItemInstance candidate, ItemInstance actual) =>
        candidate with { EquippedTo = null, MainOptions = null, SubOptions = null } ==
        actual with { EquippedTo = null, MainOptions = null, SubOptions = null } &&
        SameRows(candidate.MainOptions, actual.MainOptions) && SameRows(candidate.SubOptions, actual.SubOptions);

    private static bool SameRows<T>(IReadOnlyList<T>? candidate, IReadOnlyList<T>? actual) =>
        candidate is null ? actual is null : actual is not null && candidate.SequenceEqual(actual);
}
