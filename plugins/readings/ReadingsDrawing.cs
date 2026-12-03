using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

// The bundled readings views use their panel's inherited look for drawing. The renderer
// receives the panel palette and fonts at each mount, including independent displays.
internal sealed class PanelLook(PanelPalette palette, bool highContrast, Func<string, double, string> readable)
{
    public PanelLook(DesktopViewRequest request) : this(request.Palette, request.HighContrast,
        (color, minimum) => request.Readable((Color)ColorConverter.ConvertFromString(color), minimum).ToString()) { }

    public PanelLook(IPanelControls controls) : this(controls.Current, controls.HighContrast, controls.Readable) { }

    private static readonly DependencyProperty LookProperty = DependencyProperty.RegisterAttached(
        "ReadingsLook", typeof(PanelLook), typeof(PanelLook), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static PanelLook Of(DependencyObject view) => view.GetValue(LookProperty) as PanelLook ?? PanelTheme.Main;
    public void Apply(FrameworkElement view) => view.SetValue(LookProperty, this);
    public int Generation { get; } = Interlocked.Increment(ref _generation);
    private static int _generation;
    public bool HighContrast => highContrast;
    public PanelPalette Current => palette;
    public string Hex(string key) => Current[key].ToString();
    public string Primary => Hex("textPrimary");
    public string Secondary => Hex("textSecondary");
    public string Tertiary => Hex("textTertiary");
    public string Fill => Hex("fill");
    public string FillSelected => Hex("fillSelected");
    public string Track => Hex("track");
    public double Corner(double radius) => Current.Effects.Pixel > 0 ? 0 : radius;
    public string WarningDefault => Current.WarningDefault?.ToString() ?? AppPresets.WarningColor;
    public string CriticalDefault => Current.CriticalDefault?.ToString() ?? AppPresets.CriticalColor;
    public string Readable(string color, double minimum = PanelThemes.GraphicContrast) => readable(color, minimum);
}

internal static class PanelTheme
{
    public static PanelLook Main { get; private set; } = null!;
    public static PanelLook Use(DesktopViewRequest request)
    {
        Fonts.Use(request.PanelFont);
        return Main = new PanelLook(request);
    }
}

internal static class Fonts
{
    public static int Version { get; private set; }
    public static FontFamily Panel { get; private set; } = SystemFonts.MessageFontFamily;
    public static void Use(FontFamily panel)
    {
        if (Panel.Equals(panel)) return;
        Panel = panel; Version++;
    }
    public static Typeface Face(UiFontRole role, FontWeight? weight = null) =>
        new(Panel, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal);
}

internal static class UI
{
    private static readonly Dictionary<string, Brush> Brushes = new(StringComparer.Ordinal);
    public static FontFamily PanelFont => Fonts.Panel;
    public static Brush Brush(string color)
    {
        if (Brushes.TryGetValue(color, out var cached)) return cached;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze();
        if (Brushes.Count > 512) Brushes.Clear();
        return Brushes[color] = brush;
    }
    public static FontFamily DisplayFont => Fonts.Panel;
    public static TextBlock Line(string text, double size, string color, FontWeight? weight = null) => new()
    { Text = text, FontFamily = PanelFont, FontSize = size, Foreground = Brush(color), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
    public static TextBlock Centered(string text, double size, string color, FontWeight? weight = null, FontFamily? font = null)
    {
        var block = Line(text, size, color, weight);
        block.FontFamily = font ?? PanelFont; block.VerticalAlignment = VerticalAlignment.Center;
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }
    public static double PixelsPerDip(Visual value) => VisualTreeHelper.GetDpi(value).PixelsPerDip;
}

// Each package owns its frame callbacks and font cache across its visible views.
internal static class ReadingsPresentation
{
    internal static readonly FrameMotion Motion = new();
    internal static readonly CompactLineMetrics Compact = new(
        () => Fonts.Face(UiFontRole.Panel), () => Fonts.Version);
}
