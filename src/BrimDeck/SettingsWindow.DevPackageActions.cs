using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using BrimDeck.Core;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private sealed partial class PackageList
    {
        private void FilterPackages()
        {
            var query = _search.Text.Trim();
            foreach (var (id, row) in _packageRows)
            {
                var manifest = _app.OfficialCatalog.GetValueOrDefault(id)?.Plugin;
                bool match = new[] { id, manifest?.Name, manifest?.NameEn, _app.ExternalManifest(id)?.Name }.Any(term =>
                        term?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true) ||
                    row.Children.OfType<Button>().Any(button =>
                        button.Content?.ToString()?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true);
                row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void AddPackageActions(PackageRow row, PackageStatus package, PluginInfo? plugin)
        {
            string id = package.Id;
            var actions = row.Actions;
            actions.Children.Clear();
            row.Children.Add(actions);
            if (package.Removing)
            {
                Add(Loc.T("重试卸载", "Retry removal"), "remove", () => _app.RemovePluginPackageAsync(id, false));
                return;
            }
            if (package.State == PackageState.Installed || plugin != null)
            {
                var clear = new CheckBox
                {
                    Content = Loc.T("同时删除插件数据", "Also delete plugin data"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                clear.SetResourceReference(StyleProperty, "SettingsToggle");
                AutomationProperties.SetAutomationId(clear, id + ".clearData");
                Add(Loc.T("卸载", "Uninstall"), "remove", async () =>
                {
                    if (!ConfirmDependents(id)) return;
                    if (clear.IsChecked == true)
                    {
                        var scope = string.Join("\n", _app.PackageDataScope(id));
                        if (!_owner.Confirm(Loc.T("删除插件数据", "Delete plugin data"),
                            Loc.T("将删除以下数据：\n\n", "The following data will be deleted:\n\n") + scope,
                            Loc.T("卸载", "Uninstall"))) return;
                    }
                    await _app.RemovePluginPackageAsync(id, clear.IsChecked == true);
                });
                actions.Children.Add(clear);
                if (plugin?.Status == PluginStatus.Failed)
                    Add(Loc.T("重试", "Retry"), "retry", () => _app.SetPluginEnabled(id, plugin.Enabled));
                return;
            }
            Add(package.State == PackageState.NotInstalled ? Loc.T("安装", "Install") : Loc.T("重装", "Reinstall"),
                "install", () => _app.InstallPluginPackageAsync(id));
            Add(Loc.T("从插件 ZIP 安装…", "Install from plugin ZIP…"), "import", async () =>
            {
                var choose = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("官方插件包或便携包 (*.zip)|*.zip", "Official plugin or portable package (*.zip)|*.zip") };
                if (choose.ShowDialog(_owner) == true) await _app.InstallPluginPackageAsync(id, choose.FileName);
            });

            void Add(string title, string action, Func<Task> run)
            {
                var button = new Button { Content = title, Margin = new Thickness(0, 0, 8, 0) };
                button.SetResourceReference(StyleProperty, "SettingsOutlineButton");
                AutomationProperties.SetAutomationId(button, id + "." + action);
                button.Click += async (_, _) => await run();
                actions.Children.Add(button);
            }
        }

        private bool ConfirmDependents(string id)
        {
            var dependents = _app.Plugins!.AffectedDependents(id);
            if (dependents.Count == 0) return true;
            var names = dependents.Select(dependent => _app.OfficialCatalog.GetValueOrDefault(dependent)?.Plugin is { } description
                ? (Loc.IsEnglish ? description.NameEn : description.Name) ?? dependent : dependent);
            return _owner.Confirm(Loc.T("停用依赖方", "Stop dependent plugins"), Loc.T("此操作会先停用下列依赖方。它们会保留启用选择。\n\n",
                "These dependent plugins will stop first and keep their enable selections.\n\n") + string.Join("\n", names),
                Loc.T("继续", "Continue"));
        }

        private static string PackageLabel(PackageState state) => state switch
        {
            PackageState.Installed => Loc.T("已安装", "Installed"),
            PackageState.NotInstalled => Loc.T("未安装", "Not installed"),
            PackageState.Removed => Loc.T("已卸载", "Uninstalled"),
            PackageState.Missing => Loc.T("包文件丢失", "Package files missing"),
            PackageState.Invalid => Loc.T("包不可用", "Package unavailable"),
            _ => Loc.T("操作待完成", "Pending operation")
        };

        private static string? RuntimeLabel(PluginStatus? state) => state switch
        {
            PluginStatus.Active => Loc.T("运行中", "Running"),
            PluginStatus.Unavailable => Loc.T("等待依赖", "Waiting for dependency"),
            PluginStatus.Failed => Loc.T("运行错误", "Runtime error"),
            PluginStatus.Stopping => Loc.T("正在停止", "Stopping"),
            PluginStatus.Disabled => Loc.T("已停用", "Disabled"),
            _ => null
        };
    }
}
