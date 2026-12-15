using System.Text.Json;

namespace BattleLab.Outerplane;

public static class AccountImport
{
    public static Imported<AccountState> Read(AccountJson input, StaticData tables)
    {
        var diagnostics = new List<Diagnostic>();
        var characters = new Dictionary<ulong, CharacterInstance>();
        var items = new Dictionary<ulong, ItemInstance>();
        var repeatedCharacters = new HashSet<ulong>();
        var repeatedItems = new HashSet<ulong>();
        int equippedRows = 0;
        var characterRows = ReadList(input.Characters, "characters", "CharList");
        var itemRows = ReadList(input.Items, "items", "ItemList");
        if (characterRows is null || itemRows is null) return new(null, diagnostics);
        for (var index = 0; index < characterRows.Length; index++)
        {
            var row = characterRows[index];
            if (row.Property("CharUID").Identity() is not { } id || id == 0 ||
                row.Property("CharID").Int() is not { } definition || definition <= 0)
            {
                Add("invalid-character-id", $"characters/row-{index}", Impact.Invalid);
                continue;
            }
            var path = $"characters/{id}";
            var fusion = Required(row, "FusionCharID", path);
            var character = new CharacterInstance(id, definition, fusion is > 0 ? fusion : null,
                Required(row, "FusionLevel", path), Required(row, "Exp", path), Required(row, "TransStar", path),
                Required(row, "LevelMaxStep", path),
                new(Required(row, "First", path), Required(row, "Second", path), Required(row, "Ultimate", path),
                    Optional(row, "ChainPassive", path)),
                Optional(row, "TrustExp", path), Optional(row, "ResetTrustLevel", path));
            if (tables.FindCharacter(definition) is null) Add("missing-character-definition", path, Impact.Incomplete);
            if (character.FusionDefinitionId is { } fused && tables.FindCharacter(fused) is null)
                Add("missing-fusion-definition", path, Impact.Incomplete);
            if (!characters.TryAdd(id, character))
            {
                repeatedCharacters.Add(id);
                Add("duplicate-character-instance", path, Impact.Invalid);
            }
        }
        foreach (var id in repeatedCharacters) characters.Remove(id);

        for (var index = 0; index < itemRows.Length; index++)
        {
            var row = itemRows[index];
            var owner = row.Property("CharUID").Identity();
            if (owner > 0) equippedRows++;
            if (row.Property("ItemUID").Identity() is not { } id || id == 0 ||
                row.Property("ItemID").Int() is not { } definition || definition <= 0)
            {
                Add("invalid-item-id", $"items/row-{index}", Impact.Invalid);
                if (owner > 0) Add("unresolved-equipped-item", $"characters/{owner}", Impact.Incomplete);
                continue;
            }
            var path = $"items/{id}";
            var kind = tables.ClassifyItem(definition);
            if (owner is null) Add("invalid-equipped-owner", path, Impact.Invalid);
            if (owner is > 0 && !characters.ContainsKey(owner.Value)) Add("missing-equipped-owner", path, Impact.Incomplete);
            if (kind == ItemKind.Unclassified)
                Add(tables.MaterialIds is null ? "unclassified-item" : "missing-item-definition", path, Impact.Incomplete);
            else if (kind != ItemKind.Equipment && owner is > 0) Add("non-equipment-equipped", path, Impact.Invalid);
            var isGear = kind == ItemKind.Equipment;
            var main = isGear ? List(row, "OptionList", path)?.Select(x => x.Nonnegative() ?? -1).ToArray() : null;
            var sub = isGear ? List(row, "SubOptionList", path)?.Select(x => new SubOption(
                Required(x, "OptionID", path) ?? -1, Optional(x, "Level", path), Optional(x, "BaseLevel", path))).ToArray() : null;
            if (main?.Any(x => x < 0) is true) Add("invalid-main-option-id", path, Impact.Invalid);
            var item = new ItemInstance(id, definition, kind, owner is > 0 ? owner : null,
                isGear ? Required(row, "Exp", path) : Optional(row, "Exp", path),
                isGear ? Required(row, "BreakLimitLevel", path) : Optional(row, "BreakLimitLevel", path),
                Optional(row, "Quantity", path), Optional(row, "SmeltingCount", path), Optional(row, "IsLock", path),
                Optional(row, "SelectSubOptionNum", path),
                isGear ? Required(row, "SingularityStep", path) : null,
                isGear ? Required(row, "SingularityLevel", path) : null,
                isGear ? SingularityOption(row, path, tables.FindEquipment(definition)!.Slot) : null, main, sub);
            if (isGear)
            {
                foreach (var option in main ?? [])
                    if (option > 0 && !tables.Options.ContainsKey(option)) Add("missing-main-option", path, Impact.Incomplete);
                foreach (var option in sub ?? [])
                    if (option.Id > 0 && !tables.Options.ContainsKey(option.Id) && !tables.Gems.ContainsKey(option.Id))
                        Add("missing-sub-option", path, Impact.Incomplete);
                if (item.SingularityOption is > 0 and { } special && !tables.SingularityOptions.ContainsKey(special))
                    Add("missing-singularity-option", path, Impact.Incomplete);
            }
            if (!items.TryAdd(id, item))
            {
                repeatedItems.Add(id);
                Add("duplicate-item-instance", path, Impact.Invalid);
                if (owner > 0) Add("ambiguous-equipped-item", $"characters/{owner}", Impact.Invalid);
                if (items[id].EquippedTo is { } previous) Add("ambiguous-equipped-item", $"characters/{previous}", Impact.Invalid);
            }
        }
        foreach (var id in repeatedItems) items.Remove(id);
        foreach (var collision in items.Values.Where(x => x.Kind == ItemKind.Equipment && x.EquippedTo.HasValue)
            .GroupBy(x => (x.EquippedTo, tables.FindEquipment(x.DefinitionId)!.Slot)).Where(x => x.Count() > 1))
            Add("slot-collision", $"characters/{collision.Key.EquippedTo}/{collision.Key.Slot}", Impact.Incomplete);
        var gifts = ReadPairs(input.Gifts, "gifts", "GiftList", "GiftID", "Level");
        var synchro = ReadAssignments(input.Synchro);
        var archive = ReadArchive(input.Archive);
        var state = new AccountState(characters, items, gifts, archive, synchro, diagnostics.ToArray(),
            characterRows.Length, itemRows.Length, equippedRows);
        return new(state, state.Diagnostics);

        void Add(string code, string path, Impact impact) => diagnostics.Add(new(code, path, impact));
        int? SingularityOption(JsonElement row, string path, string slot)
        {
            const string legacyKey = "SingularityOptionID";
            const string currentKey = "SpecialOptionID";
            var current = row.Property(currentKey);
            // The newer field is overloaded by Chaos modules. Only ordinary
            // equipment known to the static kit can use this compatibility alias.
            if (!SpecGearSpace.IsOrdinarySlot(slot) || current.ValueKind == JsonValueKind.Undefined)
                return Required(row, legacyKey, path);

            var legacy = row.Property(legacyKey);
            if (legacy.ValueKind == JsonValueKind.Undefined)
                return Required(row, currentKey, path);
            if (current.Nonnegative() is { } value && legacy.Nonnegative() == value)
                return value;

            Add("conflicting-singularity-option-fields", path, Impact.Incomplete);
            return null;
        }
        int? Optional(JsonElement row, string key, string path)
        {
            var field = row.Property(key);
            if (field.Missing()) return null;
            if (field.Nonnegative() is { } value) return value;
            Add("invalid-account-value", path + "/" + key, Impact.Invalid);
            return null;
        }
        int? Required(JsonElement row, string key, string path)
        {
            if (row.Property(key).Nonnegative() is { } value) return value;
            Add("missing-or-invalid-account-value", path + "/" + key, Impact.Incomplete);
            return null;
        }
        JsonElement[]? List(JsonElement parent, string key, string path)
        {
            var field = parent.Property(key);
            if (field.ValueKind == JsonValueKind.Array) return field.Rows().ToArray();
            Add("missing-or-invalid-array", path + "/" + key, Impact.Incomplete);
            return null;
        }
        JsonElement[]? ReadList(string? source, string path, string key)
        {
            var root = JsonInput.Parse(source, path, diagnostics);
            return root.Missing() ? null : List(root, key, path);
        }
        Dictionary<int, int>? ReadPairs(string? source, string path, string key, string idKey, string valueKey)
        {
            if (ReadList(source, path, key) is not { } rows) return null;
            var before = diagnostics.Count;
            var pairs = Pairs(rows, path, idKey, valueKey);
            return before == diagnostics.Count ? pairs : null;
        }
        Dictionary<int, int> Pairs(JsonElement[] rows, string path, string idKey, string valueKey)
        {
            var pairs = new Dictionary<int, int>();
            foreach (var row in rows)
                if (row.Property(idKey).Int() is > 0 and { } id && row.Property(valueKey).Nonnegative() is { } number &&
                    pairs.TryAdd(id, number)) { }
                else Add("invalid-or-duplicate-account-key", path, Impact.Invalid);
            return pairs;
        }
        Dictionary<int, ulong>? ReadAssignments(string? source)
        {
            if (ReadList(source, "synchro", "SynchroList") is not { } rows) return null;
            var assignments = new Dictionary<int, ulong>();
            foreach (var row in rows)
            {
                if (row.Property("ID").Int() is not { } slot || slot <= 0 || row.Property("CharUID").Identity() is not { } character ||
                    !assignments.TryAdd(slot, character))
                    Add("invalid-or-duplicate-synchro-slot", "synchro", Impact.Invalid);
                else if (character > 0 && !characters.ContainsKey(character))
                    Add("missing-synchro-character", "synchro", Impact.Incomplete);
            }
            return assignments;
        }
        ArchiveState? ReadArchive(string? source)
        {
            var root = JsonInput.Parse(source, "archive", diagnostics);
            if (root.Missing()) return null;
            var known = new Dictionary<int, IReadOnlyList<int>>();
            int[] Integers(IEnumerable<JsonElement> rows, string path = "archive") => rows.Select(x =>
            {
                if (x.Nonnegative() is { } value) return value;
                Add("invalid-archive-value", path, Impact.Invalid);
                return -1;
            }).Where(x => x >= 0).ToArray();
            const string characterPath = "archive/ArchiveCharacterRewardInfo";
            var priorDiagnosticCount = diagnostics.Count;
            foreach (var row in List(root, "ArchiveCharacterRewardInfo", "archive") ?? [])
                if (row.Property("CharacterID").Int() is > 0 and { } id &&
                    known.TryAdd(id, Integers(List(row, "RewardList", characterPath) ?? [], characterPath + "/RewardList"))) { }
                else Add("invalid-or-duplicate-archive-character", characterPath, Impact.Invalid);
            var count = known.Values.SelectMany(rewards => rewards).Sum(value => (long)value);
            if (count > int.MaxValue) Add("archive-completion-count-overflow", characterPath, Impact.Invalid);
            int? completionCount = diagnostics.Count == priorDiagnosticCount ? (int)count : null;
            var events = new List<(int, int)>();
            foreach (var row in List(root, "ArchiveEventDungeonInfo", "archive") ?? [])
                if (row.Property("AreaID").Nonnegative() is { } area && row.Property("DungeonID").Nonnegative() is { } dungeon)
                    events.Add((area, dungeon));
                else Add("invalid-archive-event", "archive", Impact.Invalid);
            return new(Integers(List(root, "ArchiveItemInfo", "archive") ?? []), known,
                Pairs(List(root, "ArchiveItemRewardInfo", "archive") ?? [], "archive", "ItemSubType", "RewardLevel"),
                Integers(List(root, "ArchiveRelationRewardInfo", "archive") ?? []), events)
            {
                CharacterCompletionCount = completionCount
            };
        }
    }
}
