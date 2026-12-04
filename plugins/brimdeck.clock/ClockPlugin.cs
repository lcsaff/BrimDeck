using BrimDeck.Core;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

namespace BrimDeck.Clock;

public sealed class ClockPlugin : IOfficialPlugin, IThemePreferencesProvider, IDesktopSettingsValidator, ICompactVisibility,
    IDesktopViewFactory, IDesktopToolbarContent, IDesktopSettingsPlacement, IDesktopSettingsPages, IDesktopSettingsSearch, IDesktopCompactSettings, IDisposable
{
    IThemePreferences IThemePreferencesProvider.ThemePreferences { get; } = new ClockThemePreferences();

    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        if (!Enum.IsDefined(settings.ClockStyle)) settings.ClockStyle = ClockStyle.Minimal;
        if (!Enum.IsDefined(settings.ClockColor)) settings.ClockColor = ClockColor.White;
        if (!Enum.IsDefined(settings.ClockDatePosition)) settings.ClockDatePosition = ClockDatePosition.Right;
        if (!Enum.IsDefined(settings.ClockDateFormat)) settings.ClockDateFormat = ClockDateFormat.MonthDaySlash;
        if (!Enum.IsDefined(settings.ClockWeekday)) settings.ClockWeekday = ClockWeekday.After;
        settings.ClockCustomColor = AppPresets.NormalizeColor(settings.ClockCustomColor) is { Length: > 0 } custom ? custom : ClockColors.DefaultCustom;
        var stops = (settings.ClockGradient ?? []).Select(AppPresets.NormalizeColor).ToList();
        settings.ClockGradient = stops.Count == 3 && stops.All(stop => stop.Length > 0) ? stops : [.. ClockColors.Sunset];
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsClock(style);

    bool IDesktopCompactSettings.OwnsVisibility(string contributionId) => contributionId == Compact;

    DesktopCompactOptions? IDesktopCompactSettings.DescribeOptions(string contributionId, CompactStyle style)
    {
        if (contributionId != Compact || style is not (CompactStyle.Notch or CompactStyle.Capsule)) return null;
        bool notch = style == CompactStyle.Notch;
        return new(Loc.T("时间设置", "Clock settings"), notch ? nameof(DeckSettings.NotchClock) : nameof(DeckSettings.CapsuleClock),
            "clock.visibility", (settings, shown) =>
            {
                if (notch) settings.NotchClock = shown;
                else settings.CapsuleClock = shown;
            });
    }

    IReadOnlyList<DesktopSettingsPlacement> IDesktopSettingsPlacement.SettingsPlacements(string contributionId) =>
        contributionId == Settings ? [new("settings.appearance", "notch"), new("settings.appearance", "capsule")] : [];

    IReadOnlyList<DesktopSettingsPage> IDesktopSettingsPages.SettingsPages(string contributionId) => [];

    IReadOnlyList<DesktopSettingsSearchItem> IDesktopSettingsSearch.SettingsSearchItems(string contributionId) => contributionId == Settings ?
        [new("settings.appearance", "显示时间", "Show clock", "clock.visibility", "时钟 time")] : [];

    internal const string Compact = "brimdeck.clock.compact", Settings = "brimdeck.clock.settings";
    private readonly HashSet<ClockFace> _visible = [];
    private readonly Dictionary<ClockFace, IDisposable> _coverWatches = [];
    private DispatcherTimer? _timer;
    private IPluginContext? _context;
    private bool _active;

    public void Activate(IPluginContext context)
    {
        context.Register(new(Compact, ContributionKind.Compact, "时间", "Clock"));
        context.Register(new(Settings, ContributionKind.Settings, "时间设置", "Clock settings"));
        _context = context;
        _active = true;
    }

    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
    {
        if (!_active) return null;
        var options = request.Options.Deserialize<ClockAppearance>() ?? new();
        if (contributionId == Settings && request.Controls != null)
            return new ClockSettingsForm(request, options, _context!).Build(request.Group);
        if (contributionId != Compact) return null;
        if (request.Group == "toolbar.center") return ClockToolbar.Create(request);
        var face = new ClockFace(options, request);
        if (request.PreviewTime != null) return face;
        var cover = ClockColors.Shown(options.ClockColor, request.HighContrast) == ClockColor.Cover ? request.CoverSource : null;
        face.Loaded += (_, _) => Demand(face, cover, request);
        face.Unloaded += (_, _) => Hide(face);
        face.IsVisibleChanged += (_, _) => Demand(face, cover, request);
        return face;
    }

    bool IDesktopToolbarContent.HasToolbarContent(string contributionId, string slot) => contributionId == Compact && slot == "center";

    private void Demand(ClockFace face, IDesktopCoverSource? cover, DesktopViewRequest request)
    {
        if (!_active) return;
        if (face.IsLoaded && face.IsVisible)
        {
            if (!_visible.Add(face)) return;
            face.Time = DateTime.Now;
            if (cover is not null)
                _coverWatches.Add(face, cover.WatchColor(request, color => face.SetCoverColor(request, color)));
            Schedule();
        }
        else Hide(face);
    }

    private void Hide(ClockFace face)
    {
        if (_coverWatches.Remove(face, out var watch)) watch.Dispose();
        if (_visible.Remove(face)) Schedule();
    }

    private void Schedule()
    {
        _timer?.Stop();
        if (_visible.Count == 0) return;
        if (_timer == null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background);
            _timer.Tick += Tick;
        }
        var now = DateTime.Now;
        _timer.Interval = _visible.Any(face => face.Seconds)
            ? TimeSpan.FromMilliseconds(1020 - now.Millisecond)
            : TimeSpan.FromMilliseconds(60050 - now.Second * 1000 - now.Millisecond);
        _timer.Start();
    }

    private void Tick(object? sender, EventArgs args)
    {
        var now = DateTime.Now;
        foreach (var face in _visible)
            if (face.Seconds || face.Time.Minute != now.Minute || face.Time.Date != now.Date || face.Time.Hour != now.Hour) face.Time = now;
        Schedule();
    }

    public void Dispose()
    {
        _active = false;
        _context = null;
        if (_timer != null) { _timer.Stop(); _timer.Tick -= Tick; _timer = null; }
        foreach (var watch in _coverWatches.Values) watch.Dispose();
        _coverWatches.Clear();
        _visible.Clear();
    }
}
