using System.Windows;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Music;

internal static class MusicPageMotion
{
    internal const int Short = 240, Hover = (int)(Eased.Hover * 1000), Choose = (int)(Eased.Seconds * 750), Move = (int)(Eased.Seconds * 1000);
    private static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool),
        typeof(MusicPageMotion), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    internal static void Enable(DependencyObject visual, bool enabled) => visual.SetValue(EnabledProperty, enabled);
    internal static bool At(DependencyObject visual) => (bool)visual.GetValue(EnabledProperty);
    internal static readonly IEasingFunction Follow = new FollowEase();
    internal static readonly IEasingFunction Out = new BezierEase(.22, .8, .28, 1);

    internal static DoubleAnimation Fade(double from, double to, double milliseconds, IEasingFunction? easing = null) =>
        new(from, to, TimeSpan.FromMilliseconds(Math.Max(1, milliseconds))) { EasingFunction = easing ?? Follow };

    internal static void Glide(Animatable target, DependencyProperty property, double to, bool animate, int milliseconds)
    {
        double from = (double)target.GetValue(property);
        if (from == to) return;
        target.BeginAnimation(property, null);
        target.SetValue(property, to);
        if (!animate) return;
        var glide = Fade(from, to, milliseconds);
        glide.FillBehavior = FillBehavior.Stop;
        target.BeginAnimation(property, glide);
    }

    private sealed class FollowEase : EasingFunctionBase
    {
        public FollowEase() { EasingMode = EasingMode.EaseIn; }
        protected override Freezable CreateInstanceCore() => new FollowEase();
        protected override double EaseInCore(double normalizedTime) => Curves.Follow(normalizedTime);
    }
}
