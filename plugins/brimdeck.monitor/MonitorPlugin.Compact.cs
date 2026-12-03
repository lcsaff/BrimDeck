using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin
{
    private sealed class MonitorCompactFrame : Grid, IDesktopCompactView
    {
        private MonitorStrip _row;
        private readonly DeckSettings _settings;
        private readonly double _scale;
        private readonly Func<IReadOnlyList<CompactReading>, StripAdmission, MonitorStrip> _build;
        private readonly StripAdmission _admission = new();
        private readonly List<MonitorStrip> _lines = [];
        private MonitorSnapshot? _latest;
        private bool _column;
        private double _columnWidth;
        private Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement>? _viewport;

        public MonitorCompactFrame(DeckSettings settings, double scale, Func<IReadOnlyList<CompactReading>, StripAdmission, MonitorStrip> build)
        {
            _settings = settings;
            _scale = scale;
            _build = build;
            _row = Build(_settings.CompactReadings);
            Children.Add(_row);
        }

        public event EventHandler? CompactMetricsChanged;
        public DesktopCompactMetrics CompactMetrics => new(_row.PreferredWidth, CompactSpacing.Minimum(_row.ItemWidths(), _row.Gap), _row.Height,
            _row.ItemWidths(), _row.Gap, ColumnPreferredWidth: Math.Clamp(_row.ItemWidths().DefaultIfEmpty(0).Max(), 36 * _scale, 84 * _scale), NaturalLeadingGap: true);
        public void Update(MonitorSnapshot? sample, SensorStates states, bool animate, int smoothing)
        {
            _latest = sample;
            string previous = _admission.Layout;
            var hidden = _admission.Hidden;
            _admission.Update(sample, _settings.CompactReadings, states);
            bool changed = previous != _admission.Layout || hidden != _admission.Hidden;
            if (changed)
            {
                _row = Build(_settings.CompactReadings);
                _lines.Clear();
                Children.Clear();
                if (_column && _viewport is not null) ArrangeCompactColumn(_columnWidth, _viewport);
                else Children.Add(_row);
            }
            _row.Update(sample, animate, smoothing);
            foreach (var line in _lines) line.Update(sample, animate, smoothing);
            if (changed) CompactMetricsChanged?.Invoke(this, EventArgs.Empty);
        }
        public void ArrangeCompactColumn(double width, Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement> viewport)
        {
            _column = true;
            _columnWidth = width;
            _viewport = viewport;
            if (_lines.Count == 0)
            {
                foreach (var reading in CompactColumn.Readings(_settings.CompactReadings))
                {
                    if ((_admission.Hidden & reading.Item) != 0) continue;
                    if (reading.Item != CompactMonitorItems.Storage) { _lines.Add(Build([reading])); continue; }
                    foreach (var letters in _admission.Letters(reading).GroupBy(letter => _admission.DriveOf(letter) is { } drive ? "#" + drive : letter))
                    {
                        var drive = reading.Copy();
                        drive.Sources = [.. letters];
                        _lines.Add(Build([drive]));
                    }
                }
            }
            Children.Clear();
            var stack = new StackPanel { Width = width };
            double gap = CompactGeometry.Gap(_scale);
            foreach (var line in _lines.Where(line => line.PreferredWidth > 0))
            {
                if (line.Parent is Panel parent) parent.Children.Remove(line);
                line.Update(_latest, false, 0);
                var element = viewport(line, new(line.PreferredWidth, line.PreferredWidth, line.Height));
                element.Margin = new Thickness(element.Margin.Left, stack.Children.Count > 0 ? gap : 0, element.Margin.Right, 0);
                stack.Children.Add(element);
            }
            Children.Add(stack);
        }

        private MonitorStrip Build(IReadOnlyList<CompactReading> readings) => _build(readings, _admission);
    }
}
