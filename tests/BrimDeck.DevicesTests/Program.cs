using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.DevicesPlugin;
using BrimDeck.PluginContracts;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var temporary = new TemporaryDirectory();
        var settings = new DeckSettings
        {
            DeviceChoices =
            [
                new() { Key = "fixture:primary", Name = "Fixture keyboard", Kind = DeviceKind.Keyboard, Hardware = "B001:CAFE" },
                new() { Key = "fixture:alias", Name = "Fixture receiver", Kind = DeviceKind.Keyboard, Hardware = "B001:CAFE" }
            ]
        };
        using var plugin = new DevicesPlugin();
        var context = new FixtureContext(settings);
        plugin.Activate(context);
        var environment = new ReadingsEnvironment(Dispatcher.CurrentDispatcher, temporary.Path, _ => settings, _ => { });
        plugin.Bind(environment);
        var font = new FontFamily("Segoe UI");
        var request = new DesktopViewRequest(new(), 1, PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!), false, null, (color, _) => color, font, _ => font)
        {
            Controls = new FixtureControls(), ProfileId = "fixture-profile"
        };
        var first = plugin.CreateView("brimdeck.devices.settings", request)!;
        var second = plugin.CreateView("brimdeck.devices.settings", request)!;
        Toggle(first, Loc.T("读取电量", "Read battery"), false);
        Check(settings.DeviceChoices.All(rule => !rule.Read), "read switch applies to both aliases of the same USB hardware");

        Toggle(second, Loc.T("展开页显示", "Show on expanded page"), false);
        Check(settings.DeviceChoices.All(rule => !rule.Read) && !settings.DeviceChoices[0].Expanded,
            "an older settings view saves its change without overwriting the current rules");

        var previewPicker = Element<ComboBox>(second, "devices.preview.kind");
        previewPicker.SelectedIndex = 3;
        var preview = Element<Border>(second, "devices.preview");
        string? name = UIElementAutomationPeer.CreatePeerForElement(preview.Child)?.GetName();
        Check(name is not null && name.Contains("Fixture keyboard") && name.Contains(Devices.Figure(68)),
            "charging preview renders the selected remembered device at the sample charge");
        var rules = Children(second).OfType<StackPanel>().Single(panel =>
            panel.Children.OfType<ScrollViewer>().Any(scroll => ReferenceEquals(scroll.Content, preview)));
        rules.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        double before = ((FrameworkElement)preview.Child).Width;
        settings.DeviceFigures = false;
        plugin.Bind(environment);
        Check(((FrameworkElement)preview.Child).Width < before, "saving display options refreshes the open preview");
        rules.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Click(second, Loc.T("下移", "Move down"));
        Check(settings.DeviceChoices.Select(rule => rule.Key).SequenceEqual(new[] { "fixture:alias", "fixture:primary" }),
            "device order is persisted and the same selected device is retained");
        Check(plugin.CollectorsCreated == 0, "settings preview alone does not contact physical devices");
        return 0;
    }

    private static void Toggle(DependencyObject root, string label, bool value)
    {
        var check = Children(root).OfType<CheckBox>().Single(control => Equals(control.Content, label));
        check.IsChecked = value;
        check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void Click(DependencyObject root, string label) =>
        Children(root).OfType<Button>().Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static T Element<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Children(root).OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static IEnumerable<DependencyObject> Children(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Children(child)) yield return descendant;
        }
    }

    private static void Check(bool value, string description)
    {
        if (!value) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }

    private sealed class FixtureContext(DeckSettings settings) : IPluginContext
    {
        public string PluginId => "brimdeck.devices";
        public CancellationToken Lifetime => CancellationToken.None;
        public void Register(PluginContribution contribution) { }
        public byte[] ReadResource(string path) => throw new FileNotFoundException(path);
        public void Own(IDisposable resource) { }
        public void Publish(string id, JsonNode? state) { }
        public JsonNode? ReadSettings(string? profile) => profile is null
            ? new JsonObject { [nameof(DeckSettings.DeviceChoices)] = JsonSerializer.SerializeToNode(settings.DeviceChoices) } : null;
        public void WriteSettings(string? profile, JsonNode? value)
        {
            if (profile is null && value?[nameof(DeckSettings.DeviceChoices)]?.Deserialize<List<DeviceChoice>>() is { } rules)
                settings.DeviceChoices = rules;
        }
    }

    private sealed class FixtureControls : IDesktopSettingsControls
    {
        public Style Style(string key) => new();
        public FrameworkElement Label(string text) => new TextBlock { Text = text };
        public Brush Divider => Brushes.Transparent;
        public FrameworkElement Row(string title, FrameworkElement content) => new StackPanel { Children = { Label(title), content } };
        public FrameworkElement Toggle(string title, bool value, Action<bool> change)
        {
            var check = new CheckBox { Content = title, IsChecked = value };
            check.Click += (_, _) => change(check.IsChecked == true);
            return check;
        }
        public FrameworkElement Choice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull
            => Label(title);
        public void StylePopup(ComboBox combo) { }
        public FrameworkElement ColorGlyph(Color color, bool edit) => new Border { Background = new SolidColorBrush(color) };
        public void AttachColorPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply) { }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("BrimDeck-DeviceRules-");
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }
}
