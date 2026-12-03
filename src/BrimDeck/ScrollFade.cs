using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck;

internal static class ScrollFade
{
    public static void Foot(ScrollViewer viewer, double height)
    {
        // Only the alpha of the mask's colors counts: opaque down to the fade, transparent at the foot.
        var shown = new GradientStop(Color.FromArgb(255, 0, 0, 0), 1);
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0));
        mask.GradientStops.Add(shown);
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
        void Fit()
        {
            shown.Offset = viewer.ActualHeight > height ? 1 - height / viewer.ActualHeight : 0;
            bool more = viewer.ScrollableHeight > 1 && viewer.VerticalOffset < viewer.ScrollableHeight - 1;
            if (!ReferenceEquals(viewer.OpacityMask, more ? mask : null)) viewer.OpacityMask = more ? mask : null;
        }
        viewer.SizeChanged += (_, _) => Fit();
        viewer.ScrollChanged += (_, _) => Fit();
        Fit();
    }
}
