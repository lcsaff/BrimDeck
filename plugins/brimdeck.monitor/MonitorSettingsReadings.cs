using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using JsonValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin
{
    private (FrameworkElement Table, FrameworkElement Presets, Action Refresh) CompactReadingEditor(DeckSettings settings, DesktopViewRequest request,
        IDesktopSettingsControls controls, IReadOnlyList<string> drives, Action save, Action requestFrames)
    {
        const double rowHeight = 53;
        var look = PanelTheme.Use(request);
        var rows = new StackPanel();
        var table = new StackPanel();
        var headings = Columns();
        headings.Height = 34;
        var nameHeading = Text(controls, Loc.T("监控项", "Item"), 11, centered: false);
        nameHeading.Margin = new Thickness(6, 0, 6, 0);
        Put(headings, nameHeading, 2);
        Put(headings, Text(controls, Loc.T("显示数值", "Value"), 11), 3);
        Put(headings, Text(controls, Loc.T("显示", "Show"), 11), 4);
        table.Children.Add(headings);
        table.Children.Add(new Border { Child = rows, BorderBrush = controls.Divider, BorderThickness = new Thickness(0, 1, 0, 0) });
        var refresh = new List<Action>();
        bool syncing = false;
        var presets = new UniformGrid { Columns = 2, Width = 196 };
        var presetChoices = new List<(CompactMonitorMode Mode, RadioButton Button)>();
        foreach (var (mode, label) in new[] { (CompactMonitorMode.Full, Loc.T("完整", "Full")), (CompactMonitorMode.Brief, Loc.T("简洁", "Brief")) })
        {
            var button = new RadioButton { Style = controls.Style("SettingsSegment"), Content = label, GroupName = "CompactMonitorPreset" };
            AutomationProperties.SetName(button, Loc.T("快捷预设 ", "Preset ") + label);
            button.Checked += (_, _) =>
            {
                if (syncing) return;
                CompactMonitor.Apply(settings.CompactReadings, mode);
                save();
            };
            presets.Children.Add(button);
            presetChoices.Add((mode, button));
        }

        void Refresh()
        {
            syncing = true;
            try
            {
                foreach (var update in refresh) update();
                foreach (var (mode, button) in presetChoices) button.IsChecked = CompactMonitor.Preset(settings.CompactReadings) == mode;
            }
            finally { syncing = false; }
        }

        void Build()
        {
            refresh.Clear();
            rows.Children.Clear();
            foreach (var reading in settings.CompactReadings)
            {
                var item = reading.Item;
                string name = ReadingName(item);
                var row = Columns();
                var grip = Grip(controls);
                row.Children.Add(grip);
                var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Loc.T("颜色在上方“各项颜色”中设置。", "Set under Reading colors above.") };
                var fills = Enumerable.Range(0, CompactMonitor.Channels(item)).Select(channel =>
                    new Ellipse { Width = 10, Height = 10, Margin = new Thickness(channel == 0 ? 0 : 3, 0, 0, 0) }).ToArray();
                foreach (var dot in fills) dots.Children.Add(dot);
                ReadColors();
                refresh.Add(ReadColors);
                Put(row, dots, 1);
                var label = Text(controls, name, 13, centered: false);
                label.Foreground = controls.Brush("SettingsTextPrimary");
                label.Margin = new Thickness(6, 0, 6, 0);
                Put(row, label, 2);
                if (CompactFigures.Has(item))
                    Put(row, CompactFigurePicker(controls, reading, name, drives, save, refresh), 2);
                if (item == CompactMonitorItems.Frames)
                    Put(row, CompactFramePicker(controls, reading, save, refresh), 2);
                bool valueChoice = CompactMonitor.HasValueChoice(item) || item == CompactMonitorItems.Storage;
                var value = Switch(controls, Loc.T("显示数值 ", "Show figure ") + name, reading.ShowValue, on =>
                {
                    if (syncing) return;
                    reading.ShowValue = on;
                    save();
                });
                value.IsEnabled = valueChoice;
                var shown = Switch(controls, Loc.T("显示 ", "Show ") + name, reading.Visible, on =>
                {
                    if (syncing) return;
                    reading.Visible = on;
                    save();
                    if (on && item == CompactMonitorItems.Frames) requestFrames();
                });
                refresh.Add(() =>
                {
                    value.IsChecked = valueChoice ? reading.ShowValue : item is not (CompactMonitorItems.Cpu or CompactMonitorItems.Gpu or CompactMonitorItems.Columns);
                    shown.IsChecked = reading.Visible;
                });
                Put(row, value, 3);
                Put(row, shown, 4);
                var border = new Border { Height = rowHeight, Child = row, Tag = reading, BorderBrush = controls.Divider,
                    BorderThickness = new Thickness(0, 0, 0, 1), RenderTransform = new TranslateTransform() };
                rows.Children.Add(border);
                controls.AttachReorder(grip, name, () => rows, rowHeight, reordered =>
                {
                    settings.CompactReadings = reordered.Children.OfType<Border>().Select(child => child.Tag).OfType<CompactReading>().ToList();
                    save();
                    Build();
                });

                void ReadColors()
                {
                    var colors = MonitorThemeColors.For(settings, look);
                    for (int i = 0; i < fills.Length; i++) fills[i].Fill = UI.Brush(colors[CompactMonitor.Role(item, i)]);
                }
            }
            Refresh();
        }

        Build();
        return (table, controls.Row(Loc.T("快捷预设", "Presets"), Segment(controls, presets)), Refresh);

        static Grid Columns()
        {
            var grid = new Grid();
            foreach (var width in new[] { new GridLength(40), new GridLength(10 * CompactMonitor.Order.Max(CompactMonitor.Channels) + 9),
                new GridLength(1, GridUnitType.Star), new GridLength(Loc.IsEnglish ? 76 : 84), new GridLength(64) })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            return grid;
        }
    }

    private static (FrameworkElement Colors, FrameworkElement Presets, FrameworkElement Levels, Action Refresh) ColorSettings(
        DeckSettings settings, DesktopViewRequest request, IDesktopSettingsControls controls, Action<(string Key, JsonNode? Value)[]> save)
    {
        var look = PanelTheme.Use(request);
        var colors = new UniformGrid { Columns = 4, Width = Loc.IsEnglish ? 600 : 440, Margin = new Thickness(0, 6, 0, 6) };
        var levels = new UniformGrid { Columns = 2, Width = Loc.IsEnglish ? 300 : 220, Margin = new Thickness(0, 6, 0, 6) };
        var presets = new UniformGrid { Columns = 4, Width = 420 };
        var updates = new List<Action>();
        bool syncing = false;
        foreach (var role in Enum.GetValues<MonitorRole>())
            Swatch(colors, RoleTitle(role), () =>
            {
                var scheme = MonitorThemeColors.For(settings, look);
                return role switch
                {
                    MonitorRole.Power => PowerStyle.For(scheme, look).Draw,
                    MonitorRole.Battery => PowerStyle.For(scheme, look).Normal,
                    _ => scheme[role]
                };
            }, color =>
            {
                if (settings.MonitorPalette != MonitorPalette.Custom) settings.MonitorCustomColors.Base = settings.MonitorPalette;
                settings.MonitorPalette = MonitorPalette.Custom;
                settings.MonitorCustomColors.Set(role, color);
                SavePalette();
            });
        foreach (var preset in Enum.GetValues<MonitorPalette>().Where(item => item != MonitorPalette.Custom))
        {
            var palette = settings.Copy();
            palette.MonitorPalette = preset;
            var source = MonitorThemeColors.For(palette, look);
            string title = MonitorColors.Name(preset);
            var face = Dots(controls, title, [source.Performance, source.Memory, source.Gpu], 7);
            var button = new RadioButton { Style = controls.Style("SettingsSegment"), Content = face, GroupName = "MonitorPalette" };
            AutomationProperties.SetName(button, Loc.T("颜色预设 ", "Color preset ") + title);
            button.Checked += (_, _) =>
            {
                if (syncing) return;
                settings.MonitorPalette = preset;
                settings.MonitorCustomColors = new() { Base = preset };
                SavePalette();
            };
            updates.Add(() => button.IsChecked = settings.MonitorPalette == preset);
            presets.Children.Add(button);
        }
        Swatch(levels, Loc.T("预警", "Warning"), () => MonitorThemeColors.Warning(settings, look), color =>
        { settings.CompactWarningColor = color; save([("CompactWarningColor", JsonValue.Create(color))]); });
        Swatch(levels, Loc.T("告警", "Critical"), () => MonitorThemeColors.Critical(settings, look), color =>
        { settings.CompactCriticalColor = color; save([("CompactCriticalColor", JsonValue.Create(color))]); });
        Refresh();
        return (controls.Row(Loc.T("各项颜色", "Reading colors"), colors),
            controls.Row(Loc.T("快捷预设", "Presets"), Segment(controls, presets)),
            controls.Row(Loc.T("状态颜色", "Level colors"), levels), Refresh);

        void Refresh()
        {
            syncing = true;
            try { foreach (var update in updates) update(); }
            finally { syncing = false; }
        }
        void SavePalette() => save([("MonitorPalette", JsonValue.Create(settings.MonitorPalette)),
            ("MonitorCustomColors", JsonSerializer.SerializeToNode(settings.MonitorCustomColors))]);
        void Swatch(UniformGrid parent, string title, Func<string> current, Action<string?> change)
        {
            var button = new Button { Style = controls.Style("SettingsColorButton"),
                VerticalAlignment = VerticalAlignment.Center, ToolTip = title };
            AutomationProperties.SetName(button, title);
            var face = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
            face.Children.Add(button);
            var label = Text(controls, title, 12.5, centered: false);
            label.Foreground = controls.Brush("SettingsTextPrimary");
            label.Margin = new Thickness(8, 0, 0, 0);
            face.Children.Add(label);
            parent.Children.Add(face);
            controls.AttachColorPicker(button, current, current(), color => change(ThemeColor.Opaque(color)));
            updates.Add(() => button.Foreground = UI.Brush(current()));
        }
    }

    private static string RoleTitle(MonitorRole role) => role switch
    {
        MonitorRole.Efficiency => Loc.T("能效核", "Efficiency cores"), MonitorRole.Memory => ExpandedName(ExpandedItem.Memory),
        MonitorRole.Download => ExpandedName(ExpandedItem.Download), MonitorRole.Upload => ExpandedName(ExpandedItem.Upload),
        MonitorRole.Storage => ExpandedName(ExpandedItem.Storage), MonitorRole.Power => Loc.T("整机功耗", "System power"),
        MonitorRole.Battery => Loc.T("本机电池", "Battery"), MonitorRole.Frames => ExpandedName(ExpandedItem.Frames),
        MonitorRole.Gpu => "GPU", _ => "CPU"
    };

    private static (FrameworkElement Chips, FrameworkElement Layout, Action Refresh) ExpandedSettings(DeckSettings settings,
        DesktopViewRequest request, IDesktopSettingsControls controls, IReadOnlyList<string> drives, Action<string, JsonNode?> save, Action requestFrames)
    {
        var options = new StackPanel();
        var look = PanelTheme.Use(request);
        var title = controls.Label(Loc.T("显示的内容", "What the page shows"));
        title.Margin = new Thickness(0, 12, 0, 0);
        var chips = new UniformGrid { Columns = 5, Margin = new Thickness(0, 8, -8, 4) };
        var gridOptions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var layout = new Border();
        var sketch = new Grid { Margin = new Thickness(0, 8, 0, 8), Background = controls.Brush("SettingsInset") };
        var blocks = new StackPanel { Margin = new Thickness(8) };
        sketch.ColumnDefinitions.Add(new ColumnDefinition());
        sketch.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        sketch.Children.Add(blocks);
        var list = new Border { Margin = new Thickness(0, 8, 8, 8), CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1), BorderBrush = controls.Divider, Child = Text(controls, Loc.T("进程列表", "Process list"), 12) };
        Put(sketch, list, 1);

        var choices = new Dictionary<ExpandedItem, ToggleButton>();
        foreach (var item in ExpandedMonitor.Order)
        {
            var reading = settings.ExpandedReadings.First(row => row.Item == item);
            var chip = Chip(ExpandedName(item), reading.Visible, value =>
            {
                settings.ExpandedReadings.First(row => row.Item == item).Visible = value;
                SaveReadings();
                BuildSketch();
                if (value && item == ExpandedItem.Frames) requestFrames();
            });
            choices[item] = chip;
            chips.Children.Add(chip);
        }
        var heat = Chip(Loc.T("温度", "Temperatures"), settings.MonitorTemperatures, value =>
        {
            settings.MonitorTemperatures = value;
            save(nameof(DeckSettings.MonitorTemperatures), JsonValue.Create(value));
        });
        var mode = controls.Segments(Loc.T("排版方式", "Layout mode"), settings.ExpandedCustomCards,
            [(false, Loc.T("仅调顺序", "Reorder only")), (true, Loc.T("网格布局", "Grid layout"))], value =>
            {
                settings.ExpandedCustomCards = value;
                save(nameof(DeckSettings.ExpandedCustomCards), JsonValue.Create(value));
                ShowLayout();
            }, "MonitorExpandedLayout", 220);
        options.Children.Add(mode);
        options.Children.Add(title);
        options.Children.Add(chips);
        options.Children.Add(gridOptions);
        ShowLayout();
        Refresh();
        return (options, layout, Refresh);

        void ShowLayout()
        {
            (heat.Parent as Panel)?.Children.Remove(heat);
            if (settings.ExpandedCustomCards)
            {
                title.Visibility = chips.Visibility = Visibility.Collapsed;
                gridOptions.Children.Add(heat);
                layout.Child = GridEditor(settings, controls, drives, (name, value) =>
                {
                    if (name == nameof(DeckSettings.ExpandedGridTiles)) settings.ExpandedGridTiles = value.Deserialize<List<ExpandedGridTile>>();
                    save(name, value);
                }, modeOwnsToggle: true);
                return;
            }
            title.Visibility = chips.Visibility = Visibility.Visible;
            chips.Children.Add(heat);
            layout.Child = sketch;
            BuildSketch();
        }

        void Refresh()
        {
            var colors = MonitorThemeColors.For(settings, look);
            foreach (var (item, chip) in choices)
                chip.Content = Dots(controls, ExpandedName(item), ExpandedRoles(item).Select(role => colors[role]), 8);
            heat.Content = Dots(controls, Loc.T("温度", "Temperatures"), [look.Tertiary], 8);
        }

        void BuildSketch()
        {
            blocks.Children.Clear();
            var readings = settings.ExpandedReadings;
            var shown = ExpandedMonitor.BlocksIn(readings).Where(block => block[0] != ExpandedItem.Processes &&
                readings.Any(item => item.Visible && block.Contains(item.Item))).ToArray();
            foreach (var block in shown)
            {
                string name = string.Join(" + ", readings.Where(row => row.Visible && block.Contains(row.Item)).Select(row => ExpandedName(row.Item)));
                var grip = Grip(controls);
                var content = new DockPanel();
                DockPanel.SetDock(grip, Dock.Left);
                content.Children.Add(grip);
                content.Children.Add(Text(controls, name, 12));
                if (block[0] == ExpandedItem.Memory)
                {
                    var swap = new Button { Style = controls.Style("SettingsGlyphButton"), Content = "⇄", Width = 26 };
                    var menu = new ContextMenu { PlacementTarget = swap };
                    Menu(Loc.T("交换内存与网络位置", "Swap memory and network"), ExpandedItem.Memory);
                    Menu(Loc.T("交换下载与上传位置", "Swap download and upload"), ExpandedItem.Download);
                    swap.Click += (_, _) => menu.IsOpen = true;
                    DockPanel.SetDock(swap, Dock.Right);
                    content.Children.Insert(1, swap);
                    void Menu(string label, ExpandedItem item)
                    {
                        var action = new MenuItem { Header = label };
                        action.Click += (_, _) =>
                        {
                            settings.ExpandedReadings = ExpandedMonitor.Swap(settings.ExpandedReadings, item);
                            SaveReadings();
                            BuildSketch();
                        };
                        menu.Items.Add(action);
                    }
                }
                var holder = new Border { Height = 38, Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(6),
                    Background = controls.Brush("SettingsAccentTint"), BorderBrush = controls.Divider, BorderThickness = new Thickness(1),
                    Child = content, Tag = block[0], RenderTransform = new TranslateTransform() };
                blocks.Children.Add(holder);
                controls.AttachReorder(grip, name, () => blocks, 44, reordered =>
                {
                    var order = reordered.Children.OfType<Border>().Select(item => item.Tag).OfType<ExpandedItem>().ToList();
                    settings.ExpandedReadings = ExpandedMonitor.Arrange(settings.ExpandedReadings, order);
                    SaveReadings();
                    BuildSketch();
                });
            }
            list.Visibility = readings.Any(item => item.Item == ExpandedItem.Processes && item.Visible) ? Visibility.Visible : Visibility.Collapsed;
            sketch.ColumnDefinitions[1].Width = list.Visibility == Visibility.Visible ? new GridLength(140) : new GridLength(0);
        }

        ToggleButton Chip(string name, bool value, Action<bool> change)
        {
            var chip = new ToggleButton { Style = controls.Style("SettingsPickChip"), IsChecked = value, Margin = new Thickness(0, 0, 8, 8) };
            AutomationProperties.SetName(chip, Loc.T("展开时显示 ", "Show when expanded: ") + name);
            chip.Checked += (_, _) => change(true);
            chip.Unchecked += (_, _) => change(false);
            return chip;
        }
        void SaveReadings() => save(nameof(DeckSettings.ExpandedReadings), JsonSerializer.SerializeToNode(settings.ExpandedReadings));
    }

    private static MonitorRole[] ExpandedRoles(ExpandedItem item) => item switch
    {
        ExpandedItem.Cpu => [MonitorRole.Cpu, MonitorRole.Efficiency], ExpandedItem.Gpu => [MonitorRole.Gpu], ExpandedItem.Memory => [MonitorRole.Memory],
        ExpandedItem.Download => [MonitorRole.Download], ExpandedItem.Upload => [MonitorRole.Upload], ExpandedItem.Frames => [MonitorRole.Frames],
        ExpandedItem.Storage => [MonitorRole.Storage], ExpandedItem.Power => [MonitorRole.Power, MonitorRole.Battery], _ => []
    };

    private static StackPanel Dots(IDesktopSettingsControls controls, string title, IEnumerable<string> colors, double size)
    {
        var face = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (string color in colors)
            face.Children.Add(new Ellipse { Width = size, Height = size, Fill = UI.Brush(color), Margin = new Thickness(0, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center });
        var text = Text(controls, title, 12, centered: false);
        text.ClearValue(TextBlock.ForegroundProperty);
        text.Margin = new Thickness(3, 0, 0, 0);
        face.Children.Add(text);
        return face;
    }

    private static Border Grip(IDesktopSettingsControls controls) => new()
    {
        Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left,
        Child = Text(controls, "⠿", 15)
    };

    private static Border Segment(IDesktopSettingsControls controls, FrameworkElement child)
        => controls.SegmentBorder(child);

    private static TextBlock Text(IDesktopSettingsControls controls, string text, double size, bool centered = true)
        => new() { Text = text, FontSize = size, Foreground = controls.Brush("SettingsTextSecondary"), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis };

    private static void Put(Grid row, FrameworkElement element, int column)
    {
        Grid.SetColumn(element, column);
        row.Children.Add(element);
    }

    private static CheckBox Switch(IDesktopSettingsControls controls, string title, bool value, Action<bool> change)
    {
        var toggle = new CheckBox { Style = controls.Style("SettingsToggle"), Padding = new Thickness(0), IsChecked = value,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => change(true);
        toggle.Unchecked += (_, _) => change(false);
        return toggle;
    }
}
