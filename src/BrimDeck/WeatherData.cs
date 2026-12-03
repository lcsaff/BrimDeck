using System.Windows;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

// Adapter for the legacy weather settings and page. The loaded official package owns all
// location, collection, caching and alerts. A detached view cannot start another collection.
internal static class WeatherData
{
    internal static IWeatherDesktop? Provider => (Application.Current as App)?.Plugins?.GetProvider<IWeatherDesktop>();
    internal static bool Offline { get; set; }
    private static bool? _previewLocation, _previewWindows;
    internal static bool Located { get => _previewLocation ?? Provider?.Located ?? false; private set => _previewLocation = value; }
    internal static bool LocatedByWindows { get => _previewWindows ?? Provider?.LocatedByWindows ?? false; private set => _previewWindows = value; }
    internal sealed class State(Func<DeckSettings> settings)
    {
        public List<City> Cities { get => settings().WeatherCities; set => settings().WeatherCities = value; }
        public int Selected { get => settings().WeatherSelected; set => settings().WeatherSelected = value; }
        public WeatherSettings Schedule { get => settings().Weather; set => settings().Weather = value; }
        public bool TrySnapshot(string key, out WeatherSnapshot snapshot)
        {
            if (Provider is { } provider) return provider.TrySnapshot(key, out snapshot);
            snapshot = null!; return false;
        }
        public string AutoKey => Provider?.AutoKey is { } key && key.EndsWith("|" + Schedule.SourceFor(null), StringComparison.Ordinal) ? key : "";
        public City? LocatedCity { get; set; }
        public string DisplayAutoKey => LocatedCity is { } city ? CacheKey(city, Schedule.SourceFor(null)) : AutoKey;
        public string KeyFor(City city) => CacheKey(city, Schedule.SourceFor(city));
    }
    internal static State Load(Func<DeckSettings> settings) => new(settings);
    internal static string CacheKey(City city, string sourceId) => WeatherKeys.CacheKey(city, sourceId);
    internal static void ReleaseCachedSnapshots(bool includeSourceCache = false) => Provider?.ReleaseCachedSnapshots(includeSourceCache);
    internal static void SaveSnapshot(string key, WeatherSnapshot snapshot, string? autoKey = null) =>
        Provider?.SaveSnapshot(key, snapshot, autoKey);
    internal static Task<City?> LocateAsync(WeatherSettings settings, CancellationToken token) =>
        Offline || Provider is not { } provider ? Task.FromResult<City?>(null) : provider.LocateAsync(settings, token);
    internal static Task<(WeatherSnapshot Snapshot, bool Fresh)> CurrentAsync(City city, WeatherSettings settings, string sourceId, CancellationToken token,
        Action<WeatherSnapshot>? progress = null) => Offline || Provider is not { } provider
        ? Task.FromResult((new WeatherSnapshot(), false)) : provider.ReadAsync(city, settings, sourceId, token, progress);
    internal static bool HasWeather(WeatherSnapshot snapshot) => snapshot.Temperature is { } temperature && double.IsFinite(temperature)
        || snapshot.Sources.Keys.Any(domain => domain is "Current" or "Hourly" or "Daily" or "Air" or "History" or "Minutely");
}
