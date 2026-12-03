extern alias MonitorBundle;
extern alias DevicesBundle;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using MonitorPlugin = MonitorBundle::BrimDeck.MonitorPlugin.MonitorPlugin;
using DevicesPlugin = DevicesBundle::BrimDeck.DevicesPlugin.DevicesPlugin;

internal static class ReadingsPackageChecks
{
    public static void Run(Action<string, bool> check)
    {
        var temp = Directory.CreateTempSubdirectory("BrimDeck-readings-");
        var settings = new DeckSettings { MemoryMode = MemoryMode.Saver, MonitorTemperatures = false };
        settings.ExpandedReadings = ExpandedMonitor.Defaults(false, false, false);
        settings.CompactReadings = CompactMonitor.Readings(CompactMonitorMode.Custom, CompactMonitorItems.Cpu);
        try
        {
            var env = new ReadingsEnvironment(Dispatcher.CurrentDispatcher, temp.FullName, _ => settings, _ => { });
            using var monitor = new MonitorPlugin();
            var monitorContext = new Context("brimdeck.monitor");
            monitor.Activate(monitorContext); monitor.Bind(env);
            check("monitor registers its views and starts with no sampler", monitorContext.Contributions.Count == 4 && monitor.SamplersCreated == 0);
            MonitorLayoutSettings(monitor, monitorContext, settings, check);
            var firstView = new PluginView("brimdeck.monitor.compact", "first", null, true);
            monitor.VisibilityChanged(firstView);
            var sampler = monitor.Sampler;
            int samples = 0; sampler.Updated += _ => samples++;
            var secondView = firstView with { WindowId = "second" };
            monitor.VisibilityChanged(secondView); monitor.VisibilityChanged(secondView);
            check("two simultaneous windows and a repeated demand share one sampler", monitor.SamplersCreated == 1 && monitor.VisibleViews == 2 && ReferenceEquals(sampler, monitor.Sampler));
            PumpUntil(() => samples >= 1, TimeSpan.FromSeconds(8));
            check("the shared sampler returns an actual reading", samples > 0 && sampler.Latest is not null);
            monitor.VisibilityChanged(firstView with { Visible = false });
            check("releasing the first window leaves the second sampling", monitor.VisibleViews == 1 && !sampler.Resting);
            monitor.VisibilityChanged(secondView with { Visible = false });
            check("releasing the last demand idles the sampler", monitor.VisibleViews == 0 && sampler.Resting);
            monitor.Dispose();
            int lastCount = samples;
            PumpUntil(() => samples != lastCount, TimeSpan.FromMilliseconds(450));
            check("no callbacks arrive after monitor disposal", samples == lastCount);

            using var devices = new DevicesPlugin();
            var deviceContext = new Context("brimdeck.devices");
            devices.Activate(deviceContext); devices.Bind(env);
            check("devices register their views without starting protocols", deviceContext.Contributions.Count == 4 && devices.CollectorsCreated == 0);
            var page = new PluginView("brimdeck.devices.page", "first", null, true);
            devices.VisibilityChanged(page);
            var collector = devices.Batteries;
            var strip = new PluginView("brimdeck.devices.compact", "second", null, true);
            devices.VisibilityChanged(strip); devices.VisibilityChanged(strip);
            check("one collector serves the page and battery strip", devices.CollectorsCreated == 1 && devices.VisibleViews == 2 && collector.Demand == DeviceDemand.Watch);
            devices.VisibilityChanged(page with { Visible = false });
            check("removing one device view leaves its peer active", devices.VisibleViews == 1 && collector.Demand == DeviceDemand.Watch);
            devices.Dispose();
            check("stopping devices closes all demands", devices.VisibleViews == 0 && collector.Demand == DeviceDemand.None);
        }
        finally { temp.Delete(true); }
    }

    private static void MonitorLayoutSettings(MonitorPlugin monitor, Context context, DeckSettings settings, Action<string, bool> check)
    {
        var theme = PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var font = new FontFamily("Segoe UI");
        const string profile = "monitor-layout-profile";
        var request = new DesktopViewRequest(new(), 1, theme, false, null, (color, _) => color, font, _ => font)
        { ProfileId = profile, Controls = new SettingsControls() };
        var page = monitor.CreateView("brimdeck.monitor.settings", request)!;
        var expanded = Find<ContentControl>(page, "monitor.expanded.preview");
        var compact = Find<ContentControl>(page, "monitor.compact.preview");
        check("expanded and compact settings previews use their rendered WPF views without starting a sampler",
            expanded?.Content?.GetType().Name == "MonitorView" && compact?.Content?.GetType().Name == "MonitorStrip" && monitor.SamplersCreated == 0);
        var originalExpanded = expanded?.Content;
        var move = Find<Button>(page, "monitor.expanded.down.Cpu");
        move?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var saved = context.ReadSettings(profile)?[nameof(DeckSettings.ExpandedReadings)]?.Deserialize<List<ExpandedReading>>();
        check("moving an expanded reading writes the profile and refreshes its preview",
            saved is { Count: > 1 } && saved[0].Item == ExpandedItem.Memory && saved.FindIndex(row => row.Item == ExpandedItem.Cpu) == 3 && expanded?.Content != originalExpanded);
        var originalCompact = compact?.Content;
        var figure = Find<CheckBox>(page, "monitor.compact.figure.Cpu.Temperature");
        if (figure != null)
        {
            figure.IsChecked = true;
            figure.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        var compactReadings = context.ReadSettings(profile)?[nameof(DeckSettings.CompactReadings)]?.Deserialize<List<CompactReading>>();
        check("selecting a compact figure writes the profile and rebuilds the strip preview",
            compactReadings?.Single(row => row.Item == CompactMonitorItems.Cpu).Figures?.Contains(CompactFigures.Temperature) == true && compact?.Content != originalCompact);
        var custom = Find<CheckBox>(page, "monitor.grid.enabled");
        if (custom != null)
        {
            custom.IsChecked = true;
            custom.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        var grid = Find<ComboBox>(page, "monitor.grid.available");
        if (grid != null) grid.SelectedItem = Loc.T("帧率", "Frame rate");
        Find<Button>(page, "monitor.grid.add")?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var added = context.ReadSettings(profile)?["ExpandedLayoutGrid"]?.Deserialize<List<ExpandedGridTile>>();
        check("the four-column editor can add a reading hidden in the automatic layout",
            context.ReadSettings(profile)?[nameof(DeckSettings.ExpandedCustomCards)]?.GetValue<bool>() == true && added?.Any(tile => tile.Item == ExpandedItem.Frames) == true);
        var x = Find<TextBox>(page, "monitor.grid.column");
        var y = Find<TextBox>(page, "monitor.grid.row");
        var width = Find<TextBox>(page, "monitor.grid.width");
        if (x != null && y != null && width != null) { x.Text = "1"; y.Text = "4"; width.Text = "2"; }
        var beforeGridMove = expanded?.Content;
        Find<Button>(page, "monitor.grid.apply")?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var moved = context.ReadSettings(profile)?["ExpandedLayoutGrid"]?.Deserialize<List<ExpandedGridTile>>();
        check("moving and resizing a grid tile updates the saved coordinates and rendered preview",
            moved?.SingleOrDefault(tile => tile.Item == ExpandedItem.Frames) is { Row: 3, Column: 0, Columns: 2 } && expanded?.Content != beforeGridMove);
        Find<Button>(page, "monitor.grid.remove")?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var removed = context.ReadSettings(profile)?["ExpandedLayoutGrid"]?.Deserialize<List<ExpandedGridTile>>();
        check("removing a grid tile preserves the other grid entries", added != null && removed?.Count == added.Count - 1 && removed.All(tile => tile.Item != ExpandedItem.Frames));
        check("monitor layout edits are scoped to the requested profile without modifying the original options",
            context.ReadSettings(null) == null && settings.ExpandedReadings[0].Item == ExpandedItem.Cpu && monitor.SamplersCreated == 0);
    }

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement => Descendants(root).OfType<T>()
        .FirstOrDefault(view => AutomationProperties.GetAutomationId(view) == id);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Descendants(child)) yield return descendant;
    }

    private sealed class SettingsControls : IDesktopSettingsControls
    {
        public Style Style(string key) => new();
        public FrameworkElement Label(string text) => new TextBlock { Text = text };
        public Brush Divider => Brushes.Gray;
        public FrameworkElement Row(string title, FrameworkElement content) => new StackPanel { Children = { Label(title), content } };
        public FrameworkElement Toggle(string title, bool value, Action<bool> change)
        {
            var box = new CheckBox { Content = title, IsChecked = value };
            box.Click += (_, _) => change(box.IsChecked == true);
            return box;
        }
        public FrameworkElement Choice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull
        {
            var combo = new ComboBox { ItemsSource = choices.Select(choice => choice.Label), SelectedIndex = Array.FindIndex(choices, choice => Equals(choice.Value, value)) };
            combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) change(choices[combo.SelectedIndex].Value); };
            return Row(title, combo);
        }
        public void StylePopup(ComboBox combo) { }
        public FrameworkElement ColorGlyph(Color color, bool edit) => new Button();
        public void AttachColorPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply) { }
    }

    private static void PumpUntil(Func<bool> done, TimeSpan limit)
    {
        var end = DateTime.UtcNow + limit;
        while (!done() && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
            Thread.Sleep(10);
        }
    }
    private sealed class Context(string id) : IPluginContext
    {
        private readonly Dictionary<string, JsonNode?> _settings = [];
        public List<PluginContribution> Contributions { get; } = [];
        public string PluginId => id;
        public CancellationToken Lifetime => CancellationToken.None;
        public void Register(PluginContribution contribution) => Contributions.Add(contribution);
        public byte[] ReadResource(string path) => throw new FileNotFoundException(path);
        public void Own(IDisposable resource) { }
        public void Publish(string id, JsonNode? state) { }
        public JsonNode? ReadSettings(string? profile) => _settings.GetValueOrDefault(profile ?? "")?.DeepClone();
        public void WriteSettings(string? profile, JsonNode? value) => _settings[profile ?? ""] = value?.DeepClone();
    }
}
