using System.Windows;
using System.Windows.Media.Animation;
using BrimDeck.Core;

namespace BrimDeck;

// Cubic Bézier easing with CSS semantics, so the surface follows the same curve as the approved mock-up. EasingFunctionBase
// mirrors EaseInCore unless the mode is EaseIn (its default is EaseOut), which turned every curve here back to front: the
// soft landing started slowly and stopped hard. The curve is the whole easing, so the mode is EaseIn.
public sealed class BezierEase : EasingFunctionBase
{
    private readonly double _x1, _y1, _x2, _y2;
    public BezierEase(double x1, double y1, double x2, double y2) { _x1 = x1; _y1 = y1; _x2 = x2; _y2 = y2; EasingMode = EasingMode.EaseIn; }
    protected override Freezable CreateInstanceCore() => new BezierEase(_x1, _y1, _x2, _y2);
    protected override double EaseInCore(double normalizedTime) => Curves.Bezier(_x1, _y1, _x2, _y2, normalizedTime);
}
