using System.Text.Json;
using System.Text.Json.Nodes;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using JsonValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin : IDesktopSettingsReset
{
    public bool CanResetSettings(string contributionId, string group) => contributionId == Id + ".settings" && group == "display";

    public void ResetSettings(string contributionId, string group, string? profileId, PanelPalette currentPalette)
    {
        if (!CanResetSettings(contributionId, group) || _disposed || _context is not { Lifetime.IsCancellationRequested: false } context) return;
        var standard = JsonSerializer.SerializeToNode(new DeckSettings())!.AsObject();
        var values = context.ReadSettings(profileId)?.AsObject() ?? [];
        string[] fields =
        [
            nameof(DeckSettings.MonitorPalette), nameof(DeckSettings.MonitorCustomColors), nameof(DeckSettings.CompactWarningColor), nameof(DeckSettings.CompactCriticalColor),
            nameof(DeckSettings.CompactSmoothing), nameof(DeckSettings.CoreDisplay), nameof(DeckSettings.CoreMatrixColumns), nameof(DeckSettings.ExpandedCustomCards),
            nameof(DeckSettings.ExpandedCardOrder), nameof(DeckSettings.MonitorProcesses), nameof(DeckSettings.MonitorSort), nameof(DeckSettings.MonitorMain),
            nameof(DeckSettings.ExpandedGridTiles), nameof(DeckSettings.CompactMonitor), nameof(DeckSettings.CompactMonitorItems), nameof(DeckSettings.CompactReadings),
            nameof(DeckSettings.MonitorTemperatures), nameof(DeckSettings.MonitorStorage), nameof(DeckSettings.MonitorPower), nameof(DeckSettings.MonitorFrames),
            nameof(DeckSettings.ExpandedReadings), nameof(DeckSettings.MonitorShowFree)
        ];
        foreach (string key in fields) values[key] = standard[key]?.DeepClone();
        context.WriteSettings(profileId, values);
        var global = context.ReadSettings(null)?.AsObject() ?? [];
        foreach (string key in new[] { nameof(DeckSettings.MonitorInterval), nameof(DeckSettings.MonitorGpuUsage), nameof(DeckSettings.MonitorTrafficPeriod) })
            global[key] = standard[key]?.DeepClone();
        context.WriteSettings(null, global);
    }
    private FrameworkElement SettingsView(DeckSettings settings, DesktopViewRequest request, IDesktopSettingsControls controls)
    {
        if (request.Group == "sensors") return SetupControls(controls);
        settings = settings.Copy();
        settings.ExpandedReadings = ExpandedMonitor.Normalize(settings.ExpandedReadings);
        settings.CompactReadings = CompactMonitor.Normalize(settings.CompactReadings);
        var panel = new StackPanel();
        var rows = new List<FrameworkElement>();
        var drives = AvailableDriveLetters();
        Action refreshColors = () => { };
        Action refreshCompact = () => { };
        Action refreshExpanded = () => { };
        Action refreshFrameAccess = () => { };
        void Save(bool global, params (string Key, JsonNode? Value)[] changes)
        {
            if (_disposed || _context is null) return;
            string? profile = global ? null : request.ProfileId;
            var json = _context.ReadSettings(profile)?.AsObject() ?? [];
            foreach (var (key, value) in changes) json[key] = value;
            _context.WriteSettings(profile, json);
            refreshColors();
            refreshCompact();
            refreshExpanded();
            refreshFrameAccess();
        }
        void FinishGroup()
        {
            if (rows.Count == 0) return;
            panel.Children.Add(controls.Group([.. rows]));
            rows.Clear();
        }
        void Section(string label)
        {
            FinishGroup();
            panel.Children.Add(controls.Section(label));
        }
        void Choice<T>(string key, string label, T selected, (T Value, string Name)[] choices, Action<T>? update = null,
            bool global = false, string? help = null) where T : notnull =>
            rows.Add(controls.Segments(label, selected, choices, v => { update?.Invoke(v); Save(global, (key, JsonSerializer.SerializeToNode(v))); },
                request.Group + key, help: help));

        Section(Loc.T("通用", "General"));
        var colorOptions = ColorSettings(settings, request, controls, changes => Save(false, changes));
        refreshColors = colorOptions.Refresh;
        rows.Add(colorOptions.Colors);
        rows.Add(colorOptions.Presets);
        var cards = ListAdapters().Where(adapter => !adapter.Software).OrderBy(adapter => GpuReadings.Rank(adapter.Kind)).ToArray();
        var gpuChoices = new List<(string? Key, string? Name, string Label)> { (null, null, Loc.T("自动", "Auto")) };
        gpuChoices.AddRange(cards.Select(card => ((string?)card.Key, (string?)card.Name, GpuChoice.Describe(card.Name, card.Kind))));
        int selectedGpu = settings.MonitorGpu is not { } savedGpu ? 0 :
            GpuChoice.Find(cards, card => (card.Key, card.LegacyKey, card.Name, card.Luid), savedGpu, settings.MonitorGpuName) + 1;
        if (settings.MonitorGpu is not null && selectedGpu == 0)
        {
            selectedGpu = gpuChoices.Count;
            gpuChoices.Add((settings.MonitorGpu, settings.MonitorGpuName, Loc.T("未连接，暂按自动显示", "Disconnected; using Auto")));
        }
        var gpu = new ComboBox { Width = 292, Style = controls.Style("SettingsCombo"), ItemsSource = gpuChoices.Select(card => card.Label).ToArray(), SelectedIndex = selectedGpu };
        AutomationProperties.SetAutomationId(gpu, nameof(DeckSettings.MonitorGpu));
        controls.StylePopup(gpu);
        gpu.SelectionChanged += (_, _) =>
        {
            if (gpu.SelectedIndex < 0) return;
            var card = gpuChoices[gpu.SelectedIndex];
            Save(true, ("MonitorGpu", JsonValue.Create(card.Key)), ("MonitorGpuName", JsonValue.Create(card.Name)));
            _sampler?.ShowGpuChoice();
        };
        rows.Add(controls.Row(Loc.T("显卡", "GPU"), gpu, Loc.T(
            "自动：优先显示独显，有多块独显时显示显存最大的一块；没有独显时显示占用最高的一块。选定后不随占用切换。以 GPU 为主视图时，点击 GPU 读数可切换显卡。",
            "Auto: prefers the discrete GPU, and with several, the one with the most memory; without one, the busiest GPU. It does not switch as the load changes. Click the GPU reading while the GPU is the large gauge to switch GPUs.")));
        rows.Add(controls.Segments(Loc.T("核心显示", "Core display"), settings.CoreDisplay,
            [(CoreDisplay.Auto, Loc.T("自动", "Auto")), (CoreDisplay.Columns, Loc.T("柱状", "Columns")), (CoreDisplay.Matrix, Loc.T("点阵", "Dot matrix"))],
            value => { settings.CoreDisplay = value; Save(false, ("CoreDisplay", JsonSerializer.SerializeToNode(value))); }, request.Group + "CoreDisplay",
            help: Loc.T("自动：核心较少时用柱状，柱子多到看不清时用点阵。", "Auto: columns while there are few cores, the dot matrix when there are too many columns to read.")));
        string matrixTitle = Loc.T("点阵每行核心数", "Cores per matrix row");
        var matrixNumber = controls.Number(matrixTitle, settings.CoreMatrixColumns,
            0, CoreDisplayOptions.MaxPreferredColumns, 1, "", value =>
        {
            settings.CoreMatrixColumns = (int)Math.Round(value);
            Save(false, ("CoreMatrixColumns", JsonValue.Create(settings.CoreMatrixColumns)));
        });
        rows.Add(controls.Row(matrixTitle, matrixNumber, Loc.T("0 为自动。仅影响点阵。空间不足时自动排列，保留保存的设置。",
            "0 for automatic. Applies to the dot matrix. Tight spaces use automatic layout and keep the saved choice.")));
        Choice("MonitorTrafficPeriod", Loc.T("流量统计时长", "Traffic period"), settings.MonitorTrafficPeriod,
            Enum.GetValues<TrafficPeriod>().Select(x => (x, TrafficPeriods.Name(x))).ToArray(), global: true,
            help: Loc.T("与 Windows 流量统计一致，最近的流量稍后计入。当天从 0 点算起。",
                "Matches Windows' data usage; recent traffic is counted a little later. Today counts from midnight."));
        Choice("MonitorShowFree", Loc.T("内存与硬盘", "Memory and drives"), settings.MonitorShowFree,
            [(false, Loc.T("已用", "Used")), (true, Loc.T("剩余", "Free"))], v => settings.MonitorShowFree = v,
            help: Loc.T("收起与展开时都适用。", "Applies collapsed and expanded."));

        Section(Loc.T("收起时", "When collapsed"));
        bool CompactFramesWanted() => settings.CompactReadings.First(row => row.Item == CompactMonitorItems.Frames).Visible;
        var compactFrames = FrameAccessRow(controls, CompactFramesWanted);
        var expandedFrames = FrameAccessRow(controls, () => !CompactFramesWanted() &&
            (settings.ExpandedCustomCards && settings.ExpandedGridTiles is { } tiles
                ? tiles.Any(tile => tile.Item == ExpandedItem.Frames) : settings.ExpandedReadings.First(item => item.Item == ExpandedItem.Frames).Visible));
        refreshFrameAccess = () => { compactFrames.Refresh(); expandedFrames.Refresh(); };
        var compact = CompactReadingEditor(settings, request, controls, drives, () => Save(false, ("CompactReadings", JsonSerializer.SerializeToNode(settings.CompactReadings))),
            compactFrames.Request);
        refreshCompact = compact.Refresh;
        rows.Add(compact.Table);
        rows.Add(compactFrames.Row);
        rows.Add(compact.Presets);
        rows.Add(colorOptions.Levels);
        Choice("CompactSmoothing", Loc.T("平滑过渡", "Smoothing"), settings.CompactSmoothing,
            [(CompactSmoothing.Off, Loc.T("不平滑", "Off")), (CompactSmoothing.Ten, Loc.T("10 帧", "10 fps")), (CompactSmoothing.Thirty, Loc.T("30 帧", "30 fps"))], v => settings.CompactSmoothing = v);

        Section(Loc.T("展开时", "When expanded"));
        var expanded = ExpandedSettings(settings, request, controls, drives, (name, value) => Save(false, (name, value)), expandedFrames.Request);
        refreshExpanded = expanded.Refresh;
        rows.Add(expanded.Chips);
        rows.Add(expandedFrames.Row);
        rows.Add(expanded.Layout);
        rows.Add(SensorStopRows(controls));
        Choice("MonitorInterval", Loc.T("刷新间隔", "Update interval"), settings.MonitorInterval, [(1, Loc.T("1 秒", "1 s")), (2, Loc.T("2 秒", "2 s"))], global: true);

        Section(Loc.T("来源", "Sources"));
        Choice("MonitorGpuUsage", Loc.T("显卡占用率", "GPU usage"), settings.MonitorGpuUsage,
            [(GpuUsageSource.Driver, Loc.T("显卡驱动", "GPU driver")), (GpuUsageSource.Windows, "Windows")], global: true);
        FinishGroup();
        if (request.Group.Length == 0) panel.Children.Add(SetupControls(controls, inline: true));
        return panel;
    }

    private string[] AvailableDriveLetters()
    {
        if (_sampler?.Latest is { Storage.Count: > 0 } sample) return DriveLetters(sample).ToArray();
        try { return DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed).Select(drive => Path.TrimEndingDirectorySeparator(drive.Name)).ToArray(); }
        catch (IOException) { return [.. CompactSources.Default]; }
        catch (UnauthorizedAccessException) { return [.. CompactSources.Default]; }
    }

    private static FrameworkElement GridEditor(DeckSettings settings, IDesktopSettingsControls controls, IReadOnlyList<string> drives,
        Action<string, JsonNode?> save, bool modeOwnsToggle = false)
    {
        var body = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
        var preview = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        var edit = new StackPanel();
        var scroll = new ScrollViewer { MaxHeight = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = preview };
        List<ExpandedGridTile> Tiles() => settings.ExpandedGridTiles is { } stored ? ExpandedGrid.Normalize(stored) : ExpandedGrid.Seed(settings, drives);
        bool custom = settings.ExpandedCustomCards;
        var switchMode = controls.Toggle(Loc.T("自定义四列布局", "Custom four-column layout"), custom, enabled =>
        {
            custom = enabled;
            save("ExpandedCustomCards", JsonValue.Create(enabled));
            Draw();
        });
        AutomationProperties.SetAutomationId(switchMode, "monitor.grid.enabled");
        if (!modeOwnsToggle) body.Children.Add(switchMode);
        body.Children.Add(scroll);
        body.Children.Add(edit);

        void Draw(ExpandedGridTile? selected = null)
        {
            scroll.Visibility = edit.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (!custom) return;
            var tiles = Tiles();
            preview.Children.Clear(); preview.RowDefinitions.Clear(); preview.ColumnDefinitions.Clear();
            for (int i = 0; i < ExpandedGrid.ColumnCount; i++) preview.ColumnDefinitions.Add(new ColumnDefinition());
            int rows = tiles.Select(tile => tile.Row + tile.Rows).DefaultIfEmpty().Max();
            for (int i = 0; i < rows; i++) preview.RowDefinitions.Add(new RowDefinition { Height = new GridLength(29) });
            int selection = selected == null ? -1 : tiles.FindIndex(tile => ExpandedGrid.SameReading(tile, selected));
            var reading = new ComboBox { ItemsSource = tiles.Select(Name).ToArray(), SelectedIndex = selection >= 0 ? selection : tiles.Count == 0 ? -1 : 0 };
            AutomationProperties.SetAutomationId(reading, "monitor.grid.tiles");
            for (int i = 0; i < tiles.Count; i++)
            {
                int index = i;
                var tile = tiles[i];
                var cell = new Button { BorderBrush = controls.Divider, BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = new TextBlock { Text = Name(tile), Margin = new Thickness(4, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis } };
                AutomationProperties.SetName(cell, Name(tile));
                cell.Click += (_, _) => reading.SelectedIndex = index;
                Grid.SetColumn(cell, tile.Column); Grid.SetRow(cell, tile.Row);
                Grid.SetColumnSpan(cell, tile.Columns); Grid.SetRowSpan(cell, tile.Rows);
                preview.Children.Add(cell);
            }
            edit.Children.Clear();
            controls.StylePopup(reading);
            edit.Children.Add(controls.Row(Loc.T("网格项目", "Grid tile"), reading));
            var fields = new StackPanel();
            edit.Children.Add(fields);
            var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
            reading.SelectionChanged += (_, _) => Editor();
            Editor();

            var all = settings.Copy();
            all.ExpandedReadings = ExpandedMonitor.Defaults(true, true, true, true);
            var available = ExpandedGrid.Seed(all, drives)
                .Where(candidate => tiles.All(tile => !ExpandedGrid.SameReading(tile, candidate))).ToArray();
            if (available.Length > 0)
            {
                var add = new ComboBox { ItemsSource = available.Select(Name).ToArray(), SelectedIndex = 0 };
                controls.StylePopup(add);
                AutomationProperties.SetAutomationId(add, "monitor.grid.available");
                edit.Children.Add(controls.Row(Loc.T("可添加项目", "Available tiles"), add));
                var addTile = ActionButton(Loc.T("添加项目", "Add tile"), () =>
                {
                    if (add.SelectedIndex < 0) return;
                    var tile = available[add.SelectedIndex];
                    var next = ExpandedGrid.Place(tiles, tile with { Row = Math.Min(rows, ExpandedGrid.MaxRows - tile.Rows) });
                    if (next.Count <= tiles.Count) { NoRoom(); return; }
                    Commit(next, tile);
                });
                AutomationProperties.SetAutomationId(addTile, "monitor.grid.add");
                edit.Children.Add(addTile);
            }
            edit.Children.Add(ActionButton(Loc.T("恢复默认布局", "Restore default layout"), () => Commit(ExpandedGrid.Seed(settings, drives), null)));
            edit.Children.Add(message);

            void Editor()
            {
                fields.Children.Clear();
                message.Text = "";
                if (reading.SelectedIndex < 0) return;
                var tile = tiles[reading.SelectedIndex];
                var (minimumRows, maximumRows) = ExpandedGrid.RowRange(tile.Item);
                var column = Number("column", Loc.T("列", "Column"), tile.Column + 1, 1, ExpandedGrid.ColumnCount);
                var row = Number("row", Loc.T("行", "Row"), tile.Row + 1, 1, ExpandedGrid.MaxRows);
                var width = Number("width", Loc.T("跨列", "Column span"), tile.Columns, 1, ExpandedGrid.ColumnCount);
                var height = Number("height", Loc.T("跨行", "Row span"), tile.Rows, minimumRows, maximumRows);
                var apply = ActionButton(Loc.T("应用位置和大小", "Apply position and size"), () =>
                {
                    if (!Read(column, 1, ExpandedGrid.ColumnCount, out int x) || !Read(row, 1, ExpandedGrid.MaxRows, out int y) ||
                        !Read(width, 1, ExpandedGrid.ColumnCount, out int w) || !Read(height, minimumRows, maximumRows, out int h) ||
                        x + w - 1 > ExpandedGrid.ColumnCount || y + h - 1 > ExpandedGrid.MaxRows)
                    { message.Text = Loc.T("位置和大小须在网格范围内。", "The position and size must fit within the grid."); return; }
                    var next = ExpandedGrid.Place(tiles, tile with { Column = x - 1, Row = y - 1, Columns = w, Rows = h });
                    if (next.Count < tiles.Count) { NoRoom(); return; }
                    Commit(next, tile);
                });
                AutomationProperties.SetAutomationId(apply, "monitor.grid.apply");
                fields.Children.Add(apply);
                var remove = ActionButton(Loc.T("移除项目", "Remove tile"), () => Commit(tiles.Where(item => item != tile).ToList(), null));
                AutomationProperties.SetAutomationId(remove, "monitor.grid.remove");
                fields.Children.Add(remove);
            }
            TextBox Number(string key, string label, int value, int min, int max)
            {
                var box = new TextBox { Text = value.ToString(), MaxLength = 3, ToolTip = $"{min}–{max}" };
                AutomationProperties.SetAutomationId(box, "monitor.grid." + key);
                fields.Children.Add(controls.Row(label, box));
                return box;
            }
            void NoRoom() => message.Text = Loc.T("网格没有足够的空间。", "The grid has no room for this tile.");
        }
        void Commit(List<ExpandedGridTile> next, ExpandedGridTile? selected)
        {
            save("ExpandedLayoutGrid", JsonSerializer.SerializeToNode(next));
            Draw(selected);
        }
        Draw();
        return body;

        static string Name(ExpandedGridTile tile) => tile.Letter ?? ExpandedName(tile.Item);
        static bool Read(TextBox input, int min, int max, out int value) => int.TryParse(input.Text, out value) && value >= min && value <= max;
    }
    private static string ExpandedName(ExpandedItem item) => item switch
    {
        ExpandedItem.Gpu => "GPU", ExpandedItem.Memory => Loc.T("内存", "Memory"), ExpandedItem.Download => Loc.T("下载", "Download"), ExpandedItem.Upload => Loc.T("上传", "Upload"),
        ExpandedItem.Frames => Loc.T("帧率", "Frame rate"), ExpandedItem.Storage => Loc.T("硬盘", "Drives"), ExpandedItem.Power => Loc.T("功耗与电池", "Power and battery"),
        ExpandedItem.Processes => Loc.T("进程列表", "Process list"), _ => "CPU"
    };
    private static string ReadingName(CompactMonitorItems item) => item switch
    {
        CompactMonitorItems.Columns => Loc.T("核心柱", "Core columns"), CompactMonitorItems.Memory => Loc.T("内存", "Memory"), CompactMonitorItems.Gpu => "GPU",
        CompactMonitorItems.Download => Loc.T("下载", "Download"), CompactMonitorItems.Upload => Loc.T("上传", "Upload"),
        CompactMonitorItems.DownloadTotal => Loc.T("累计下载", "Downloaded"), CompactMonitorItems.UploadTotal => Loc.T("累计上传", "Uploaded"),
        CompactMonitorItems.Storage => Loc.T("硬盘", "Drives"), CompactMonitorItems.Power => Loc.T("整机功耗", "System power"),
        CompactMonitorItems.Charge => Loc.T("本机电池", "This PC's battery"), CompactMonitorItems.Frames => Loc.T("帧率", "Frame rate"),
        CompactMonitorItems.Battery => Loc.T("设备电量", "Device batteries"), _ => "CPU"
    };
}
