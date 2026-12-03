using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using BrimDeck.Core.Notices;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private sealed record LiveTime(Notice Notice, Action<string> Update);
        private readonly Dictionary<TextBlock, LiveTime> _liveRows = new();
        private DispatcherTimer? _liveClock;
        private bool _pageOpen;

        private TextBlock? NoticeTimeLine(Notice notice, DateTimeOffset now)
        {
            if (NoticeClock.Live(notice.Timing, now, TimeZoneInfo.Local) is not { } words) return null;
            var line = Words(words, 13, 21, _ui.Hex("reminder"), FontWeights.SemiBold);
            line.Margin = new Thickness(0, 0, 0, 4);
            TrackTime(line, notice, value => { if (line.Text != value) line.Text = value; }, now);
            return line;
        }

        private void PrefixLiveTime(TextBlock line, Notice notice, DateTimeOffset now)
        {
            if (NoticeClock.Live(notice.Timing, now, TimeZoneInfo.Local) is not { } words) return;
            var time = new Run(words + " · ") { Foreground = _ui.Brush(_ui.Hex("reminder")) };
            line.Inlines.Add(time);
            TrackTime(line, notice, value =>
            {
                string text = value + " · ";
                if (text != time.Text) time.Text = text;
            }, now);
        }

        private void TrackTime(TextBlock line, Notice notice, Action<string> update, DateTimeOffset now)
        {
            if (!NoticeClock.IsLive(notice.Timing, now)) return;
            line.Loaded += (_, _) =>
            {
                var current = DateTimeOffset.UtcNow;
                if (NoticeClock.Live(notice.Timing, current, TimeZoneInfo.Local) is { } text) update(text);
                if (NoticeClock.IsLive(notice.Timing, current)) _liveRows[line] = new(notice, update);
                WatchPageLive();
            };
            line.Unloaded += (_, _) =>
            {
                _liveRows.Remove(line);
                WatchPageLive();
            };
        }

        private void WatchPageLive()
        {
            if (!_pageOpen || _liveRows.Count == 0 && _focusTimes.Count == 0)
            {
                _liveClock?.Stop();
                return;
            }
            if (_liveClock is null)
            {
                _liveClock = new DispatcherTimer(DispatcherPriority.Background);
                _liveClock.Tick += (_, _) => UpdateLiveLines();
            }
            var cadence = TimeSpan.FromSeconds(_liveRows.Count > 0 ? 1 : 15);
            if (_liveClock.Interval != cadence) _liveClock.Interval = cadence;
            if (!_liveClock.IsEnabled) _liveClock.Start();
        }

        private void UpdateLiveLines()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (var update in _focusTimes.ToArray()) update(now);
            foreach (var (line, live) in _liveRows.ToArray())
            {
                if (NoticeClock.Live(live.Notice.Timing, now, TimeZoneInfo.Local) is { } words) live.Update(words);
                if (!NoticeClock.IsLive(live.Notice.Timing, now)) _liveRows.Remove(line);
            }
            WatchPageLive();
        }
    }
}
