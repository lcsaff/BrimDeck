using System.IO;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using Microsoft.Win32;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private FrameworkElement BackupControls()
    {
        var group = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var export = new Button { Content = Loc.T("导出配置备份", "Export settings backup") };
        var import = new Button { Content = Loc.T("导入配置备份", "Import settings backup"), Margin = new Thickness(8, 0, 0, 0) };
        row.Children.Add(export); row.Children.Add(import); group.Children.Add(row);
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
        group.Children.Add(result);
        var filter = "BrimDeck (*" + ConfigBackup.Extension + ")|*" + ConfigBackup.Extension;
        export.Click += (_, _) =>
        {
            var file = new SaveFileDialog { Filter = filter, DefaultExt = ConfigBackup.Extension, FileName = "BrimDeck" };
            if (file.ShowDialog(this) != true) return;
            try
            {
                App.WritePackage(file.FileName, _app.ExportContent(themes: true, sounds: true, prices: true, keys: false));
                result.Text = file.FileName;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { result.Text = ex.Message; }
        };
        import.Click += (_, _) =>
        {
            var file = new OpenFileDialog { Filter = filter, DefaultExt = ConfigBackup.Extension };
            if (file.ShowDialog(this) != true) return;
            try
            {
                var package = App.OpenPackage(file.FileName);
                if (MapImport(package, file.SafeFileName) is not { } map) return;
                var restored = _app.Import(package, map);
                result.Text = string.Join(Environment.NewLine, new[] { restored.BackupPath }
                    .Concat(restored.Notes.Select(note => note.Text + " " + string.Join(", ", note.Names))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BackupException) { result.Text = ex.Message; }
        };
        return group;
    }

    private Dictionary<string, BackupDisplay?>? MapImport(BackupPackage package, string name)
    {
        var current = Native.Displays.Current().Select(d => new BackupDisplay(d.Id, d.Name)).ToList();
        var missing = ConfigBackup.DisplaysToMatch(package.Settings, current.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var choices = new List<(string Id, ComboBox Picker)>();
        var form = new StackPanel { Margin = new Thickness(16) };
        form.Children.Add(new TextBlock { Text = Loc.T($"导入 {name} 并替换当前配置？现有配置会先保存为备份。",
            $"Import {name} and replace the current settings? Your current settings will be backed up first."), TextWrapping = TextWrapping.Wrap });
        foreach (var display in missing)
        {
            form.Children.Add(new Label { Content = display.Name });
            var picker = new ComboBox { ItemsSource = new[] { Loc.T("暂不映射", "Leave unassigned") }.Concat(current.Select(d => d.Name)), SelectedIndex = 0 };
            form.Children.Add(picker);
            choices.Add((display.Id, picker));
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = Loc.T("取消", "Cancel"), IsCancel = true };
        var accept = new Button { Content = Loc.T("导入", "Import"), Margin = new Thickness(8, 0, 0, 0) };
        actions.Children.Add(cancel); actions.Children.Add(accept); form.Children.Add(actions);
        var dialog = new Window { Title = Loc.T("导入配置", "Import settings"), Owner = this, Width = 400,
            SizeToContent = SizeToContent.Height, MaxHeight = SystemParameters.WorkArea.Height, Content = new ScrollViewer { Content = form },
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        TextClarity.SetClearType(dialog, true);
        accept.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowModal() == true ? choices.ToDictionary(c => c.Id,
            c => c.Picker.SelectedIndex > 0 ? current[c.Picker.SelectedIndex - 1] : null, StringComparer.OrdinalIgnoreCase) : null;
    }
}
