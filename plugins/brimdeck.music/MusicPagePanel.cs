using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Music;

internal static class MusicPagePaint
{
    internal static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    internal static Color ToColor(BrimDeck.Core.ThemeColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);
}

internal sealed class MusicPageLook(DesktopViewRequest request) : IPanelPalette
{
    public PanelPalette Current => request.Palette;
    public int Generation => Current.GetHashCode();
    public string Hex(string key) => Current[key].ToString();
    public string Primary => Hex("textPrimary");
    public string Secondary => Hex("textSecondary");
    public string Tertiary => Hex("textTertiary");
    public string Accent => Hex("accent");
    public string Hairline => Hex("hairline");
    public string Track => Hex("track");
    public double Corner(double radius) => Current.Effects.Pixel > 0 ? 0 : radius;
    public Color ColorOf(string key) => MusicPagePaint.ToColor(Current[key]);
    public Color? MarqueeBackdrop => InkFade ? null : ColorOf("surface");
    public bool InkFade => Current.HasOverlay || Current.Surface.A < 255;
    public Color Readable(Color color) => request.Readable(color, PanelThemes.GraphicContrast);
}
