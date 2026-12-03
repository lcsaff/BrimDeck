using BrimDeck.Core;

namespace BrimDeck.Clock;

internal sealed class ClockThemePreferences : IThemePreferences
{
    public void Capture(DeckSettings settings, ThemeChoices row)
    {
        row.ClockStyle = settings.ClockStyle;
        row.ClockColor = settings.ClockColor;
        row.ClockCustomColor = settings.ClockCustomColor;
        row.ClockGradient = [.. settings.ClockGradient];
    }

    public bool Restore(DeckSettings settings, ThemeChoices row)
    {
        if (!row.Contains(nameof(ThemeChoices.ClockStyle)) && !row.Contains(nameof(ThemeChoices.ClockColor)) &&
            !row.Contains(nameof(ThemeChoices.ClockGradient)) && !row.Contains(nameof(ThemeChoices.ClockCustomColor))) return false;
        settings.ClockStyle = Enum.IsDefined(row.ClockStyle) ? row.ClockStyle : ClockStyle.Minimal;
        settings.ClockColor = row.ClockColor;
        settings.ClockCustomColor = row.ClockCustomColor;
        if (row.ClockGradient.Count == 3) settings.ClockGradient = [.. row.ClockGradient];
        return true;
    }

    public void Match(DeckSettings settings, PanelPalette palette, PanelPalette? previous)
    {
        if (previous is not null) PaletteChanged(settings, previous, palette);
        ApplyClock(palette, settings);
    }

    public bool PaletteChanged(DeckSettings settings, PanelPalette previous, PanelPalette next)
    {
        var current = settings.ClockGradient.Select(ThemeColor.Opaque).ToList();
        int preset = previous.ClockGradients.ToList().FindIndex(gradient => gradient.Stops.SequenceEqual(current, StringComparer.OrdinalIgnoreCase));
        if (preset < 0) return false;
        var stops = next.ClockGradients[Math.Min(preset, next.ClockGradients.Count - 1)].Stops;
        if (stops.SequenceEqual(current, StringComparer.OrdinalIgnoreCase)) return false;
        settings.ClockGradient = [.. stops];
        return true;
    }

    internal static void ApplyClock(PanelPalette palette, DeckSettings settings)
    {
        if (palette.Clock is not { } clock) return;
        if (ClockStyles.TryParse(clock.Style, out var style)) settings.ClockStyle = style;
        var chosen = PanelThemes.ParseClockColor(clock.Color);
        if (chosen is { } color) settings.ClockColor = color;
        if (chosen == ClockColor.Custom && clock.Custom.Length > 0) settings.ClockCustomColor = clock.Custom;
        if (chosen == ClockColor.Gradient && clock.Gradient is { Count: 3 } stops) settings.ClockGradient = [.. stops];
    }
}
