using System.Globalization;
using System.Text.Json;

namespace BattleLab.Outerplane;

internal sealed record Transcend(int DisplayStars, int PlusSteps, int SkillLevel, StatBlock Stats);
internal sealed record Geas(string Source, Dictionary<int, StatBlock> Levels);
internal sealed record LevelCap(int Maximum, int Modifier);
internal sealed record CharacterDefinition(CharacterIdentity Identity, Dictionary<string, (int Min, int Max)> Base,
    Dictionary<int, StatBlock> Evolution, Dictionary<int, Transcend> Transcendence, StatBlock ClassPassive,
    Dictionary<int, StatBlock> Skill8, Dictionary<int, StatBlock>[] Skills,
    Dictionary<int, StatBlock> Fusion, Dictionary<int, Geas> Geas)
{
    internal AffinityDefinition? Affinity { get; init; }
    internal int? DailyGiftInfusionPermille { get; init; }
}
internal sealed record EquipmentDefinition(EquipmentIdentity Identity, decimal? EnchantCostRate, string? ClassLimit, string? MainGroup);
internal sealed record Option(string Stat, string Apply, decimal? Value, string? Buff, decimal? Factor, decimal? Max,
    bool CombatOnly, int? LevelThreshold, string? TargetElement = null);
internal sealed record EquipmentPassiveSource(Option?[][] Stats, string?[] Text);
internal sealed record SetCombatEffect(string Key, string? Type, string? Apply, string? Target, int? Value, string? Stat, string? Condition);
internal sealed record SetTier(int Level, int[] Breakthroughs, Option? Two, Option? Four, bool IgnoreLowSet,
    SetCombatEffect[] TwoCombat, SetCombatEffect[] FourCombat);
internal sealed record Enhancement(float? Factor, float? Breakthrough, int? Limit, float? SingularityActivation,
    float[] SingularitySteps, Dictionary<string, int[]> Curves)
{
    internal decimal ScaleMain(decimal raw, string slot, int level, int breakthrough, bool activated, int singularitySteps) =>
        slot == "ooparts" ? raw : StatMath.MainOption(raw, activated ? Limit!.Value : level,
            Factor!.Value, breakthrough, Breakthrough!.Value, activated ? SingularityActivation!.Value : 0,
            activated ? SingularitySteps.Take(singularitySteps) : []);
}

internal sealed class StatBlock
{
    private readonly Dictionary<string, decimal> values = new(StringComparer.Ordinal);
    internal decimal Get(string key) => values.GetValueOrDefault(key);
    internal void Add(string key, decimal amount) => values[key] = Get(key) + amount;
    internal void Add(StatBlock source)
    {
        foreach (var (key, amount) in source.values) Add(key, amount);
    }
}

public sealed class StaticData
{
    internal StaticData(TableVersion version) => Version = version;
    public TableVersion Version { get; }
    internal Dictionary<int, CharacterDefinition> Characters { get; init; } = [];
    internal Dictionary<int, EquipmentDefinition> Equipment { get; init; } = [];
    internal HashSet<int>? MaterialIds { get; init; }
    internal Dictionary<int, int> EvolutionLevels { get; init; } = [];
    internal Dictionary<string, LevelCap> LevelCaps { get; init; } = [];
    internal int[] Experience { get; init; } = [];
    internal Enhancement Enhance { get; init; } = new(null, null, null, null, [], []);
    internal Dictionary<string, int> GemBaseByGrade { get; init; } = [];
    internal Dictionary<string, (int Enhancement, int Added)[]> GemUnlocksBySlot { get; init; } = [];
    internal Dictionary<int, int> ReforgeByStar { get; init; } = [];
    internal int? ReforgeAscendedBonus { get; init; }
    internal int? MaxReforgeSegments { get; init; }
    internal Dictionary<int, Option> Options { get; init; } = [];
    internal Dictionary<int, Option> Gems { get; init; } = [];
    internal Dictionary<int, Option> SingularityOptions { get; init; } = [];
    internal Dictionary<string, Option?[]> Buffs { get; init; } = [];
    internal Dictionary<(string Stat, string Apply), (string Key, bool Percent)> StatKeys { get; init; } = [];
    internal Dictionary<int, EquipmentPassiveSource> EquipmentPassives { get; init; } = [];
    internal HashSet<int> CombatPassives { get; init; } = [];
    internal Dictionary<int, Option?[]> ExclusivePassives { get; init; } = [];
    internal Dictionary<string, SetTier[]> Sets { get; init; } = [];
    internal StatBlock[] ArchiveRates { get; init; } = [];
    internal (string Stat, int Amount)[] AffinityCandidates { get; init; } = [];
    internal int[] AffinityExperience { get; init; } = [];
    internal (int Count, int Level)[] ArchiveThresholds { get; init; } = [];
    public CharacterIdentity? FindCharacter(int id) => Characters.GetValueOrDefault(id)?.Identity;
    public EquipmentIdentity? FindEquipment(int id) => Equipment.GetValueOrDefault(id)?.Identity;
    internal LevelCap? CharacterLevelCap(CharacterIdentity character, int stage) => stage == 0
        ? new LevelCap(100, 0) : LevelCaps.GetValueOrDefault($"{character.BirthStars}|{stage}");
    public int? EnhancementLevel(ItemInstance item)
    {
        if (!Equipment.TryGetValue(item.DefinitionId, out var definition) ||
            item.Experience is not { } xp || item.Breakthrough is not (>= 0 and <= 4) ||
            item.SingularityStep is not (0 or 1) || item.SingularityLevel is not { } level ||
            level < 0 || level > Enhance.SingularitySteps.Length || (item.SingularityStep == 0 && level > 0))
            return null;
        var gear = definition.Identity;
        if (!Enhance.Curves.TryGetValue($"{gear.Slot}|{gear.Grade}|{gear.Stars}", out var curve))
            return null;
        if (item.SingularityStep == 1) return 10 + level;
        // GV802 pads lower-star talisman curves with zero thresholds. An unenhanced
        // item has zero Exp; the highest matching threshold would misread it as +10.
        return xp == 0 ? 0 : StatMath.LevelAt(xp, curve, (float)(definition.EnchantCostRate ?? 0));
    }
    // Invert the same (possibly cost-adjusted) threshold lookup used by assembly.
    // A skipped, unrepresentable or unknown exact level is not a projection.
    internal int? ExperienceAtEnhancement(ItemInstance item, int level)
    {
        if (item.SingularityStep != 0 ||
            EnhancementLevel(item with { Experience = int.MaxValue }) < level)
            return null;
        var low = 0;
        var high = int.MaxValue;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (EnhancementLevel(item with { Experience = middle }) >= level) high = middle;
            else low = middle + 1;
        }
        return EnhancementLevel(item with { Experience = low }) == level ? low : null;
    }
    public ItemKind ClassifyItem(int id) => Equipment.ContainsKey(id) ? ItemKind.Equipment :
        MaterialIds?.Contains(id) == true ? ItemKind.Material : ItemKind.Unclassified;
}

public static class StaticImport
{
    internal const int MaxSkillLevel = 5;
    internal const int MaxTranscendenceSkillLevel = 4;
    private static readonly string[] RequiredTables = [
        "version", "archive-bonus", "buffs", "char-level-max", "characters", "codex-curve", "ee-passives",
        "enhance", "equipment-passives", "equipment", "exp-character", "gems", "multi-tier-passives",
        "options", "progression", "sets", "singularity-options", "stat-keys", "sub-ticks",
        "trust-buffs", "trust-character"
    ];
    internal static readonly HashSet<string> Axes = new([
        "atk", "def", "hp", "spd", "eff", "res", "chc", "chd", "pen", "dmgInc", "dmgRed", "cdmgRed"
    ], StringComparer.Ordinal);
    internal static bool HasRateBucket(string key) => key is "atkPct" or "defPct" or "hpPct" or "spdPct" or "effRate" or "resRate";
    internal static bool IsPercent(string key) => key is "chc" or "chd" or "pen" or "dmgInc" or "dmgRed" or "cdmgRed" || HasRateBucket(key);

    public static Imported<StaticData> Read(Func<string, string?> supply, TableVersion expected)
    {
        var diagnostics = new List<Diagnostic>();
        var tables = new Dictionary<string, JsonElement>();
        foreach (var name in RequiredTables)
        {
            var value = JsonInput.Parse(supply(name + ".json"), name, diagnostics);
            var expectedKind = name is "archive-bonus" or "codex-curve" or "exp-character" or "trust-buffs" or "trust-character"
                ? JsonValueKind.Array : JsonValueKind.Object;
            if (value.ValueKind != expectedKind) diagnostics.Add(new("invalid-table-shape", name, Impact.Invalid));
            tables[name] = value;
        }
        var version = tables["version"];
        if (expected.Schema != 2 || version.Property("schema").Int() != expected.Schema ||
            version.Property("resVersion").Text() != expected.Resource || version.Property("hash").Text() != expected.Hash ||
            string.IsNullOrWhiteSpace(expected.Resource) || string.IsNullOrWhiteSpace(expected.Hash))
            diagnostics.Add(new("unsupported-table-version", "version", Impact.Invalid));
        if (diagnostics.Count != 0) return new(null, diagnostics);

        Dictionary<int, T> ById<T>(JsonElement values, string location, Func<JsonElement, string, T> read)
        {
            var rows = new Dictionary<int, T>();
            foreach (var field in values.Fields())
            {
                var path = location + "/" + field.Name;
                if (!int.TryParse(field.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                    id <= 0 || rows.ContainsKey(id))
                    diagnostics.Add(new("invalid-or-duplicate-table-id", path, Impact.Invalid));
                else rows.Add(id, read(field.Value, path));
            }
            return rows;
        }
        int RequiredInt(JsonElement row, string key, string path)
        {
            if (row.Property(key).Nonnegative() is { } value) return value;
            diagnostics.Add(new("missing-or-invalid-table-value", path + "/" + key, Impact.Invalid));
            return -1;
        }
        StatBlock Block(JsonElement row, string path)
        {
            var block = new StatBlock();
            foreach (var field in row.Fields().Where(x => Axes.Contains(x.Name) || HasRateBucket(x.Name)))
            {
                if (field.Value.Number() is { } value) block.Add(field.Name, IsPercent(field.Name) ? value * 10 : value);
                else diagnostics.Add(new("invalid-stat-value", path + "/" + field.Name, Impact.Invalid));
            }
            return block;
        }
        CharacterDefinition Character(JsonElement row, string path)
        {
            var id = int.Parse(path.AsSpan(path.LastIndexOf('/') + 1), CultureInfo.InvariantCulture);
            var ing = row.Property("ingredients");
            var baseline = new Dictionary<string, (int Min, int Max)>();
            foreach (var key in new[] { "atk", "def", "hp", "spd", "eff", "res", "chc", "chd" })
            {
                var axis = ing.Property("base").Property(key);
                var min = RequiredInt(axis, "min", path + "/" + key);
                var max = RequiredInt(axis, "max", path + "/" + key);
                if (max < min) diagnostics.Add(new("invalid-base-range", path + "/" + key, Impact.Invalid));
                baseline[key] = (min, max);
            }
            Dictionary<int, StatBlock> Blocks(string key) => ById(ing.Property(key), path + "/" + key, Block);
            Dictionary<int, StatBlock> SparsePassive(string key, int maxLevel)
            {
                var rows = ing.Property(key);
                var location = path + "/" + key;
                if (rows.ValueKind != JsonValueKind.Object)
                    diagnostics.Add(new("invalid-passive-table", location, Impact.Invalid));
                var blocks = ById(rows, location, (row, where) =>
                {
                    if (row.ValueKind != JsonValueKind.Object)
                        diagnostics.Add(new("invalid-passive-row", where, Impact.Invalid));
                    return Block(row, where);
                });
                foreach (var level in blocks.Keys.Where(level => level > maxLevel))
                    diagnostics.Add(new("invalid-passive-level", location + "/" + level, Impact.Invalid));
                return blocks;
            }
            return new(new(id, RequiredInt(row, "star", path), row.Property("element").Text(), row.Property("cls").Text())
                { Name = row.Property("name").Text(), Variant = row.Property("nickname").Text() },
                baseline, Blocks("evoByLevel"),
                ById(ing.Property("transcendByStar"), path + "/transcendByStar", (r, where) =>
                    new Transcend(RequiredInt(r, "showUIStar", where), RequiredInt(r, "starPlus", where),
                        RequiredInt(r, "skillLevel", where), Block(r, where))),
                Block(ing.Property("classPassive"), path), SparsePassive("skill8ByLevel", MaxTranscendenceSkillLevel),
                [SparsePassive("s1ByLevel", MaxSkillLevel), SparsePassive("s2ByLevel", MaxSkillLevel),
                    SparsePassive("s3ByLevel", MaxSkillLevel)], Blocks("corePassiveByFusion"),
                ById(ing.Property("geasByNode"), path + "/geasByNode", (r, where) =>
                    new Geas(r.Property("source").Text() ?? "", ById(r.Property("levels"), where, Block))))
            {
                Affinity = ReadAffinity(row.Property("trust"), path),
                DailyGiftInfusionPermille = ReadInfusion(row.Property("giftInfusion"), path)
            };
        }
        AffinityDefinition? ReadAffinity(JsonElement row, string path)
        {
            if (row.Missing()) return null;
            var stat = row.Property("stat").Text();
            var steps = row.Property("steps").Rows().Select(step =>
            {
                var fields = step.Rows().ToArray();
                return fields.Length == 2
                    ? (Level: fields[0].Nonnegative() ?? -1, Amount: fields[1].Nonnegative() ?? -1)
                    : (Level: -1, Amount: -1);
            }).ToArray();
            if (stat is not ("atk" or "def" or "hp") ||
                !steps.Select(x => x.Level).SequenceEqual(new[] {20, 40, 60, 80, 100}) ||
                steps.Any(x => x.Amount is <= 0 or > 100_000))
            {
                diagnostics.Add(new("invalid-affinity-rewards", path + "/trust", Impact.Invalid));
                return null;
            }
            return new(stat, steps);
        }
        int? ReadInfusion(JsonElement row, string path)
        {
            if (row.Missing()) return null;
            if (row.Nonnegative() is > 0 and <= 1000 and var amount) return amount;
            diagnostics.Add(new("invalid-daily-gift-infusion", path + "/giftInfusion", Impact.Invalid));
            return null;
        }
        Option? ReadOption(JsonElement row, string path)
        {
            if (row.Missing()) return null;
            var stat = row.Property("st").Text();
            var apply = row.Property("ap").Text();
            var buff = row.Property("buffId").Text();
            if ((stat is null || apply is null) && !(stat is null && apply is null && buff is { Length: > 0 }))
            {
                diagnostics.Add(new("invalid-option", path, Impact.Invalid));
                return null;
            }
            return new(stat ?? "", apply ?? "", row.Property("v").Number(), buff, row.Property("f").Number(),
                row.Property("max").Number(), row.Property("combatOnly").True(), row.Property("levelThreshold").Nonnegative(),
                row.Property("targetElement").Text());
        }
        Option?[] OptionRows(JsonElement rows, string path) => rows.Rows().Select(row => ReadOption(row, path)).ToArray();
        Dictionary<int, Option> OptionTable(string name) => ById(tables[name], name, ReadOption)
            .Where(x => x.Value is not null).ToDictionary(x => x.Key, x => x.Value!);
        int[] Integers(JsonElement rows, string where) => rows.Rows().Select((row, index) =>
        {
            if (row.Nonnegative() is { } n) return n;
            diagnostics.Add(new("invalid-integer-row", where + "/" + index, Impact.Invalid));
            return -1;
        }).ToArray();
        var gear = ById(tables["equipment"], "equipment", (row, path) =>
        {
            var id = int.Parse(path.AsSpan(path.LastIndexOf('/') + 1), CultureInfo.InvariantCulture);
            if (row.Property("slot").Text() is not { Length: > 0 } || row.Property("grade").Text() is not { Length: > 0 })
                diagnostics.Add(new("missing-slot-or-grade", path, Impact.Invalid));
            return new EquipmentDefinition(new(id, row.Property("slot").Text() ?? "", row.Property("grade").Text() ?? "",
                RequiredInt(row, "star", path), row.Property("armorSetId").Key())
                { Name = row.Property("name").Text() }, row.Property("enchantCostRate").Number(),
                row.Property("classLimit").Text(), row.Property("mainGroup").Key());
        });
        var sets = new Dictionary<string, SetTier[]>();
        foreach (var field in tables["sets"].Fields())
        {
            var path = "sets/" + field.Name;
            sets[field.Name] = field.Value.Property("levels").Rows().Select(r =>
            {
                var effects = r.Property("combatEffects");
                SetCombatEffect[] Combat(string key) => effects.Property(key).Rows().Select(effect => new SetCombatEffect(
                    effect.Property("buffId").Text() ?? effect.Property("type").Text() ?? key,
                    effect.Property("type").Text(), effect.Property("ap").Text(), effect.Property("target").Text(),
                    effect.Property("v").Int(), effect.Property("st").Text(), effect.Property("cond").Text())).ToArray();
                return new SetTier(RequiredInt(r, "level", path), Integers(r.Property("breakLimitCounts"), path),
                    ReadOption(r.Property("p2"), path), ReadOption(r.Property("p4"), path), r.Property("ignoreLowSet").True(),
                    Combat("p2"), Combat("p4"));
            }).ToArray();
        }
        foreach (var (id, item) in gear)
            if (item.Identity.ArmorSet is { } set && !sets.ContainsKey(set))
                diagnostics.Add(new("missing-armor-set", "equipment/" + id, Impact.Invalid));
        var buffs = tables["buffs"].Fields().ToDictionary(x => x.Name, x => OptionRows(x.Value, "buffs/" + x.Name));
        var options = OptionTable("options");
        foreach (var (id, option) in options)
            if (option.Buff is { } buff && !buffs.ContainsKey(buff))
                diagnostics.Add(new("missing-option-buff", "options/" + id, Impact.Invalid));
        var keys = new Dictionary<(string, string), (string, bool)>();
        foreach (var stat in tables["stat-keys"].Fields())
        foreach (var apply in stat.Value.Fields())
            if (apply.Value.Property("key").Text() is { } key)
                keys[(stat.Name, apply.Name)] = (key, apply.Value.Property("percent").True());
        var enhance = tables["enhance"];
        var singularity = enhance.Property("singularity");
        var reforge = enhance.Property("reforge");
        var gems = enhance.Property("gemSlots");
        var gemBaseByGrade = new Dictionary<string, int>(StringComparer.Ordinal);
        var gemUnlocks = new Dictionary<string, (int Enhancement, int Added)[]>(StringComparer.Ordinal);
        foreach (var field in gems.Property("baseByGrade").Fields())
            if (field.Value.Nonnegative() is { } slots) gemBaseByGrade[field.Name] = slots;
        foreach (var field in gems.Property("unlocks").Fields())
        {
            var rows = field.Value.Rows().Select(r => (r.Property("enhanceLevel").Nonnegative(),
                r.Property("slots").Nonnegative())).ToArray();
            if (field.Value.ValueKind == JsonValueKind.Array && rows.All(r => r.Item1.HasValue && r.Item2.HasValue))
                gemUnlocks[field.Name] = rows.Select(r => (r.Item1!.Value, r.Item2!.Value)).ToArray();
        }
        // Optional late additions to schema 2, used by research queries only.
        // Do not change Import acceptance or substitute Gear Solver fallback defaults.
        var reforgeByStar = new Dictionary<int, int>();
        foreach (var field in reforge.Property("countByStar").Fields())
            if (int.TryParse(field.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var stars) &&
                stars is >= 1 and <= 6 && field.Value.Nonnegative() is { } amount)
                reforgeByStar.TryAdd(stars, amount);
        var curves = enhance.Property("expCurves").Fields().ToDictionary(x => x.Name, x => Integers(x.Value, "enhance/" + x.Name));
        var xp = Integers(tables["exp-character"], "exp-character");
        if (xp.Length <= 100 || !Sorted(xp)) diagnostics.Add(new("invalid-experience-curve", "exp-character", Impact.Invalid));
        foreach (var (name, curve) in curves)
            if (curve.Length == 0 || !Sorted(curve)) diagnostics.Add(new("invalid-enhance-curve", "enhance/" + name, Impact.Invalid));
        var materials = supply("items.json") is { } rawItems
            ? ById(JsonInput.Parse(rawItems, "items", diagnostics), "items", (_, _) => true).Keys.ToHashSet() : null;
        var data = new StaticData(expected)
        {
            Characters = ById(tables["characters"], "characters", Character), Equipment = gear, MaterialIds = materials,
            Experience = xp, Options = options, Buffs = buffs, StatKeys = keys, Sets = sets,
            EvolutionLevels = ById(tables["progression"].Property("evoUnlockLevel"), "progression",
                (row, path) => row.Nonnegative() ?? InvalidInt(path)),
            LevelCaps = tables["char-level-max"].Fields().ToDictionary(row => row.Name, row => new LevelCap(
                RequiredInt(row.Value, "maxLevel", "char-level-max/" + row.Name),
                RequiredInt(row.Value, "statModifierAfter100", "char-level-max/" + row.Name))),
            Enhance = new(Float(enhance, "enhanceFactor"), Float(enhance, "tierFactor"), RequiredInt(enhance, "maxEnhanceLevel", "enhance"),
                Float(singularity, "activation"), singularity.Property("steps").Rows()
                    .Select((r, i) => (float)(r.Number() ?? InvalidInt("enhance/singularity/" + i))).ToArray(), curves),
            GemBaseByGrade = gemBaseByGrade, GemUnlocksBySlot = gemUnlocks,
            ReforgeByStar = reforgeByStar,
            ReforgeAscendedBonus = reforge.Property("ascendedBonus").Nonnegative(),
            MaxReforgeSegments = reforge.Property("maxTicksPerSub").Nonnegative(),
            Gems = OptionTable("gems"), SingularityOptions = OptionTable("singularity-options"),
            EquipmentPassives = ById(tables["equipment-passives"], "equipment-passives", (row, path) =>
                new EquipmentPassiveSource(
                    row.Property("statsByTier").Rows().Select(tier => OptionRows(tier, path)).ToArray(),
                    row.Property("textByTier").Rows().Select(text => text.Text()).ToArray())),
            CombatPassives = ById(tables["multi-tier-passives"], "multi-tier-passives", (_, _) => true).Keys.ToHashSet(),
            ExclusivePassives = ById(tables["ee-passives"], "ee-passives", OptionRows),
            AffinityCandidates = tables["trust-buffs"].Rows()
                .Where(row => row.Property("apply").Text() == "OAT_ADD")
                .Select(row => (Stat: row.Property("stat").Text(), Amount: row.Property("value").Nonnegative()))
                .Where(row => (row.Stat is "ST_ATK" or "ST_DEF" or "ST_HP") && row.Amount is > 0 and <= 100_000)
                .Select(row => (row.Stat!, row.Amount!.Value)).Distinct().OrderBy(row => row.Item1).ThenBy(row => row.Item2).ToArray(),
            AffinityExperience = AffinityRules.ValidCurve(tables["trust-character"].Rows()
                .Select(row => row.Nonnegative() ?? -1).ToArray()),
            ArchiveRates = tables["codex-curve"].Rows().Select(row => Block(row, "codex-curve")).ToArray(),
            ArchiveThresholds = tables["archive-bonus"].Rows().Select(row =>
                (RequiredInt(row, "requiredCount", "archive-bonus"), RequiredInt(row, "level", "archive-bonus"))).ToArray()
        };
        if (data.Characters.Count == 0 || data.ArchiveRates.Length == 0 ||
            data.LevelCaps.Values.Any(cap => cap.Maximum < 100 || cap.Maximum >= xp.Length) ||
            data.ArchiveThresholds.Any(row => row.Level < 0 || row.Level >= data.ArchiveRates.Length))
            diagnostics.Add(new("invalid-progression-reference", "static", Impact.Invalid));
        return new(diagnostics.Any(x => x.Impact == Impact.Invalid) ? null : data, diagnostics);

        int InvalidInt(string path)
        {
            diagnostics.Add(new("missing-or-invalid-table-value", path, Impact.Invalid));
            return -1;
        }
        float? Float(JsonElement row, string key) => (float)(row.Property(key).Number() ?? InvalidInt("enhance/" + key));
        static bool Sorted(int[] values) => values.Zip(values.Skip(1)).All(pair => pair.First <= pair.Second);
    }
}
