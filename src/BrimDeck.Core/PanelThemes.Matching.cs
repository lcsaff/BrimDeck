namespace BrimDeck.Core;

public static partial class PanelThemes
{
    public static ClockColor? ParseClockColor(string name) => name.Trim().ToLowerInvariant() switch
    {
        "default" or "white" => ClockColor.White, "amber" => ClockColor.Amber, "cyan" => ClockColor.Cyan, "pink" => ClockColor.Pink, "lime" => ClockColor.Lime,
        "custom" => ClockColor.Custom, "gradient" => ClockColor.Gradient, "cover" => ClockColor.Cover, _ => null
    };
    private static string ClockColorKey(ClockColor color) => color == ClockColor.White ? "default" : ClockColors.Key(color);

    public static void ApplyMatching(PanelPalette palette, DeckSettings settings, PanelPalette? previous = null)
    {
        foreach (var participant in settings.ThemeParticipants) participant.Match(settings, palette, previous);
    }

    public static bool PaletteChanged(PanelPalette previous, PanelPalette next, DeckSettings settings)
    {
        bool changed = false;
        foreach (var participant in settings.ThemeParticipants) changed |= participant.PaletteChanged(settings, previous, next);
        return changed;
    }
}
