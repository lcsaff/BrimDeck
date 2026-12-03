using System.IO;
using System.Text.Json;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using WeatherLive = BrimDeck.Weather.WeatherLive;
using WeatherPlugin = BrimDeck.Weather.WeatherPlugin;

internal static class WeatherPreviewChecks
{
    internal static int Run()
    {
        string original = WeatherFiles.Root;
        string root = Path.Combine(Path.GetTempPath(), $"BrimDeck-weather-preview-{Guid.NewGuid():N}");
        string folder = Path.Combine(root, "weather");
        string file = Path.Combine(folder, "compact-current.json");
        WeatherFiles.UseRoot(root);
        try
        {
            var city = new City("Test city", 30, 120);
            var key = new WeatherSelection(city, "open-meteo", "", 0);
            var now = DateTimeOffset.UtcNow;
            var stale = new WeatherReading(city.Name, 10, null, null, true, now.AddHours(-3));
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, JsonSerializer.Serialize(new { City = city, key.Source, Value = stale, LocatedAt = now }));
            if (WeatherLive.ForPreview(key) is not null)
                throw new InvalidOperationException("Preview uses expired weather.");

            WeatherLive.FromDetails(city, key.Source, new WeatherSnapshot { Current = new() { ObservedAt = now, Temperature = 17 } });
            var live = WeatherLive.Acquire(key, () => throw new InvalidOperationException("Preview needs no live refresh."),
                Changed, new Context(), compact: false);
            live.Release(Changed);
            if (WeatherLive.ForPreview(key) is not { Temperature: 17 } ||
                WeatherLive.ForPreview(key with { City = null }) is not { Temperature: 17 })
                throw new InvalidOperationException("Preview lost the last valid reading after the live reader was released.");
            if (WeatherLive.ForPreview(key with { City = new City("Another city", 31, 121) }) is not null ||
                WeatherLive.ForPreview(key with { Source = "hefeng" }) is not null)
                throw new InvalidOperationException("Preview used weather for a different city or source.");

            SharedReader(city);
            Warnings(city);
            Console.WriteLine("PASS: fresh matching previews, shared collection, cached reads, cancellation on deactivation and one prompt per new warning.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            WeatherFiles.UseRoot(original);
            if (File.Exists(file)) File.Delete(file);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void Changed() { }

    private static void SharedReader(City city)
    {
        var original = WeatherSources.All[0];
        var source = new DelayedSource();
        using var plugin = new WeatherPlugin();
        var context = new Context();
        plugin.Activate(context);
        var preferences = new WeatherSettings { Source = source.Info.Id, Warnings = false, RainAlerts = false };
        plugin.Bind(new(() => city, () => preferences, () => MemoryMode.Balanced, () => true, () => true, () => false, _ => { }));
        WeatherSources.All[0] = source;
        try
        {
            var selection = new WeatherSelection(city, source.Info.Id, "", 0);
            int updates = 0;
            using var left = plugin.Acquire(selection, () => updates++);
            using var right = plugin.Acquire(selection, () => updates++);
            PumpUntil(() => source.Calls > 0);
            left.Dispose();
            if (source.Calls != 1 || source.Pending.IsCancellationRequested) throw new Exception("One display released another's reader.");
            var cached = new WeatherSnapshot { Current = new() { Temperature = 8, ObservedAt = DateTimeOffset.Now }, FetchedAt = DateTimeOffset.Now };
            plugin.SaveSnapshot("test-city", cached, null); plugin.ReleaseCachedSnapshots();
            if (!plugin.TrySnapshot("test-city", out var restored) || restored.Temperature != 8 || source.Calls != 1)
                throw new Exception("Reading the snapshot offline issued another request or lost its cached value.");
            plugin.Dispose();
            if (!source.Pending.IsCancellationRequested) throw new Exception("Stopping weather left a request active.");
            source.Finish.SetResult(new WeatherPart { Current = new() { Temperature = 1 } });
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
            if (updates != 0 || source.Calls != 1) throw new Exception("A retired weather reader published a result.");
        }
        finally { WeatherSources.All[0] = original; }
    }

    private static void Warnings(City city)
    {
        var posted = new List<BrimDeck.Core.Notices.NoticeInput>();
        var prefs = new WeatherSettings { Warnings = true };
        var environment = new WeatherEnvironment(() => city, () => prefs, () => MemoryMode.Balanced,
            () => false, () => false, () => true, posted.Add);
        var now = DateTimeOffset.Now;
        var existing = new WarningItem { Id = "existing", Title = "Existing warning", ExpireTime = now.AddHours(1) };
        var fresh = new WarningItem { Id = "new", Title = "New warning", Text = "Heavy rain", ExpireTime = now.AddHours(1) };
        BrimDeck.Weather.WeatherNotices.PostWarnings(environment, city, [existing]);
        BrimDeck.Weather.WeatherNotices.PostWarnings(environment, city, [existing, fresh]);
        BrimDeck.Weather.WeatherNotices.PostWarnings(environment, city, [fresh]);
        prefs.Warnings = false;
        BrimDeck.Weather.WeatherNotices.PostWarnings(environment, city, [new() { Id = "off", Title = "Disabled" }]);
        if (posted.Count != 1 || posted[0].Body != fresh.Text || posted[0].Category != BrimDeck.Core.Notices.NoticeCategory.Warning)
            throw new Exception("Weather did not route exactly one new warning through the host.");
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var frame = new DispatcherFrame();
        var until = DateTime.UtcNow.AddSeconds(3);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { if (ready() || DateTime.UtcNow > until) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
        if (!ready()) throw new TimeoutException("The weather collector did not start.");
    }

    private sealed class DelayedSource : IWeatherSource
    {
        public WeatherSourceInfo Info { get; } = new("fixture", "Fixture", [WeatherDomain.Current]);
        public bool CanServe(City city, WeatherSettings settings) => true;
        public int Calls;
        public CancellationToken Pending;
        public TaskCompletionSource<WeatherPart?> Finish { get; } = new();
        public Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
        { Calls++; Pending = token; return Finish.Task; }
    }
    private sealed class Context : IPluginContext
    {
        public string PluginId => "brimdeck.weather";
        public CancellationToken Lifetime => CancellationToken.None;
        public byte[] ReadResource(string path) => throw new FileNotFoundException(path);
        public void Register(PluginContribution contribution) { }
        public void Own(IDisposable resource) { }
        public void Publish(string contributionId, JsonNode? state) { }
        public JsonNode? ReadSettings(string? profileId) => null;
        public void WriteSettings(string? profileId, JsonNode? value) { }
    }
}
