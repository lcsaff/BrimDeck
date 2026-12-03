using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private PackageList? _packageList;

    private FrameworkElement PluginManagementContent()
    {
        _packageList ??= new PackageList(this);
        _packageList.Refresh(true);
        return _packageList;
    }

    internal void RefreshPluginManagement()
    {
        if (_settingsPage == "settings.plugins") _packageList?.Refresh(false);
    }

    internal void RevealPluginPackage(string route) => _packageList?.RevealPackage(route);

    private sealed partial class PackageList : Border
    {
        private readonly SettingsWindow _owner;
        private readonly App _app;
        private readonly StackPanel _rows = new();
        private readonly TextBox _search = new() { Margin = new Thickness(0, 4, 0, 10) };
        private readonly Label _filterLabel = new() { Padding = new Thickness(0) };
        private sealed class PackageRow : StackPanel
        {
            internal string? StateKey { get; set; }
            internal CheckBox Toggle { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
            internal TextBlock NameLabel { get; } = new() { FontSize = 15, FontWeight = FontWeights.SemiBold };
            internal WrapPanel Actions { get; } = new() { Margin = new Thickness(0, 4, 0, 0) };
        }

        private readonly Dictionary<string, PackageRow> _packageRows = new(StringComparer.Ordinal);
        private string? _status;

        internal PackageList(SettingsWindow owner)
        {
            _owner = owner;
            _app = owner._app;
            var body = new StackPanel();
            _filterLabel.SetResourceReference(Label.ForegroundProperty, "SettingsTextSecondary");
            _filterLabel.Target = _search;
            _search.SetResourceReference(StyleProperty, "SettingsField");
            AutomationProperties.SetAutomationId(_search, "settings.plugins.filter");
            AutomationProperties.SetAutomationId(_rows, "settings.plugins.list");
            body.Children.Add(_filterLabel);
            body.Children.Add(_search);
            body.Children.Add(_rows);
            Child = body;
            _search.TextChanged += (_, _) => FilterPackages();
        }

        internal void Refresh(bool structureChanged)
        {
            if (_app.Plugins is not { } plugins) return;
            string filterLabel = Loc.T("筛选插件", "Filter plugins");
            _filterLabel.Content = filterLabel;
            AutomationProperties.SetName(_search, filterLabel);
            var entries = plugins.Plugins.ToDictionary(plugin => plugin.Id, StringComparer.Ordinal);

            string status = $"{_app.RunningPackage}\n" + string.Join("\n",
                _app.PackageStatuses.Select(p => $"{p.Id}/{p.State}/{p.Error}/{_app.PackageOperationError(p.Id)}/{entries.GetValueOrDefault(p.Id)}"));
            if (!structureChanged && status == _status) return;
            _status = status;
            var contributions = plugins.Contributions.ToLookup(item => item.PluginId);
            foreach (var package in _app.PackageStatuses)
            {
                string id = package.Id;
                var plugin = entries.GetValueOrDefault(id);
                var manifest = _app.OfficialCatalog[id].Plugin;
                string name = (Loc.IsEnglish ? manifest?.NameEn : manifest?.Name) ?? manifest?.Name ?? plugin?.Name ?? id;
                bool enabled = _app.Settings.IsPluginEnabled(id);
                if (!_packageRows.TryGetValue(id, out var row))
                {
                    row = new PackageRow { Margin = new Thickness(0, 6, 0, 14) };
                    AutomationProperties.SetAutomationId(row, id + ".package");
                    var toggle = row.Toggle;
                    toggle.SetResourceReference(StyleProperty, "SettingsToggle");
                    AutomationProperties.SetAutomationId(toggle, id);
                    toggle.Click += async (_, _) =>
                    {
                        bool next = toggle.IsChecked == true;
                        if (!next && !ConfirmDependents(id)) { toggle.IsChecked = _app.Settings.IsPluginEnabled(id); return; }
                        await _app.SetPluginEnabled(id, next);
                    };
                    var heading = new DockPanel();
                    DockPanel.SetDock(toggle, Dock.Right);
                    heading.Children.Add(toggle);
                    heading.Children.Add(row.NameLabel);
                    row.Children.Add(heading);
                    _packageRows.Add(id, row);
                    _rows.Children.Add(row);
                }
                var action = _app.RunningPackage is { } running && running.Id == id ? running.Action : (App.PackageAction?)null;
                var rowKey = $"{Loc.IsEnglish}\n{_app.Settings.CurrentProfile}\n{action}\n{name}\n{enabled}\n{package}\n{plugin}\n{_app.PackageOperationError(id)}\n" +
                    string.Join("\n", contributions[id].Select(entry => $"{entry.Activation}/{entry.Contribution.Id}"));
                row.Toggle.IsEnabled = plugin != null && !_app.PackageOperationRunning && !package.Removing;
                row.Actions.IsEnabled = !_app.PackageOperationRunning;
                if (row.StateKey == rowKey) continue;
                row.StateKey = rowKey;
                row.Toggle.IsChecked = enabled;
                row.NameLabel.Text = name;
                AutomationProperties.SetName(row.Toggle, name);
                if (row.Children.Count > 1) row.Children.RemoveRange(1, row.Children.Count - 1);
                if (action.HasValue)
                    Detail(row, action switch
                    {
                        App.PackageAction.Install => Loc.T("正在安装…", "Installing…"),
                        App.PackageAction.Remove => Loc.T("正在卸载…", "Uninstalling…"),
                        App.PackageAction.Enable => Loc.T("正在启用…", "Enabling…"),
                        _ => Loc.T("正在停用…", "Disabling…")
                    });
                var version = manifest?.Version;
                Detail(row, string.Join(" · ", new[] { version, PackageLabel(package.State), RuntimeLabel(plugin?.Status) }
                    .Where(text => text != null)));
                if (manifest?.Dependencies is { Length: > 0 } dependencies)
                    Detail(row, Loc.T("依赖 ", "Requires ") + string.Join(", ", dependencies.Select(dependency =>
                        dependency.Id + " ≥ " + dependency.MinVersion + (dependency.MaxVersion is { } max ? " ≤ " + max : ""))));
                foreach (var error in new[] { package.Error, plugin?.Error, _app.PackageOperationError(id) }.OfType<string>().Distinct())
                    Detail(row, error, error: true);
                AddPackageActions(row, package, plugin);
                foreach (var item in contributions[id].Where(c => c.Contribution.Kind == ContributionKind.Settings))
                {
                    var open = new Button { Content = RegistrationViews.Title(item), HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 4, 0, 0) };
                    open.SetResourceReference(StyleProperty, "SettingsLink");
                    open.Click += (_, _) => _app.ShowPluginSettings(item.Contribution.Id);
                    row.Children.Add(open);
                }
                foreach (var item in contributions[id].Where(c => c.Contribution.Kind is ContributionKind.Command or ContributionKind.Hotkey))
                {
                    var command = new Button { Content = RegistrationViews.Title(item), HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 4, 0, 0) };
                    command.SetResourceReference(StyleProperty, "SettingsOutlineButton");
                    AutomationProperties.SetAutomationId(command, item.Contribution.Id);
                    row.Children.Add(command);
                    var result = new TextBlock { Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
                    row.Children.Add(result);
                    if (_app.PluginGesture(item) is { Length: > 0 } gesture)
                        result.Text = $"{gesture} · {_app.PluginHotkeyStatus(item.Contribution.Id)}";
                    command.Click += async (_, _) =>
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
            _search.Clear();
            var owner = _app.OfficialCatalog.FirstOrDefault(pair => pair.Key == route ||
                pair.Value.Plugin?.ContributionIds.Contains(route, StringComparer.Ordinal) == true ||
                pair.Value.Plugin?.SettingsAliases?.ContainsKey(route) == true);
            string? id = owner.Key;
            var row = id is null ? null : _packageRows.GetValueOrDefault(id);
            var heading = _owner._settingsBody.Children[0];
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsVisible || heading != _owner._settingsBody.Children[0]) return;
                if (row is null)
                {
                    _search.Focus();
                    _owner._settingsScroll.ScrollToTop();
                    return;
                }
                row.BringIntoView();
                if (row.Toggle.IsEnabled) row.Toggle.Focus();
                else row.Actions.Children.OfType<Button>().FirstOrDefault(button =>
                    button.IsEnabled && AutomationProperties.GetAutomationId(button) == id + ".install")?.Focus();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private static void Detail(Panel panel, string text, bool error = false)
        {
            var detail = new TextBlock { Text = text, Margin = new Thickness(0, 2, 0, 4), TextWrapping = TextWrapping.Wrap };
            detail.SetResourceReference(TextBlock.ForegroundProperty, error ? "SettingsError" : "SettingsTextSecondary");
            panel.Children.Add(detail);
        }
    }
}
