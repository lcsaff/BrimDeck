using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

// Temporary adapter for the built-in compact layout and its settings previews.
internal static class ClockViews
{
    internal const string CompactId = "brimdeck.clock.compact", SettingsId = "brimdeck.clock.settings";

    internal static DesktopViewRequest Request(DeckSettings settings, PanelLook look, Color? cover, double scale) =>
        new(PluginSettings.Read(settings, "brimdeck.clock", settings.CurrentProfile), scale, look.Current, look.HighContrast,
            cover, look.Readable, Fonts.Panel, Fonts.Bundled);

    internal static FrameworkElement? Create(PluginRuntime? runtime, DeckSettings settings, PanelLook look, Color? cover,
        double scale, DateTime? previewTime = null)
    {
        var provider = runtime?.GetProvider<IDesktopViewFactory>(CompactId);
        return provider?.CreateView(CompactId, Request(settings, look, cover, scale) with { PreviewTime = previewTime });
    }
}

// Common color swatches used by the media settings and its compact equalizer.
internal static class SwatchBrushes
{
    public static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
    public static Color Preset(ClockColor color, PanelLook? look = null) =>
        PanelTheme.ToColor((look ?? PanelTheme.Main).Current.ClockPreset(color));

    public static Brush Fill(IReadOnlyList<Color> colors, bool diagonal = true)
    {
        if (colors.Count == 1) return new SolidColorBrush(colors[0]);
        var stops = new GradientStopCollection(colors.Select((color, i) => new GradientStop(color, (double)i / (colors.Count - 1))));
        return new LinearGradientBrush(stops, new Point(0, 0), diagonal ? new Point(1, 1) : new Point(1, 0));
    }

}
