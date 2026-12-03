using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.DesktopContracts;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck;

internal sealed class PanelPresentation : IPanelPresentation
{
    public FontFamily PanelFont => UI.PanelFont;
    public double InkRise => Fonts.InkRise;
    public Brush Brush(string color) => UI.Brush(color);
    public double PixelsPerDip(Visual visual) => UI.PixelsPerDip(visual);
    public void OwnHover(DependencyObject element) => Feedback.SetOwnHover(element, true);
    public void Scroll(ScrollViewer viewer) => ScrollFade.Foot(viewer, 18);
    public void PopupText(FrameworkElement popup, DependencyObject? from) => PanelTheme.Text(popup, from);
    public void Enter(UIElement content) => Soft.Enter(content);
    public void Enter(UIElement content, double opacity, double offset) => Soft.Enter(content, opacity, offset);
    public void Leave(UIElement content, Action done) => Soft.Leave(content, done);
    public bool Animates(DependencyObject content) => Soft.At(content);
    public bool Animates(DeckSettings settings) => Soft.For(settings);
    public void Glide(TranslateTransform target, double to) => Soft.Glide(target, TranslateTransform.XProperty, to, true, Soft.Choose);
    public void Glide(FrameworkElement target, double to) => Soft.Glide(target, FrameworkElement.WidthProperty, to, true, Soft.Choose);
    public double CompactMiddle(double height, double dpi) => CompactLine.Middle(height, dpi);
    public double CompactAbove(double middle, double font, double dpi) => CompactLine.Above(middle, font, dpi);
    public void PlaceCompact(TextBlock block, double baseline) => CompactLine.Place(block, baseline);
    public IPanelMarquee Marquee(PanelMarqueeOptions options) => new PanelMarquee
    {
        Text = options.Text, Width = options.Width, Height = options.Height, FontSize = options.Font, EdgeWidth = options.Edge,
        ScrollAllowed = options.Scroll, CenterWhenFits = false, Backdrop = options.Backdrop, InkFade = options.InkFade,
        Baseline = options.Baseline, CenterCompactInk = true, Laps = true, Rested = options.Rested
    };
}
