using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;

namespace BrimDeck.DevicesPlugin;

public sealed partial class DevicesPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IPluginImportNotes, IDesktopBinding, IPluginViews, IDevicesDesktop, IDesktopViewFactory, IDesktopSettingsNavigationSection, IDesktopSettingsSearch, IDisposable
{
    public IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId) => contributionId == Id + ".settings" ?
        [
            new(contributionId, "设备规则", "Device rules", "devices.rules", "电量 充电 告警 warning battery charging")
        ] : [];

    DesktopSettingsNavigationSection? IDesktopSettingsNavigationSection.SettingsNavigationSection(string contributionId) =>
        contributionId == Id + ".settings" ? new(Id, "设备电量", "Device batteries") : null;

    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.DevicesWidth = double.IsFinite(settings.DevicesWidth) ? Math.Clamp(settings.DevicesWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 460;
        settings.DevicesHeight = double.IsFinite(settings.DevicesHeight) ? Math.Clamp(settings.DevicesHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 200;
        settings.DeviceChoices = [.. (settings.DeviceChoices ?? []).OfType<DeviceChoice>().Where(device => !string.IsNullOrWhiteSpace(device.Key)).DistinctBy(device => device.Key).Take(256)];
        foreach (var device in settings.DeviceChoices)
        {
            device.Name ??= "";
            device.Kind = Enum.IsDefined(device.Kind) ? device.Kind : DeviceKind.Other;
            var label = device.Label?.Trim();
            device.Label = string.IsNullOrEmpty(label) ? null : label.Length > DeviceChoice.MaximumLabel ? label[..DeviceChoice.MaximumLabel] : label;
            static string? Hex(string? color) => AppPresets.NormalizeColor(color) is { Length: > 0 } valid ? valid : null;
            device.Color = Hex(device.Color); device.ChargeColor = Hex(device.ChargeColor); device.WarningColor = Hex(device.WarningColor); device.CriticalColor = Hex(device.CriticalColor);
        }
        settings.DeviceLowPercent = DeviceThresholds.LowChoices.Contains(settings.DeviceLowPercent) ? settings.DeviceLowPercent : DeviceThresholds.DefaultLowPercent;
        // Getting low starts above low: a warning at or under the low threshold takes the next choice above it.
        settings.DeviceWarningPercent = DeviceThresholds.WarningChoices.Contains(settings.DeviceWarningPercent) ? settings.DeviceWarningPercent : DeviceThresholds.DefaultWarningPercent;
        if (settings.DeviceWarningPercent <= settings.DeviceLowPercent) settings.DeviceWarningPercent = DeviceThresholds.WarningChoices.First(percent => percent > settings.DeviceLowPercent);
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsDevices(style);

    private const string Id = "brimdeck.devices";
    private readonly HashSet<(string Window, string Part)> _views = [];
    private readonly DeviceArrivals _arrivals = new();
    private ReadingsEnvironment? _environment;
    private IPluginContext? _context;
    private DeviceBatteries? _batteries;
    private bool _disposed;
    public int VisibleViews => _views.Count;
    public int CollectorsCreated { get; private set; }
    public DeviceBatteryPace Pace { get; } = new();
    public IDeviceBatteries Batteries
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_batteries is { IsDisposed: false }) return _batteries;
            var env = _environment ?? throw new InvalidOperationException("The device service has not been bound.");
            _batteries = new DeviceBatteries(env.Dispatcher);
            _batteries.UsePlan(MemoryPlan.For(env.Settings(null).MemoryMode));
            _batteries.Changed += Observe;
            CollectorsCreated++;
            return _batteries;
        }
    }
    private event Action? Updated;

    public IEnumerable<ImportNote> AfterImport(BackupPackage package, DeckSettings settings)
    {
        if (CollectorsCreated == 0 || Batteries is not { Settled: true, Demand: DeviceDemand.Watch } devices) yield break;
        var connected = devices.All.Select(device => device.Key).ToHashSet(StringComparer.Ordinal);
        var absentDevices = settings.DeviceChoices.Where(choice => !connected.Contains(choice.Key))
            .Select(choice => string.IsNullOrWhiteSpace(choice.Label) ? choice.Name : choice.Label!)
            .Where(name => name.Length > 0).Distinct().ToList();
        if (absentDevices.Count > 0) yield return new(Loc.T("这些设备现在没有连接，连接后按导入的名称和颜色显示：",
                "These devices are not connected now. Once connected, they show with the imported names and colors:"), absentDevices);
    }

    public void Attach(IDesktopPlatform desktop) => Bind(new ReadingsEnvironment(desktop.Dispatcher, desktop.DataDirectory,
        desktop.Profile, notice => { if (desktop.Settings.NoticesEnabled) desktop.Post(notice); })
        { AdoptDeviceChoices = choices => { desktop.Settings.DeviceChoices = choices; desktop.Save(); } });

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Settings && _environment is { } environment) Bind(environment);
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new(Id + ".page", ContributionKind.Page, "设备", "Devices"));
        context.Register(new(Id + ".compact", ContributionKind.Compact, "设备电量", "Device batteries"));
        context.Register(new(Id + ".settings", ContributionKind.Settings, "设备设置", "Device settings"));
        context.Register(new(Id + ".sample", ContributionKind.Background, "读取设备电量", "Read device batteries"));
    }
    public void Bind(ReadingsEnvironment environment)
    {
        if (_disposed) return;
        if (_environment is null)
        {
            DeviceReadStore.Start(environment.DataDirectory);
            DeviceBatteryPaceStore.Start(environment.DataDirectory);
            Pace.Load(DeviceBatteryPaceStore.Read(), DateTimeOffset.UtcNow);
        }
        _environment = environment;
        var choices = environment.Settings(null).DeviceChoices;
        var off = DeviceLists.ReadOff(choices).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool switched = !DeviceReadSwitches.Off.SetEquals(off);
        foreach (var hardware in DeviceReadSwitches.Off.Except(off, StringComparer.OrdinalIgnoreCase))
            DeviceReadStore.Book.Resume(hardware);
        DeviceReadSwitches.Use(choices);
        if (switched) _batteries?.Refresh();
        if (DeviceReadStore.Book.Dirty) ThreadPool.QueueUserWorkItem(_ => DeviceReadStore.Save());
        _batteries?.UsePlan(MemoryPlan.For(environment.Settings(null).MemoryMode));
        UpdateDemand();
        Updated?.Invoke();
    }
    public void VisibilityChanged(PluginView view)
    {
        if (_disposed || view.ContributionId is not (Id + ".compact" or Id + ".page" or Id + ".settings")) return;
        var key = (view.WindowId, view.ContributionId);
        if (view.Visible) _views.Add(key); else _views.Remove(key);
        UpdateDemand();
    }
    private void UpdateDemand()
    {
        if (_environment is null) return;
        if (_views.Count > 0) Batteries.SetDemand(DeviceDemand.Watch);
        else _batteries?.SetDemand(DeviceDemand.None);
    }
    private void Observe()
    {
        if (_disposed || _environment is not { } env || _batteries is not { } devices) return;
        var settings = env.Settings(null);
        if (settings.DeviceChoices.Count > 0 && DeviceLists.Adopt(devices.All, settings.DeviceChoices) is { } adopted)
        {
            env.AdoptDeviceChoices?.Invoke(adopted);
            DeviceReadSwitches.Use(adopted);
        }
        if (settings.DeviceBatteryEstimates)
        {
            Pace.Observe(devices.Showing, DateTimeOffset.UtcNow);
            if (Pace.Dirty) ThreadPool.QueueUserWorkItem(_ => DeviceBatteryPaceStore.Save(Pace));
        }
        var now = DateTimeOffset.UtcNow;
        foreach (var change in _arrivals.Observe(devices.All, devices.Settled && devices.Demand == DeviceDemand.Watch,
            now, settings.DeviceWarningPercent, settings.DeviceLowPercent))
        {
            var choice = DeviceLists.Find(settings.DeviceChoices, change.Device.Key);
            bool wanted = change.Kind == DeviceEventKind.Connected ? settings.DeviceConnectNotice : settings.DeviceBatteryNotice;
            if (!wanted || choice is { Collapsed: false, Expanded: false }) continue;
            string figure = Devices.Figure(change.Device.Lowest);
            env.Notify(new NoticeInput
            {
                Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("devices"), AppName = Loc.T("设备", "Devices"),
                InstanceKey = $"devices:{change.Kind}:{change.Device.Key}:{now.ToUnixTimeMilliseconds()}",
                IconRef = DeviceIcon.Ref(change.Device),
                Title = choice?.Label is { Length: > 0 } name ? name : change.Device.Name,
                Body = change.Kind switch { DeviceEventKind.Connected => Loc.T("已连接", "Connected") +
                    (change.Device.Lowest is null ? "" : " · " + figure), DeviceEventKind.Charged => Loc.T("已充到 ", "Charged to ") + figure,
                    _ => Loc.T("电量降到 ", "Down to ") + figure }, Category = NoticeCategory.Info, Level = NoticeLevel.Plain, CreatedAt = now, Unlisted = true
            });
        }
        Updated?.Invoke();
    }
    public bool Stopped(string hardware) => DeviceReadStore.Book.Stopped(hardware);
    public void Resume(string hardware)
    {
        if (_disposed) return;
        DeviceReadStore.Book.Resume(hardware);
        DeviceReadStore.Save();
        _batteries?.Refresh();
        Updated?.Invoke();
    }
    public void SavePace() { if (!_disposed) DeviceBatteryPaceStore.Save(Pace); }
    public void ClearPace() { Pace.Clear(); DeviceBatteryPaceStore.Erase(); Updated?.Invoke(); }

    public FrameworkElement? CreateView(string id, DesktopViewRequest request)
    {
        if (_disposed || _environment is not { } env) return null;
        var settings = env.Settings(request.ProfileId);
        bool compact = id == Id + ".compact";
        if (id == Id + ".settings" && request.Controls is { } controls && _context is { } context)
            return DeviceSettings(request, controls, context);
        if (!compact && id != Id + ".page") return null;
        var frame = compact ? null : new DevicesPageFrame(request.Scale);
        Grid root = frame is null ? new DevicesCompactFrame(request.Scale) : frame;
        var look = PanelTheme.Use(request);
        look.Apply(root);
        var inks = new DeviceInks(MonitorThemeColors.For(settings, look), settings.DeviceChoices,
            settings.DeviceWarningPercent, settings.DeviceLowPercent, look);
        DevicesView? page = null;
        DeviceStrip? strip = null;
        DevicesLayout? previous = null;
        if (frame is not null && DescribePage(id, settings) is { } presentation)
            frame.ArrangePage(presentation.Width, presentation.Height, presentation.HeaderRow);
        void Render()
        {
            if (_disposed) return;
            var all = _batteries?.Showing ?? [];
            if (compact)
            {
                var rows = DeviceLists.Collapsed(all, settings.DeviceChoices);
                var data = new StripDevices([.. rows.Select(row => StripDevice.Of(row, inks))], settings.DeviceFigures);
                if (strip?.Holds(data) == true) strip.SetDevices(data);
                else { strip = new DeviceStrip(data, request.Scale); root.Children.Clear(); root.Children.Add(strip); }
                strip.Width = strip.PreferredWidth;
                if (root is DevicesCompactFrame compactView) compactView.SetStrip(strip);
                return;
            }
            var shown = DeviceLists.Expanded(all, settings.DeviceChoices);
            var space = frame!.Space;
            var layout = DevicesLayout.For(space.Width, space.Height, shown.Count, previous);
            if (page is null || layout != previous)
            {
                previous = layout;
                page = new DevicesView(layout, inks, settings.DeviceBatteryEstimates ? Pace : null);
                if (request.Scale != 1) page.LayoutTransform = new ScaleTransform(request.Scale, request.Scale);
                root.Children.Clear(); root.Children.Add(page);
            }
            page.Update(shown, _batteries?.Settled == true, settings.Animations && !request.HighContrast);
        }
        if (frame is not null) frame.Reflow = Render;
        root.Loaded += (_, _) => { Updated += Render; Render(); };
        root.Unloaded += (_, _) => Updated -= Render;
        Render();
        return root;
    }

    private sealed class DevicesPageFrame(double scale) : Grid, IDesktopPageLayout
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; ReadingsPresentation.Motion.StopAll(); _views.Clear();
        if (_batteries is { } batteries) { batteries.Changed -= Observe; batteries.Dispose(); _batteries = null; }
        if (_environment is not null) { DeviceReadStore.Finish(); DeviceBatteryPaceStore.Finish(Pace); }
        Updated = null; _environment = null; _context = null;
    }
}
