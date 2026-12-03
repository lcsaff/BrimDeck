using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck.Music;

internal sealed class MusicTransportButton : Button
{
    internal bool AnimationsEnabled { get; init; }
    private bool _touched;
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);
        if (args.Property == IsMouseOverProperty || args.Property == IsPressedProperty || args.Property == IsEnabledProperty) Update();
    }
    protected override void OnMouseEnter(MouseEventArgs args) { _touched = args.StylusDevice is not null; base.OnMouseEnter(args); Update(); }
    protected override void OnMouseMove(MouseEventArgs args) { base.OnMouseMove(args); Source(args); }
    protected override void OnPreviewMouseDown(MouseButtonEventArgs args) { Source(args); base.OnPreviewMouseDown(args); }
    private void Source(MouseEventArgs args) { bool touch = args.StylusDevice is not null; if (_touched != touch) { _touched = touch; Update(); } }
    public override void OnApplyTemplate() { base.OnApplyTemplate(); Update(); }
    private void Update()
    {
        bool animate = AnimationsEnabled && IsLoaded && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if (Template?.FindName("Hover", this) is Ellipse hover)
        {
            double opacity = !IsEnabled ? 0 : IsPressed ? .16 : PressFeedback.Hovers(IsMouseOver, _touched) ? .10 : 0;
            double ms = IsPressed ? PressFeedback.Fill : opacity >= hover.Opacity ? Eased.Hover * 1000 : Eased.HoverOut * 1000;
            Animate(hover, OpacityProperty, opacity, ms, animate);
        }
        if (Template?.FindName("ControlScale", this) is ScaleTransform scale)
        {
            bool down = IsEnabled && IsPressed;
            double target = down ? PressFeedback.Scale : 1;
            Animate(scale, ScaleTransform.ScaleXProperty, target, PressFeedback.ScaleLength(down), animate);
            Animate(scale, ScaleTransform.ScaleYProperty, target, PressFeedback.ScaleLength(down), animate);
        }
    }
    private static void Animate(DependencyObject target, DependencyProperty property, double value, double ms, bool animate)
    {
        var animation = animate ? new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new MusicControlEase() } : null;
        if (target is UIElement element) { element.BeginAnimation(property, animation); if (!animate) element.SetValue(property, value); }
        else if (target is Animatable animated) { animated.BeginAnimation(property, animation); if (!animate) animated.SetValue(property, value); }
    }
    private sealed class MusicControlEase : EasingFunctionBase
    {
        public MusicControlEase() { EasingMode = EasingMode.EaseIn; }
        protected override Freezable CreateInstanceCore() => new MusicControlEase();
        protected override double EaseInCore(double time) => Curves.Follow(time);
    }
}
