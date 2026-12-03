using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace BrimDeck;

// The original grip label's shared text drawing, without loading the monitor presenter.
internal static class GripDrawing
{
    private static readonly Dictionary<(string, double, string, double, bool), FormattedText> Texts = [];
    private static int _fontSeen = -1;
    internal static double PixelsPerDip(Visual visual) => VisualTreeHelper.GetDpi(visual).PixelsPerDip;
    internal static FormattedText Text(string text, double size, string color, double pixelsPerDip, bool strong = false)
    {
        if (_fontSeen != Fonts.Version) { _fontSeen = Fonts.Version; Texts.Clear(); }
        var key = (text, size, color, pixelsPerDip, strong);
        if (Texts.TryGetValue(key, out var cached)) return cached;
        if (Texts.Count > 768) Texts.Clear();
        return Texts[key] = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            Fonts.Face(BrimDeck.Core.UiFontRole.Panel, strong ? FontWeights.SemiBold : FontWeights.Normal),
            size, UI.Brush(color), pixelsPerDip);
    }
}
