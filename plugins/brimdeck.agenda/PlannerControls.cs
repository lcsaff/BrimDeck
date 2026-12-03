global using PanelLook = BrimDeck.DesktopContracts.IPanelPalette;
global using AgendaCenter = BrimDeck.Agenda.AgendaPlugin;
using BrimDeck.Agenda;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace BrimDeck;

// These adapters allow the planner and the notice editor to use the same AgendaFields.
// Each operation uses the active host's panel font, feedback and motion preferences.
internal static class UI
{
    public static FontFamily PanelFont => AgendaPlugin.Presentation.PanelFont;
    public static Brush Brush(string color) => AgendaPlugin.Presentation.Brush(color);
    public static double PixelsPerDip(Visual visual) => AgendaPlugin.Presentation.PixelsPerDip(visual);
}

internal static class Feedback
{
    public static void SetOwnHover(DependencyObject element, bool value)
    {
        if (value) AgendaPlugin.Presentation.OwnHover(element);
    }
}

internal static class PanelTheme
{
    public static void Text(FrameworkElement popup, DependencyObject? from) => AgendaPlugin.Presentation.PopupText(popup, from);
}

internal static class Soft
{
    public const int Choose = (int)(Core.Eased.Seconds * 750);
    public static void Glide(TranslateTransform target, DependencyProperty property, double to, bool animate, int duration) =>
        AgendaPlugin.Presentation.Glide(target, to);
    public static void Glide(FrameworkElement target, DependencyProperty property, double to, bool animate, int duration) =>
        AgendaPlugin.Presentation.Glide(target, to);
    public static void Enter(UIElement element) => AgendaPlugin.Presentation.Enter(element);
    public static void Enter(UIElement element, double fromOpacity, double fromY) => AgendaPlugin.Presentation.Enter(element, fromOpacity, fromY);
    public static void Leave(UIElement element, Action done) => AgendaPlugin.Presentation.Leave(element, done);
    public static bool At(UIElement element) => AgendaPlugin.Presentation.Animates(element);
}

internal static class PopupMotion
{
    public static void AfterClose(Action change) => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, change);
}
