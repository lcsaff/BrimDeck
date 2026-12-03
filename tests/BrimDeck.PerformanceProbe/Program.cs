using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Native;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows;
using System.Windows.Threading;

internal static class Program
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static ConstructorInfo? IsolatedConstructor => typeof(App).GetConstructor(Members, [typeof(string), typeof(string), typeof(string)]);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["inspect"])
        {
            var displays = Displays.Current().Select(d => new { d.Id, d.Name, d.Primary, d.Bounds.Width, d.Bounds.Height, d.Refresh });
            Console.WriteLine(JsonSerializer.Serialize(new {
                Isolated = IsolatedConstructor is not null,
                Storage = typeof(DeckSettings).Assembly.GetType("BrimDeck.Core.AppDataDirectory") is not null,
                Displays = displays, PointerReadable = GetCursorPos(out _), Runtime = Environment.Version.ToString(), Processors = Environment.ProcessorCount,
                OS = Environment.OSVersion.VersionString
            }));
            return 0;
        }
        if (args is not ["measure", var folder, var token, var screenCount] || !int.TryParse(screenCount, out int expected)
            || expected is not (1 or 2) || !Guid.TryParseExact(token, "N", out _) || !Path.IsPathFullyQualified(folder))
            return 2;
        if (File.ReadAllText(Path.Combine(folder, ".brimdeck-probe")) != token)
            throw new InvalidOperationException("Data directory is not owned by this measurement.");
        if(!GetCursorPos(out _))throw new InvalidOperationException("Performance measurement requires an accessible interactive desktop cursor. No input was sent.");
        var started = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        App app;
        if (IsolatedConstructor is { } ctor)
        {
            if (typeof(DeckSettings).Assembly.GetType("BrimDeck.Core.AppDataDirectory") is null)
                throw new InvalidOperationException("The host does not yet isolate all application data.");
            app = (App)ctor.Invoke([folder, AppContext.BaseDirectory, token]);
        }
        else
        {
            var baselineFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BrimDeck");
            if (!Path.GetFullPath(folder).Equals(baselineFolder, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The legacy host requires the reserved empty data directory.");
            app = new App();
        }
        app.InitializeComponent();
        app.Dispatcher.InvokeAsync(async () => {
            try
            {
                var panels = app.Windows.OfType<Window>()
                    .Where(window => window.GetType().Name is "RegisteredPanelWindow" or "MainWindow").ToArray();
                if (panels.Length != expected || panels.Any(panel => !panel.IsVisible || Expanded(panel)))
                    throw new InvalidOperationException($"Expected {expected} visible collapsed panels.");
                double startup = (DateTime.UtcNow - started).TotalMilliseconds;
                await Task.Delay(15000);
                if(!GetCursorPos(out var cursor))throw new InvalidOperationException("The interactive desktop became unavailable before sampling.");
                foreach(var panel in panels)
                {
                    var surface=panel.GetType().GetMethod("ScreenArea",Members)?.Invoke(panel,null) as Rect?;
                    if(surface?.Contains(new Point(cursor.X,cursor.Y))==true)throw new InvalidOperationException("Move the pointer away from the panel before measuring its idle state.");
                }
                using var process = Process.GetCurrentProcess();
                var elapsed = Stopwatch.StartNew();
                var cpu = process.TotalProcessorTime;
                var memory = new List<long>();
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(1000);
                    process.Refresh();
                    memory.Add(process.WorkingSet64);
                }
                double cpuPercent = (process.TotalProcessorTime - cpu).TotalMilliseconds / elapsed.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
                var shelf = Service(app, "IShelfDesktop") is { } owner ? Property(owner, "Workspace") : Property(app, "Shelf");
                var music = Service(app, "IMusicDesktop");
                var counts = new {
                    Monitor = ActiveCollector(app, "IMonitorDesktop", "_sampler", "Monitor"),
                    Devices = ActiveCollector(app, "IDevicesDesktop", "_batteries", "Devices"),
                    Media = music is null ? Present(Property(app, "Media")) : Convert.ToInt32(Property(music, "Monitoring")), Weather = WeatherCollectors(),
                    Pipe = typeof(App).GetField("_noticePipe", Members)?.GetValue(app) is { } router
                        ? Present(Field(router, "_listener")) : Present(Field(Property(app, "Notices")!, "_pipe")),
                    Clipboard = shelf is null ? 0 : shelf.GetType().GetProperty("Watching", Members)?.GetValue(shelf) is bool watching
                        ? Convert.ToInt32(watching) : Present(Field(shelf, "_watch"))
                };
                if (panels.Any(Expanded))
                    throw new InvalidOperationException("A panel opened during idle sampling.");
                var firstFrame = new TaskCompletionSource();
                var opening = Stopwatch.StartNew();
                var stages = new Dictionary<string, double>();
                void Mark(string name) => stages.TryAdd(name, Math.Round(opening.Elapsed.TotalMilliseconds, 2));
                var trace = typeof(App).GetProperty("PageOpenTiming", Members);
                trace?.SetValue(app, (Action<string>)Mark);
                void Layout(object? sender, EventArgs e)
                {
                    if (panels.Any(panel => ShowsAgenda(panel) && panel.IsMeasureValid && panel.IsArrangeValid)) Mark("layout");
                }
                void Frame(object? sender, EventArgs e)
                {
                    Mark("firstRendering");
                    if (!stages.ContainsKey("layout")) return;
                    CompositionTarget.Rendering -= Frame;
                    Mark("rendering");
                    firstFrame.TrySetResult();
                }
                foreach (var deck in panels) deck.LayoutUpdated += Layout;
                CompositionTarget.Rendering += Frame;
                try
                {
                    opening.Restart();
                    app.OpenPageFromHotkey(0);
                    Mark("handlerReturned");
                    await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
                }
                finally
                {
                    trace?.SetValue(app, null);
                    foreach (var deck in panels) deck.LayoutUpdated -= Layout;
                    CompositionTarget.Rendering -= Frame;
                }
                if (panels.Count(ShowsAgenda) != 1)
                    throw new InvalidOperationException("First visible page was not Agenda.");
                double frame = stages["rendering"];
                Console.WriteLine(JsonSerializer.Serialize(new {
                    Panels = panels.Length, StartupIdleMs = Math.Round(startup, 1), CPU = Math.Round(cpuPercent, 3),
                    WSMinMiB = Math.Round(memory.Min() / 1048576d, 2), WSMaxMiB = Math.Round(memory.Max() / 1048576d, 2),
                    Counts = counts, FirstRenderingCallbackMs = Math.Round(stages["firstRendering"], 1),
                    FirstAgendaFrameMs = Math.Round(frame, 1), AgendaStagesMs = stages
                }));
                app.ExitApplication();
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        }, DispatcherPriority.ApplicationIdle);
        return app.Run();
    }

    private static bool Expanded(Window panel) => Property(panel, "Expanded") is true || Property(panel, "IsOpenForHotkey") is true;
    private static bool ShowsAgenda(Window panel) => Expanded(panel) && (Property(panel, "SelectedPageId") is string id
        ? id == "brimdeck.agenda.page" : Property(panel, "CurrentPage") is DeckPage.Agenda);
    private static int ActiveCollector(App app, string provider, string field, string legacy)
    {
        var worker = Service(app, provider) is { } plugin ? Field(plugin, field) : Property(app, legacy);
        return worker is not null && Property(worker, "IsDisposed") is not true &&
            (Property(worker, "Demand") is not Enum demand || Convert.ToInt32(demand) != 0) ? 1 : 0;
    }
    private static object? Service(App app, string name)
    {
        var runtime = Property(app, "Plugins");
        var contract = Type.GetType("BrimDeck.DesktopContracts." + name + ", BrimDeck.DesktopContracts");
        return runtime is null || contract is null ? null : runtime.GetType().GetMethods(Members)
            .Single(method => method.Name == "GetProvider" && method.IsGenericMethod && method.GetParameters().Length == 0)
            .MakeGenericMethod(contract).Invoke(runtime, null);
    }

    private static object? Property(object value, string property) => value.GetType().GetProperty(property, Members)?.GetValue(value);
    private static object? Field(object value, string field) => value.GetType().GetField(field, Members)!.GetValue(value);
    private static int Present(object? value) => value is null ? 0 : 1;
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    private static int WeatherCollectors()
    {
        var type = typeof(App).Assembly.GetType("BrimDeck.WeatherLive")
            ?? AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "BrimDeck.Weather").GetType("BrimDeck.Weather.WeatherLive", true)!;
        var active = type.GetField("Active", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        return ((IDictionary)active!).Count;
    }
}
