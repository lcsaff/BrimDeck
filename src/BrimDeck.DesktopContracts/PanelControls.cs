using BrimDeck.Core;
using BrimDeck.Core.Notices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck.DesktopContracts;

public interface IPanelControls
{
    PanelPalette Current { get; }
    FontFamily PanelFont { get; }
    bool HighContrast { get; }
    int Generation { get; }
    string Hex(string key);
    string Readable(string color, double contrast = PanelThemes.GraphicContrast);
    double Corner(double radius);
    string Primary => Hex("textPrimary");
    string Secondary => Hex("textSecondary");
    string Tertiary => Hex("textTertiary");
    string Fill => Hex("fill");
    string FillSelected => Hex("fillSelected");
    string Hairline => Hex("hairline");
    string Accent => Hex("accent");
    string Track => Hex("track");
    bool Animations { get; }
    void ShowMenu(Button anchor, ContextMenu menu);
    void ShowContextMenu(FrameworkElement anchor, ContextMenu menu, bool atPointer = true)
    {
        PrepareMenu(menu); menu.PlacementTarget = anchor;
        menu.Placement = atPointer ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
    void CloseMenu();
    Style? MenuStyle(string name);
    void PrepareMenu(ContextMenu menu);
    Brush Brush(string color);
    TextBlock Line(string text, double size, string color, FontWeight? weight = null);
    TextBlock Words(string text, double size, double line, string color, FontWeight? weight = null, bool wrap = false);
    double Width(string text, double size, FontWeight? weight = null);
    string Mix(string under, string over, double share);
    string Tint(string color, double opacity);
    Button Bare(object face, string name, Action click, Action<bool, bool>? paint = null);
    Button Face(FrameworkElement child, string name, Action click, double height, double radius, Thickness padding);
    Button Segment(FrameworkElement child, string name, bool selected, Action click, Action<bool> brighten, double height, Thickness padding);
    Border Segments(IReadOnlyList<Button> items, int selected, int? from, bool animate);
    void PlaceCompactLabel(TextBlock label, double height, double scale, double dpi);
}

public sealed record PanelMarqueeOptions(string Text, double Width, double Height, double Font, double Edge,
    bool Scroll, Color? Backdrop, bool InkFade, double Baseline, bool Rested);
public interface IPanelMarquee
{
    FrameworkElement Element { get; }
    string Text { get; }
    event Action? Finished;
}

public interface IPanelPalette
{
    int Generation { get; }
    string Hex(string key);
    double Corner(double radius);
    Color ColorOf(string key);
    Color? MarqueeBackdrop { get; }
    bool InkFade { get; }
    string Primary => Hex("textPrimary");
    string Secondary => Hex("textSecondary");
    string Tertiary => Hex("textTertiary");
    string Accent => Hex("accent");
    string Reminder => Hex("reminder");
    string Hairline => Hex("hairline");
    string Fill => Hex("fill");
    string FillSelected => Hex("fillSelected");
    string Track => Hex("track");
}

// The panel supplies the same typography, popup animation, input and scrolling as its other pages.
public interface IPanelPresentation
{
    FontFamily PanelFont { get; }
    double InkRise { get; }
    Brush Brush(string color);
    double PixelsPerDip(Visual visual);
    void OwnHover(DependencyObject element);
    void Scroll(ScrollViewer viewer);
    void PopupText(FrameworkElement popup, DependencyObject? from);
    void Enter(UIElement content);
    void Enter(UIElement content, double opacity, double offset);
    void Leave(UIElement content, Action done);
    bool Animates(DependencyObject content);
    bool Animates(DeckSettings settings);
    void Glide(TranslateTransform target, double to);
    void Glide(FrameworkElement target, double to);
    IPanelMarquee Marquee(PanelMarqueeOptions options);
    double CompactMiddle(double height, double dpi);
    double CompactAbove(double middle, double font, double dpi);
    void PlaceCompact(TextBlock block, double baseline);
}
