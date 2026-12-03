using System.Windows;
using System.Windows.Controls;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Weather;

// Weather starts empty while its shared reader is in flight. The source owns that transition,
// so a host viewport initially allocated zero width can reflow when the first real reading arrives.
internal sealed class WeatherCompactSlot:ContentControl,IDesktopCompactView
{
    private DesktopCompactMetrics _metrics=new(0,0,0);
    public DesktopCompactMetrics CompactMetrics=>_metrics;
    public event EventHandler? CompactMetricsChanged;
    protected override void OnContentChanged(object oldContent,object newContent)
    {
        base.OnContentChanged(oldContent,newContent);
        double width=0,height=0;
        if(newContent is FrameworkElement child)
        {
            child.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            width=double.IsFinite(child.DesiredSize.Width)?Math.Max(0,child.DesiredSize.Width):0;
            height=double.IsFinite(child.DesiredSize.Height)?Math.Max(0,child.DesiredSize.Height):0;
        }
        var metrics=new DesktopCompactMetrics(width,width,height);
        if(_metrics==metrics)return;
        _metrics=metrics;CompactMetricsChanged?.Invoke(this,EventArgs.Empty);
    }
}
