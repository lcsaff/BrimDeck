using System.Windows;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

internal static class Motion
{
    private static readonly FrameMotion Clock = new();
    public static bool Enabled { get => Clock.Enabled; set => Clock.Enabled = value; }
    public static void Start(UIElement element, Func<double, bool> step) => Clock.Start(element, step);
    public static void StopAll() => Clock.StopAll();
}
