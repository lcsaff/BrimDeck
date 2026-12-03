using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IDesktopBinding, IPluginViews, IMonitorDesktop, IDesktopViewFactory, IDesktopSettingsPages, IDesktopSettingsNavigationSection, IDesktopSettingsSearch, IDisposable, IAsyncDisposable
{
    DesktopSettingsNavigationSection? IDesktopSettingsNavigationSection.SettingsNavigationSection(string contributionId) =>
        contributionId == Id + ".settings" ? new(Id, "系统监控", "System monitor") : null;

    IReadOnlyList<DesktopSettingsPage> IDesktopSettingsPages.SettingsPages(string contributionId) =>
        contributionId == Id + ".settings" ?
        [
            new(Id + ".settings.display", "显示与读数", "Display and readings", "display", ["legacy:9"]),
            new(Id + ".settings.sensors", "增强传感器", "Enhanced sensors", "sensors", ["legacy:10"])
        ] : [];
    IReadOnlyList<DesktopSettingsSearchItem> IDesktopSettingsSearch.SettingsSearchItems(string contributionId) =>
        contributionId == Id + ".settings" ?
        [
            new(contributionId + ".display", "显卡", "GPU", nameof(DeckSettings.MonitorGpu), "显卡选择 graphics adapter"),
            new(contributionId + ".display", "核心显示", "Core display", "displayCoreDisplay", "CPU 核心 点阵 matrix"),
            new(contributionId + ".display", "流量统计时长", "Traffic period", "displayMonitorTrafficPeriod"),
            new(contributionId + ".display", "内存与硬盘", "Memory and drives", "displayMonitorShowFree"),
            new(contributionId + ".display", "平滑过渡", "Smoothing", "displayCompactSmoothing"),
            new(contributionId + ".display", "刷新间隔", "Update interval", "displayMonitorInterval"),
            new(contributionId + ".display", "显卡占用率", "GPU usage", "displayMonitorGpuUsage")
        ] : [];

    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.MonitorWidth = double.IsFinite(settings.MonitorWidth) ? Math.Clamp(settings.MonitorWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : MonitorSizes.Default.Width;
        settings.MonitorHeight = double.IsFinite(settings.MonitorHeight) ? Math.Clamp(settings.MonitorHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : MonitorSizes.Default.Height;
        if (!Enum.IsDefined(settings.MonitorPalette)) settings.MonitorPalette = MonitorPalette.Theme;
        settings.MonitorCustomColors ??= new();
        settings.MonitorCustomColors.Normalize();
        settings.CompactWarningColor = AppPresets.NormalizeColor(settings.CompactWarningColor) is { Length: > 0 } warning ? warning : null;
        settings.CompactCriticalColor = AppPresets.NormalizeColor(settings.CompactCriticalColor) is { Length: > 0 } critical ? critical : null;
        settings.MonitorInterval = Math.Clamp(settings.MonitorInterval, 1, 2);
        if (!Enum.IsDefined(settings.MonitorTrafficPeriod)) settings.MonitorTrafficPeriod = TrafficPeriod.Today;
        if (!Enum.IsDefined(settings.MonitorSort)) settings.MonitorSort = ProcessSort.Cpu;
        if (!Enum.IsDefined(settings.MonitorMain)) settings.MonitorMain = MonitorMain.Cpu;
        if (!Enum.IsDefined(settings.MonitorGpuUsage)) settings.MonitorGpuUsage = GpuUsageSource.Driver;
        settings.MonitorGpu = string.IsNullOrWhiteSpace(settings.MonitorGpu) ? null : settings.MonitorGpu.Trim();
        settings.MonitorGpuName = settings.MonitorGpu is null || string.IsNullOrWhiteSpace(settings.MonitorGpuName) ? null : settings.MonitorGpuName.Trim();
        if (!Enum.IsDefined(settings.CompactSmoothing)) settings.CompactSmoothing = CompactSmoothing.Ten;
        if (!Enum.IsDefined(settings.CoreDisplay)) settings.CoreDisplay = CoreDisplay.Auto;
        settings.CoreMatrixColumns = CoreDisplayOptions.NormalizeColumns(settings.CoreMatrixColumns);
        if (settings.ExpandedGridTiles is not null) settings.ExpandedGridTiles = MonitorGridOptions.Normalize(settings.ExpandedGridTiles);
        settings.ExpandedCardOrder = MonitorCardOptions.Normalize(settings.ExpandedCardOrder);
        if (!Enum.IsDefined(settings.CompactMonitor)) settings.CompactMonitor = CompactMonitorMode.Full;
        settings.CompactMonitorItems &= CompactMonitorItems.All;
        if (settings.CompactMonitorItems == CompactMonitorItems.None) settings.CompactMonitorItems = CompactMonitorItems.Cpu;
        if (settings.ExpandedTable is { } expanded)
        {
            settings.ExpandedTable = MonitorReadingOptions.Normalize(expanded);
            (settings.MonitorProcesses, settings.MonitorStorage, settings.MonitorPower, settings.MonitorFrames) = MonitorReadingOptions.Switches(settings.ExpandedTable);
        }
        settings.CompactReadings = Core.CompactReadingOptions.Normalize(settings.CompactReadings);
        Core.CompactReadingOptions.MoveColors(settings);
        settings.CompactMonitor = Core.CompactReadingOptions.Preset(settings.CompactReadings) ?? CompactMonitorMode.Custom;
        settings.CompactMonitorItems = Core.CompactReadingOptions.Shown(settings.CompactReadings);
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsMonitor(style);

    private const string Id = "brimdeck.monitor";
    private readonly Dictionary<(string Window, string Contribution), string?> _views = [];
    private IPluginContext? _context;
    private ReadingsEnvironment? _environment;
    private Action? _openDisplaySettings;
    private SystemSampler? _sampler;
    private bool _disposed;
    private Task? _stopping;
    public int VisibleViews => _views.Count;
    public int SamplersCreated { get; private set; }
    public bool SystemHasBattery => !_disposed && BatteryProvider.SystemHasBattery;
    public bool OnMains => !_disposed && BatteryProvider.OnMains;
    public Reading<BatterySample> QuickBattery() => _disposed ? Reading<BatterySample>.Unavailable(BatteryModel.NoBattery) : BatteryProvider.Quick();
    public SensorReport? ReadSensors() => _disposed ? null : SensorClient.ReadOnce();
    public IReadOnlyList<GpuAdapter> ListAdapters() => _disposed ? [] : [.. GpuAdapters.Read().Adapters.Values];
    public async Task<IReadOnlyList<StorageDrive>> ListDrivesAsync()
    {
        if (_disposed) return [];
        if (_sampler?.Latest?.Storage is { Count: > 0 } drives) return drives;
        var reader = new StorageReader();
        reader.Start(false);
        await reader.Pending.ConfigureAwait(false);
        return _disposed ? [] : reader.Listed;
    }
    public IReadOnlyList<SensorStop> Stops => SensorGuard.Stops;
    public void Resume(SensorStop stop) { if (!_disposed) SensorGuard.Resume(stop); }
    public event Action? StopsChanged { add => SensorGuard.Changed += value; remove => SensorGuard.Changed -= value; }
    public IMonitorSampler Sampler
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_sampler is { IsDisposed: false }) return _sampler;
            var env = _environment ?? throw new InvalidOperationException("The monitor has not been bound.");
            _sampler = new SystemSampler(env.Dispatcher, () => (env.Settings(null).MonitorGpu, env.Settings(null).MonitorGpuName));
            _sampler.UsePlan(MemoryPlan.For(env.Settings(null).MemoryMode));
            _sampler.Updated += snapshot => Updated?.Invoke(snapshot);
            SamplersCreated++;
            return _sampler;
        }
    }
    private event Action<MonitorSnapshot>? Updated;

    public void Attach(IDesktopPlatform desktop)
    {
        _openDisplaySettings = () => desktop.OpenSettings(Id + ".settings.display", null);
        Bind(new ReadingsEnvironment(desktop.Dispatcher, desktop.DataDirectory,
            desktop.Profile, notice => { if (desktop.Settings.NoticesEnabled) desktop.Post(notice); }));
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Settings && _environment is { } environment) Bind(environment);
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new(Id + ".page", ContributionKind.Page, "系统监控", "System monitor"));
        context.Register(new(Id + ".compact", ContributionKind.Compact, "系统监控", "System monitor"));
        context.Register(new(Id + ".settings", ContributionKind.Settings, "监控设置", "Monitor settings"));
        context.Register(new(Id + ".sample", ContributionKind.Background, "采集系统读数", "Collect system readings"));
    }
    public void Bind(ReadingsEnvironment environment)
    {
        if (_disposed) return;
        if (_environment is null) { MonitorLog.DataDirectory = environment.DataDirectory; SensorGuard.Start(environment.DataDirectory); }
        _environment = environment;
        if (_views.Count != 0) UpdateDemand();
    }
    public void VisibilityChanged(PluginView view)
    {
        if (_disposed || view.ContributionId is not (Id + ".compact" or Id + ".page")) return;
        var key = (view.WindowId, view.ContributionId);
        if (view.Visible) _views[key] = view.ProfileId; else _views.Remove(key);
        UpdateDemand();
    }
    private static ExpandedDemand Demand(DeckSettings settings, bool compact)
    {
        if (!compact)
        {
            var itemsShown = settings.ExpandedCustomCards && settings.ExpandedGridTiles is { } tiles
                ? tiles.Select(tile => tile.Item) : ExpandedMonitor.Shown(settings.ExpandedReadings);
            var demand = ExpandedMonitor.Demand(itemsShown, settings.MonitorTemperatures);
            return demand.HasFlag(ExpandedDemand.Storage) ? demand | ExpandedDemand.DiskActivity : demand;
        }
        var items = CompactMonitor.Shown(settings.CompactReadings);
        ExpandedDemand needed = 0;
        if ((items & (CompactMonitorItems.Cpu | CompactMonitorItems.Columns)) != 0) needed |= ExpandedDemand.Cpu;
        if (items.HasFlag(CompactMonitorItems.Memory)) needed |= ExpandedDemand.Memory;
        if (items.HasFlag(CompactMonitorItems.Gpu)) needed |= ExpandedDemand.Gpu;
        if ((items & (CompactMonitorItems.Download | CompactMonitorItems.Upload | CompactMonitorItems.DownloadTotal | CompactMonitorItems.UploadTotal)) != 0) needed |= ExpandedDemand.Network;
        if (items.HasFlag(CompactMonitorItems.Storage))
        {
            needed |= ExpandedDemand.Storage;
            if (settings.CompactReadings.FirstOrDefault(reading => reading.Item == CompactMonitorItems.Storage) is { } drive &&
                (drive.Gauge == DriveGauge.Activity || drive.ShowValue && CompactFigures.Shows(drive, CompactFigures.Speed)))
                needed |= ExpandedDemand.DiskActivity;
        }
        if (items.HasFlag(CompactMonitorItems.Power)) needed |= ExpandedDemand.Power;
        if (items.HasFlag(CompactMonitorItems.Frames)) needed |= ExpandedDemand.Frames;
        if (settings.CompactReadings.Any(r => r.ShowValue && r.Item is CompactMonitorItems.Cpu or CompactMonitorItems.Gpu && items.HasFlag(r.Item) && CompactFigures.Shows(r, CompactFigures.Temperature))) needed |= ExpandedDemand.Temperatures;
        return needed;
    }
    private void UpdateDemand()
    {
        if (_environment is not { } env || _views.Count == 0 && _sampler is null) return;
        ExpandedDemand wanted = 0;
        bool charge = false;
        int seconds = 2;
        var plan = MemoryPlan.For(env.Settings(null).MemoryMode);
        foreach (var ((_, part), profile) in _views)
        {
            var settings = env.Settings(profile);
            bool compact = part == Id + ".compact";
            wanted |= Demand(settings, compact);
            charge |= compact && CompactMonitor.Shown(settings.CompactReadings).HasFlag(CompactMonitorItems.Charge);
            seconds = Math.Min(seconds, plan.ReadingSeconds(settings.MonitorInterval, !compact));
        }
        var sampler = (SystemSampler)Sampler;
        sampler.UsePlan(plan);
        sampler.GpuUsage = env.Settings(null).MonitorGpuUsage;
        sampler.TrafficPeriod = env.Settings(null).MonitorTrafficPeriod;
        bool Has(ExpandedDemand flag) => wanted.HasFlag(flag);
        sampler.SetReads(Has(ExpandedDemand.Cpu), Has(ExpandedDemand.Memory), Has(ExpandedDemand.Network));
        sampler.SetExtras(Has(ExpandedDemand.Temperatures), Has(ExpandedDemand.Storage), Has(ExpandedDemand.Storage | ExpandedDemand.Temperatures),
            Has(ExpandedDemand.Power), charge || Has(ExpandedDemand.Power), Has(ExpandedDemand.Frames), Has(ExpandedDemand.Gpu), Has(ExpandedDemand.DiskActivity));
        sampler.SetDemand(wanted != 0 || charge, seconds, Has(ExpandedDemand.Processes), immediate: _views.Count == 0);
    }
    public FrameworkElement? CreateView(string id, DesktopViewRequest request)
    {
        if (_environment is not { } env || _disposed) return null;
        var settings = env.Settings(request.ProfileId);
        if (id == Id + ".settings" && request.Controls is { } controls)
            return SettingsView(settings, request, controls);
        bool compact = id == Id + ".compact";
        if (!compact && id != Id + ".page") return null;
        var look = PanelTheme.Use(request);
        var frame = compact ? null : new MonitorPageFrame(request.Scale);
        Grid root = frame is null ? new Grid() : frame;
        look.Apply(root);
        if (compact)
        {
            root = new MonitorCompactFrame(settings, request.Scale,
                (readings, admission) => BuildStrip(settings, look, request.Scale, VisualTreeHelper.GetDpi(root).DpiScaleX, readings, admission));
            look.Apply(root);
        }
        else if (DescribePage(id, settings) is { } presentation)
            frame!.ArrangePage(presentation.Width, presentation.Height, presentation.HeaderRow);
        void Save(string key, System.Text.Json.Nodes.JsonNode? value)
        {
            if (_disposed || _context is null) return;
            var json = _context.ReadSettings(request.ProfileId)?.AsObject() ?? [];
            json[key] = value;
            _context.WriteSettings(request.ProfileId, json);
        }
        void MainChanged(MonitorMain value) => Save("MonitorMain", (int)value);
        void SortChanged(ProcessSort value) => Save("MonitorSort", (int)value);
        void Hold(bool hold) { if (_sampler is not null) _sampler.HoldProcesses = hold; }
        void ChangeGpu(GpuSample gpu)
        {
            if (_context is null || _disposed) return;
            var json = _context.ReadSettings(null)?.AsObject() ?? [];
            json["MonitorGpu"] = gpu.Key; json["MonitorGpuName"] = gpu.Name;
            _context.WriteSettings(null, json);
            _sampler?.ShowGpuChoice();
        }
        MonitorView? page = null;
        string? pageKey = null;
        ExpandedPlan? previousPlan = null;
        var colors = MonitorThemeColors.For(settings, look);
        bool animate = settings.Animations && !request.HighContrast;
        void Render(MonitorSnapshot? reading)
        {
            if (_disposed) return;
            if (root is MonitorCompactFrame compactView)
            {
                var states = _sampler is { } active ? new SensorStates(active.CpuSensor, active.GpuSensor, active.StorageState, active.DriveSensor)
                {
                    Power = active.PowerSensor, Charge = active.BatterySensor, Frames = active.FramesSensor,
                    DiskActivity = active.DiskActivitySensor
                } : SensorStates.Unknown;
                compactView.Update(reading, states, animate && settings.CompactSmoothing != CompactSmoothing.Off, (int)settings.CompactSmoothing);
                return;
            }
            var sample = reading ?? MonitorSnapshot.Empty(Environment.ProcessorCount, Loc.T("正在读取", "Reading"));
            var space = frame!.Space;
            var sampler = _sampler;
            bool hasBattery = SystemHasBattery;
            if (settings.ExpandedCustomCards)
            {
                var saved = settings.ExpandedGridTiles ?? ExpandedGrid.Seed(settings, DriveLetters(sample));
                var (tiles, columns) = ExpandedGrid.Trim(ExpandedGrid.Normalize(saved));
                var layout = MonitorLayout.For(space.Width, space.Height, processes: false);
                string key = $"grid|{layout}|{columns}|" + string.Join("|", tiles.Select(tile => $"{tile.Item}/{tile.Letter}/{tile.Column}/{tile.Row}/{tile.Columns}/{tile.Rows}"));
                if (page is null || pageKey != key)
                    Replace(new MonitorView(tiles, columns, layout, colors, settings.MonitorMain, settings.MonitorSort, SortChanged, Hold, ChangeGpu,
                        settings.MonitorTemperatures, Power(), settings.CoreDisplay, settings.MonitorShowFree, settings.CoreMatrixColumns,
                        tiles.Count == 0 ? Message(layout.Body, layout.Caption, grid: true) : null), key, grid: true);
            }
            else
            {
                int drives = !settings.ShowsExpanded(ExpandedItem.Storage) || sampler?.StorageState == SensorState.None ? 0
                    : sampler?.StorageCount is > 0 and var count ? count : MonitorLayout.MaximumStorageLines * MonitorLayout.MaximumStorageColumns;
                bool both = settings.ShowsExpanded(ExpandedItem.Cpu) && settings.ShowsExpanded(ExpandedItem.Gpu);
                bool small = settings.MonitorTemperatures && both && (settings.MonitorMain == MonitorMain.Cpu ? sampler?.GpuSensor != SensorState.None : sampler?.CpuSensor == SensorState.Found);
                int power = settings.ShowsExpanded(ExpandedItem.Power) && (hasBattery || sampler?.PowerSensor != SensorState.None) ? 1 : 0;
                var plan = ExpandedLayout.For(ExpandedMonitor.Shown(settings.ExpandedReadings), space.Width, space.Height,
                    new ExpandedContent(drives, power), null, settings.MonitorMain, previousPlan);
                previousPlan = plan;
                string key = $"{plan.Signature}|{small}|{hasBattery}";
                if (page is not null && pageKey == key) page.ResizeCards(plan);
                else Replace(new MonitorView(plan, colors, settings.MonitorMain, settings.MonitorSort, MainChanged, SortChanged, Hold, ChangeGpu,
                    settings.MonitorTemperatures, small, Power(), plan.Kind is ExpandedKind.Empty or ExpandedKind.Unavailable
                        ? Message(plan.Body, plan.Caption, unavailable: plan.Kind == ExpandedKind.Unavailable) : null,
                    settings.CoreDisplay, settings.MonitorShowFree, settings.CoreMatrixColumns), key);
            }
            page!.Update(sample, animate && reading is not null);

            PowerOptions Power() => new(PowerStyle.For(colors, look), BatteryModel.LowPercent, hasBattery, hasBattery ? QuickBattery() : default,
                page is null && animate);
            void Replace(MonitorView next, string key, bool grid = false)
            {
                var previous = page;
                page = next;
                pageKey = key;
                if (request.Scale != 1) next.LayoutTransform = new ScaleTransform(request.Scale, request.Scale);
                if (previous is not null)
                {
                    Hold(false);
                    previous.CloseCard();
                    next.KeepCardScrollFrom(previous);
                    if (grid) next.KeepGridScrollFrom(previous);
                    MonitorCrossfade.Swap(root, next, previous, animate && root.IsVisible);
                }
                else root.Children.Add(next);
            }
        }
        if (frame is not null) frame.Reflow = () => Render(_sampler?.Latest);
        root.Loaded += (_, _) => { Updated += Render; Render(_sampler?.Latest); };
        root.Unloaded += (_, _) => { Updated -= Render; Hold(false); page?.CloseCard(); };
        Render(_sampler?.Latest);
        return root;

        FrameworkElement Message(double body, double caption, bool unavailable = false, bool grid = false)
        {
            string title = unavailable ? Loc.T("选中的监控项在这台电脑上读不到", "The chosen readings are not available on this PC") : Loc.T("还没有选择要显示的监控项", "No readings chosen");
            string note = grid ? Loc.T("在设置的系统监控页将项目添加到网格。", "Add readings to the grid on the System monitor settings page.")
                : unavailable ? Loc.T("可以在设置中换成其他监控项。", "You can choose other readings in settings.")
                : Loc.T("在设置中选择展开时显示的项目。选择之前展开页不会读取任何数据。", "Choose what the expanded page shows in settings. The expanded page reads nothing until you do.");
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = title, FontFamily = request.PanelFont, FontSize = body + 1, Foreground = UI.Brush(look.Secondary), TextAlignment = TextAlignment.Center });
            panel.Children.Add(new TextBlock { Text = note, FontFamily = request.PanelFont, FontSize = caption + .5, Foreground = UI.Brush(look.Tertiary), TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            if (_openDisplaySettings is { } open)
            {
                var button = new Button { Content = Loc.T("打开设置", "Open settings"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
                button.Click += (_, _) => open();
                panel.Children.Add(button);
            }
            AutomationProperties.SetName(panel, title + ". " + note);
            return panel;
        }
    }

    private static MonitorStrip BuildStrip(DeckSettings settings, PanelLook look, double scale, double dpi, IReadOnlyList<CompactReading> readings,
        StripAdmission admission)
    {
        var present = new StripPresence();
        var chosen = CompactMonitor.Shown(readings) & ~admission.Hidden;
        present.Set(chosen, chosen, false);
        var strip = new MonitorStrip(readings, new StripColors(MonitorThemeColors.For(settings, look)), scale, true, present, dpi,
            admission.Hidden, admission, coreDisplay: settings.CoreDisplay, free: settings.MonitorShowFree, matrixColumns: settings.CoreMatrixColumns);
        look.Apply(strip);
        strip.Width = strip.PreferredWidth;
        return strip;
    }

    private static IEnumerable<string> DriveLetters(MonitorSnapshot sample) => sample.Storage.SelectMany(drive => drive.Volumes)
        .Select(volume => volume.Letter).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);

    private sealed class MonitorPageFrame(double scale) : Grid, IDesktopPageLayout
    {
        public Size Space { get; private set; }
        public Action? Reflow { get; set; }
        public void ArrangePage(double width, double height, double bodyTop)
        {
            double side = PanelHeader.ForPanel(height).ContentSide, bottom = height < 170 ? 10 : 16;
            Margin = new Thickness(side * scale, 0, side * scale, bottom * scale);
            var space = new Size(Math.Max(1, width - 2 * side), Math.Max(1, height - bodyTop - bottom));
            if (Space == space) return;
            Space = space;
            Reflow?.Invoke();
        }
    }
    private Task StopAsync()
    {
        if (_stopping is not null) return _stopping;
        _disposed = true; ReadingsPresentation.Motion.StopAll(); _views.Clear();
        var closing = _sampler?.StopAsync() ?? Task.CompletedTask;
        _stopping = FinishAsync(closing, _environment is not null);
        _sampler = null;
        Updated = null; _environment = null; _context = null; _openDisplaySettings = null;
        return _stopping;
    }

    private static async Task FinishAsync(Task closing, bool finishGuard)
    {
        await closing;
        if (finishGuard) SensorGuard.Finish();
    }

    public void Dispose() => _ = StopAsync();
    public ValueTask DisposeAsync() => new(StopAsync());
}
