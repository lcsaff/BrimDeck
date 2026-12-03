using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private FrameworkElement? DisplayControls()
    {
        var settings = _app.Settings;
        var displays = _app.Displays;
        var missing = settings.DisplayMonitors.Where(chosen => displays.All(d => d.Id != chosen.Id)).ToArray();
        if (displays.Count < 2 && missing.Length == 0) return null;
        var form = new StackPanel();
        var controls = new FormControls(this);
        form.Children.Add(controls.Choice(Loc.T("显示位置", "Show on"), settings.Display,
            [(DisplayPlacement.Primary, Loc.T("仅主显示器", "Primary only")), (DisplayPlacement.Chosen, Loc.T("自选显示器", "Choose displays"))],
            placement => Change(s =>
            {
                s.Display = placement;
                if (placement == DisplayPlacement.Chosen && s.DisplayMonitors.Count == 0 && displays.FirstOrDefault(d => d.Primary) is { } primary)
                    s.DisplayMonitors.Add(new(primary.Id, primary.Name));
            }), "Display"));
        if (settings.Display != DisplayPlacement.Chosen) return form;

        foreach (var display in displays)
        {
            var chosen = settings.DisplayMonitors.FirstOrDefault(d => d.Id == display.Id);
            var labels = new[] { Loc.T("当前方案", "Current profile") }.Concat(settings.Profiles.Select(p => p.Name))
                .Append(Loc.T("隐藏", "Hide")).ToArray();
            var selection = chosen is null ? labels.Length - 1 : settings.Profiles.FindIndex(p => p.Id == chosen.Profile) + 1;
            var picker = new ComboBox { ItemsSource = labels, SelectedIndex = selection };
            picker.SelectionChanged += (_, _) =>
            {
                int index = picker.SelectedIndex;
                if (index < 0) return;
                bool hidden = index == labels.Length - 1;
                if (hidden && settings.DisplayMonitors.All(d => d.Id == display.Id))
                {
                    picker.SelectedIndex = selection;
                    return;
                }
                Change(s =>
                {
                    s.DisplayMonitors.RemoveAll(d => d.Id == display.Id);
                    if (!hidden) s.DisplayMonitors.Add(new(display.Id, display.Name) { Profile = index == 0 ? null : settings.Profiles[index - 1].Id });
                });
            };
            form.Children.Add(controls.Row(display.Name, picker));
        }
        foreach (var gone in missing)
        {
            var remove = new Button { Content = Loc.T("移除", "Remove") };
            remove.Click += (_, _) => Change(s => s.DisplayMonitors.RemoveAll(d => d.Id == gone.Id));
            form.Children.Add(controls.Row(gone.Name + Loc.T("（未连接）", " (disconnected)"), remove));
        }
        return form;

        void Change(Action<DeckSettings> edit)
        {
            var next = _app.Settings.Copy();
            edit(next);
            _app.UpdateSettings(next);
            Refresh(true);
        }
    }
}
