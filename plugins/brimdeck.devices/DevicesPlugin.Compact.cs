using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.DevicesPlugin;

public sealed partial class DevicesPlugin
{
    private sealed class DevicesCompactFrame(double scale) : Grid, IDesktopCompactView
    {
        private DeviceStrip? _strip;
        private double _columnWidth;
        private Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement>? _viewport;
        private (double Width, double Height) _last = (-1, -1);
        public event EventHandler? CompactMetricsChanged;
        public DesktopCompactMetrics CompactMetrics => _strip?.CompactMetrics ?? new(0, 0, 0);
        public void SetStrip(DeviceStrip strip)
        {
            _strip = strip;
            if (_viewport != null) ArrangeCompactColumn(_columnWidth, _viewport);
            var now = (CompactMetrics.PreferredWidth, CompactMetrics.Height);
            if (_last == now) return;
            _last = now; CompactMetricsChanged?.Invoke(this, EventArgs.Empty);
        }
        public void ArrangeCompactColumn(double width, Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement> viewport)
        {
            _columnWidth = width; _viewport = viewport;
            if (_strip == null) return;
            if (_strip.Parent is Panel previous) previous.Children.Remove(_strip);
            _strip.Stack(CompactGeometry.Gap(scale)); _strip.Width = _strip.PreferredWidth;
            Children.Clear(); Children.Add(viewport(_strip, _strip.CompactMetrics with { Height = _strip.Height }));
        }
    }
}
