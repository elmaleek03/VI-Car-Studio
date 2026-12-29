using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GTA6TechStudio.Services;

/// <summary>Reading JSON without a class for each: a missing value reads as empty, zero or false.</summary>
public static class JsonRead
{
    public static JsonNode? At(this JsonNode? n, string key) => n is JsonObject o && o.TryGetPropertyValue(key, out var v) ? v : null;
    public static JsonNode? At(this JsonNode? n, int index) => n is JsonArray a && index < a.Count ? a[index] : null;
    public static IEnumerable<JsonNode?> Each(this JsonNode? n) => n as JsonArray ?? Enumerable.Empty<JsonNode?>();
    public static int Count(this JsonNode? n) => (n as JsonArray)?.Count ?? 0;

    public static string S(this JsonNode? n) => n switch
    {
        null => "",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        _ => n.ToJsonString()
    };

    public static double? Num(this JsonNode? n) =>
        n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    public static long I(this JsonNode? n) => (long)(n.Num() ?? 0);

    public static bool B(this JsonNode? n) => n is JsonValue v && v.GetValueKind() switch
    {
        JsonValueKind.True => true,
        JsonValueKind.Number => n.Num() != 0,
        JsonValueKind.String => n.S().Length > 0,
        _ => false
    } || n is JsonObject;

}
