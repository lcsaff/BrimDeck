using System.Diagnostics;
using System.IO;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

internal static class StandaloneReleaseChecks
{
    public static int Run(string mode, string packages, string dataDirectory)
    {
        var temporary = Directory.CreateDirectory(dataDirectory);
        var core = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(core, PortableUpdate.CoreMarker)) || Directory.Exists(Path.Combine(core, "plugins")))
            throw new InvalidDataException("Expected the extracted, empty core release.");
        var app = new App(temporary.FullName, core, Guid.NewGuid().ToString("N")) { Offline = true };
        app.InitializeComponent();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var registration = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                using var process = Process.GetCurrentProcess();
                var started = process.StartTime;
                var runtime = app.Plugins!;
                var panel = app.Windows.OfType<RegisteredPanelWindow>().Single();
                var catalog = app.OfficialCatalog;
                if (mode is "restart-zips" or "preview-zips")
                {
                    Check(panel.IsVisible && runtime.Plugins.Count == 13 && runtime.Plugins.All(p => p.Status == PluginStatus.Active),
                        $"restarted from the installed store, all 13 plugins active, PID {process.Id}");
                    Check(panel.VisiblePageIds.Count == 8 && !File.Exists(Path.Combine(temporary.FullName, "crash.log")),
                        "saved page layout restored in the new process");
                    if (mode == "preview-zips")
                    {
                        timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                        app.ShowPluginManager();
                        app.Windows.OfType<PluginManagerWindow>().Single().Title += " · 官方插件安装验证";
                        Console.WriteLine($"Preview ready, PID {process.Id}");
                    }
                    else app.ExitApplication();
                    return;
                }
                Check(panel.IsVisible && runtime.Plugins.Count == 0 && runtime.Contributions.Count == 0, $"empty core started, PID {process.Id}");
                var names = catalog.Values.Select(p => Path.GetFileNameWithoutExtension(p.Plugin!.EntryAssembly)).ToHashSet();
                Check(!AssemblyLoadContext.All.SelectMany(c => c.Assemblies).Any(a => names.Contains(a.GetName().Name!)), "empty process loaded no plugin entry assemblies");
                var settings = app.Settings.Copy();
                settings.UsageAutoSync = false;
                foreach (var source in settings.Apps) source.Enabled = false;
                settings.ClipboardRecord = false;
                app.UpdateSettings(settings);

                // Install dependency-free packages first. Every archive is installed through the manager's normal operation.
                var pending = catalog.Keys.ToHashSet();
                while (pending.Count != 0)
                {
                    string id = pending.Order().First(id => catalog[id].Plugin!.Dependencies.All(d => !pending.Contains(d.Id)));
                    var zip = Directory.GetFiles(packages, id + "-*.zip").Single();
                    await app.InstallPluginPackageAsync(id, zip);
                    var state = runtime.Plugins.SingleOrDefault(p => p.Id == id);
                    var entries = runtime.Contributions.Where(c => c.PluginId == id).ToArray();
                    Check(state?.Status == PluginStatus.Active && entries.Length > 0,
                        $"{Path.GetFileName(zip)} active, {entries.Length} contributions, PID {process.Id}", app.PackageOperationError(id) ?? state?.Error);
                    if (entries.FirstOrDefault(e => e.Contribution.Kind == ContributionKind.Settings) is { } preferences)
                    {
                        app.ShowPluginSettings(preferences.Contribution.Id);
                        var settingsWindow = app.Windows.OfType<SettingsWindow>().Single();
                        settingsWindow.UpdateLayout();
                        Capture((FrameworkElement)settingsWindow.Content, "settings-" + id);
                        var form = Descendants(settingsWindow).OfType<FrameworkElement>().Single(e => e is not Button &&
                            AutomationProperties.GetAutomationId(e) == preferences.Contribution.Id);
                        var afterOpen = runtime.Plugins.SingleOrDefault(plugin => plugin.Id == id);
                        Check(form is not TextBlock && afterOpen is { Status: PluginStatus.Active, Error: null },
                            $"settings opened: {preferences.Contribution.Id}", afterOpen?.Error ?? (form as TextBlock)?.Text);
                    }
                    await app.SetPluginEnabled(id, false);
                    Check(runtime.Contributions.All(c => c.PluginId != id), $"disabled and withdrew contributions: {id}");
                    await app.SetPluginEnabled(id, true);
                    await app.RemovePluginPackageAsync(id, clearData: false);
                    Check(runtime.Plugins.All(p => p.Id != id) && runtime.Contributions.All(c => c.PluginId != id),
                        $"uninstalled: {id}", app.PackageOperationError(id));
                    await app.InstallPluginPackageAsync(id, zip);
                    Check(runtime.Plugins.Any(p => p.Id == id && p.Status == PluginStatus.Active)
                        && runtime.Contributions.Count(c => c.PluginId == id) == entries.Length,
                        $"reinstalled from its ZIP: {id}", app.PackageOperationError(id));
                    await app.RemovePluginPackageAsync(id, clearData: true);
                    Check(runtime.Plugins.All(p => p.Id != id), $"uninstalled and cleared package data: {id}", app.PackageOperationError(id));
                    await app.InstallPluginPackageAsync(id, zip);
                    Check(runtime.Plugins.Any(p => p.Id == id && p.Status == PluginStatus.Active),
                        $"clean reinstall from its ZIP: {id}", app.PackageOperationError(id));
                    pending.Remove(id);
                }
                var pages = runtime.Contributions.Count(c => c.Contribution.Kind == ContributionKind.Page);
                var compact = runtime.Contributions.Count(c => c.Contribution.Kind == ContributionKind.Compact);
                Check(pages == 8 && compact == 11 && runtime.Plugins.Count == 13 && runtime.Plugins.All(p => p.Status == PluginStatus.Active),
                    $"all installed together, {pages} pages, {compact} compact views");
                var allPages = runtime.Contributions.Where(c => c.Contribution.Kind == ContributionKind.Page).ToArray();
                var layout = app.Settings.Copy();
                foreach (var entry in allPages)
                    RegistrationViews.Layout(layout, entry.Contribution.Id, create: true)!["visible"] = true;
                app.UpdateSettings(layout);
                Check(panel.VisiblePageIds.Count == allPages.Length, $"all {allPages.Length} installed pages visible in the panel");
                for (int position = 0; position < panel.VisiblePageIds.Count; position++)
                {
                    var id = panel.VisiblePageIds[position];
                    if (panel.SelectedPageId != id) panel.OpenPageAt(position);
                    panel.UpdateLayout();
                    Capture((FrameworkElement)panel.Content, "page-" + id);
                    var owner = allPages.Single(e => e.Contribution.Id == id).PluginId;
                    var state = runtime.Plugins.Single(p => p.Id == owner);
                    var mounted = (Dictionary<string, FrameworkElement>)typeof(RegisteredPanelWindow)
                        .GetField("_viewElements", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(panel)!;
                    Check(panel.SelectedPageId == id && mounted.TryGetValue(id, out var view) && view is not TextBlock &&
                        view.IsVisible && view.ActualWidth > 0 && view.ActualHeight > 0 && state.Status == PluginStatus.Active && state.Error is null,
                        $"page opened and laid out: {id}", state.Error);
                }
                Check(panel.SelectedPageId is not null && ReferenceEquals(panel, app.MainWindow) && process.StartTime == started,
                    $"installed page visible in original window: {panel.SelectedPageId}, PID {process.Id}");
                Check(!File.Exists(Path.Combine(temporary.FullName, "crash.log")), "no unhandled desktop exception");
                app.ExitApplication();
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        }, DispatcherPriority.ApplicationIdle);
        return app.Run();
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    private static void Capture(FrameworkElement element, string name)
    {
        if (Environment.GetEnvironmentVariable("BRIMDECK_TEST_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        ClockReleaseChecks.Capture(element, folder, name);
    }

    internal static void Check(bool result, string description, string? error = null)
    {
        if (!result) throw new InvalidOperationException(description + " " + error);
        Console.WriteLine("PASS " + description);
    }
}
