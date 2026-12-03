using System.Windows.Media.Animation;
namespace BrimDeck;

internal static class Soft
{
    public const int Quick = 160, Short = 240;
    private static readonly IEasingFunction Out = Curve(.22, .8, .28, 1);
    public static readonly IEasingFunction InOut = Curve(.45, 0, .25, 1);
    private static IEasingFunction Curve(double x1, double y1, double x2, double y2)
    {
        var curve = new BezierEase(x1, y1, x2, y2);
        curve.Freeze();
        return curve;
    }
    public static DoubleAnimation Fade(double from, double to, int milliseconds, IEasingFunction? easing = null) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = easing ?? Out };
}
