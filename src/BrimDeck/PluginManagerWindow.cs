using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class PluginManagerWindow : Window
{
    private readonly App _app;
    private readonly StackPanel _rows = new();
    private readonly TextBox _search = new() { Margin = new Thickness(0, 6, 0, 4), MinWidth = 200 };
    private readonly Dictionary<string, StackPanel> _packageRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _packageRowKeys = new(StringComparer.Ordinal);
    private string? _status;
    private readonly TextBlock _saveStatus = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    public PluginManagerWindow(App app)
    {
        _app = app;
        TextClarity.SetClearType(this, true);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        var palette = new SettingsPalette(SettingsPalette.IsDark(app.Settings.Theme));
        palette.Apply(Resources);
        Background = UI.Brush(palette.Surface); Foreground = UI.Brush(palette.Primary);
        Title = Loc.T("BrimDeck · 插件管理", "BrimDeck · Plugin management");
        Width = 520; Height = 550; MinWidth = 380; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var content = new DockPanel { Margin = new Thickness(20) };
        var body = new StackPanel(); body.Children.Add(_saveStatus);
        body.Children.Add(new TextBlock { Text = Loc.T("官方插件", "Official plugins"), FontSize = 22, FontWeight = FontWeights.SemiBold });
        AutomationProperties.SetName(_search, Loc.T("搜索插件和设置", "Search plugins and settings"));
        body.Children.Add(new Label { Content = Loc.T("搜索插件和设置", "Search plugins and settings"), Target = _search });
        body.Children.Add(_search);
        body.Children.Add(_rows);
        content.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = content;
        _search.TextChanged += (_, _) => FilterPackages();
        Refresh(true);
    }

    internal void SaveStatus(string text, bool error = false)
    {
        _saveStatus.Text = text;
        _saveStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        _saveStatus.Foreground = error ? Brushes.IndianRed : Foreground;
    }

    internal void Refresh(bool structureChanged)
    {
        if (_app.Plugins is not { } plugins) return;
        var entries = plugins.Plugins.ToDictionary(plugin => plugin.Id, StringComparer.Ordinal);
        var contributions = plugins.Contributions.ToLookup(item => item.PluginId);
        string status = $"{_app.PackageOperationRunning}\n" + string.Join("\n",
            _app.PackageStatuses.Select(p => $"{p.Id}/{p.State}/{p.Error}/{_app.PackageOperationError(p.Id)}/{entries.GetValueOrDefault(p.Id)}"));
        if (!structureChanged && status == _status) return;
        _status = status;
        foreach (var package in _app.PackageStatuses)
        {
            string id = package.Id;
            var plugin = entries.GetValueOrDefault(id);
            var manifest = _app.OfficialCatalog[id].Plugin;
            string name = (Loc.IsEnglish ? manifest?.NameEn : manifest?.Name) ?? manifest?.Name ?? plugin?.Name ?? id;
            bool enabled = _app.Settings.IsPluginEnabled(id);
            if (!_packageRows.TryGetValue(id, out var row))
            {
                row = new StackPanel { Margin = new Thickness(0, 12, 0, 2) };
                _packageRows.Add(id, row);
                _rows.Children.Add(row);
            }
            var rowKey = $"{_app.Settings.CurrentProfile}\n{name}\n{enabled}\n{package}\n{plugin}\n{_app.PackageOperationError(id)}\n" +
                string.Join("\n", contributions[id].Select(entry => $"{entry.Activation}/{entry.Contribution.Id}"));
            bool canToggle = plugin != null && !_app.PackageOperationRunning && !package.Removing;
            if (_packageRowKeys.GetValueOrDefault(id) == rowKey)
            {
                row.Children.OfType<CheckBox>().First().IsEnabled = canToggle;
                if (row.Children.OfType<WrapPanel>().FirstOrDefault() is { } actions) actions.IsEnabled = !_app.PackageOperationRunning;
                continue;
            }
            _packageRowKeys[id] = rowKey;
            row.Children.Clear();
            var toggle = new CheckBox { IsChecked = enabled, Content = name, FontWeight = FontWeights.SemiBold,
                IsEnabled = canToggle };
            AutomationProperties.SetAutomationId(toggle, id);
            toggle.Click += async (_, _) =>
            {
                bool next = toggle.IsChecked == true;
                if (!next && !ConfirmDependents(id)) { toggle.IsChecked = enabled; return; }
                await _app.SetPluginEnabled(id, next);
            };
            row.Children.Add(toggle);
            var version = manifest?.Version;
            Detail(row, string.Join(" · ", new[] { version, PackageLabel(package.State), RuntimeLabel(plugin?.Status) }
                .Where(text => text != null)));
            if (manifest?.Dependencies is { Length: > 0 } dependencies)
                Detail(row, Loc.T("依赖 ", "Requires ") + string.Join(", ", dependencies.Select(dependency =>
                    dependency.Id + " ≥ " + dependency.MinVersion + (dependency.MaxVersion is { } max ? " ≤ " + max : ""))));
            foreach (var error in new[] { package.Error, plugin?.Error, _app.PackageOperationError(id) }.OfType<string>().Distinct())
                Detail(row, error);
            AddPackageActions(row, package, plugin);
            foreach (var item in contributions[id].Where(c => c.Contribution.Kind == ContributionKind.Settings))
            {
                var open = new Button { Content = RegistrationViews.Title(item), HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(16, 4, 0, 0) };
                open.Click += (_, _) => _app.ShowPluginSettings(item.Contribution.Id);
                row.Children.Add(open);
            }
            foreach (var item in contributions[id].Where(c => c.Contribution.Kind is ContributionKind.Command or ContributionKind.Hotkey))
            {
                var action = new Button { Content = RegistrationViews.Title(item), HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(16, 4, 0, 0) };
                AutomationProperties.SetAutomationId(action, item.Contribution.Id);
                row.Children.Add(action);
                var result = new TextBlock { Margin = new Thickness(16, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
                row.Children.Add(result);
                if (_app.PluginGesture(item) is { Length: > 0 } gesture)
                    result.Text = $"{gesture} · {_app.PluginHotkeyStatus(item.Contribution.Id)}";
                action.Click += async (_, _) =>
                {
                    var reply = await plugins.ExecuteAsync(item.Contribution.Id, activation: item.Activation);
                    result.Text = reply.Error ?? "";
                };
            }
        }
        FilterPackages();
    }

    internal void RevealPackage(string route)
    {
        var owner = _app.OfficialCatalog.FirstOrDefault(pair => pair.Key == route ||
            pair.Value.Plugin?.ContributionIds.Contains(route, StringComparer.Ordinal) == true ||
            pair.Value.Plugin?.SettingsAliases?.ContainsKey(route) == true);
        if (owner.Key is not { } id || !_packageRows.TryGetValue(id, out var row)) return;
        _search.Clear();
        Dispatcher.InvokeAsync(() =>
        {
            row.BringIntoView();
            row.Children.OfType<WrapPanel>().SelectMany(actions => actions.Children.OfType<Button>())
                .FirstOrDefault(button => button.IsEnabled)?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static void Detail(Panel panel, string text) => panel.Children.Add(new TextBlock { Text = text,
        Margin = new Thickness(18, 2, 0, 4), TextWrapping = TextWrapping.Wrap });

}
