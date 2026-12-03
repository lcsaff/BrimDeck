using System.Text.Json;
using System.Text.Json.Nodes;
using JsonValueNode = System.Text.Json.Nodes.JsonValue;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// A saved theme keeps its extension fields verbatim, including fields written by absent or newer packages.
[JsonConverter(typeof(ThemeChoices.Converter))]
public sealed class ThemeChoices
{
    private JsonObject _values = new();
    public sealed class AppColors
    {
        public string Theme { get; set; } = "";
        public string Warning { get; set; } = "";
        public string Critical { get; set; } = "";
    }

    public bool Contains(string key) => _values.ContainsKey(key);

    public T Get<T>(string key, Func<T> initial)
    {
        if (_values[key] is JsonValueNode value && value.TryGetValue<T>(out var cached)) return cached;
        var result = _values[key] is { } stored ? stored.Deserialize<T>() : initial();
        if (result == null) result = initial();
        if (!typeof(T).IsValueType && typeof(T) != typeof(string)) Set(key, result);
        return result!;
    }
    public void Set<T>(string key, T value) => _values[key] = JsonValueNode.Create(value);

    // Flat theme files used these names before plugin preferences. Their accessors remain source-compatible.
    public Dictionary<string, AppColors> Apps { get => Get(nameof(Apps), static () => new Dictionary<string, AppColors>()); set => Set(nameof(Apps), value); }
    public ClockStyle ClockStyle { get => Get(nameof(ClockStyle), static () => ClockStyle.Minimal); set => Set(nameof(ClockStyle), value); }
    public ClockColor ClockColor { get => Get(nameof(ClockColor), static () => ClockColor.White); set => Set(nameof(ClockColor), value); }
    public string ClockCustomColor { get => Get(nameof(ClockCustomColor), static () => ClockColors.DefaultCustom); set => Set(nameof(ClockCustomColor), value); }
    public List<string> ClockGradient { get => Get(nameof(ClockGradient), static () => new List<string>()); set => Set(nameof(ClockGradient), value); }

    public ThemeChoices Copy() => new() { _values = (JsonObject)_values.DeepClone() };
    public static ThemeChoices From(DeckSettings settings)
    {
        var row = new ThemeChoices();
        foreach (var participant in settings.ThemeParticipants) participant.Capture(settings, row);
        return row;
    }

    public void ApplyTo(DeckSettings settings)
    {
        foreach (var participant in settings.ThemeParticipants) participant.Restore(settings, this);
    }

    public sealed class Converter : JsonConverter<ThemeChoices>
    {
        public override ThemeChoices Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            new() { _values = JsonNode.Parse(ref reader) as JsonObject ?? throw new JsonException("Expected a theme preferences object.") };
        public override void Write(Utf8JsonWriter writer, ThemeChoices value, JsonSerializerOptions options) => value._values.WriteTo(writer, options);
    }
}

public interface IThemePreferencesProvider
{
    IThemePreferences ThemePreferences { get; }
}

public interface IThemePreferences
{
    void Capture(DeckSettings settings, ThemeChoices row);
    bool Restore(DeckSettings settings, ThemeChoices row);
    void Match(DeckSettings settings, PanelPalette palette, PanelPalette? previous);
    void RestoreShared(DeckSettings settings, ThemeChoices row, bool clearMissing) { }
    bool PaletteChanged(DeckSettings settings, PanelPalette previous, PanelPalette next) => false;
}

public sealed partial class DeckSettings
{
    internal Func<IEnumerable<IThemePreferences>>? ActiveThemePreferences { get; set; }
    internal IEnumerable<IThemePreferences> ThemeParticipants => ActiveThemePreferences?.Invoke() ?? [];
}

public static partial class PanelThemes
{
    internal static void SaveChoices(DeckSettings target, DeckSettings source, string theme)
    {
        foreach (var participant in source.ThemeParticipants)
        {
            if (!target.ThemeChoices.TryGetValue(theme, out var row)) target.ThemeChoices[theme] = row = new();
            participant.Capture(source, row);
        }
    }

    internal static void RestoreShared(DeckSettings target, ThemeChoices row, bool clearMissing)
    {
        foreach (var participant in target.ThemeParticipants) participant.RestoreShared(target, row, clearMissing);
    }

    public static void SwitchTheme(DeckSettings settings, string from, PanelPalette? previous, string to, PanelPalette next)
    {
        from = NormalizeId(from); to = NormalizeId(to);
        settings.PanelTheme = to;
        if (from == to) return;
        SaveChoices(settings, settings, from);
        settings.ThemeChoices.TryGetValue(to, out var saved);
        foreach (var participant in settings.ThemeParticipants)
            if (saved is null || !participant.Restore(settings, saved)) participant.Match(settings, next, previous);
    }

    public static void ForgetTheme(DeckSettings settings, string id) => settings.ThemeChoices.Remove(NormalizeId(id));
}
