using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed class NoticeCompactPanel : Grid, IDesktopCompactView
    {
        private const int MaximumIcons = 5;
        private readonly NoticesPlugin _owner;
        private readonly DesktopViewRequest _request;
        private readonly IPanelPalette _look;
        private readonly DispatcherTimer _clock;
        private readonly HashSet<string> _references = new(StringComparer.Ordinal);
        private readonly FrameworkElement?[] _levels = new FrameworkElement?[3];
        private readonly List<AttentionWords> _elapsed = [];
        private IAgentDesktop? _agents;
        private IDesktopIconSource? _icons;
        private DateTimeOffset _since;
        private string? _key, _reserve;
        private double _room = double.PositiveInfinity;
        private bool _column;

        internal NoticeCompactPanel(NoticesPlugin owner, DesktopViewRequest request)
        {
            _owner = owner;
            _request = request;
            _look = owner._desktop!.Palette(request.ProfileId);
            _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _clock.Tick += (_, _) => UpdateElapsed();
            Loaded += (_, _) => Attach();
            Unloaded += (_, _) => Detach();
            IsVisibleChanged += (_, _) => ClockState();
            Refresh(force: true);
        }

        public event EventHandler? CompactMetricsChanged;
        public bool ReflowsCompactRow => true;
        public DesktopCompactMetrics CompactMetrics => new(_levels[0]?.Width ?? 0, _levels[2]?.Width ?? 0,
            _levels[0]?.Height ?? 0, ColumnPreferredWidth: _levels[2]?.Width ?? 0, CenteredInk: true);

        public void ArrangeCompactRow(double width)
        {
            if (!_column && Math.Abs(_room - width) < .01) return;
            _column = false;
            _room = width;
            ArrangeLevel();
        }

        public double FitCompactRow(double width)
        {
            ArrangeCompactRow(width);
            return Children.Count > 0 && Children[0] is FrameworkElement level ? level.Width : 0;
        }

        public void ArrangeCompactColumn(double width, Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement> viewport)
        {
            _column = true;
            _room = width;
            ArrangeLevel();
        }

        private void Attach()
        {
            _agents = _owner._desktop?.Provider<IAgentDesktop>();
            _icons = _owner._desktop?.Provider<IDesktopIconSource>();
            _owner.Hub.Changed += Changed;
            _owner.NoticeIconLoaded += IconLoaded;
            if (_agents is not null) _agents.Changed += Changed;
            if (_icons is not null) _icons.IconLoaded += IconLoaded;
            Refresh(force: true);
        }

        private void Detach()
        {
            _owner.Hub.Changed -= Changed;
            _owner.NoticeIconLoaded -= IconLoaded;
            if (_agents is not null) _agents.Changed -= Changed;
            if (_icons is not null) _icons.IconLoaded -= IconLoaded;
            _agents = null;
            _icons = null;
            _clock.Stop();
        }

        private void Changed()
        {
            if (Dispatcher.CheckAccess()) Refresh();
            else Dispatcher.InvokeAsync(() => { if (IsLoaded) Refresh(); });
        }

        private void IconLoaded(string reference)
        {
            if (_references.Contains(reference)) Refresh(force: true);
        }

        private void Refresh(bool force = false)
        {
            if (_owner._disposed || _owner._desktop is not { } desktop) return;
            DeckSettings settings = desktop.Profile(_request.ProfileId);
            var peers = _agents ?? desktop.Provider<IAgentDesktop>();
            var sessions = settings.NoticeStripAgents ? peers?.Active ?? [] : [];
            var unread = settings.NoticesPage ? _owner.Hub.Notices.Where(notice => !notice.Viewed).ToArray() : [];
            var knownSessions = (peers?.All ?? []).Select(session => (session.Harness, session.Id)).ToHashSet();
            var counted = new HashSet<(string, string)>();
            int count = unread.Count(notice => notice.Origin == NoticeOrigin.Test ||
                (AgentKeys.Ask(notice.ReplaceKey) ?? AgentKeys.Done(notice.ReplaceKey) ?? AgentKeys.Started(notice.ReplaceKey)) is not { } key ||
                !knownSessions.Contains(key) || counted.Add(key));
            var apps = settings.NoticeStripIcons ? unread.DistinctBy(notice => notice.Call ? "call:" + notice.Id : notice.AppKey)
                .OrderByDescending(notice => notice.Call).Take(MaximumIcons).ToArray() : [];
            string keyText = $"{settings.NoticeAgentsMerged}/{settings.Animations}/{count}/{_look.Generation}|" +
                string.Join('|', apps.Select(notice => $"{notice.AppKey}/{notice.IconRef}/{notice.Call}/{notice.SourcePresent}")) + "|" +
                string.Join('|', sessions.Select(session => $"{session.Key}/{session.State}/{session.Since.UtcTicks}/{session.UpdatedAt.UtcTicks}"));
            if (!force && _key == keyText) return;
            _key = keyText;
            var previous = CompactMetrics;
            _elapsed.Clear();
            _reserve = null;
            _references.Clear();
            var ordered = sessions.OrderBy(session => Rank(session.State)).ThenBy(session => Waits(session) ? session.UpdatedAt.UtcTicks : -session.UpdatedAt.UtcTicks)
                .ThenBy(session => session.Key, StringComparer.Ordinal).GroupBy(session => session.Harness, StringComparer.Ordinal).SelectMany(group => group).ToArray();
            double scale = CompactGeometry.SafeScale(_request.Scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            bool animate = desktop.Presentation.Animates(settings);
            int waiting = sessions.Count(Waits), working = sessions.Count(session => session.State == AgentState.Working);
            bool elapsed = waiting == 0 && working == 1;
            string action = waiting > 1 ? Loc.T($"{waiting} 个待处理", $"{waiting} waiting") : waiting == 1
                ? ordered.First(Waits).State == AgentState.Question ? Loc.T("待回答", "Question") : Loc.T("待批准", "Approval")
                : working > 1 ? Loc.T($"{working} 个运行中", $"{working} working") : elapsed
                    ? Elapsed(DateTimeOffset.UtcNow - ordered.First(session => session.State == AgentState.Working).Since) : Loc.T("已完成", "Done");
            string total = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
            string noticeTip = count == 0 ? "" : Loc.T($"{count} 条未读通知", Loc.Count(count, "unread notice", "unread notices")) +
                (apps.Length == 0 ? "" : Loc.T("：", ": ") + string.Join(Loc.T("、", ", "), apps.Select(notice => notice.AppName)));
            string sessionTip = string.Join('\n', sessions.Select(session => session.Name + (session.Project.Length > 0 ? " · " + session.Project : "") + " · " + StateName(session.State)));
            Func<(FrameworkElement Icon, double Pad)> App(Notice? notice) => () => (NoticeIcon(notice, settings, scale), 0);
            Func<(FrameworkElement Icon, double Pad)> Agent(AgentSession session) => () =>
                (NoticeCompactStacks.State(AgentIcon(session, scale), session.State, scale, _look, animate), NoticeCompactStacks.RingPad(scale));
            var notices = count == 0 ? [] : apps.Length == 0 ? new[] { App(null) } : apps.Select(App).ToArray();
            var agents = ordered.Select(Agent).ToArray();
            var merged = ordered.Where(Waits).Select(Agent).Concat(notices).Concat(ordered.Where(session => !Waits(session)).Select(Agent)).ToArray();
            for (int level = 0; level < _levels.Length; level++)
            {
                int limit = level == 2 ? 1 : MaximumIcons;
                if (settings.NoticeAgentsMerged)
                {
                    if (merged.Length == 0) { _levels[level] = null; continue; }
                    var words = level == 0 && (waiting > 0 || count == 0 && ordered.Length > 0) ? AgentWords() : null;
                    if (count > 0)
                    {
                        if (words is null) words = Words(total, _look.Primary);
                        else words.Add("  " + total, _look.Primary);
                    }
                    _levels[level] = Row(merged, limit, words, string.Join('\n', new[] { noticeTip, sessionTip }.Where(line => line.Length > 0)),
                        words is not null && _elapsed.Contains(words) ? _reserve : null);
                }
                else
                {
                    var words = level == 0 && agents.Length > 0 ? AgentWords() : null;
                    var left = agents.Length == 0 ? null : Row(agents, limit, words, sessionTip, words is not null && _elapsed.Contains(words) ? _reserve : null);
                    var right = notices.Length == 0 ? null : Row(notices, limit, Words(total, _look.Primary), noticeTip);
                    _levels[level] = left is null || right is null ? left ?? right : Join(left, right, scale, dpi);
                }
            }
            ArrangeLevel();
            ClockState();
            if (previous.PreferredWidth != CompactMetrics.PreferredWidth || previous.MinimumWidth != CompactMetrics.MinimumWidth || previous.Height != CompactMetrics.Height)
                CompactMetricsChanged?.Invoke(this, EventArgs.Empty);

            AttentionWords Words(string text, string color) => NoticeCompactStacks.Words(text, scale, color, _request.PanelFont);
            AttentionWords AgentWords()
            {
                var words = Words(action, waiting > 0 ? _look.Hex("caution") : _look.Secondary);
                if (elapsed)
                {
                    _elapsed.Add(words);
                    _since = ordered.First(session => session.State == AgentState.Working).Since;
                    _reserve = Pattern(action);
                }
                return words;
            }
            FrameworkElement Row(Func<(FrameworkElement Icon, double Pad)>[] items, int limit, AttentionWords? words, string tip, string? reserve = null)
            {
                var stack = NoticeCompactStacks.Stack(items.Take(limit).Reverse().Select(make => make()).ToArray(), scale);
                var row = NoticeCompactStacks.Row(stack, words, scale, dpi, reserve);
                row.ToolTip = tip;
                AutomationProperties.SetName(row, tip.Replace('\n', ' '));
                return row;
            }
        }

        private void ArrangeLevel()
        {
            var chosen = _levels.FirstOrDefault(level => level is not null && level.Width <= _room + .01) ?? _levels[2];
            if (Children.Count == 1 && ReferenceEquals(Children[0], chosen)) return;
            Children.Clear();
            if (chosen is not null) Children.Add(chosen);
        }

        private void ClockState()
        {
            if (IsLoaded && IsVisible && _elapsed.Count > 0) _clock.Start(); else _clock.Stop();
        }

        private void UpdateElapsed()
        {
            string text = Elapsed(DateTimeOffset.UtcNow - _since);
            if (Pattern(text) != _reserve) { Refresh(force: true); return; }
            foreach (var words in _elapsed) words.FirstText = text;
        }

        private FrameworkElement NoticeIcon(Notice? notice, DeckSettings settings, double scale)
        {
            double size = NoticeCompactStacks.Diameter(scale);
            if (notice is null || notice.Call)
            {
                var glyph = notice is null ? NoticeGlyph.Bell : NoticeGlyph.Call;
                string ink = notice is null ? "textPrimary" : notice.SourcePresent ? "success" : "danger";
                return NoticeCompactStacks.Plate(size, scale, _look, NoticeCompactStacks.Glyph(glyph, Math.Round(size * .5), _look.ColorOf(ink)));
            }
            if (_owner._desktop is { } desktop &&
                _owner.NoticeMark(notice, settings, desktop.Controls(_request.ProfileId), size, DesktopNoticeMarkSlot.Compact) is { } mark)
                return mark;
            string? reference = notice.IconRef;
            BitmapSource? picture = Picture(reference, out var accent);
            return NoticeCompactStacks.Icon(picture, size, scale, _look, notice.AppName, NoticeAccent(notice, settings, accent), Fallback, reference);
        }

        private FrameworkElement AgentIcon(AgentSession session, double scale)
        {
            string reference = "agent:" + session.Harness;
            BitmapSource? picture = Picture(reference, out var loadedAccent);
            return NoticeCompactStacks.Icon(picture, NoticeCompactStacks.Diameter(scale), scale, _look, session.Name,
                loadedAccent ?? AgentColor(session.Harness), Fallback);
        }

        private BitmapSource? Picture(string? reference, out Color? accent)
        {
            accent = null;
            if (string.IsNullOrEmpty(reference)) return null;
            _references.Add(reference);
            var icons = _icons ?? _owner._desktop?.Provider<IDesktopIconSource>();
            return icons?.Handles(reference) == true ? icons.GetIcon(reference, out accent) : _owner.ReadNoticeIcon(reference);
        }

        private FrameworkElement Fallback(string? name, string? reference, double size, Color color) =>
            _owner._desktop?.IconPlate(name ?? "", NoticeIconPath(reference), size, _request.Readable(color, PanelThemes.GraphicContrast)) ?? new Border();

        private static FrameworkElement Join(FrameworkElement agents, FrameworkElement notices, double scale, double dpi)
        {
            double gap = CompactGeometry.Whole(8 * scale);
            var row = new Grid { Width = agents.Width + gap + notices.Width, Height = Math.Max(agents.Height, notices.Height), Background = Brushes.Transparent };
            double middle = NoticeCompactStacks.Middle(row.Height, dpi);
            agents.HorizontalAlignment = notices.HorizontalAlignment = HorizontalAlignment.Left;
            agents.VerticalAlignment = notices.VerticalAlignment = VerticalAlignment.Top;
            agents.Margin = new Thickness(0, middle - NoticeCompactStacks.Middle(agents.Height, dpi), 0, 0);
            notices.Margin = new Thickness(agents.Width + gap, middle - NoticeCompactStacks.Middle(notices.Height, dpi), 0, 0);
            row.Children.Add(agents);
            row.Children.Add(notices);
            return row;
        }

        private static bool Waits(AgentSession session) => session.State is AgentState.Approval or AgentState.Question;
        private static int Rank(AgentState state) => state switch { AgentState.Approval or AgentState.Question => 0, AgentState.Working => 1,
            AgentState.Done => 2, AgentState.Started or AgentState.Idle => 3, _ => 4 };

        private static string StateName(AgentState state) => state switch
        {
            AgentState.Approval => Loc.T("待批准", "Approval"), AgentState.Question => Loc.T("待回答", "Question"),
            AgentState.Working => Loc.T("运行中", "Working"), AgentState.Started => Loc.T("已启动", "Started"),
            AgentState.Done => Loc.T("已完成", "Done"), AgentState.Idle => Loc.T("空闲", "Idle"), _ => Loc.T("已结束", "Ended")
        };

        private static string Elapsed(TimeSpan time)
        {
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
        }
        private static string Pattern(string text) => new([.. text.Select(c => char.IsAsciiDigit(c) ? '0' : c)]);

        private Color AgentColor(string harness)
        {
            string key = harness switch
            {
                "qoder-cn" => "qoder", "trae-cn" => "trae", "workbuddy-ai" => "workbuddy", _ => harness
            };
            return _request.Palette.AppDefault(key) is { } themed
                ? Color.FromArgb(themed.A, themed.R, themed.G, themed.B) : Color.FromRgb(142, 142, 147);
        }
    }
}

internal sealed class AttentionWords(string text, double fontSize, string ink, FontFamily family) : FrameworkElement
{
    private readonly List<(string Text, Brush Ink)> _runs = [(text, NoticeCompactStacks.Brush(ink))];
    private Typeface Face => new(family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;
    public double WordsWidth => _runs.Sum(run => WidthFor(run.Text));
    public double WidthFor(string value) => CompactText.Width(value, Face, fontSize, Dpi);
    public string FirstText
    {
        set { _runs[0] = (value, _runs[0].Ink); InvalidateVisual(); }
    }
    public void Add(string words, string color) => _runs.Add((words, NoticeCompactStacks.Brush(color)));
    protected override Size MeasureOverride(Size availableSize) => new(WordsWidth, double.IsFinite(Height) ? Height : family.LineSpacing * fontSize);
    protected override void OnRender(DrawingContext drawing)
    {
        double x = 0, middle = NoticeCompactStacks.Middle(RenderSize.Height, Dpi);
        foreach (var (words, color) in _runs) x += CompactText.Draw(drawing, this, words, Face, fontSize, color, x, middle, Dpi);
    }
}
