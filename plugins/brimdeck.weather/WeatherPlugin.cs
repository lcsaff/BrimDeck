using BrimDeck.PluginContracts;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using System.Windows;
using System.Windows.Controls;

namespace BrimDeck.Weather;

public sealed partial class WeatherPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IDesktopBinding, IWeatherDesktop, IDesktopViewFactory, IDisposable
{
    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.WeatherWidth = double.IsFinite(settings.WeatherWidth) ? Math.Clamp(settings.WeatherWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 760;
        settings.WeatherHeight = double.IsFinite(settings.WeatherHeight) ? Math.Clamp(settings.WeatherHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 350;
        // 过滤空白城市时保留原索引：选中项若被删掉就回退到自动定位（-1），不能被后面一座城顶替。
        int selectedBefore = settings.WeatherSelected;
        var kept = new List<(int Original, City City)>();
        var cities = settings.WeatherCities ?? [];
        for (int i = 0; i < cities.Count; i++)
        {
            var city = cities[i];
            if (city is null || string.IsNullOrWhiteSpace(city.Name)) continue;
            kept.Add((i, city with { Name = city.Name.Trim(), LocationId = (city.LocationId ?? "").Trim() }));
        }
        settings.WeatherCities = kept.Take(DeckSettings.MaxWeatherCities).Select(entry => entry.City).ToList();
        int selectedAt = selectedBefore >= 0 ? kept.FindIndex(entry => entry.Original == selectedBefore) : -1;
        // 被过滤或超限截断的选中项回退到自动定位，绝不滑到相邻城市。
        settings.WeatherSelected = selectedAt >= 0 && selectedAt < settings.WeatherCities.Count ? selectedAt : -1;
        settings.Weather ??= new(); settings.Weather.Normalize();
        // Without the current location the page shows a saved city: the first one when none is chosen.
        if (!settings.Weather.UseLocation && settings.WeatherSelected < 0 && settings.WeatherCities.Count > 0) settings.WeatherSelected = 0;
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsWeather(style);

    internal static CancellationToken Lifetime { get; private set; }
    internal static WeatherEnvironment? Environment { get; private set; }
    internal bool Active => _lifetime?.IsCancellationRequested == false;
    private IPluginContext? _context;
    private CancellationTokenSource? _lifetime;
    private readonly HashSet<WeatherView> _views = [];
    private event Action? SelectionUpdated;
    private IWeatherLease? _background;
    private IDesktopPlatform? _desktop;
    public void Attach(IDesktopPlatform desktop)
    {
        _desktop=desktop;
        WeatherSecrets.Use(desktop.Credentials);
        Bind(new(() => desktop.Settings.WeatherCities.ElementAtOrDefault(desktop.Settings.WeatherSelected),
            () => desktop.Settings.Weather, () => desktop.Settings.MemoryMode,
            () => desktop.VisibleSettings.Any(settings => settings.ShowsWeather(settings.Style)),
            () => desktop.Settings.WeatherPage, () => desktop.Settings.NoticesEnabled, desktop.Post)
        {
            DataDirectory = desktop.DataDirectory, BackgroundEnabled = () => !desktop.Exiting && !desktop.Offline,
            ViewHost = profile => new WeatherPanelHost(desktop, desktop.Controls(profile))
        });
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Resume) Wake();
        else UpdateBackground();
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        HeFengMonitor.Changed += SourceChanged;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.Lifetime);
        Lifetime = _lifetime.Token;
        context.Register(new("brimdeck.weather.page", ContributionKind.Page, "天气", "Weather"));
        context.Register(new("brimdeck.weather.compact", ContributionKind.Compact, "天气", "Weather"));
        context.Register(new("brimdeck.weather.settings", ContributionKind.Settings, "天气设置", "Weather settings"));
        context.Register(new("brimdeck.weather.refresh", ContributionKind.Background, "刷新天气", "Refresh weather"));
        context.Register(new("brimdeck.weather.prompt", ContributionKind.Prompt, "天气提醒", "Weather alerts"));
    }

    public void Bind(WeatherEnvironment environment)
    {
        Environment = environment;
        if (environment.DataDirectory is { Length: > 0 } path) WeatherFiles.UseRoot(path);
        UpdateBackground();
    }
    private void UpdateBackground()
    {
        var environment = Environment;
        WeatherSelection? selection = null;
        if (_lifetime?.IsCancellationRequested == false && environment?.BackgroundEnabled() == true)
        {
            var preferences = environment.Preferences();
            bool alerts = environment.ShowAlerts() && (preferences.Warnings || preferences.RainAlerts);
            bool warmPage = environment.MemoryMode() == MemoryMode.Smooth && environment.ShowPage();
            var city = environment.SelectedCity();
            if ((alerts || warmPage) && (city is not null || preferences.UseLocation))
            {
                string source = preferences.SourceFor(city);
                selection = new(city, source, source == "hefeng" ? preferences.HeFengHost : "", source == "hefeng" ? SourceGeneration : 0);
            }
        }
        if (_background?.Key == selection) return;
        _background?.Dispose();
        _background = selection is null ? null : Acquire(selection, () => { });
    }
    public IWeatherViewHost Panel(string? profile) => Environment?.ViewHost?.Invoke(profile)
        ?? throw new InvalidOperationException("Weather panel services are unavailable.");

    public IWeatherPage CreatePage(IWeatherViewHost host)
    {
        var page = new WeatherView(this, host);
        page.Loaded += (_, _) => _views.Add(page);
        page.Unloaded += (_, _) => _views.Remove(page);
        return page;
    }
    internal void SelectionChanged(WeatherView source)
    {
        UpdateBackground();
        foreach (var view in _views.ToArray()) if (view != source) view.ReloadSettings();
        SelectionUpdated?.Invoke();
    }
    public FrameworkElement CreateBadge(IWeatherViewHost host, WeatherReading reading, double scale, double dpi) =>
        CompactWeatherBadge.Build(host.Controls, reading.Name, reading.Temperature, reading.Feels, reading.Code, reading.Day,
            host.Preferences, scale, host.Controls.Primary, host.Controls.Secondary, new WeatherInks(host.Controls), dpi);

    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
    {
        if (Environment?.ViewHost?.Invoke(request.ProfileId) is not { } host) return null;
        if (contributionId == "brimdeck.weather.compact") return Compact(host, request.Scale);
        if (contributionId == "brimdeck.weather.settings") return SettingsForm(host, request);
        if (contributionId != "brimdeck.weather.page") return null;
        var page = CreatePage(host);
        var settings = request.Options.Deserialize<DeckSettings>() ?? new();
        double width = request.Options["page.width"]?.GetValue<double>() ?? settings.WeatherWidth;
        double height = request.Options["page.height"]?.GetValue<double>() ?? settings.WeatherHeight;
        var content = new WeatherPageContainer(page, request.Scale);
        content.ArrangePage(width, height, PanelHeader.ForPanel(height).Row);
        return content;
    }

    private FrameworkElement Compact(IWeatherViewHost host, double scale)
    {
        var slot = new WeatherCompactSlot();
        IWeatherLease? lease = null;
        void Refresh()
        {
            lease?.Dispose(); lease = null;
            if (_lifetime?.IsCancellationRequested != false || !slot.IsLoaded || !slot.IsVisible || host.Offline) return;
            var city = host.Cities.ElementAtOrDefault(host.Selected);
            if (city is null && !host.Preferences.UseLocation) { slot.Content = null; return; }
            var source = host.Preferences.SourceFor(city);
            lease = Acquire(new(city, source, source == "hefeng" ? host.Preferences.HeFengHost : "", source == "hefeng" ? HeFengMonitor.Generation : 0), Show, true);
            Show();
        }
        void Show()
        {
            slot.Content = lease is { Stale: false, Latest: { } reading }
                ? CreateBadge(host, reading, scale, System.Windows.Media.VisualTreeHelper.GetDpi(slot).DpiScaleX) : null;
        }
        slot.Loaded += (_, _) => { SelectionUpdated += Refresh; Refresh(); };
        slot.Unloaded += (_, _) => { SelectionUpdated -= Refresh; lease?.Dispose(); lease = null; };
        slot.IsVisibleChanged += (_, _) => Refresh();
        return slot;
    }

    public IWeatherLease Acquire(WeatherSelection key, Action changed) => Acquire(key, changed, false);
    private IWeatherLease Acquire(WeatherSelection key, Action changed, bool compact)
    {
        var environment = Environment ?? throw new InvalidOperationException("The weather display has not been bound.");
        var context = _context ?? throw new InvalidOperationException("The weather plugin is inactive.");
        var live = WeatherLive.Acquire(key, environment.Preferences, changed, context, compact);
        return new Lease(live, changed, compact);
    }
    private sealed class Lease(WeatherLive live, Action changed, bool compact) : IWeatherLease
    {
        private Action? _changed = changed;
        public WeatherSelection Key => live.Key;
        public WeatherReading? Latest => live.Latest;
        public bool Stale => live.Stale;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _changed, null) is { } callback) live.Release(callback, compact);
        }
    }

    public WeatherReading? Preview(WeatherSelection key) => WeatherLive.ForPreview(key);
    public void Wake() => WeatherLive.Wake();
    public void LocatedAt(City city) => WeatherLive.Located(city);
    public bool Located => WeatherData.Located;
    public bool LocatedByWindows => WeatherData.LocatedByWindows;
    public string AutoKey => WeatherData.AutoKey;
    public bool TrySnapshot(string key, out WeatherSnapshot snapshot) => WeatherData.TryReadSnapshot(key, out snapshot);
    public void SaveSnapshot(string key, WeatherSnapshot snapshot, string? autoKey)
    {
        if (_lifetime?.IsCancellationRequested == false) WeatherData.SaveSnapshot(key, snapshot, autoKey);
    }
    public int SourceGeneration => HeFengMonitor.Generation;
    public HeFengCheck SourceStatus => HeFengMonitor.Current;
    public event Action<HeFengCheck>? SourceStatusChanged;
    private void SourceChanged(HeFengCheck check) => SourceStatusChanged?.Invoke(check);
    public void InvalidateSource() => HeFengMonitor.Invalidate();
    public async Task<HeFengCheck> ProbeAsync(WeatherSettings settings, CancellationToken token)
    {
        using var request = Link(token);
        return await Track(HeFengSource.ProbeAsync(settings, request.Token));
    }
    public async Task<PlaceAnswer> SearchAsync(string words, CancellationToken token)
    {
        using var request = Link(token);
        return await Track(PlaceFinder.Shared.SearchAsync(words, request.Token));
    }
    public async Task<Place?> ResolveAsync(Place place, CancellationToken token)
    {
        using var request = Link(token);
        return await Track(PlaceFinder.Shared.ResolveAsync(place, request.Token));
    }
    public void ReleaseCachedSnapshots(bool includeSourceCache = false)
    {
        WeatherData.ReleaseCachedSnapshots();
        if (includeSourceCache) WeatherCache.ReleaseMemory();
    }
    public async Task<City?> LocateAsync(WeatherSettings settings, CancellationToken token)
    {
        using var request = Link(token);
        return await Track(WeatherData.LocateAsync(settings, request.Token));
    }
    public async Task<(WeatherSnapshot Snapshot, bool Fresh)> ReadAsync(City city, WeatherSettings settings, string source,
        CancellationToken token, Action<WeatherSnapshot>? progress)
    {
        using var request = Link(token);
        request.Token.ThrowIfCancellationRequested();
        return await Track(WeatherData.CurrentAsync(city, settings, source, request.Token, progress));
    }

    private Task<T> Track<T>(Task<T> work)
    {
        _context?.Track(work);
        return work;
    }
    private CancellationTokenSource Link(CancellationToken token) =>
        CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime?.Token ?? new CancellationToken(true));

    public void Dispose()
    {
        if (_lifetime is null) return;
        _lifetime.Cancel();
        HeFengMonitor.Changed -= SourceChanged; SourceStatusChanged = null;
        foreach (var view in _views.ToArray()) view.Stop();
        _views.Clear(); SelectionUpdated = null;
        _background?.Dispose(); _background = null;
        WeatherLive.StopAll();
        WeatherData.ReleaseCachedSnapshots();
        RequestGate.Stop();
        WeatherHttp.Stop();
        _lifetime?.Dispose(); _lifetime = null;
        _context = null; Environment = null;
    }
}
