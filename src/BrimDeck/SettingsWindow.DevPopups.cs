using System.Windows;
using System.Windows.Controls.Primitives;

namespace BrimDeck;
internal sealed partial class SettingsWindow
{
    private static void FitSettingsPopup(FrameworkElement anchor,Popup menu,FrameworkElement surface,double limit)
    {
        const double Gap=4,Edge=8;
        if(PresentationSource.FromVisual(anchor)?.CompositionTarget is not {} target)return;
        var fromDevice=target.TransformFromDevice;
        var top=anchor.PointToScreen(new Point(0,0));var bottom=anchor.PointToScreen(new Point(anchor.ActualWidth,anchor.ActualHeight));
        var work=Native.WindowsHost.WorkAreaAt(new Point((top.X+bottom.X)/2,(top.Y+bottom.Y)/2));
        double below=fromDevice.Transform(new Vector(0,work.Bottom-bottom.Y)).Y-Gap-Edge;
        double above=fromDevice.Transform(new Vector(0,top.Y-work.Top)).Y-Gap-Edge;
        surface.MaxHeight=double.PositiveInfinity;surface.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        bool down=Math.Min(surface.DesiredSize.Height,limit)<=below||below>=above;
        menu.Placement=down?PlacementMode.Bottom:PlacementMode.Top;menu.VerticalOffset=down?Gap:-Gap;
        surface.MaxHeight=Math.Max(0,Math.Min(limit,down?below:above));
    }
}
