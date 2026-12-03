using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

namespace BrimDeck.DevicesPlugin;

public sealed partial class DevicesPlugin : IDesktopSettingsReset
{
    private const double SettingsDeviceRowHeight = 56;

    public bool CanResetSettings(string contributionId, string group) => contributionId == Id + ".settings";

    public void ResetSettings(string contributionId, string group, string? profileId, PanelPalette currentPalette)
    {
        if (!CanResetSettings(contributionId, group) || _disposed || _context is not { Lifetime.IsCancellationRequested: false } context) return;
        var standard = new DeckSettings();
        var values = context.ReadSettings(profileId)?.AsObject() ?? [];
        values[nameof(DeckSettings.DeviceLowPercent)] = standard.DeviceLowPercent;
        values[nameof(DeckSettings.DeviceWarningPercent)] = standard.DeviceWarningPercent;
        values[nameof(DeckSettings.DeviceFigures)] = standard.DeviceFigures;
        values[nameof(DeckSettings.DeviceBatteryEstimates)] = standard.DeviceBatteryEstimates;
        values[nameof(DeckSettings.DeviceConnectNotice)] = standard.DeviceConnectNotice;
        values[nameof(DeckSettings.DeviceBatteryNotice)] = standard.DeviceBatteryNotice;
        context.WriteSettings(profileId, values);
    }

    private FrameworkElement DeviceSettings(DesktopViewRequest request, IDesktopSettingsControls controls, IPluginContext context)
    {
        var body = new StackPanel();
        var look = PanelTheme.Use(request);
        var settings = _environment!.Settings(request.ProfileId).Copy();
        var names = new[] { Loc.T("名称", "Name"), Loc.T("主题", "Theme"), Loc.T("充电", "Charging"), Loc.T("预警", "Warning"),
            Loc.T("告警", "Critical"), Loc.T("收起时", "Collapsed"), Loc.T("展开页", "Page"), Loc.T("读取", "Read") };
        var rows = new StackPanel();
        var fields = new Dictionary<string, (TextBlock Text, SettingsDeviceRing Ring)>(StringComparer.Ordinal);
        string fingerprint = "";
        var preview = new Border { Height = 96, CornerRadius = new CornerRadius(8), Background = controls.Brush("SettingsInset"),
            BorderBrush = controls.Divider, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetAutomationId(preview, "devices.preview");
        body.Children.Add(controls.Section(Loc.T("收起时", "When collapsed")));
        body.Children.Add(preview);
        body.Children.Add(controls.Group(controls.Toggle(Loc.T("显示数字", "Show figures"), settings.DeviceFigures, value =>
        {
            settings.DeviceFigures = value;
            Save((nameof(DeckSettings.DeviceFigures), value));
        })));
        body.Children.Add(controls.Section(Loc.T("电量阈值", "Battery thresholds")));
        var warning = new ComboBox { Width = 110, Style = controls.Style("SettingsCombo") };
        var low = new ComboBox { Width = 110, Style = controls.Style("SettingsCombo"), ItemsSource = DeviceThresholds.LowChoices.Select(percent => $"{percent}%").ToArray(),
            SelectedIndex = Array.IndexOf(DeviceThresholds.LowChoices.ToArray(), settings.DeviceLowPercent) };
        controls.StylePopup(warning);
        controls.StylePopup(low);
        string warningName = Loc.T("预警阈值", "Warning threshold"), lowName = Loc.T("告警阈值", "Critical threshold");
        AutomationProperties.SetName(warning, warningName);
        AutomationProperties.SetName(low, lowName);
        int[] warningChoices = [];
        bool filling = false;
        void FillWarning()
        {
            filling = true;
            warningChoices = DeviceThresholds.WarningChoices.Where(percent => percent > settings.DeviceLowPercent).ToArray();
            warning.ItemsSource = warningChoices.Select(percent => $"{percent}%").ToArray();
            warning.SelectedIndex = Math.Max(0, Array.IndexOf(warningChoices, settings.DeviceWarningPercent));
            filling = false;
        }
        FillWarning();
        warning.SelectionChanged += (_, _) =>
        {
            if (filling || warning.SelectedIndex < 0) return;
            settings.DeviceWarningPercent = warningChoices[warning.SelectedIndex];
            Save((nameof(DeckSettings.DeviceWarningPercent), settings.DeviceWarningPercent));
        };
        low.SelectionChanged += (_, _) =>
        {
            if (low.SelectedIndex < 0) return;
            settings.DeviceLowPercent = DeviceThresholds.LowChoices[low.SelectedIndex];
            if (settings.DeviceWarningPercent <= settings.DeviceLowPercent)
                settings.DeviceWarningPercent = DeviceThresholds.WarningChoices.First(percent => percent > settings.DeviceLowPercent);
            FillWarning();
            Save((nameof(DeckSettings.DeviceLowPercent), settings.DeviceLowPercent), (nameof(DeckSettings.DeviceWarningPercent), settings.DeviceWarningPercent));
        };
        body.Children.Add(controls.Group(controls.Row(warningName, warning,
            Loc.T("电量不高于此值时显示为偏低，使用预警颜色。", "At or under this level a battery shows as getting low, in its warning color.")),
            controls.Row(lowName, low, Loc.T("电量不高于此值时显示为低电量，使用告警颜色。", "At or under this level a battery shows as low, in its critical color."))));
        string estimateName = Loc.T("电量时间估计", "Battery time estimates");
        var estimates = SettingsSwitch(controls, estimateName, settings.DeviceBatteryEstimates, value =>
        {
            Save((nameof(DeckSettings.DeviceBatteryEstimates), value));
            if (value && _batteries is { } batteries) { Pace.Observe(batteries.Showing, DateTimeOffset.UtcNow); SavePace(); }
        });
        var clear = SettingsButton(controls, Loc.T("清除历史读数", "Clear readings"), () =>
        {
            if (MessageBox.Show(Loc.T("将删除已保存的电量读数，之后需要重新收集一段时间才会显示估计。",
                "This deletes the saved battery readings. Estimates show again after a new period of collecting."),
                Loc.T("清除历史读数", "Clear readings"), MessageBoxButton.OKCancel) == MessageBoxResult.OK) ClearPace();
        });
        clear.FontSize = 11;
        clear.Margin = new Thickness(0, 0, 12, 0);
        var estimateControls = new StackPanel { Orientation = Orientation.Horizontal, Children = { clear, estimates } };
        body.Children.Add(controls.Group(controls.Row(estimateName, estimateControls,
            Loc.T("估计设备还能用多久、充满还需多久，显示在展开的设备页上。开启后需要先收集一段时间的电量读数。",
                "Estimates how long a device will last or take to charge on the expanded devices page, after battery readings have been collected."))));

        body.Children.Add(controls.Section(Loc.T("提示", "Notices")));
        body.Children.Add(controls.Group(
            controls.Toggle(Loc.T("设备接入时提示", "Notify when a device connects"), settings.DeviceConnectNotice,
                value => Save((nameof(DeckSettings.DeviceConnectNotice), value)),
                Loc.T("设备接入后，名称和电量在岛上显示几秒。", "When a device connects, its name and battery show on the island for a few seconds.")),
            controls.Toggle(Loc.T("电量提示", "Battery notices"), settings.DeviceBatteryNotice,
                value => Save((nameof(DeckSettings.DeviceBatteryNotice), value)),
                Loc.T($"充电中的设备电量达到 {DeviceArrivals.ChargedPercent}%，或未充电的设备电量降到预警阈值、告警阈值时，在岛上显示几秒。",
                    $"When a charging device reaches {DeviceArrivals.ChargedPercent}%, or an unplugged device falls to the warning or critical threshold, it shows on the island for a few seconds."))));
        body.Children.Add(controls.Section(Loc.T("设备", "Devices")));
        var headings = DeviceColumns();
        headings.Height = 34;
        int[] columns = [2, 4, 5, 6, 7, 8, 9, 10];
        for (int i = 0; i < names.Length; i++)
        {
            var heading = SettingsText(controls, names[i], 11, "SettingsTextTertiary");
            heading.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            if (i == 0) heading.Margin = new Thickness(4, 0, 6, 0);
            Put(headings, heading, columns[i]);
        }
        AutomationProperties.SetAutomationId(rows, "devices.rules");
        var table = new StackPanel
        {
            Children = { headings, new Border { Child = rows, BorderBrush = controls.Divider, BorderThickness = new Thickness(0, 1, 0, 0) } }
        };
        body.Children.Add(new Border { Child = table, BorderBrush = controls.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 0, 0, 28) });

        void Update()
        {
            if (_disposed || _environment is not { } environment) return;
            var all = _batteries?.All ?? [];
            var saved = environment.Settings(null).DeviceChoices;
            var current = DeviceLists.Adopt(all, saved) ?? saved;
            var listed = DeviceLists.Remember(all, current);
            var collapsed = DeviceLists.Collapsed(all, listed);
            if (collapsed.Count == 0)
                preview.Child = SettingsText(controls, _batteries?.Settled == true ? Loc.T("没有要显示的设备", "No devices to show") :
                    Loc.T("正在查找设备…", "Looking for devices…"), 12, "SettingsTextSecondary", centered: true);
            else
            {
                var inks = new DeviceInks(MonitorThemeColors.For(settings, look), listed, settings.DeviceWarningPercent, settings.DeviceLowPercent, look);
                var strip = new DeviceStrip(new([.. collapsed.Select(device => StripDevice.Of(device, inks))], settings.DeviceFigures), 1);
                strip.Width = strip.PreferredWidth;
                var capsule = new Border { Height = 32, CornerRadius = new CornerRadius(16), Background = UI.Brush(look.Hex("surface")),
                    Padding = new Thickness(14, 4, 14, 4), Child = strip, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, LayoutTransform = new ScaleTransform(1.5, 1.5) };
                AutomationProperties.SetName(capsule, Loc.T("收起时的预览", "Collapsed preview"));
                preview.Child = capsule;
            }
            string key = string.Join("|", listed.Select(choice =>
                $"{choice.Key}={choice.Name}={choice.Label}={choice.Collapsed}={choice.Expanded}={choice.Color}={choice.ChargeColor}={choice.WarningColor}={choice.CriticalColor}={ReadState(Find(choice), choice)}={Find(choice) is not null}"))
                + "#" + (_batteries?.Settled == true);
            if (key == fingerprint)
            {
                foreach (var device in all)
                    if (fields.TryGetValue(device.Key, out var parts)) { parts.Text.Text = Detail(device); parts.Ring.Show(device); }
                return;
            }
            fingerprint = key;
            rows.Children.Clear();
            fields.Clear();
            if (listed.Count == 0)
            {
                var empty = SettingsText(controls, _batteries?.Settled == true ?
                    Loc.T("没有已连接的无线设备。连接后会自动出现在这里。", "No wireless devices connected. They show here once connected.") :
                    Loc.T("正在查找设备…", "Looking for devices…"), 12.5, "SettingsTextSecondary");
                empty.Margin = new Thickness(0, 14, 0, 14);
                rows.Children.Add(empty);
            }
            else foreach (var choice in listed) rows.Children.Add(DeviceRow(choice, Find(choice)));

            DeviceBattery? Find(DeviceChoice choice) => all.FirstOrDefault(device => device.Key == choice.Key);
            bool? ReadState(DeviceBattery? device, DeviceChoice choice) => Hardware(device, choice) is { } hardware
                ? !DeviceLists.ReadOff(current).Contains(hardware, StringComparer.OrdinalIgnoreCase) && !Stopped(hardware) : null;

            Border DeviceRow(DeviceChoice choice, DeviceBattery? device)
            {
                string name = choice.Label ?? (choice.Name.Length > 0 ? choice.Name : choice.Key);
                var row = DeviceColumns();
                var handle = new Border { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
                    HorizontalAlignment = HorizontalAlignment.Left, Child = SettingsText(controls, "⠿", 15, "SettingsTextTertiary", centered: true) };
                row.Children.Add(handle);
                var ring = new SettingsDeviceRing(look.Primary, look.Tertiary, look.Hex("hairline"))
                {
                    Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
                };
                if (device is null) ring.Show(choice.Kind); else ring.Show(device);
                Put(row, ring, 1);
                var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                var title = new Button { Content = name, Style = controls.Style("SettingsCardName"), HorizontalAlignment = HorizontalAlignment.Left,
                    FontSize = 13, Margin = new Thickness(-4, 0, 0, 0), ToolTip = Loc.T("单击重命名", "Click to rename") };
                AutomationProperties.SetName(title, Loc.T("重命名 ", "Rename ") + name);
                var input = new TextBox { Style = controls.Style("SettingsField"), Height = 26, FontSize = 12.5,
                    Padding = new Thickness(6, 0, 6, 0), Width = 260, HorizontalAlignment = HorizontalAlignment.Left,
                    Visibility = Visibility.Collapsed, MaxLength = DeviceChoice.MaximumLabel };
                AutomationProperties.SetName(input, Loc.T("设备名称", "Device name"));
                var detail = SettingsText(controls, device is null ? Loc.T("未连接", "Not connected") : Detail(device), 11.5, "SettingsTextSecondary");
                bool editing = false;
                void Finish(bool keep)
                {
                    if (!editing) return;
                    editing = false;
                    string text = input.Text.Trim();
                    input.Visibility = Visibility.Collapsed;
                    title.Visibility = Visibility.Visible;
                    detail.Text = Find(choice) is { } latest ? Detail(latest) : Loc.T("未连接", "Not connected");
                    if (keep && text != name)
                        Edit(rule => rule.Label = text.Length == 0 || text == choice.Name ? null : text);
                }
                title.Click += (_, _) =>
                {
                    editing = true;
                    input.Text = name;
                    title.Visibility = Visibility.Collapsed;
                    input.Visibility = Visibility.Visible;
                    if (choice.Name.Length > 0 && choice.Name != name) detail.Text = Loc.T("原名 ", "Was ") + choice.Name;
                    input.Focus(); input.SelectAll();
                };
                input.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
                    else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
                };
                input.LostKeyboardFocus += (_, _) => Finish(true);
                labels.Children.Add(title); labels.Children.Add(input); labels.Children.Add(detail);
                Put(row, labels, 2);
                if (device is null)
                {
                    var forget = SettingsButton(controls, Loc.T("忘记", "Forget"), () => EditDevices(rules =>
                    {
                        if (_batteries?.All.Any(item => item.Key == choice.Key) != true) rules.RemoveAll(item => item.Key == choice.Key);
                    }));
                    forget.FontSize = 11;
                    forget.Margin = new Thickness(0, 0, 8, 0);
                    AutomationProperties.SetName(forget, Loc.T("忘记 ", "Forget ") + name);
                    Put(row, forget, 3);
                    ring.Opacity = labels.Opacity = .55;
                }
                var colors = MonitorThemeColors.For(settings, look);
                Swatch(4, names[1], choice.Color, look.Primary, (rule, value) => rule.Color = value);
                Swatch(5, names[2], choice.ChargeColor, DevicesView.ChargingOn(look), (rule, value) => rule.ChargeColor = value);
                Swatch(6, names[3], choice.WarningColor, colors.Warning, (rule, value) => rule.WarningColor = value);
                Swatch(7, names[4], choice.CriticalColor, colors.Critical, (rule, value) => rule.CriticalColor = value);
                var compact = SettingsSwitch(controls, Loc.T("收起时显示", "Show when collapsed") + " " + name, choice.Collapsed,
                    value => Edit(rule => rule.Collapsed = value));
                compact.Opacity = settings.NotchDevices || settings.CapsuleDevices ? 1 : .4;
                Put(row, compact, 8);
                Put(row, SettingsSwitch(controls, Loc.T("在展开页显示", "Show on the page") + " " + name, choice.Expanded,
                    value => Edit(rule => rule.Expanded = value)), 9);
                if (Hardware(device, choice) is { } hardware)
                    Put(row, SettingsSwitch(controls, Loc.T("读取电量", "Read battery") + " " + name, ReadState(device, choice) == true,
                        value =>
                        {
                            EditDevices(rules =>
                            {
                                if (DeviceLists.Find(rules, choice.Key) is { } item) item.Hardware ??= hardware;
                                DeviceLists.SetRead(rules, hardware, value);
                            });
                            if (value) Resume(hardware);
                        }), 10);
                if (device is not null) fields[choice.Key] = (detail, ring);
                controls.AttachReorder(handle, name, () => rows, SettingsDeviceRowHeight, list =>
                    EditDevices(_ => { }, list.Children.OfType<Border>().Select(item => item.Tag).OfType<string>().ToArray()));
                return new Border { Child = row, Height = SettingsDeviceRowHeight, BorderBrush = controls.Divider,
                    BorderThickness = new Thickness(0, 0, 0, 1), Tag = choice.Key, RenderTransform = new TranslateTransform() };

                void Edit(Action<DeviceChoice> change) => EditDevices(rules => { if (DeviceLists.Find(rules, choice.Key) is { } rule) change(rule); });
                void Swatch(int column, string label, string? own, string fallback, Action<DeviceChoice, string?> change)
                {
                    var button = new Button { Style = controls.Style("SettingsColorButton"), HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center, ToolTip = label,
                        Content = controls.ColorGlyph((Color)ColorConverter.ConvertFromString(own ?? fallback), edit: true) };
                    AutomationProperties.SetName(button, name + " · " + label);
                    controls.AttachColorPicker(button, () => own ?? fallback, fallback,
                        color => Edit(rule => change(rule, AppPresets.NormalizeColor(color) is { Length: > 0 } valid ? valid : null)));
                    Put(row, button, column);
                }
            }
        }

        void Save(params (string Name, JsonNode? Value)[] values)
        {
            if (_disposed || context.Lifetime.IsCancellationRequested) return;
            var json = context.ReadSettings(request.ProfileId)?.AsObject() ?? [];
            foreach (var (name, value) in values) json[name] = value;
            context.WriteSettings(request.ProfileId, json);
            Update();
        }
        void EditDevices(Action<List<DeviceChoice>> edit, IEnumerable<string>? order = null)
        {
            if (_disposed || context.Lifetime.IsCancellationRequested || _environment is not { } environment) return;
            var data = context.ReadSettings(null)?.AsObject() ?? [];
            var saved = data[nameof(DeckSettings.DeviceChoices)]?.Deserialize<List<DeviceChoice>>() ?? environment.Settings(null).DeviceChoices;
            var changed = DeviceLists.Remember(_batteries?.All ?? [], saved, order);
            edit(changed);
            data[nameof(DeckSettings.DeviceChoices)] = JsonSerializer.SerializeToNode(changed);
            context.WriteSettings(null, data);
            body.Dispatcher.InvokeAsync(Update, System.Windows.Threading.DispatcherPriority.Background);
        }
        body.Loaded += (_, _) => { Updated += Update; Update(); };
        body.Unloaded += (_, _) => Updated -= Update;
        Update();
        return body;
    }

    private static Grid DeviceColumns()
    {
        var grid = new Grid { Background = Brushes.Transparent };
        foreach (var width in new[] { new GridLength(28), new GridLength(44), new GridLength(1, GridUnitType.Star), GridLength.Auto,
            new GridLength(50), new GridLength(50), new GridLength(50), new GridLength(50), new GridLength(68), new GridLength(64), new GridLength(52) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private static string? Hardware(DeviceBattery? device, DeviceChoice choice)
        => device is null ? choice.Hardware : DeviceLists.ReadSwitchable(device.Source) ? device.Hardware ?? choice.Hardware : null;

    private string Detail(DeviceBattery device) => string.Join(" · ", new[]
    {
        Devices.KindName(device.Kind), Devices.SourceName(device.Source),
        device.Parts.Count > 0 ? string.Join("  ", device.Parts.Select(part => Devices.PartName(part.Part) + " " + Devices.Figure(part.Percent))) :
        device.Lowest is not null ? Devices.Figure(device.Lowest) :
        device.Hardware is { } hardware && Stopped(hardware)
            ? Loc.T("读取时设备异常，已停止读取", "Stopped: the device misbehaved while read")
            : device.Hardware is { } key && DeviceLists.ReadOff(_environment!.Settings(null).DeviceChoices).Contains(key, StringComparer.OrdinalIgnoreCase)
                ? Loc.T("已关闭读取", "Reading off") : Loc.T("未报告电量", "No battery reported")
    }.Concat(device.Charging ? [Loc.T("充电中", "Charging")] : []));

    private static void Put(Grid row, FrameworkElement element, int column)
    {
        Grid.SetColumn(element, column);
        row.Children.Add(element);
    }

    private static TextBlock SettingsText(IDesktopSettingsControls controls, string text, double size, string color, bool centered = false)
        => new() { Text = text, FontSize = size, Foreground = controls.Brush(color), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Stretch };

    private static CheckBox SettingsSwitch(IDesktopSettingsControls controls, string name, bool value, Action<bool> change)
    {
        var toggle = new CheckBox { Style = controls.Style("SettingsToggle"), Padding = new Thickness(0), IsChecked = value,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, name);
        toggle.Checked += (_, _) => change(true);
        toggle.Unchecked += (_, _) => change(false);
        return toggle;
    }

    private static Button SettingsButton(IDesktopSettingsControls controls, string title, Action action)
    {
        var button = new Button { Style = controls.Style("SettingsButton"), Content = title, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => action();
        return button;
    }

    private sealed class SettingsDeviceRing(string ink, string faint, string track) : FrameworkElement
    {
        private DeviceKind _kind = DeviceKind.Other;
        private int? _percent;
        public void Show(DeviceBattery device) { _kind = device.Kind; _percent = device.Lowest; InvalidateVisual(); }
        public void Show(DeviceKind kind) { _kind = kind; _percent = null; InvalidateVisual(); }
        protected override void OnRender(DrawingContext drawing)
        {
            double size = Math.Min(ActualWidth, ActualHeight), stroke = 3, icon = 14;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            DevicesView.Ring(drawing, center, size, stroke, _percent is { } p ? Devices.Clamp(p) / 100.0 : null, ink, track);
            DeviceGlyphs.Draw(drawing, _kind, new Rect(center.X - icon / 2, center.Y - icon / 2, icon, icon), _percent is null ? faint : ink);
        }
    }
}
