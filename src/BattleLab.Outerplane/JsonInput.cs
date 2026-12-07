using System.Globalization;
using System.Text.Json;

namespace BattleLab.Outerplane;

internal static class JsonInput
{
    internal static JsonElement Property(this JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : default;
    internal static bool Missing(this JsonElement element) => element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
    internal static IEnumerable<JsonProperty> Fields(this JsonElement element) =>
        element.ValueKind == JsonValueKind.Object ? element.EnumerateObject().ToArray() : [];
    internal static IEnumerable<JsonElement> Rows(this JsonElement element) =>
        element.ValueKind == JsonValueKind.Array ? element.EnumerateArray().ToArray() : [];
    internal static string? Text(this JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString() : null;
    internal static string? Key(this JsonElement element) => element.Text() ??
        (element.ValueKind == JsonValueKind.Number ? element.GetRawText() : null);
    internal static int? Int(this JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value) ? value : null;
    internal static decimal? Number(this JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var value) ? value : null;
    internal static ulong? Identity(this JsonElement element) =>
        ulong.TryParse(element.Key(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    internal static bool True(this JsonElement element) => element.ValueKind == JsonValueKind.True;
    internal static int? Nonnegative(this JsonElement element) => element.Int() is >= 0 and var value ? value : null;

    internal static JsonElement Parse(string? source, string name, List<Diagnostic> diagnostics)
    {
        if (source is null)
        {
            diagnostics.Add(new("missing-input", name, Impact.Incomplete));
            return default;
        }
        try
        {
            using var document = JsonDocument.Parse(source);
            if (HasDuplicateProperty(document.RootElement))
            {
                diagnostics.Add(new("duplicate-json-property", name, Impact.Invalid));
                return default;
            }
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            diagnostics.Add(new("invalid-json", name, Impact.Invalid));
            return default;
        }
    }

    private static bool HasDuplicateProperty(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
            return element.EnumerateArray().Any(HasDuplicateProperty);
        if (element.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().Any(field => !names.Add(field.Name) || HasDuplicateProperty(field.Value));
    }
}
