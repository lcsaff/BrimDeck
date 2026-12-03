using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.PluginHost;
using BrimDeck.PluginContracts;
using BrimDeck.DesktopContracts;
using JsonValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private readonly HashSet<string> _devOpenPageSizes = [];

    private void ExpandedDev(RegisteredContribution[] registrations)
    {
        var pages = registrations.Where(item => item.Contribution.Kind == ContributionKind.Page).ToDictionary(item => item.Contribution.Id, StringComparer.Ordinal);
        var order = RegistrationViews.Ordered([], pages.Keys, S.ContributionLayout[nameof(S.PageOrder)]).Where(pages.ContainsKey).ToArray();
        var start = new ComboBox { Width = 150, Style = (Style)FindResource("SettingsCombo") };
        AutomationProperties.SetName(start, Loc.T("每次打开时显示", "Page shown on opening"));
        AutomationProperties.SetAutomationId(start, "settings.openingPage");
        PopupMotion.Attach(start);
        var starts = new List<(string Id, string Label)>();
        bool filling = false;
        void FillStarts()
        {
            filling = true;
            starts = [("last", Loc.T("上次停留的页面", "Last viewed page")), ("hover", Loc.T("鼠标所在的区段", "Part under pointer"))];
            starts.AddRange(RegistrationViews.Ordered([], pages.Keys, S.ContributionLayout[nameof(S.PageOrder)]).Where(pages.ContainsKey).Select(id => pages[id]).Where(item => RegistrationViews.Shown(_app, S, S.CurrentProfile, item, S.Style))
                .Select(item => (item.Contribution.Id, RegistrationViews.Title(item))));
            start.ItemsSource = starts.Select(item => item.Label).ToList();
            start.SelectedIndex = Math.Max(0, starts.FindIndex(item => item.Id == ((string?)S.ContributionLayout[nameof(S.DefaultPage)] ?? "last")));
            filling = false;
        }
        FillStarts();
        start.SelectionChanged += (_, _) =>
        {
            if (filling || start.SelectedIndex < 0) return;
            var id = starts[start.SelectedIndex].Id;
            ChangeDev(next => { next.ContributionLayout[nameof(next.DefaultPage)] = id; ContributionIds.SyncLegacyChoice(next, nameof(next.DefaultPage), id); });
        };
        SectionTitle(Loc.T("显示的页面", "Pages shown"), help: () => Loc.T("调整页面的顺序、显示状态和大小。拖动左侧的手柄，或按 Alt+↑/↓ 调整顺序。",
            "Change the order, visibility and size of pages. Drag the handle, or press Alt+Up/Down to reorder."));
        var rows = new StackPanel();
        foreach (var id in order) rows.Children.Add(DevPageRow(pages[id], rows, FillStarts));
        UpdateDividers(rows);
        if (rows.Children.Count == 0) rows.Children.Add(TextLine(Loc.T("尚未启用提供展开页的插件。", "No plugins with expanded pages are enabled."), 12, TextSecondary));
        Group(rows);
        SectionTitle(Loc.T("通用", "General"));
        Group(Row(Loc.T("每次打开时显示", "Page shown on opening"), start, help: () => Loc.T("可以记住上次停留的页面、按鼠标所在区段选择页面，或每次打开指定的页面。",
                "Keep the last viewed page, follow the part under the pointer, or always open a chosen page.")),
            Toggle(Loc.T("右键点击打开设置", "Right-click opens settings"), S.RightClickSettings, value => ChangeDev(next => next.RightClickSettings = value),
                help: Loc.T("在展开的面板上右键点击可打开设置。", "Right-click the expanded panel to open settings."), automationId: nameof(S.RightClickSettings)),
            MouseWheelRow(), ExpandPlaceRow());
        var placed = new StackPanel();
        AddPlacedForms(placed, registrations, "settings.expanded", "expanded");
        foreach (var item in placed.Children.OfType<FrameworkElement>().ToArray()) { placed.Children.Remove(item); Target.Children.Add(item); }
    }

    private Border DevPageRow(RegisteredContribution item, StackPanel rows, Action refill)
    {
        string id = item.Contribution.Id, name = RegistrationViews.Title(item);
        var options = new StackPanel { Margin = new Thickness(20, 4, 0, 8) };
        var preferences = PluginSettings.Read(S, item.PluginId, S.CurrentProfile);
        var layout = RegistrationViews.Layout(S, id);
        var presentation = _app.Plugins?.GetProvider<IDesktopPagePresentation>(id, item.Activation)?.DescribePage(id, S);
        double Number(string key, double fallback) => layout?[key] is JsonValue own && own.TryGetValue<double>(out var value) ? value
            : preferences["page." + key] is JsonValue defined && defined.TryGetValue<double>(out var number) ? number : fallback;
        void Size(string key, double value)
        {
            ChangeDev(next => RegistrationViews.Layout(next, id, create: true)![key] = value);
            if (!_preview || !_previewExpanded)
            {
                _preview = true; _previewExpanded = true; _previewStyle = null;
                _app.BeginSettingsPanelPreview(expanded: true);
            }
            _app.SelectSettingsPanelPreviewPage(id);
        }
        options.Children.Add(SliderRow(Loc.T("宽度", "Width"), Number("width", presentation?.Width ?? 760), presentation?.MinWidth ?? DeckPages.MinWidth,
            presentation?.MaxWidth ?? DeckPages.MaxWidth, 10, "DIP", value => Size("width", value)));
        options.Children.Add(SliderRow(Loc.T("高度", "Height"), Number("height", presentation?.Height ?? 240), presentation?.MinHeight ?? DeckPages.MinHeight,
            presentation?.MaxHeight ?? DeckPages.MaxHeight, 10, "DIP", value => Size("height", value)));
        Border row = null!;
        Button arrow = null!;
        void Show(bool open)
        {
            if (open) _devOpenPageSizes.Add(id); else _devOpenPageSizes.Remove(id);
            options.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            PointArrow(arrow, open);
            row.Height = open ? double.NaN : 44;
        }
        arrow = ChevronButton(Loc.T("展开 ", "Show ") + name, () => Show(!_devOpenPageSizes.Contains(id)));
        arrow.Margin = new Thickness(12, 0, 0, 0);
        var visibleLabel=presentation?.SettingsVisibilityLabel??Loc.T("显示"+(name.Length>0&&name[0]<128?" ":""),"Show ")+name;
        var heading = SettingLabel(visibleLabel);
        var enabled = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = RegistrationViews.Shown(_app, S, S.CurrentProfile, item, S.Style),
            Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(enabled, visibleLabel);
        AutomationProperties.SetAutomationId(enabled, id + ".visible");
        void Enable(bool shown)
        {
            ChangeDev(next => RegistrationViews.Layout(next, id, create: true)!["visible"] = shown);
            options.IsEnabled = shown; options.Opacity = shown ? 1 : .45; refill();
        }
        options.IsEnabled = enabled.IsChecked == true; options.Opacity = options.IsEnabled ? 1 : .45;
        enabled.Checked += (_, _) => Enable(true); enabled.Unchecked += (_, _) => Enable(false);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(enabled); controls.Children.Add(arrow);
        var line = new Grid { Background = Brushes.Transparent };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) });
        line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) }); line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var handle = new GripHandle { Width = 22, Child = Grip(TextTertiary), Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left };
        line.Children.Add(handle); Grid.SetColumn(heading, 1); line.Children.Add(heading);
        Grid.SetColumn(controls, 2); line.Children.Add(controls);
        Grid.SetRow(options, 1); Grid.SetColumn(options, 1); Grid.SetColumnSpan(options, 2); line.Children.Add(options);
        line.MouseLeftButtonDown += (_, args) => { if (args.GetPosition(line).Y < 44) { Show(!_devOpenPageSizes.Contains(id)); args.Handled = true; } };
        AttachDrag(handle, name, () => rows, 44, list =>
        {
            var order = list.Children.OfType<Border>().Select(entry => entry.Tag).OfType<string>().ToArray();
            ChangeDev(next =>
            {
                RegistrationViews.StoreOrder(next, nameof(next.PageOrder), order);
                var complete = next.ContributionLayout[nameof(next.PageOrder)]!.AsArray().Select(node => (string)node!).ToArray();
                ContributionIds.SyncLegacyOrder(next, nameof(next.PageOrder), complete);
            });
            refill();
        }, () =>
        {
            _devOpenPageSizes.Clear();
            foreach (var page in rows.Children.OfType<Border>()) { page.Height = 44; if (page.Child is Grid content) foreach (var child in content.Children.OfType<FrameworkElement>().Where(child => Grid.GetRow(child) == 1)) child.Visibility = Visibility.Collapsed; }
        });
        row = new Border { Child = line, Tag = id, RenderTransform = new TranslateTransform(), BorderBrush = UI.Brush(_palette.RowDivider) };
        AutomationProperties.SetAutomationId(row, id + ".layout");
        Show(_devOpenPageSizes.Contains(id));
        return row;
    }
}
