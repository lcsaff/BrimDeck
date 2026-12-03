using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// Stable field spellings, defaults and accepted numeric values of existing usage settings.
internal static class LegacyUsageSchema
{
    public static readonly ProviderId[] BuiltIns = [ProviderId.Claude, ProviderId.Codex, ProviderId.Antigravity, ProviderId.Cursor];
    public static readonly ProviderId[] UsageSources = [.. BuiltIns, ProviderId.ZCode, ProviderId.Dsh, ProviderId.Kimi, ProviderId.OpenCode, ProviderId.Pi, ProviderId.Hermes, ProviderId.CodeAgent, ProviderId.CommandCode, ProviderId.WorkBuddy, ProviderId.WorkBuddyAi, ProviderId.MiMo, ProviderId.Qoder, ProviderId.QoderCn, ProviderId.QwenWorkCn, ProviderId.QwenWork, ProviderId.Trae, ProviderId.TraeCn];
    public static bool IsQuotaSource(ProviderId source) => Enum.IsDefined(source) && source is not (ProviderId.Hermes or ProviderId.Pi);
    public static bool IsUsageSource(ProviderId source) => UsageSources.Contains(source);
    public static string Key(ProviderId id) => id switch
    {
        ProviderId.GlmChina => "glm-cn", ProviderId.GlmGlobal => "glm-global", ProviderId.NewApi => "newapi", ProviderId.Sub2Api => "sub2api", ProviderId.KimiApi => "kimi-api", ProviderId.KimiPlatform => "kimi-platform",ProviderId.OpenCodeGo => "opencode-go", ProviderId.CommandCodeApi => "commandcode-api", ProviderId.MiMoApi => "mimo-api", ProviderId.MiMoLinked => "mimo-linked", ProviderId.MiMoTokenPlan => "mimo-token-plan", ProviderId.QoderCn => "qoder-cn", ProviderId.QwenWorkCn => "qwenwork-cn", ProviderId.TraeCn => "trae-cn", ProviderId.VolcengineArk => "volcengine-ark", ProviderId.BytePlusArk => "byteplus-ark",
        _ => id.ToString().ToLowerInvariant()
    };
    // Console pages people copy from the address bar; everything from the first such segment on is dropped.
    private static readonly string[] FrontendPages = ["console", "dashboard", "panel", "login", "pricing", "keys"];
    public static string NormalizeSite(string site, bool removeV1 = true)
    {
        site = site.Trim().TrimEnd('/');
        if (removeV1 && Uri.TryCreate(site, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            int page = Array.FindIndex(segments, s => FrontendPages.Contains(s, StringComparer.OrdinalIgnoreCase));
            if (page >= 0) site = uri.GetLeftPart(UriPartial.Authority) + string.Concat(segments[..page].Select(s => "/" + s));
        }
        if (removeV1 && site.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) site = site[..^3].TrimEnd('/');
        return site;
    }
}

// Write stable source identifiers; existing numeric enum settings remain readable.
public sealed class QuotaSourceConverter : JsonConverter<ProviderId>
{
    public override ProviderId Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var id)) return (ProviderId)id;
        if (reader.TokenType == JsonTokenType.String)
        {
            var key = reader.GetString();
            foreach (var source in Enum.GetValues<ProviderId>().Where(LegacyUsageSchema.IsQuotaSource))
                if (string.Equals(key, LegacyUsageSchema.Key(source), StringComparison.OrdinalIgnoreCase) || string.Equals(key, source.ToString(), StringComparison.OrdinalIgnoreCase)) return source;
        }
        return (ProviderId)(-1);
    }
    public override void Write(Utf8JsonWriter writer, ProviderId value, JsonSerializerOptions options) => writer.WriteStringValue(LegacyUsageSchema.Key(value));
}
