using BrimDeck.Core;

namespace BrimDeck;

// A monitor color scheme as the panel draws it on the panel theme in use: ftop's palettes in their light or dark variant by the
// theme, or the theme's own colors (its accent and its cyan, pink and lime), or the custom colors over the scheme they start
// from, each moved just far enough to read on the theme's surface. The page is built again when the theme changes
// (Look.Generation is part of its key). The warning and critical colors are the collapsed readings' own settings, or the
// panel theme's.
internal static class MonitorThemeColors
{
    // look: the look of the panel the colors are drawn on; the main look by default (the settings window's previews).
    public static MonitorColors For(DeckSettings settings, PanelLook? look = null) => For(settings.MonitorPalette, settings.MonitorCustomColors, look) with
    {
        Warning = Warning(settings, look), Critical = Critical(settings, look)
    };
    // They color the readings' values too, so they are held to the text minimum (PanelThemes.LevelContrast).
    public static string Warning(DeckSettings settings, PanelLook? look = null)
    { var Look = look ?? PanelTheme.Main; return Drawn(Look, settings.CompactWarningColor ?? Look.WarningDefault, PanelThemes.LevelContrast); }
    public static string Critical(DeckSettings settings, PanelLook? look = null)
    { var Look = look ?? PanelTheme.Main; return Drawn(Look, settings.CompactCriticalColor ?? Look.CriticalDefault, PanelThemes.LevelContrast); }

    public static MonitorColors For(MonitorPalette palette, MonitorCustomColors custom, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        string Shown(string color) => Drawn(Look, color, PanelThemes.GraphicContrast);
        if (palette == MonitorPalette.Custom)
            return custom.Over(For(custom.Base == MonitorPalette.Custom ? MonitorPalette.Theme : custom.Base, custom, Look), Shown);
        var theme = Look.Current;
        if (palette == MonitorPalette.Theme)
            return MonitorColors.FromTheme(Shown(theme["accent"].ToString()),
                [.. new[] { ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Amber }.Select(color => Shown(theme.ClockPreset(color).ToString()))],
                Shown(Look.WarningDefault), Shown(Look.CriticalDefault));
        return MonitorColors.For(palette, theme.IsDark).Map(Shown);
    }
    // Opaque "#RRGGBB" as drawn on the theme, which ColorMath needs for the core groups' shades and for telling colors apart.
    private static string Drawn(PanelLook look, string color, double minimum) => ThemeColor.Opaque(look.Readable(ThemeColor.Opaque(color), minimum));

}
