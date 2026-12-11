using System.Globalization;
using System.Text.Json;

namespace BattleLab.Server;

internal static class ReplayPayload
{
    private static readonly HashSet<string> StaticFiles = [
        "version.json", "characters.json", "equipment.json", "exp-character.json", "char-level-max.json",
        "progression.json", "archive-bonus.json", "codex-curve.json", "enhance.json", "options.json",
        "gems.json", "buffs.json", "sets.json", "stat-keys.json", "singularity-options.json",
        "equipment-passives.json", "ee-passives.json", "multi-tier-passives.json", "sub-ticks.json", "items.json",
        "trust-buffs.json", "trust-character.json"
    ];
    private static readonly HashSet<string> PrivateFields = [
        "authorization", "accesstoken", "refreshtoken", "sessiontoken", "sessionid", "cookie", "setcookie",
        "password", "credentials", "apikey", "clientsecret", "email", "phonenumber", "credential"
    ];
    private static readonly HashSet<string> AnalysisFields = [
        "mode", "goals", "constraints", "horizon", "budget", "policy", "variables", "seeds", "minSuccess", "depth"
    ];

    public static JsonElement? Request(string kind, JsonElement? value)
    {
        var permitted = kind switch
        {
            "scenario" or "kifu" => new[] { "batch" },
            "analysis" => ["analyze_conditions", "diagnose_analysis"],
            "inverse-search" => ["inverse_search"],
            "gear-optimization" => ["optimize_gear"],
            "account-snapshot" => ["import_outerplane"],
            _ => Array.Empty<string>()
        };
        if (permitted.Length == 0 && value is null) return null;
        if (value is not { ValueKind: JsonValueKind.Object } request || !request.TryGetProperty("op", out var op) ||
            op.ValueKind != JsonValueKind.String || !permitted.Contains(op.GetString()))
            throw new ArgumentException("Supply the Runtime request for this resource kind.");
        CheckPrivateFields(request);
        var prepared = new Dictionary<string, object?> { ["op"] = op.GetString() };
        foreach (var field in request.EnumerateObject())
        {
            if (field.Name is "documents" or "observe" || AnalysisFields.Contains(field.Name) ||
                (kind == "gear-optimization" && field.Name is "actors" or "slots" or "objective"))
                prepared.Add(field.Name, field.Value);
        }
        if (kind == "gear-optimization") prepared.Add("inventory", Import(request.GetProperty("inventory"), false));
        if (kind == "account-snapshot")
            foreach (var (key, field) in Import(request, true)) prepared.Add(key, field);
        if (kind != "account-snapshot" && !prepared.ContainsKey("documents"))
            throw new ArgumentException("Provide the executable content and scenario documents.");
        return JsonSerializer.SerializeToElement(prepared);
    }

    public static void CheckPrivateFields(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in value.EnumerateArray()) CheckPrivateFields(child);
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in value.EnumerateObject())
            {
                var normalized = string.Concat(field.Name.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
                if (!seen.Add(field.Name) || PrivateFields.Contains(normalized))
                    throw new ArgumentException("Duplicate properties and private credential fields are invalid for storage.");
                CheckPrivateFields(field.Value);
            }
        }
    }

    private static Dictionary<string, object?> Import(JsonElement request, bool inventory)
    {
        var files = new List<object>();
        foreach (var entry in request.GetProperty("files").EnumerateArray())
        {
            var name = entry.GetProperty("file").GetString();
            using var source = JsonDocument.Parse(entry.GetProperty("source").GetString()!);
            var data = source.RootElement;
            object? cleaned = name switch
            {
                "user_character.json" => Account(data, "CharList",
                    "CharUID CharID FusionCharID FusionLevel Exp TransStar LevelMaxStep First Second Ultimate ChainPassive TrustExp ResetTrustLevel"),
                "user_item.json" => Account(data, "ItemList",
                    "ItemUID ItemID CharUID Exp BreakLimitLevel Quantity SmeltingCount IsLock SelectSubOptionNum SingularityStep SingularityLevel SingularityOptionID OptionList SubOptionList"),
                "user_gift.json" => Account(data, "GiftList", "GiftID Level"),
                "synchro_info.json" => Account(data, "SynchroList", "ID CharUID"),
                "user_archive.json" => Archive(data),
                not null when StaticFiles.Contains(name) && data.ValueKind is JsonValueKind.Array or JsonValueKind.Object => ValidateStatic(data),
                _ => throw new ArgumentException("Unsupported file for replay storage.")
            };
            files.Add(new { file = name, source = JsonSerializer.Serialize(cleaned) });
        }
        var version = request.GetProperty("version");
        var input = new Dictionary<string, object?>
        {
            ["version"] = new { schema = version.GetProperty("schema").GetInt32(), resource = version.GetProperty("resource").GetString(),
                hash = version.GetProperty("hash").GetString() },
            ["files"] = files
        };
        if (request.TryGetProperty("overrides", out var overrides) && overrides.ValueKind != JsonValueKind.Null)
            input["overrides"] = overrides.EnumerateArray().Select(row => new
            {
                position = row.GetProperty("position").GetInt32(), level = row.GetProperty("level").GetInt32()
            }).ToArray();
        if (inventory) input.Add("includeInventory", true);
        return input;
    }

    private static JsonElement ValidateStatic(JsonElement data)
    {
        CheckPrivateFields(data);
        return data;
    }

    private static Dictionary<string, object?> Account(JsonElement root, string list, string fields) =>
        new() { [list] = Rows(root.GetProperty(list), fields) };

    private static object?[] Rows(JsonElement rows, string fields) => rows.EnumerateArray().Select(row =>
    {
        var values = new Dictionary<string, object?>();
        foreach (var field in fields.Split(' '))
            if (row.TryGetProperty(field, out var value))
                values.Add(field, field switch
                {
                    "OptionList" or "RewardList" => Numbers(value),
                    "SubOptionList" => Rows(value, "OptionID Level BaseLevel"),
                    "CharUID" or "ItemUID" => Id(value),
                    _ => Number(value)
                });
        return (object?)values;
    }).ToArray();

    private static Dictionary<string, object?> Archive(JsonElement data)
    {
        var result = new Dictionary<string, object?>();
        foreach (var field in new[] { "ArchiveItemInfo", "ArchiveRelationRewardInfo" })
            if (data.TryGetProperty(field, out var rows)) result.Add(field, Numbers(rows));
        foreach (var (key, fields) in new[] { ("ArchiveCharacterRewardInfo", "CharacterID RewardList"),
                     ("ArchiveItemRewardInfo", "ItemSubType RewardLevel"), ("ArchiveEventDungeonInfo", "AreaID DungeonID") })
            if (data.TryGetProperty(key, out var rows)) result.Add(key, Rows(rows, fields));
        return result;
    }

    private static object? Id(JsonElement element) => element.ValueKind == JsonValueKind.String
        ? ulong.Parse(element.GetString()!, NumberStyles.None, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
        : element.GetUInt64();
    private static int? Number(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetInt32();
    private static int?[]? Numbers(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null :
        value.EnumerateArray().Select(Number).ToArray();
}
