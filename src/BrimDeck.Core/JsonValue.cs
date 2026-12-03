using System.Globalization;
using System.Text.Json;

namespace BrimDeck.Core;

public static class JsonValue
{
    public static JsonElement Get(this JsonElement obj, string name) => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) ? v : default;
    public static string Text(this JsonElement obj) => obj.ValueKind == JsonValueKind.String ? obj.GetString() ?? "" : "";
    public static double? Number(this JsonElement obj)
    {
        if (obj.ValueKind == JsonValueKind.Number && obj.TryGetDouble(out var value) && double.IsFinite(value)) return value;
        if (obj.ValueKind == JsonValueKind.String && double.TryParse(obj.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value)) return value;
        return null;
    }
    public static long Count(this JsonElement obj) => (long)Math.Clamp(obj.Number() ?? 0, 0, 1e15);
    public static DateTimeOffset? Date(this JsonElement obj)
    {
        if (obj.Number() is { } epoch)
        {
            try { return DateTimeOffset.FromUnixTimeMilliseconds((long)(epoch > 100_000_000_000 ? epoch : epoch * 1000)); }
            catch (ArgumentOutOfRangeException) { return null; }
        }
        return DateTimeOffset.TryParse(obj.Text(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) ? dt : null;
    }
    public static IEnumerable<JsonElement> Items(this JsonElement obj) => obj.ValueKind == JsonValueKind.Array ? obj.EnumerateArray() : [];
}
