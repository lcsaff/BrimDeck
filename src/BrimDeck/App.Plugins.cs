using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using JsonValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck;

public partial class App
{
    internal PluginRuntime? Plugins { get; private set; }
    internal IReadOnlyDictionary<string, string> PackageErrors { get; private set; } = new Dictionary<string, string>();
    private Dictionary<string, Guid> _activeContributions = new(StringComparer.Ordinal);
    private PluginManagerWindow? _manager;
    private SettingsWindow? _settingsWindow;
    private RegisteredPanelWindow? _trayAnchor;
    private System.Windows.Threading.DispatcherTimer? _shellUpdateTimer;
    private readonly Dictionary<string, RegisteredPanelWindow> _registeredPanels = [];
    private readonly Dictionary<string, JsonNode?> _shownPrompts = [];
    private static readonly string DesktopVersion =
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? ApplicationVersion.Current;

    private async Task InitializePluginsAsync()
    {
        BindPackagePreferences(Settings);
        var packages = InitializePackageStore();
        Plugins = new PluginRuntime(ApplicationVersion.Parse(DesktopVersion),
            new DesktopPluginSettings(this), new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher), AttachDesktopPlugin);
        await Plugins.LoadAsync(packages.Plugins, Settings.DisabledPlugins.ToHashSet(StringComparer.Ordinal));
        _activeContributions = ActiveRegistrations();
        Plugins.Changed += PluginContributionsChanged;
        Step(BindThemeResources);
    }

    private Dictionary<string, Guid> ActiveRegistrations() =>
        Plugins!.Contributions.ToDictionary(item => item.Contribution.Id, item => item.Activation, StringComparer.Ordinal);

    internal bool HasContribution(string id) => _activeContributions.ContainsKey(id);

    private void PluginContributionsChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(PluginContributionsChanged); return; }
        if (Exiting || Plugins is null) return;
        var current = ActiveRegistrations();
        bool structureChanged = current.Count != _activeContributions.Count
            || current.Any(item => _activeContributions.GetValueOrDefault(item.Key) != item.Value);
        _activeContributions = current;
        if (structureChanged)
        {
            Step(BindThemeResources);
            NotifyDesktopPlugins(DesktopChange.Packages);
            Step(ApplyHotkeys);
        }
        _manager?.Refresh(structureChanged);
        _settingsWindow?.Refresh(structureChanged);
        foreach (var panel in _registeredPanels.Values)
            if (structureChanged) panel.RefreshContributions(); else panel.RefreshPublishedViews();
        PublishPrompts();
    }

    private readonly HashSet<string> _attachedPackages = new(StringComparer.Ordinal);

    private void AttachDesktopPlugin(IPluginContext context, IOfficialPlugin instance)
    {
        if (instance is IDesktopSettingsValidator validator)
        {
            validator.Validate(Settings);
            _profileSettings.Clear();
        }
        if (instance is not IDesktopBinding plugin) return;
        var desktop = new DesktopPlatform(this, context, _attachedPackages.Contains(context.PluginId));
        context.Own(context.Lifetime.Register(() =>
        {
            if (Dispatcher.CheckAccess()) desktop.Withdraw(null);
            else Dispatcher.InvokeAsync(() => desktop.Withdraw(null));
        }));
        plugin.Attach(desktop);
        if (instance is IPluginBackupCollections backup) ReplayPluginCollections(context.PluginId, backup);
        _attachedPackages.Add(context.PluginId);
    }

    private void ValidateActivePackageSettings(DeckSettings settings)
    {
        if (Plugins is not { } runtime) return;
        foreach (var validator in runtime.GetProviders<IDesktopSettingsValidator>()) validator.Validate(settings);
    }

    private void BindPackagePreferences(DeckSettings settings)
    {
        settings.PackageValidation = ValidateActivePackageSettings;
        settings.ActiveThemePreferences = () => Plugins?.GetProviders<IThemePreferencesProvider>()
            .Select(provider => provider.ThemePreferences) ?? [];
    }

    private void NotifyDesktopPlugins(DesktopChange change)
    {
        if (Plugins is not { } runtime) return;
        foreach (var plugin in runtime.GetProviders<IDesktopBinding>())
        {
            try { plugin.Changed(change); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                LogDesktopFailure(error);
                Dispatcher.InvokeAsync(async () => { if (!Exiting) await runtime.FailProviderAsync(plugin, error); });
            }
        }
    }

    private void PublishPrompts()
    {
        foreach (var stale in _shownPrompts.Keys.Except(_activeContributions.Keys).ToArray())
        {
            WithdrawShellPrompt(stale, null);
            _shownPrompts.Remove(stale);
        }
        foreach (var item in Plugins!.Contributions.Where(c => c.Contribution.Kind == ContributionKind.Prompt))
        {
            var contribution = item.Contribution;
            if (JsonNode.DeepEquals(_shownPrompts.GetValueOrDefault(contribution.Id), contribution.State)) continue;
            _shownPrompts[contribution.Id] = contribution.State?.DeepClone();
            if (contribution.State is not JsonObject body || body["text"] is not JsonValue value || !value.TryGetValue<string>(out var text))
            {
                WithdrawShellPrompt(contribution.Id, null);
                continue;
            }
            var title = body["title"] is JsonValue name && name.TryGetValue<string>(out var caption) ? caption : RegistrationViews.Title(item);
            var prompt = new DesktopPrompt(contribution.Id, title, text);
            if (Plugins.GetProvider<IDesktopPromptReceiver>() is { } receiver) receiver.ReceivePrompt(item.PluginId, prompt);
            else PresentShellPrompt(contribution.Id, prompt);
        }
    }

    private void PresentShellPrompt(object owner, DesktopPrompt prompt, CancellationToken lifetime = default)
    {
        if (Exiting || lifetime.IsCancellationRequested) return;
        foreach (var panel in _registeredPanels.Values.Where(panel => panel.IsVisible && prompt.VisibleOn?.Invoke(panel.Settings) != false))
            panel.ShowPrompt(owner, prompt, lifetime);
    }

    private void WithdrawShellPrompt(object owner, string? key)
    {
        foreach (var panel in _registeredPanels.Values) panel.WithdrawPrompt(owner, key);
    }

    private IReadOnlyList<(string Header, Action Click)> PluginTrayCommands() =>
        [.. Plugins!.Contributions.Where(entry => entry.Contribution.Kind == ContributionKind.TrayCommand &&
                Plugins.GetProvider<IDesktopCommandState>(entry.Contribution.Id, entry.Activation)?.CanExecute(entry.Contribution.Id) != false)
            .Select(entry => (Plugins.GetProvider<IDesktopCommandState>(entry.Contribution.Id, entry.Activation)?.Label(entry.Contribution.Id)
                ?? RegistrationViews.Title(entry), (Action)(() => _ = Plugins.ExecuteAsync(entry.Contribution.Id, activation: entry.Activation))))];

    private Dictionary<string, string>? _themeResources;

    private void BindThemeResources()
    {
        var resources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in Plugins!.Contributions.Where(c => c.Contribution.Kind == ContributionKind.Theme))
        {
            if (entry.Contribution.State is JsonObject body
                && body["id"] is JsonValue idNode && idNode.TryGetValue<string>(out var id)
                && body["json"] is JsonValue fileNode && fileNode.TryGetValue<string>(out var json))
                resources.TryAdd(id, json);
        }
        if (_themeResources is not null && resources.Count == _themeResources.Count
            && resources.All(pair => _themeResources.GetValueOrDefault(pair.Key) == pair.Value)) return;
        _themeResources = resources;
        PanelThemes.UseContributions(resources);
        if (_registeredPanels.Count != 0) ApplyPanelTheme(reload: true);
    }

    private void StartPluginShell(string[] arguments)
    {
        ReturnFromRule(); Profiles.Keep(Settings);
        UseLanguage(); UseFont(); PanelTheme.Use(Settings);
        Step(() => DisplayPower.Install(Dispatcher));
        Step(ArrangePluginShell);
        Step(ScheduleDaylight);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        Step(ApplyProfileRules);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += ShellDisplaysChanged;
        Step(InitializeHotkeys);
        Step(StartBackgroundUpdates);
        _shellUpdateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _shellUpdateTimer.Tick += (_, _) => CheckUpdatesIfDue();
        _shellUpdateTimer.Start();
        if (Updates.RestartFailed) OpenUpdateSettings();
        else if (_activeContributions.Count == 0 || arguments.Contains("--settings")) OpenSettings();
    }

    private void ShellDisplaysChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(() => { if (!Exiting) ArrangePluginShell(); });

    private void ArrangePluginShell()
    {
        Displays = Native.Displays.Current();
        var plan = DisplayLayout.Arrange(Settings.Display, Settings.DisplayMonitors, HoldingRule, Displays.Select(d => (d.Id, d.Primary)).ToList());
        RuleHidesAll = plan.Hidden;
        var chosen = plan.Others.Prepend(plan.Main).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _registeredPanels.Keys.Except(chosen).ToArray())
        {
            _registeredPanels[id].Close();
            _registeredPanels.Remove(id);
        }
        foreach (var display in Displays.Where(d => chosen.Contains(d.Id)))
        {
            if (_registeredPanels.TryGetValue(display.Id, out var window)) window.Configure(display, plan.ProfileOf(display.Id));
            else
            {
                window = new RegisteredPanelWindow(this, display, plan.ProfileOf(display.Id));
                _registeredPanels[display.Id] = window;
            }
            window.SetSuppressed(RuleHidesAll || UserHidden);
        }
        var main = _registeredPanels.GetValueOrDefault(plan.Main);
        var anchor = Settings.ShowTrayIcon ? main : null;
        if (!ReferenceEquals(_trayAnchor, anchor))
        {
            if (anchor is not null) new System.Windows.Interop.WindowInteropHelper(anchor).EnsureHandle();
            var tray = anchor is null ? null : new TrayIcon(anchor, OpenSettings, ExitApplication, ToggleHidden, () => UserHidden,
                ToggleClickThrough, () => Settings.ClickThrough, () => Settings.Profiles.Count < 2 ? [] :
                    Settings.Profiles.Select(profile => (Profiles.Name(profile), profile.Id == Settings.CurrentProfile,
                        (Action)(() => SelectManagedProfile(profile.Id)))).ToArray())
            {
                PluginEntries = PluginTrayCommands
            };
            _tray?.Dispose();
            _tray = tray;
            _trayAnchor = anchor;
        }
        NotifyDesktopPlugins(DesktopChange.Displays);
        if (main is null) OpenSettings();
        else MainWindow = main;
    }

    internal void ShowPluginManager()
    {
        if (_manager is null)
        {
            _manager = new PluginManagerWindow(this);
            _manager.Closed += (_, _) => { _manager = null; RequestTrim(); };
            _manager.Show();
            if (Store.LoadWarning is { } warning) _manager.SaveStatus(warning, true);
        }
        if (_manager.WindowState == WindowState.Minimized) _manager.WindowState = WindowState.Normal;
        _manager.Activate();
    }

    internal void RememberShellPage(Guid profile, string id)
    {
        var settings = SettingsFor(profile);
        ContributionIds.SyncLegacyChoice(settings, nameof(settings.LastPage), id);
        settings.ContributionLayout[nameof(Settings.LastPage)] = id;
        if (profile != Settings.CurrentProfile) Settings = Profiles.Store(Settings, profile, settings);
        QueueSave();
    }

    internal void ShowPluginSettings(string contributionId, string? controlName = null)
    {
        var core = contributionId switch
        {
            "legacy:0" => "settings.general", "legacy:1" => "settings.appearance", "legacy:2" => "settings.expanded",
            "legacy:7" => "settings.about", "legacy:8" => "settings.theme", "legacy:11" => "settings.hotkeys",
            "legacy:16" => "settings.profiles",
            "settings.general" or "settings.appearance" or "settings.expanded" or "settings.about" or
                "settings.theme" or "settings.hotkeys" or "settings.profiles" => contributionId,
            _ => null
        };
        if (core is not null)
        {
            OpenSettings();
            _settingsWindow?.OpenSettingsRoute(core, controlName);
            return;
        }
        if (SettingsWindow.TryResolveRegisteredSettingsRoute(this, contributionId, out var route, out var placedControl))
        {
            OpenSettings();
            if (_settingsWindow?.OpenSettingsRoute(route, controlName ?? placedControl) == true) return;
        }
        var id = OfficialCatalog.Values.Select(entry => entry.Plugin?.SettingsAliases?.GetValueOrDefault(contributionId))
            .FirstOrDefault(alias => alias is not null) ?? contributionId;
        if (Plugins?.Contributions.Any(item => item.Contribution.Id == id && item.Contribution.Kind == ContributionKind.Settings) == true)
        {
            OpenSettings();
            if (_settingsWindow?.OpenSettingsRoute(id, controlName) == true) return;
        }
        ShowPluginManager();
        _manager?.RevealPackage(contributionId);
    }

    internal void SelectManagedProfile(Guid id)
    {
        if (Settings.CurrentProfile == id || Profiles.Find(Settings, id) is null) return;
        ChooseProfile(id);
        _manager?.Refresh(true);
    }

    internal Task SetPluginEnabled(string id, bool enabled) => ManagePackageAsync(id, async () =>
    {
        bool previous = Settings.IsPluginEnabled(id);
        Settings.SetPluginEnabled(id, enabled);
        try { await PersistSettingsAsync(); }
        catch
        {
            Settings.SetPluginEnabled(id, previous);
            throw;
        }
        await Plugins!.SetEnabledAsync(id, enabled);
    });

    private sealed class DesktopPluginSettings(App app) : IPluginSettingsStore
    {
        public JsonNode? Read(string pluginId, string? profileId) => app.Dispatcher.Invoke(() =>
            PluginSettings.Read(app.Settings, pluginId, profileId is null ? null : Guid.Parse(profileId)));

        public void Write(string pluginId, string? profileId, JsonNode? value)
        {
            if (value is not null and not JsonObject) throw new ArgumentException("Plugin settings must be an object.");
            app.Dispatcher.Invoke(() =>
            {
                var settings = app.Settings.Copy();
                PluginSettings.Write(settings, pluginId, profileId is null ? null : Guid.Parse(profileId), (JsonObject?)value ?? new());
                if (app._registeredPanels.Count != 0) app.UpdateSettings(settings);
                else
                {
                    app.Settings = settings;
                    app.NotifyDesktopPlugins(DesktopChange.Settings);
                    app._profileSettings.Clear();
                    app.FlushSettings();
                    foreach (var panel in app._registeredPanels.Values) panel.Refresh();
                }
            });
        }
    }
}
