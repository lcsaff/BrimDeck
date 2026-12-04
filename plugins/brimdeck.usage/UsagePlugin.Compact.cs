using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Usage;

public sealed partial class UsagePlugin
{
    private sealed class UsageCompactPanel(double scale) : StackPanel, IDesktopCompactView
    {
        private FrameworkElement[] _items = [];
        private double _columnWidth, _lastWidth = -1;
        public event EventHandler? CompactMetricsChanged;
        private double Gap => CompactGeometry.Gap(scale);
        public DesktopCompactMetrics CompactMetrics
        {
            get
            {
                var widths = _items.Select(item => item.Width).ToArray();
                double preferred = widths.Sum() + Math.Max(0, widths.Length - 1) * Gap;
                return new(preferred, widths.FirstOrDefault(), CompactGeometry.Whole(24 * scale), widths, Gap,
                    ColumnPreferredWidth: Math.Max(36 * scale, widths.DefaultIfEmpty(0).Max()), PrimaryItems: true);
            }
        }
        public void UpdateItems(FrameworkElement[] items)
        {
            Children.Clear();
            _items = items;
            if (_columnWidth > 0) BuildColumn(_columnWidth);
            else for (int i = 0; i < items.Length; i++)
            {
                items[i].Margin = new Thickness(i == 0 ? 0 : Gap, 0, 0, 0);
                Children.Add(items[i]);
            }
            double width = CompactMetrics.PreferredWidth;
            if (width == _lastWidth) return;
            _lastWidth = width; CompactMetricsChanged?.Invoke(this, EventArgs.Empty);
        }
        public void ArrangeCompactColumn(double width, Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement> viewport)
        { _columnWidth = width; BuildColumn(width); }
        private void BuildColumn(double width)
        {
            foreach (var item in _items) if (item.Parent is Panel parent) parent.Children.Remove(item);
            Children.Clear(); Orientation = Orientation.Vertical; Width = width;
            double size = _items.Select(item => item.Width).DefaultIfEmpty(0).Max();
            if (size <= 0) return;
            double gap = CompactGeometry.Whole(6 * scale);
            int perLine = Math.Max(1, (int)Math.Floor((width + gap) / (size + gap)));
            for (int at = 0; at < _items.Length; at += perLine)
            {
                int count = Math.Min(perLine, _items.Length - at);
                double start = (width - (count * size + (count - 1) * gap)) / 2;
                var line = new Grid { Width = width, Height = size, Margin = new Thickness(0, at == 0 ? 0 : gap, 0, 0) };
                for (int i = 0; i < count; i++)
                {
                    var item = _items[at + i]; item.Margin = new Thickness(Math.Round(start + i * (size + gap)), 0, 0, 0);
                    item.HorizontalAlignment = HorizontalAlignment.Left; line.Children.Add(item);
                }
                Children.Add(line);
            }
        }
    }
}
