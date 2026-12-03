using BrimDeck.PluginHost;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;

namespace BrimDeck;

public partial class App : Application
{
    private readonly string _dataFolder;
    private readonly string _installDirectory;
    private readonly string _instanceSuffix;
    private readonly bool _isolated;

    public App() : this(AppDataDirectory.Path,
        AppContext.BaseDirectory, Environment.UserName, false) { }

    internal App(string dataFolder, string installDirectory, string instanceSuffix)
        : this(dataFolder, installDirectory, instanceSuffix, true) { }

    private App(string dataFolder, string installDirectory, string instanceSuffix, bool isolated)
    {
        _dataFolder = AppDataDirectory.Path = Path.GetFullPath(dataFolder);
        _installDirectory = installDirectory;
        _instanceSuffix = instanceSuffix;
        _isolated = isolated;
        _noticePipe = new SharedNoticePipe(isolated ? $"BrimDeck.test.{instanceSuffix}" : null, LogDesktopFailure);
    }
    private Mutex? _mutex;
    private EventWaitHandle? _settingsEvent;
    private RegisteredWaitHandle? _listener;
    private TrayIcon? _tray;
    internal DropHelper? DropHelper { get; private set; }
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    public DeckSettings Settings { get; private set; } = new();
    public SettingsStore Store { get; private set; } = null!;
    public ProviderSecrets Secrets { get; private set; } = null!;
    public AppUpdates Updates { get; internal set; } = null!;
    public IReadOnlyList<DisplayInfo> Displays { get; private set; } = [];
    public CancellationTokenSource Lifetime { get; } = new();
    public bool Exiting { get; private set; }

    // Tooltip delays are not inherited, so the defaults are replaced for every element before any window exists.
    // The system hover time on some machines is a full second; every tooltip here opens after the same short pause.
    static App()
    {
        System.Windows.Controls.ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(120));
        System.Windows.Controls.ToolTipService.BetweenShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(400));
        System.Windows.Controls.ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(20000));
    }

    // The element whose tooltip opens next (OnStartup).
    private WeakReference<DependencyObject>? _toolTipOwner;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Menus and tooltips take the text rendering of what they open from as they open (PanelTheme.Text). A tooltip opened by
        // the service has no placement target, so its owner is noted as the service raises ToolTipOpening on it.
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent,
            new System.Windows.Controls.ToolTipEventHandler((_, args) => _toolTipOwner = new WeakReference<DependencyObject>((DependencyObject)args.OriginalSource)), true);
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.OpenedEvent, new RoutedEventHandler((sender, _) =>
        {
            var tip = (System.Windows.Controls.ToolTip)sender;
            PanelTheme.Text(tip, tip.PlacementTarget ?? (_toolTipOwner?.TryGetTarget(out var owner) == true ? owner : null));
        }));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent,
            new RoutedEventHandler((sender, _) => PanelTheme.Text((System.Windows.Controls.ContextMenu)sender, ((System.Windows.Controls.ContextMenu)sender).PlacementTarget)));
        Resources[SystemParameters.VerticalScrollBarWidthKey] = 7.0;
        var suffix = _instanceSuffix;
        var eventName = "Local\\BrimDeck.Settings." + suffix;
        _mutex = new Mutex(true, "Local\\BrimDeck.Instance." + suffix, out var first);
        if (!first)
        {
            try { using var existing = EventWaitHandle.OpenExisting(eventName); existing.Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown(); return;
        }
        _settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        SetCurrentProcessExplicitAppUserModelID("BrimDeck.Desktop");
        RecordCrashes();
        var folder = _dataFolder;
        // 和风密钥存在 DPAPI 的 secrets.dat 里，与设置分开存放，所以先接上密钥存储再读设置。
        Secrets = new ProviderSecrets(folder);
        if (!LoadSettings(folder)) { Shutdown(); return; }
        _save.Tick += (_, _) => FlushSettings();
        if (Settings.AvoidDirect3D9) Native.Direct3D9Block.Install();
        if(!_isolated)
        {
            DropHelper=Native.DropHelper.StartIfNeeded(Dispatcher);
            if(DropHelper is {} helper)helper.Message+=message=>{if(helper.Owner is RegisteredPanelWindow panel)panel.HelperDrag(message);};
        }
        if (!_isolated) Step(RefreshStartupRegistration);
        Updates = new AppUpdates(BrimDeck.Updates.GitHubUpdates.Create(folder,
            () => PackageStatuses.Where(s => s.State is not (PackageState.NotInstalled or PackageState.Removed) && !s.Removing)
                .Select(s => s.Id).ToHashSet(StringComparer.Ordinal)), folder);
        await InitializePluginsAsync();
        if (Exiting) return;
        StartPluginShell(e.Args);
        _listener = ThreadPool.RegisterWaitForSingleObject(_settingsEvent, (_, _) => Dispatcher.BeginInvoke(ShowFromRelaunch), null, Timeout.Infinite, false);
        if (Store.IsFirstStart) FlushSettings();
        Step(WarmSettingsWriter);
        RequestTrim();
        Step(PublishPrompts);
    }

    private void RefreshStartupRegistration()
    {
        try
        {
            Settings.LaunchAtStartup = StartupRegistration.IsEnabled();
            // When moving from the old EXE to an installed copy, keep an enabled startup entry at the new stable path.
            if (Settings.LaunchAtStartup) StartupRegistration.SetEnabled(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    internal void SetLaunchAtStartup(bool enabled)
    {
        if (_isolated) return;
        try
        {
            StartupRegistration.SetEnabled(enabled);
            var next = Settings.Copy();
            next.LaunchAtStartup = enabled;
            UpdateSettings(next);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _settingsWindow?.SaveStatus(error.Message, true);
            _settingsWindow?.Refresh(true);
        }
    }
    // A resident app must not vanish without a trace. Unhandled errors are appended to crash.log in the data folder;
    // errors on the UI thread are logged and the app keeps running, and unobserved task errors are only logged.
    // Runs one step of a start (OnStartup, a panel's Loaded) so that its failure is recorded like any other error and what
    // follows it still runs.
    internal void Step(Action step)
    {
        try { step(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _recordCrash?.Invoke(ex); }
    }
    internal void LogDesktopFailure(Exception error) => _recordCrash?.Invoke(error);

    private Action<object>? _recordCrash;
    private void RecordCrashes()
    {
        var log = Path.Combine(_dataFolder, "crash.log");
        void Write(object error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                // The log keeps only recent entries.
                if (File.Exists(log) && new FileInfo(log).Length > 1_048_576) File.Delete(log);
                File.AppendAllText(log, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {ApplicationVersion.Current}\n{error}\n\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _recordCrash = Write;
        DispatcherUnhandledException += (_, args) => { Write(args.Exception); args.Handled = !Exiting; };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Write(args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) => { Write(args.Exception); args.SetObserved(); };
    }
    // The user's own font goes in front of the interface's families (Fonts); false when it is the one already in use.
    // The families are published at the start whatever is chosen, so the XAML defaults are never what the text is drawn in by accident.
    // A change counts as a new look (PanelTheme.Outdate): the pages, the collapsed row and the caches keyed on the theme are built again.
    private bool UseFont() { bool changed = Fonts.Use(Settings.UiFont); if (changed) PanelTheme.Outdate(); if (!_fontsPublished) { _fontsPublished = true; Fonts.Publish(Resources); } return changed; }
    private bool _fontsPublished;
    // Names used by XAML templates follow the language through these resources.
    private void UseLanguage()
    {
        Loc.Use(Settings.Language);
        Resources["PinSourceName"] = Loc.T("固定显示", "Pin");
        Resources["UnpinSourceName"] = Loc.T("取消固定", "Unpin");
    }
    public void OpenSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => { _settingsWindow = null; RequestTrim(); };
            _settingsWindow.Show();
            if (Store.LoadWarning is { } warning) _settingsWindow.SaveStatus(warning, true);
        }
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }
    private void ShowFromRelaunch()
    {
        if (Exiting) return;
        SetUserHidden(false);
        OpenSettings();
    }

    internal void OpenUpdateSettings() { OpenSettings(); _settingsWindow?.OpenUpdates(); }

    public void UpdateSettings(DeckSettings settings) => UpdateSettingsCore(settings, null);

    private void UpdateSettingsCore(DeckSettings settings, Action? restoreCredentials)
    {
        bool pluginSelectionChanged = !Settings.DisabledPlugins.ToHashSet(StringComparer.Ordinal).SetEquals(settings.DisabledPlugins);
        try { ReconcileCredentials(Settings, settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            LogDesktopFailure(error);
            var message = Loc.T("密钥文件无法更新，请检查本机设置目录后重试。", "The key file could not be updated. Check the local settings folder and try again.");
            _manager?.SaveStatus(message, true);
            _settingsWindow?.SaveStatus(message, true);
            return;
        }
        restoreCredentials?.Invoke();
        bool newProfile = settings.CurrentProfile != Settings.CurrentProfile;
        bool memoryChanged = settings.MemoryMode != Settings.MemoryMode;
        BindPackagePreferences(settings);
        settings.Normalize();
        Profiles.Keep(settings);
        Settings = settings;
        _profileSettings.Clear();
        UseLanguage();
        UseFont();
        PanelTheme.Use(Settings);
        RefreshHoldingRule();
        ArrangePluginShell();
        ScheduleDaylight();
        ApplyProfileRules();
        ApplyHotkeys();
        NotifyDesktopPlugins(DesktopChange.Settings);
        if (pluginSelectionChanged) RestorePluginSelection();
        _manager?.Refresh(newProfile);
        _settingsWindow?.Refresh(newProfile);
        if (memoryChanged)
        {
            UpdateCollectionLatency();
            RequestTrim();
        }
        QueueSave();
    }

    private void RestorePluginSelection()
    {
        if (Plugins is not null)
        {
            foreach (var plugin in Plugins.Plugins)
            {
                bool enabled = Settings.IsPluginEnabled(plugin.Id);
                if (plugin.Enabled == enabled) continue;
                _ = SetPluginEnabled(plugin.Id, enabled);
            }
        }
    }
    private void SystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!Exiting) ApplyPanelTheme(systemChanged: true);
        });
    }

    internal void ApplyPanelTheme(bool reload = false, bool systemChanged = false)
    {
        var previous = PanelTheme.Current;
        bool wasHigh = PanelTheme.HighContrast;
        bool changed = PanelTheme.Use(Settings, reload, systemChanged);
        if (changed && systemChanged && !wasHigh && !PanelTheme.HighContrast
            && PanelThemes.PaletteChanged(previous, PanelTheme.Current, Settings)) QueueSave();
        foreach (var panel in _registeredPanels.Values) panel.RefreshTheme(reload, systemChanged);
        ScheduleDaylight();
    }

    // A theme with a night look changes look at its hours (PanelThemes.LookAt): the timer is set for the next change, and at
    // most ten minutes ahead, so a clock changed by hand or a machine that slept past the hour catches up soon after. The switch
    // carries a preset clock gradient over, as Windows switching "system" between dark and light does.
    private DispatcherTimer? _daylight;
    internal void ScheduleDaylight()
    {
        var changes = _registeredPanels.Values.Select(panel => panel.NextThemeChange).Append(PanelTheme.NextDaylightChange(Settings));
        if (changes.Where(change => change is not null).Min() is not { } next) { _daylight?.Stop(); return; }
        if (_daylight is null)
        {
            _daylight = new DispatcherTimer(DispatcherPriority.Background);
            _daylight.Tick += (_, _) => { _daylight.Stop(); if (!Exiting) ApplyPanelTheme(systemChanged: true); };
        }
        var wait = next - DateTime.Now;
        _daylight.Interval = TimeSpan.FromMilliseconds(Math.Clamp(wait.TotalMilliseconds + 500, 1000, TimeSpan.FromMinutes(10).TotalMilliseconds));
        _daylight.Stop(); _daylight.Start();
    }
    // The first save of a session took about 115 ms on the UI thread (the serializer's first use), which landed 400 ms after the first opening
    // of a page (the last page is saved then) as a stall in its animation. Once the app is idle a pool thread serializes a copy of the
    // settings once, so the first real save finds the serializer ready.
    private void WarmSettingsWriter()
    {
        var copy = Settings.Copy();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ThreadPool.QueueUserWorkItem(_ =>
        {
            try { copy.Normalize(); System.Text.Json.JsonSerializer.SerializeToNode(copy); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex); }
        }));
    }
    // Settings changed outside UpdateSettings are written after the same short pause instead of immediately.
    // Reads the settings. While the file cannot be opened, starting with defaults would replace it at the first save and act on them
    // (a clipboard history that is not to be kept is deleted), so the user is asked instead: try again, or exit with nothing changed.
    private bool LoadSettings(string folder)
    {
        var store = new SettingsStore(folder, DesktopVersion);
        while (true)
        {
            try { Settings = store.Load(); Store = store; return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Loc.Use(Loc.SystemLanguage());
                string text = Loc.T($"无法打开设置文件：\n{store.FilePath}\n\n{ex.Message}\n\n文件可能正被其他程序占用，或当前用户没有读取权限。设置没有改动。取消将退出 BrimDeck。",
                    $"The settings file cannot be opened:\n{store.FilePath}\n\n{ex.Message}\n\nAnother program may be using it, or you may not have permission to read it. Your settings have not been changed. Cancel exits BrimDeck.");
                if (MessageBox.Show(text, "BrimDeck", MessageBoxButton.RetryCancel, MessageBoxImage.Warning, MessageBoxResult.Retry) != MessageBoxResult.Retry) return false;
            }
        }
    }
    public void QueueSave() { _save.Stop(); _save.Start(); }
    // The settings are turned into text here, where they live, and written on the thread pool: writing the file (and the virus
    // scan that follows a write) took 60 ms and more, which showed as a stall after every page switch. Writes run one after
    // another in the order they were asked for, so the newest settings always land last.
    private Task _writing = Task.CompletedTask;
    public void FlushSettings()
    {
        _save.Stop();
        // The profile in use keeps every change, including those made in place (PanelSettingsEdited).
        Profiles.Keep(Settings);
        string text = Store.Serialize(Settings);
        _writing = _writing.ContinueWith(_ =>
        {
            string? error = null;
            try { Store.Write(text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = Loc.T("保存失败，请检查设置目录权限。", "Saving failed. Check the permissions of the settings folder."); }
            Dispatcher.BeginInvoke(() =>
            {
                _manager?.SaveStatus(error ?? "", error is not null);
                _settingsWindow?.SaveStatus(error ?? "", error is not null);
            });
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
    private void FinishWriting()
    {
        try { _writing.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { }
    }

    public void ExitApplication()
    {
        if (!Exiting) _ = ClosePluginShellAsync();
    }

    internal void InstallUpdate()
    {
        if (Updates.PrepareRestart(() => { FinishWriting(); Profiles.Keep(Settings); Store.Save(Settings); })) ExitApplication();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _ruleTimer?.Stop();
        Exiting = true;
        DisposeNoticePipe();
        if (Plugins is not null)
        {
            Plugins.Changed -= PluginContributionsChanged;
            // Emergency/session shutdown cannot pump the dispatcher. The ordinary exit awaits cleanup.
            _ = Plugins.DisposeAsync();
        }
        Lifetime.Cancel();
        _shellUpdateTimer?.Stop();
        _daylight?.Stop();
        _trim?.Stop();
        UpdateCollectionLatency();
        DisplayPower.Uninstall();
        StopBackgroundUpdates();
        if (_save.IsEnabled) FlushSettings();
        FinishWriting();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= ShellDisplaysChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemThemeChanged;
        DisposeHotkeys();
        DropHelper?.Dispose();DropHelper=null;
        _tray?.Dispose();
        _listener?.Unregister(null);
        _settingsEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    private async Task ClosePluginShellAsync()
    {
        Exiting = true;
        Lifetime.Cancel();
        foreach (var panel in _registeredPanels.Values) panel.Close();
        _manager?.Close();
        _settingsWindow?.Close();
        await _pluginOperations.WaitAsync();
        try
        {
            if (Plugins is not null) await Plugins.DisposeAsync();
            FlushSettings();
            await _writing;
        }
        finally
        {
            _pluginOperations.Release();
            Shutdown();
        }
    }
}
