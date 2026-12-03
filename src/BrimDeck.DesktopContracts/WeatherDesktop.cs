using BrimDeck.Core;
using BrimDeck.Core.Notices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck.DesktopContracts;

public sealed record WeatherSelection(City? City, string Source, string Host, int Generation);
public sealed record WeatherReading(string Name, double Temperature, double? Feels, int? Code, bool Day, DateTimeOffset At);
public interface IWeatherLease : IDisposable
{
    WeatherSelection Key { get; }
    WeatherReading? Latest { get; }
    bool Stale { get; }
}

// Compatibility surface for the existing desktop weather views. All getters are evaluated on
// the UI dispatcher so a change of profile or look takes effect without rebuilding the plugin.
public sealed record WeatherEnvironment(Func<City?> SelectedCity, Func<WeatherSettings> Preferences,
    Func<MemoryMode> MemoryMode, Func<bool> ShowBadge, Func<bool> ShowPage, Func<bool> ShowAlerts, Action<NoticeInput> Post)
{
    public string? DataDirectory { get; init; }
    public Func<bool> BackgroundEnabled { get; init; } = () => false;
    public Func<string?, IWeatherViewHost>? ViewHost { get; init; }
}

// Presentation services of a panel. They keep the same font, controls, menu placement and
// contrast as its other pages, including when a different profile is shown on each display.
public interface IWeatherViewHost
{
    IPanelControls Controls { get; }
    bool Offline { get; }
    WeatherSettings Preferences { get; }
    List<City> Cities { get; }
    int Selected { get; set; }
    void Save();
    void OpenSettings(bool addCity = false);
}

public interface IWeatherPage
{
    FrameworkElement Element { get; }
    void Render(double panelWidth, double panelHeight, double width, double height);
    void Cancel();
    void Show(bool force = false);
    void ReloadSettings();
}

public interface IWeatherDesktop
{
    IWeatherViewHost Panel(string? profile);
    void Bind(WeatherEnvironment environment);
    IWeatherPage CreatePage(IWeatherViewHost host);
    FrameworkElement CreateBadge(IWeatherViewHost host, WeatherReading reading, double scale, double dpi);
    IWeatherLease Acquire(WeatherSelection key, Action changed);
    WeatherReading? Preview(WeatherSelection key);
    void Wake();
    void LocatedAt(City city);
    bool Located { get; }
    bool LocatedByWindows { get; }
    string AutoKey { get; }
    bool TrySnapshot(string key, out WeatherSnapshot snapshot);
    void SaveSnapshot(string key, WeatherSnapshot snapshot, string? autoKey);
    int SourceGeneration { get; }
    HeFengCheck SourceStatus { get; }
    event Action<HeFengCheck>? SourceStatusChanged;
    void InvalidateSource();
    Task<HeFengCheck> ProbeAsync(WeatherSettings settings, CancellationToken token);
    Task<PlaceAnswer> SearchAsync(string words, CancellationToken token);
    Task<Place?> ResolveAsync(Place place, CancellationToken token);
    void ReleaseCachedSnapshots(bool includeSourceCache = false);
    Task<City?> LocateAsync(WeatherSettings settings, CancellationToken token);
    Task<(WeatherSnapshot Snapshot, bool Fresh)> ReadAsync(City city, WeatherSettings settings, string source,
        CancellationToken token, Action<WeatherSnapshot>? progress);
}
