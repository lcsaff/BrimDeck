using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
namespace BrimDeck.Music;

internal static class MusicFeedback
{
    internal static void Glide<T>(T target, DependencyProperty property, double to, bool animate, int milliseconds = (int)(Eased.Hover * 1000)) where T : DependencyObject, IAnimatable
    {
        double from = (double)target.GetValue(property);
        target.BeginAnimation(property, null); target.SetValue(property, to);
        if (animate && double.IsFinite(from) && Math.Abs(from - to) > 0)
            target.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = new Follow(), FillBehavior = FillBehavior.Stop });
    }
    internal static void Glide(SolidColorBrush brush, Color to, bool animate)
    {
        var from = brush.Color; brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to;
        if (animate && from != to) brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(from, to, TimeSpan.FromSeconds(Eased.Hover)) { EasingFunction = new Follow(), FillBehavior = FillBehavior.Stop });
    }
    private sealed class Follow : EasingFunctionBase
    {
        public Follow() { EasingMode = EasingMode.EaseIn; }
        protected override Freezable CreateInstanceCore() => new Follow();
        protected override double EaseInCore(double time) => Curves.Follow(time);
    }
}
