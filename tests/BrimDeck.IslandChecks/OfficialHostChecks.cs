using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using BrimDeck.DesktopContracts;

internal static partial class OfficialHostChecks
{
    // Each invocation starts a real WPF application with a fresh data directory and its own instance mutex.
    // Pass the desktop build output to exercise the exact catalog embedded in BrimDeck.dll.
    internal static int Run(string mode, string builtHost)
    {
        var temp = Directory.CreateTempSubdirectory("BrimDeck-official-");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            string install = Path.Combine(temp.FullName, "install"), data = Path.Combine(temp.FullName, "data");
            Directory.CreateDirectory(install);
            int count = 0;
            void Check(string label, bool result)
            {
                if (!result) throw new InvalidOperationException(label);
                Console.WriteLine("PASS: " + label); count++;
            }
            if (mode is not ("empty" or "hot-plug"))
            {
                string plugins = Path.Combine(builtHost, "plugins");
                foreach (var source in Directory.EnumerateFiles(plugins, "*", SearchOption.AllDirectories))
                {
                    var destination = Path.Combine(install, "plugins", Path.GetRelativePath(plugins, source));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(source, destination);
                }
            }
            var baseline = Path.Combine(FindRepository(), "docs", "plans", "official-plugins", "fixtures", "settings.json");
            Directory.CreateDirectory(data);
            File.Copy(baseline, Path.Combine(data, "settings.json"));
            var store = new SettingsStore(data, "1.4.0-alpha.2");
            var released = File.ReadAllLines(Path.Combine(FindRepository(), "plugins", "official.txt"))
                .Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
            // Default startup receives the untouched legacy bytes.
            var raw = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(baseline))!;
            var side = Guid.Parse((string)raw["DisplayMonitors"]![1]!["Profile"]!);
            if (mode is not ("empty" or "default" or "hot-plug"))
            {
                var selection = store.Load();
                foreach (var id in released) selection.SetPluginEnabled(id, id == "brimdeck." + mode || mode == "sync" && id == "brimdeck.shelf"
                    || mode == "compact-quota" && id == "brimdeck.usage");
                if (mode == "compact-quota") SeedCompactQuota(selection, data);
                if (mode is "usage" or "cycle")
                {
                    foreach (var source in selection.Apps) source.Enabled = false;
                    selection.UsageAutoSync = false;
                    selection.ClipboardRecord = false;
                }
                if (mode == "agent") selection.NotchNotices = selection.CapsuleNotices = selection.NoticeStripAgents = true;
                if (mode is "shelf" or "sync")
                {
                    selection.ClipboardRecord = false;
                    selection.ClipboardKeepHistory = true;
                    selection.LanClipboardSync = selection.WeTypeClipboardSync = selection.DoubaoClipboardSync = false;
                    selection.ClipboardPage = true;
                }
                if (mode == "usage") selection.RefreshHotkey = "Ctrl+Alt+Shift+F24";
                if (mode == "notices") selection.NoticeHotkey = "Ctrl+Alt+Shift+F23";
                if (mode == "themes") selection.PanelTheme = "dracula";
                if (mode == "mail")
                    selection.MailAccounts.Add(new BrimDeck.Core.Mail.MailAccount { Address = "mail@example.invalid", Host = "localhost", Provider = "imap" });
                store.Save(selection);
            }
            var app = new App(data, install, Guid.NewGuid().ToString("N")) { Offline = true };
            app.InitializeComponent();
            using var stop = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
            Exception? failure = null;
            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var runtime = app.Plugins!;
                    IShelfWorkspace? ActiveShelf() => runtime.GetProvider<IShelfDesktop>()?.Workspace;
                    IClipboardSyncSessions? Sync() => runtime.GetProvider<IClipboardSyncDesktop>()?.Sessions;
                    if (mode == "default")
                    {
                        Check("default installation starts the registered panel without constructing a legacy window",
                            app.MainWindow is RegisteredPanelWindow &&
                            typeof(App).Assembly.GetType("BrimDeck.MainWindow") is null);
                        bool ready = released.SetEquals(runtime.Plugins.Select(p => p.Id)) && runtime.Plugins.All(p => p.Status == PluginStatus.Active) && app.PackageErrors.Count == 0;
                        if (!ready) Console.Error.WriteLine(string.Join(Environment.NewLine, released.Except(runtime.Plugins.Select(p => p.Id)).Select(id => "Missing " + id)
                            .Concat(runtime.Plugins.Where(p => p.Status != PluginStatus.Active).Select(p => p.Id + " " + p.Status + " " + p.Error))
                            .Concat(app.PackageErrors.Select(p => p.Key + " " + p.Value))));
                        Check("default installation activates the released package set", ready);
                        var contributions = runtime.Contributions.Select(c => c.Contribution.Id).ToHashSet();
                        Check("all eight original pages and eleven compact parts are registered",
                            ContributionIds.Pages.Values.All(contributions.Contains) && ContributionIds.Parts.Values.All(contributions.Contains));
                        Check("first startup preserves the original configuration", Directory.GetFiles(data, "settings.before-plugins-*.json")
                            .Any(path => File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(baseline))));
                        var deck = (RegisteredPanelWindow)app.MainWindow;
                        app.OpenPageFromHotkey(0);
                        Check("first position opens Weather in Desk", deck.SelectedPageId == ContributionIds.Pages[DeckPage.Weather]);
                        app.OpenPageFromHotkey(0);
                        Check("repeating the same position collapses the panel", !deck.Expanded);
                        await app.SetPluginEnabled("brimdeck.weather", false);
                        app.OpenPageFromHotkey(0);
                        Check("position skips a disabled plugin", deck.SelectedPageId == deck.VisiblePageIds.First());
                        app.OpenPageFromHotkey(0);
                        app.SelectManagedProfile(side);
                        app.OpenPageFromHotkey(0);
                        Check("the same position opens Music in Side", deck.SelectedPageId == ContributionIds.Pages[DeckPage.Music]);
                        await app.SetPluginEnabled("brimdeck.sync", false);
                        int shelfIndex = deck.VisiblePageIds.ToList().IndexOf("brimdeck.shelf.page");
                        app.OpenPageFromHotkey(shelfIndex);
                        var localFile = Path.Combine(data, "local-only.txt");
                        File.WriteAllText(localFile, "fixture");
                        ActiveShelf()!.AddFiles([localFile], null); deck.UpdateLayout();
                        Check("the original clipboard page can open and receive files with sync disabled", Sync() == null &&
                            shelfIndex >= 0 && deck.SelectedPageId == ContributionIds.Pages[DeckPage.Clipboard] && ActiveShelf()!.Data.Files.Any(f => f.Path == localFile));
                        await app.SetPluginEnabled("brimdeck.shelf", false);
                        app.OpenPageFromHotkey(0);
                        Check("the original panel can navigate after its active clipboard page is removed",
                            ActiveShelf() == null && !deck.VisiblePageIds.Contains("brimdeck.shelf.page") && deck.SelectedPageId != ContributionIds.Pages[DeckPage.Clipboard]);
                        app.ExitApplication();
                        return;
                    }
                    Check("inactive packages do not start their business services",
                        (mode is "usage" or "compact-quota" || runtime.GetPackageProvider<IOfficialPlugin>("brimdeck.usage") is null) && (mode == "devices" || runtime.GetProvider<IDevicesDesktop>() is null)
                        && (mode == "monitor" || runtime.GetProvider<IMonitorDesktop>() is null) && (mode is "shelf" or "sync" || ActiveShelf() is null));
                    var panel = app.Windows.OfType<RegisteredPanelWindow>().Single();
                    Check("the panel is visible", panel.IsVisible);
                    if (mode is "empty" or "hot-plug") Check("missing official packages are diagnosed", runtime.Plugins.Count == 0 && app.PackageErrors.Count > 0);
                    else
                    {
                        if (app.PackageErrors.Count != 0)
                            throw new InvalidOperationException(string.Join(Environment.NewLine, app.PackageErrors.Select(e => $"{e.Key}: {e.Value}")));
                        Check("all released packages verified", released.SetEquals(runtime.Plugins.Select(p => p.Id)));
                    }
                    if (mode == "hot-plug")
                    {
                        using var process = System.Diagnostics.Process.GetCurrentProcess();
                        var processStart = process.StartTime;
                        var release = Environment.GetEnvironmentVariable("BRIMDECK_TEST_PLUGIN_ZIPS");
                        string Archive(string id)
                        {
                            if (!string.IsNullOrEmpty(release))
                                return Directory.GetFiles(release, id + "-*.zip").Single();
                            var file = Path.Combine(temp.FullName, id + ".zip");
                            if (!File.Exists(file))
                                System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(builtHost, "plugins", id), file);
                            return file;
                        }
                        Console.WriteLine($"Empty WPF host PID {process.Id}, started {processStart:O}");
                        var selection = app.Settings.Copy();
                        selection.ClipboardRecord = false;
                        selection.UsageAutoSync = false;
                        foreach (var entry in selection.Apps) entry.Enabled = false;
                        selection.LanClipboardSync = selection.WeTypeClipboardSync = selection.DoubaoClipboardSync = false;
                        selection.Maximized = selection.Borderless = selection.Exclusive = selection.Occupied = WindowBehavior.Normal;
                        selection.BackgroundWindows = false;
                        app.UpdateSettings(selection);
                        const string shelfId = "brimdeck.shelf", syncId = "brimdeck.sync";
                        await app.InstallPluginPackageAsync(syncId, Archive(syncId));
                        Check("missing required package appears in the newly installed entry", runtime.Plugins.Single().Error?.Contains(shelfId) == true);
                        await app.InstallPluginPackageAsync(shelfId, Archive(shelfId));
                        Check("installing the required package starts both in the existing window", app.Windows.OfType<RegisteredPanelWindow>().Single() == panel &&
                            runtime.Plugins.All(plugin => plugin.Status == PluginStatus.Active) && Sync() != null);
                        app.ShowPluginSettings("legacy:13");
                        var settingsWindow = app.Windows.OfType<SettingsWindow>().Single();
                        settingsWindow.UpdateLayout();
                        var shelfForm = Descendants(settingsWindow).OfType<FrameworkElement>().Single(group => group is not Button &&
                            System.Windows.Automation.AutomationProperties.GetAutomationId(group) == shelfId + ".settings");
                        var openEditor = shelfForm;
                        Check("legacy links resolve to the active plugin settings", openEditor is StackPanel);
                        panel.OpenPageAt(0);
                        panel.UpdateLayout();
                        var search = Descendants(panel).OfType<TextBox>().Single();
                        search.Text = "fixture search";
                        await app.InstallPluginPackageAsync("brimdeck.clock", Archive("brimdeck.clock"));
                        settingsWindow.UpdateLayout();
                        Check("installing an unrelated package preserves the open settings editor", Descendants(settingsWindow).Contains(openEditor));
                        panel.UpdateLayout();
                        Check("installing an unrelated package preserves the open page and search text",
                            Descendants(panel).OfType<TextBox>().Contains(search) && search.Text == "fixture search");
                        await app.RemovePluginPackageAsync("brimdeck.clock", clearData: false);
                        Check("the manager can identify which plugin must stop first", runtime.AffectedDependents(shelfId).SequenceEqual([syncId]));
                        var workspace = ActiveShelf() ?? throw new InvalidOperationException("Shelf workspace did not start.");
                        var phrase = Shelf.AddPhrase(workspace.Data, "package cycle fixture", DateTimeOffset.Now);
                        workspace.Edited();
                        var peer = new BrimDeck.Core.ClipboardSync.LanClipboardPeer("192.0.2.1", 52349, new byte[32], new byte[32], null);
                        var sync = Sync() ?? throw new InvalidOperationException("Sync workspace did not start.");
                        sync.SetLanPeer(peer);
                        var syncFile = Path.Combine(sync.Folder, "accounts.dat");
                        var saved = File.ReadAllBytes(syncFile);
                        await app.RemovePluginPackageAsync(shelfId, clearData: false);
                        Check("uninstall closes the settings form and withdraws sync without clearing its selection", Sync() == null &&
                            runtime.Plugins.Single().Enabled && !Descendants(settingsWindow).Contains(openEditor) &&
                            !Descendants(settingsWindow).OfType<FrameworkElement>().Any(group =>
                                System.Windows.Automation.AutomationProperties.GetAutomationId(group) is "brimdeck.shelf.settings" or "brimdeck.sync.settings"));
                        Check("uninstall leaves the pairing bytes in place", File.ReadAllBytes(syncFile).SequenceEqual(saved));
                        await app.InstallPluginPackageAsync(shelfId, Archive(shelfId));
                        Check("reinstall restores shelf data and the enabled sync session", Sync() != null &&
                            ActiveShelf()!.Data.Clips.Any(item => item.Id == phrase.Id));
                        await app.SetPluginEnabled(syncId, false);
                        await app.RemovePluginPackageAsync(shelfId, clearData: true);
                        await app.InstallPluginPackageAsync(shelfId, Archive(shelfId));
                        Check("clear data removes only shelf data and preserves the disabled sync choice", Sync() == null &&
                            ActiveShelf()!.Data.Clips.All(item => item.Id != phrase.Id) && File.ReadAllBytes(syncFile).SequenceEqual(saved));
                        await app.RemovePluginPackageAsync(shelfId, clearData: false);
                        await app.RemovePluginPackageAsync(syncId, clearData: false);
                        foreach (var id in released.Except([shelfId, syncId]).Order())
                        {
                            await app.InstallPluginPackageAsync(id, Archive(id));
                            Check($"{id} installs and activates", runtime.Plugins.Single(p => p.Id == id).Status == PluginStatus.Active);
                            var owned = runtime.Contributions.Where(item => item.PluginId == id).ToArray();
                            if (owned.FirstOrDefault(item => item.Contribution.Kind == BrimDeck.PluginContracts.ContributionKind.Settings) is { } preferences)
                                app.ShowPluginSettings(preferences.Contribution.Id);
                            await app.SetPluginEnabled(id, false);
                            Check($"{id} withdraws all contributions when disabled", runtime.Contributions.All(item => item.PluginId != id));
                            await app.RemovePluginPackageAsync(id, clearData: false);
                            await app.InstallPluginPackageAsync(id, Archive(id));
                            Check($"{id} retains the disabled selection on reinstall", runtime.Plugins.Single(p => p.Id == id).Status == PluginStatus.Disabled);
                            await app.SetPluginEnabled(id, true);
                            Check($"{id} starts a fresh activation", runtime.Contributions.Any(item => item.PluginId == id &&
                                owned.All(previous => previous.Activation != item.Activation)));
                            await app.RemovePluginPackageAsync(id, clearData: false);
                        }
                        panel.OpenPageAt(0);
                        Check("zero-plugin cycle preserved process and panel identity", runtime.Plugins.Count == 0 &&
                            app.Windows.OfType<RegisteredPanelWindow>().Single() == panel &&
                            Environment.ProcessId == process.Id && process.StartTime == processStart);
                        foreach (var id in released.Order())
                        {
                            await app.InstallPluginPackageAsync(id, Archive(id));
                            await app.SetPluginEnabled(id, true);
                        }
                        var failed = runtime.Plugins.Where(plugin => plugin.Status != PluginStatus.Active).Select(plugin => $"{plugin.Id}: {plugin.Error}");
                        Check("all standalone ZIPs run together in the original host: " + string.Join(", ", failed),
                            runtime.Plugins.Count == released.Count && runtime.Plugins.All(plugin => plugin.Status == PluginStatus.Active) &&
                            process.Id == Environment.ProcessId && app.Windows.OfType<RegisteredPanelWindow>().Single() == panel);
                        Check("the complete installation registers eight original pages and eleven compact views",
                            runtime.Contributions.Count(c => c.Contribution.Kind == BrimDeck.PluginContracts.ContributionKind.Page) == 8 &&
                            runtime.Contributions.Count(c => c.Contribution.Kind == BrimDeck.PluginContracts.ContributionKind.Compact) == 11);
                    }
                    if (mode is "shelf" or "sync")
                    {
                        var workspace = (object?)ActiveShelf() as IShelfWorkspace;
                        Check("the installed shelf owns its workspace without recording when switched off", workspace != null && !workspace.Watching);
                        var file = Path.Combine(data, "drop-fixture.txt");
                        File.WriteAllText(file, "test drop");
                        workspace!.AddFiles([file], null);
                        var phrase = Shelf.AddPhrase(workspace.Data, "isolated fixture phrase", DateTimeOffset.Now);
                        workspace.Edited();
                        Check("a file and an editable phrase survive with local recording disabled",
                            workspace.Data.Files.Single().Path == file && workspace.ClipData(phrase).GetText() == phrase.Text);
                        panel.OpenPageAt(0); panel.UpdateLayout();
                        Check("the installed shelf supplies its editable page",
                            panel.Expanded && Descendants(panel).OfType<Button>().Any(b => Equals(b.Content, Loc.T("编辑", "Edit"))));
                        if (mode == "sync")
                        {
                            var session = (object?)Sync() as IClipboardSyncSessions;
                            Check("sync binds to the installed shelf with no account required", session != null && session.LanPeer == null);
                            var peer = new BrimDeck.Core.ClipboardSync.LanClipboardPeer("192.0.2.1", 52349,
                                System.Security.Cryptography.RandomNumberGenerator.GetBytes(32), System.Security.Cryptography.RandomNumberGenerator.GetBytes(32), null) { DeviceName = "Offline fixture" };
                            await SyncPackageChecks.Listener(session!.GetType().Assembly, timeout.Token);
                            Check("the packaged sync listener starts and stops with its private runtime", true);
                            session!.SetLanPeer(peer);
                            var fileName = Path.Combine(session.Folder, "accounts.dat");
                            var bytes = File.ReadAllBytes(fileName);
                            await app.SetPluginEnabled("brimdeck.shelf", false);
                            var state = runtime.Plugins.Single(p => p.Id == "brimdeck.sync");
                            Check("removing the dependency explains and stops sync",
                                Sync() == null && state.Status == PluginStatus.Unavailable && state.Error?.Contains("brimdeck.shelf") == true);
                            await app.SetPluginEnabled("brimdeck.shelf", true);
                            var restored = (object?)Sync() as IClipboardSyncSessions;
                            Check("reactivation restores the encrypted trusted-device record intact",
                                restored?.LanPeer?.Key.SequenceEqual(peer.Key) == true && File.ReadAllBytes(fileName).SequenceEqual(bytes));
                        }
                        else
                        {
                            await app.SetPluginEnabled("brimdeck.shelf", false);
                            Check("disabling the shelf removes its page and workspace", ActiveShelf() == null && !app.HasContribution("brimdeck.shelf.page"));
                            await app.SetPluginEnabled("brimdeck.shelf", true);
                        }
                        Check("the new activation reopens the retained clipboard and file list",
                            (object?)ActiveShelf() is IShelfWorkspace next && !ReferenceEquals(next, workspace) &&
                            next.Data.Clips.Any(c => c.Id == phrase.Id) && next.Data.Files.Single().Path == file);
                    }
                    if (mode == "monitor")
                    {
                        var provider = runtime.GetProvider<IMonitorDesktop>("brimdeck.monitor.sample")!;
                        panel.OpenPageAt(0);
                        panel.UpdateLayout();
                        Check("the package renders its original monitor controls", Descendants(panel).Any(v => v.GetType().Name == "MonitorView" && v.GetType().Assembly.GetName().Name == "BrimDeck.Monitor"));
                        var sampler = provider.Sampler;
                        var actual = provider.VisibleViews;
                        runtime.SetViewVisible("brimdeck.monitor.page", "additional-test-view", app.Settings.CurrentProfile.ToString(), true);
                        Check("the monitor page and a second requester share one native sampler",
                            actual > 0 && provider.VisibleViews == actual + 1 && provider.SamplersCreated == 1);
                        for (int i = 0; i < 200 && sampler.Latest == null; ++i) await Task.Delay(20);
                        Check("the installed monitor package delivers a Windows snapshot", sampler.Latest != null);
                        await app.SetPluginEnabled("brimdeck.monitor", false);
                        Check("disabling the installed monitor stops its sampler and withdraws the page",
                            sampler.Resting && provider.VisibleViews == 0 && !app.HasContribution("brimdeck.monitor.page"));
                        await app.SetPluginEnabled("brimdeck.monitor", true);
                        Check("the monitor can be re-enabled", !ReferenceEquals(provider, runtime.GetProvider<IMonitorDesktop>("brimdeck.monitor.sample")));
                    }
                    if (mode == "devices")
                    {
                        var provider = runtime.GetProvider<IDevicesDesktop>("brimdeck.devices.sample")!;
                        panel.OpenPageAt(0);
                        panel.UpdateLayout();
                        Check("the package renders its original devices controls", Descendants(panel).Any(v => v.GetType().Name == "DevicesView" && v.GetType().Assembly.GetName().Name == "BrimDeck.Devices"));
                        var collector = provider.Batteries;
                        var actual = provider.VisibleViews;
                        runtime.SetViewVisible("brimdeck.devices.compact", "additional-test-view", app.Settings.CurrentProfile.ToString(), true);
                        Check("the installed devices page and a second requester share one protocol collector",
                            actual > 0 && provider.VisibleViews == actual + 1 && provider.CollectorsCreated == 1 && collector.Demand == BrimDeck.Native.DeviceDemand.Watch);
                        await app.SetPluginEnabled("brimdeck.devices", false);
                        Check("disabling devices releases the protocols and withdraws the page",
                            collector.Demand == BrimDeck.Native.DeviceDemand.None && provider.VisibleViews == 0 && !app.HasContribution("brimdeck.devices.page"));
                        await app.SetPluginEnabled("brimdeck.devices", true);
                        Check("the device collector can be re-enabled", !ReferenceEquals(provider, runtime.GetProvider<IDevicesDesktop>("brimdeck.devices.sample")));
                    }
                    if (mode == "rules")
                    {
                        var previous = app.Settings.CurrentProfile;
                        var options = app.Settings.Copy();
                        options.ProfileRules = [new ProfileRule { Name = Path.GetFileName(Environment.ProcessPath)!,
                            Trigger = ProfileTrigger.Running, Profile = side, ClickThrough = true,
                            Displays = [new ProfileRuleDisplay { Id = app.Displays.First(d => d.Primary).Id, Hidden = true }] }];
                        app.UpdateSettings(options);
                        for (int i = 0; i < 50 && app.Settings.CurrentProfile != side; i++) await Task.Delay(50);
                        Check("an active application rule switches the standalone window profile and hides its monitor",
                            app.Settings.CurrentProfile == side && app.RuleHidesAll && !panel.IsVisible && app.Settings.ClickThrough);
                        options = app.Settings.Copy();
                        options.ProfileRules.Clear();
                        app.UpdateSettings(options);
                        for (int i = 0; i < 50 && app.Settings.CurrentProfile == side; i++) await Task.Delay(50);
                        Check("ending the rule restores the previous profile, pointer policy and window",
                            app.Settings.CurrentProfile == previous && !app.RuleHidesAll && panel.IsVisible && !app.Settings.ClickThrough);
                    }
                    if (mode is "cycle" or "disabled")
                    {
                        if (mode == "cycle")
                        {
                            var ids = released.ToArray();
                            foreach (var id in ids) await app.SetPluginEnabled(id, true);
                            Check("all independent packages activate together", runtime.Plugins.Where(p => ids.Contains(p.Id))
                                .All(p => p.Status == PluginStatus.Active));
                            foreach (var id in ids.Reverse()) await app.SetPluginEnabled(id, false);
                        }
                        await Task.Delay(TimeSpan.FromSeconds(15), timeout.Token);
                        using var network = new HttpRequestCounter();
                        bool releasedResources = true;
                        for (int sample = 0; sample < 10; sample++)
                        {
                            await Task.Delay(1000, timeout.Token);
                            releasedResources &= runtime.Contributions.Count == 0 && !app.NoticePipeListening
                                && runtime.GetProvider<IMusicDesktop>() is null && runtime.GetProvider<IDevicesDesktop>() is null && runtime.GetProvider<IMonitorDesktop>() is null && ActiveShelf() is null
                                && runtime.GetPackageProvider<IOfficialPlugin>("brimdeck.usage") is null && runtime.GetProvider<IAgentDesktop>() is null && runtime.GetProvider<IAgendaDesktop>()?.Data is null && runtime.GetProvider<IMailDesktop>()?.Connections is null;
                        }
                        Check("all monitored services remain released during ten idle samples", releasedResources);
                        Check("no managed HTTP requests start in the idle window", network.Count == 0);
                    }
                    if (mode == "themes")
                    {
                        Check("all nine package resources appear alongside the two base themes",
                            PanelThemes.BuiltIns.Count == 11 && PanelTheme.Current.Id == "dracula");
                        app.ShowPluginSettings("legacy:8");
                        var themeWindow = app.Windows.OfType<SettingsWindow>().Single();
                        themeWindow.UpdateLayout();
                        Button ThemeButton(string id) => Descendants(themeWindow).OfType<Button>().Single(button =>
                            AutomationProperties.GetAutomationId(button) == id);
                        ThemeButton("theme.create").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        themeWindow.UpdateLayout();
                        string path = Directory.GetFiles(Path.Combine(data, "themes"), "*.json").Single();
                        var themeBefore = File.ReadAllText(path);
                        var editor = Descendants(themeWindow).OfType<StackPanel>().Single(item =>
                            AutomationProperties.GetAutomationId(item) == "brimdeck.themes.settings");
                        var name = Descendants(editor).OfType<TextBox>().First();
                        name.Text = "Unsaved draft";
                        ThemeButton("theme.cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check("creating a theme uses the current palette and cancel leaves its file intact",
                            File.ReadAllText(path) == themeBefore && PanelTheme.Current.Id == "dracula");
                        themeWindow.UpdateLayout();
                        ThemeButton("theme.edit." + Path.GetFileNameWithoutExtension(path)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        themeWindow.UpdateLayout();
                        Descendants(editor).OfType<TextBox>().First().Text = "Independent fixture theme";
                        Descendants(editor).OfType<TextBox>().Single(input => AutomationProperties.GetAutomationId(input) == "theme.effect.shadowBlur").Text = "23";
                        ThemeButton("theme.save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check("saving the theme editor updates the user file", PanelThemes.Parse(File.ReadAllText(path)).Name == "Independent fixture theme");
                        Check("the theme effect editor persists the numeric draft", PanelThemes.Parse(File.ReadAllText(path)).Effects?.ShadowBlur == 23);
                        await app.SetPluginEnabled("brimdeck.themes", false);
                        Check("removing themes immediately uses the base palette and preserves the choice",
                            PanelTheme.Current.Id == PanelThemes.Dark && PanelThemes.BuiltIns.Count == 2 && app.Settings.PanelTheme == "dracula");
                        await app.SetPluginEnabled("brimdeck.themes", true);
                        Check("enabling the same package restores the selected palette", PanelTheme.Current.Id == "dracula");
                    }
                    if (mode == "clock")
                    {
                        Check("clock registers a compact view without any page", app.HasContribution("brimdeck.clock.compact")
                            && runtime.Contributions.All(c => c.Contribution.Kind != BrimDeck.PluginContracts.ContributionKind.Page));
                        Check("horizontal panel renders the verified clock", Descendants(panel).Any(v => v.GetType().Assembly.GetName().Name == "BrimDeck.Clock"));
                        panel.OpenPageAt(0);
                        Check("an out-of-range page shortcut leaves the panel collapsed", !panel.Expanded);
                        await app.SetPluginEnabled("brimdeck.clock", false);
                        Check("disabling clock removes its visuals and contributions", !app.HasContribution("brimdeck.clock.compact")
                            && !Descendants(panel).Any(v => v.GetType().Assembly.GetName().Name == "BrimDeck.Clock"));
                        await app.SetPluginEnabled("brimdeck.clock", true);
                    }
                    if (mode == "notices")
                    {
                        var provider = runtime.GetProvider<INoticesDesktop>("brimdeck.notices.windows")!;
                        Check("the saved notices shortcut is registered", app.PluginHotkeyStatus("brimdeck.notices.open-key") == HotkeyStatus.Active);
                        var message = new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("acceptance"),
                            AppName = "Acceptance", InstanceKey = "acceptance-message", Title = "Official package check" };
                        var delivery = provider.Post(message);
                        Check("the independent notification package receives a message",
                            delivery.Notice != null && provider.Hub.Notices.Any(n => n.InstanceKey == message.InstanceKey));
                        panel.OpenPageAt(0);
                        Check("the notification page renders without the compatibility package", panel.Expanded
                            && Descendants(panel).OfType<TextBlock>().Any(text => text.Text.Contains(message.Title)));
                        var source = provider.WindowsSource;
                        await app.SetPluginEnabled("brimdeck.notices", false);
                        Check("disabling notices unregisters its shortcut", app.PluginHotkeyStatus("brimdeck.notices.open-key") == HotkeyStatus.Unset);
                        Check("stopping notifications releases its source and removes its last page",
                            source.State == NoticeSourceState.Off && !app.HasContribution("brimdeck.notices.page")
                            && Descendants(panel).OfType<TextBlock>().Any(text => text.Text == Loc.T("当前没有可用的展开页", "No expanded pages available")));
                        await app.SetPluginEnabled("brimdeck.notices", true);
                        Check("re-enabling notices restores its shortcut", app.PluginHotkeyStatus("brimdeck.notices.open-key") == HotkeyStatus.Active);
                        var restored = runtime.GetProvider<INoticesDesktop>("brimdeck.notices.windows")!;
                        for (int i = 0; i < 100 && !restored.Hub.Notices.Any(n => n.InstanceKey == message.InstanceKey); ++i) await Task.Delay(20);
                        Check("immediately disabling and reactivating preserves the accepted notice",
                            restored.Hub.Notices.Any(n => n.InstanceKey == message.InstanceKey));
                    }
                    if (mode == "music")
                    {
                        var media = runtime.GetProvider<IMusicDesktop>()!;
                        panel.OpenPageAt(0);
                        Check("official music page opens with one session monitor", panel.Expanded && media.Monitoring
                            && Descendants(panel).OfType<Slider>().Any());
                        media.SetAudio(null, false, true, false);
                        Check("audio visualization opens from the verified music package", media.Capturing);
                        await app.SetPluginEnabled("brimdeck.music", false);
                        await media.AudioReleased.WaitAsync(TimeSpan.FromSeconds(8), timeout.Token);
                        Check("removing music releases Windows media, audio and lyrics", !media.Monitoring && !media.Capturing
                            && runtime.GetProvider<IMusicDesktop>() == null && !app.HasContribution("brimdeck.music.equalizer"));
                        await app.SetPluginEnabled("brimdeck.music", true);
                        Check("music reactivation obtains a fresh service", runtime.GetProvider<IMusicDesktop>() != null && !ReferenceEquals(runtime.GetProvider<IMusicDesktop>(), media));
                    }
                    if (mode == "agent")
                    {
                        using var payload = System.Text.Json.JsonDocument.Parse("""{"session_id":"original-hook","hook_event_name":"PermissionRequest","tool_name":"Read","tool_input":{"file_path":"fixture.txt"}}""");
                        var hook = BrimDeck.Protocol.AgentHook.Plan(BrimDeck.Protocol.AgentHookFormats.Claude, "claude", "Fixture hook", payload.RootElement, chinese: false);
                        var agent = runtime.GetProvider<IAgentDesktop>("brimdeck.agent.pipe")!;
                        var receipt = await agent.HandleAsync(hook.Report!, timeout.Token);
                        for (int i = 0; i < 100 && !Descendants(panel).OfType<TextBlock>().Any(t => t.Text.Contains("Fixture hook")); i++) await Task.Delay(20);
                        Check("original hook report updates the independent agent and visible compact panel", receipt.Reply.Result == BrimDeck.Protocol.NoticeResults.Accepted
                            && runtime.GetProvider<IAgentDesktop>()?.Active.Count == 1 && Descendants(panel).OfType<TextBlock>().Any(t => t.Text.Contains("Fixture hook")));
                        await app.SetPluginEnabled("brimdeck.agent", false);
                        Check("retiring the active agent removes its compact and service", runtime.GetProvider<IAgentDesktop>() == null && !app.HasContribution("brimdeck.agent.compact")
                            && !Descendants(panel).OfType<TextBlock>().Any(t => t.Text.Contains("Fixture hook")));
                        await app.SetPluginEnabled("brimdeck.agent", true);
                        Check("the new agent restores session history without an outstanding approval", runtime.GetProvider<IAgentDesktop>()?.All.Any(s => s.Id == "original-hook" && s.State == BrimDeck.Core.Agents.AgentState.Working) == true);
                    }
                    if (mode == "compact-quota") await CheckCompactQuota(app, panel, Check);
                    if (mode == "mail")
                    {
                        var account = app.Settings.MailAccounts.Single();
                        var mailbox = runtime.GetProvider<IMailDesktop>()?.Connections!;
                        for (int i = 0; i < 100 && mailbox.Status(account.Id)?.State != BrimDeck.Core.Mail.MailState.Refused; ++i) await Task.Delay(20);
                        Check("mail checks an existing account independently of notifications", !mailbox.CanNotify && mailbox.Status(account.Id)?.State == BrimDeck.Core.Mail.MailState.Refused);
                        var settings = await CheckNoticeDependency(app, "brimdeck.mail.settings", Check);
                        string receiveName = account.Address + " · " + Loc.T("接收", "Receive");
                        CheckBox Receive() => Descendants(settings).OfType<CheckBox>().Single(box => AutomationProperties.GetName(box) == receiveName);
                        var receive = Receive();
                        Check("mail account settings remain enabled with notices off", receive.IsEnabled && receive.IsChecked == true);
                        receive.IsChecked = false;
                        receive.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Check("mail account changes persist independently of notices", !app.Settings.MailAccounts.Single().Enabled);
                        receive = Receive();
                        receive.IsChecked = true;
                        receive.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Check("verified mail package owns service icons", runtime.GetProvider<IMailDesktop>()?.ReadIcon("mail-gmail") is { Length: > 0 });
                        await app.SetPluginEnabled("brimdeck.mail", false);
                        Check("disabling mail stops the watcher and removes its settings", runtime.GetProvider<IMailDesktop>()?.Connections == null && mailbox.Status(account.Id) == null && !app.HasContribution("brimdeck.mail.settings"));
                        await app.SetPluginEnabled("brimdeck.mail", true);
                        Check("reactivation keeps mailbox and credential identity", app.Settings.MailAccounts.Single().Id == account.Id && runtime.GetProvider<IMailDesktop>()?.Connections?.Status(account.Id) != null);

                    }
                    if (mode == "agenda")
                    {
                        var planner = runtime.GetProvider<IAgendaDesktop>()?.Data!;
                        for (int i = 0; i < 100 && planner.ReadState == null; ++i) await Task.Delay(20);
                        var day = new DateOnly(2026, 12, 2);
                        Check("planner owns editable data without notifications", planner.ReadState != null && !planner.CanNotify && planner.Book.SetNote(day, "Offline planner"));
                        panel.OpenPageAt(0);
                        Check("standalone planner renders its original WPF editor", Descendants(panel).Any(v => v.GetType().FullName == "BrimDeck.Agenda.PlannerPage"));
                        var settings = await CheckNoticeDependency(app, "brimdeck.agenda.settings", Check);
                        settings.Close();
                        panel.SetExpanded(true);
                        panel.UpdateLayout();
                        var addEvent = Descendants(panel).OfType<Button>().First(button => AutomationProperties.GetName(button) == Loc.T("添加日程", "Add event"));
                        addEvent.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        panel.UpdateLayout();
                        var editor = Descendants(panel).OfType<FrameworkElement>().Single(view => view.GetType().Name == "AgendaEventForm");
                        Descendants(editor).OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == Loc.T("标题", "Title"))
                            .Text = "Event edited with notices off";
                        Descendants(editor).OfType<Button>().Single(button => AutomationProperties.GetName(button) == Loc.T("添加", "Add"))
                            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Check("the planner editor saves an event with notices off", !planner.CanNotify
                            && planner.Book.Events.Any(item => item.Title == "Event edited with notices off"));
                        await app.SetPluginEnabled("brimdeck.agenda", false);
                        Check("disabling planner removes its page and data service", runtime.GetProvider<IAgendaDesktop>()?.Data == null && !app.HasContribution("brimdeck.agenda.page"));
                        await app.SetPluginEnabled("brimdeck.agenda", true);
                        var restored = runtime.GetProvider<IAgendaDesktop>()?.Data!;
                        for (int i = 0; i < 100 && restored.ReadState == null; ++i) await Task.Delay(20);
                        Check("reactivated planner reads the original data file and the event saved with notices off",
                            restored.Book.Note(day) == "Offline planner" && restored.Book.Events.Any(item => item.Title == "Event edited with notices off"));
                    }
                if (mode == "usage")
                    {
                        var package = runtime.GetPackageProvider<IOfficialPlugin>("brimdeck.usage")!;
                        var readerAssembly = package.GetType().GetProperty("Reader")!.GetValue(package)!.GetType().Assembly;
                        Check("usage reader is loaded from the private collectible package",
                            readerAssembly.GetName().Name == "BrimDeck.Usage.Readers"
                            && System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(readerAssembly)?.IsCollectible == true);
                        Check("the migrated manual refresh gesture is registered by the usage plugin",
                            app.PluginHotkeyStatus("brimdeck.usage.refresh-key") == HotkeyStatus.Active);
                        var savedIds = app.Settings.Apps.Select(entry => entry.InstanceId).ToArray();
                        app.ShowPluginSettings("legacy:3");
                        var settingsWindow = app.Windows.OfType<SettingsWindow>().Single();
                        settingsWindow.UpdateLayout();
                        var group = Descendants(settingsWindow).OfType<FrameworkElement>().Single(item => item is not Button &&
                            System.Windows.Automation.AutomationProperties.GetAutomationId(item) == "brimdeck.usage.settings");
                        Button UsageButton(string id) => Descendants(group).OfType<Button>().Single(item =>
                            System.Windows.Automation.AutomationProperties.GetAutomationId(item) == id);
                        UsageButton("usage.add-source").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var added = app.Settings.Apps.Single(entry => !savedIds.Contains(entry.InstanceId));
                        var sourcePicker=UsageButton("quota-"+added.InstanceId.ToString("N"));
                        sourcePicker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var sourcePopup=(Popup)sourcePicker.Tag;
                        Descendants(sourcePopup.Child).OfType<Button>().Single(button=>AutomationProperties.GetName(button)==Loc.T("选择 ","Select ")+ProviderCatalog.Name(ProviderId.OpenRouter))
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        for(int wait=0;wait<60&&app.Settings.Entry(added.InstanceId)?.QuotaSource!=ProviderId.OpenRouter;wait++)await Task.Delay(20);
                        Check("usage settings add and select a source without changing migrated instance IDs", app.Settings.Entry(added.InstanceId)?.QuotaSource == ProviderId.OpenRouter
                            && savedIds.SequenceEqual(app.Settings.Apps.Where(entry => entry.InstanceId != added.InstanceId).Select(entry => entry.InstanceId)));
                        settingsWindow.UpdateLayout();
                        var addedRow = Descendants(group).OfType<Expander>().Single(item =>
                            System.Windows.Automation.AutomationProperties.GetAutomationId(item) == $"usage.source.{added.InstanceId:N}");
                        addedRow.IsExpanded = true;
                        settingsWindow.UpdateLayout();
                        var sourceKey=Descendants(addedRow).OfType<PasswordBox>().Single(field=>AutomationProperties.GetAutomationId(field)=="secret-"+added.InstanceId.ToString("N"));
                        sourceKey.Password="isolated-usage-fixture-key";
                        sourceKey.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,sourceKey,null)
                            {RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
                        Check("usage settings save a source key in encrypted storage", app.Secrets.Read(added.InstanceId) == "isolated-usage-fixture-key"
                            && !store.Serialize(app.Settings).Contains("isolated-usage-fixture-key", StringComparison.Ordinal));
                        var confirmRemoval=app.Dispatcher.InvokeAsync(()=>
                        {
                            var dialog=app.Windows.OfType<Window>().Single(window=>window.Title==Loc.T("移除应用","Remove app"));
                            Descendants(dialog).OfType<Button>().Single(button=>button.Content?.ToString()==Loc.T("移除","Remove"))
                                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        },DispatcherPriority.ApplicationIdle);
                        UsageButton($"usage.source.remove.{added.InstanceId:N}").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await confirmRemoval;
                        Check("removing a usage source clears its key and retains other instance IDs",
                            savedIds.SequenceEqual(app.Settings.Apps.Select(entry => entry.InstanceId)) && app.Secrets.Read(added.InstanceId).Length == 0);
                        var collect = package.GetType().GetMethod("CollectAsync")!;
                        Task Collect() => (Task)collect.Invoke(package, [app.Settings.Copy(), null, null, false])!;
                        var lifetime = (CancellationToken)package.GetType().GetProperty("Lifetime")!.GetValue(package)!;
                        var reading = Collect();
                        Check("two simultaneous window requests share one collection",
                            ReferenceEquals(reading, Collect()));
                        await app.SetPluginEnabled("brimdeck.usage", false);
                        try { await reading; } catch (OperationCanceledException) { }
                        Check("disabling usage cancels the round and removes its commands",
                            lifetime.IsCancellationRequested && !app.HasContribution("brimdeck.usage.refresh")
                            && app.PluginHotkeyStatus("brimdeck.usage.refresh-key") == HotkeyStatus.Unset);
                        var offlineBackup = app.ExportContent(false, false, true, false) with
                        {
                            Collections = new Dictionary<string, System.Text.Json.Nodes.JsonArray>
                            {
                                ["prices.json"] = System.Text.Json.Nodes.JsonArray.Create(System.Text.Json.JsonSerializer.SerializeToElement(
                                    new[] { new ModelPrice("offline/restore", new TokenPrices(.01m, .02m, null, null, null), []) }))!
                            }
                        };
                        using (var bytes = new MemoryStream())
                        {
                            ConfigBackup.Write(bytes, offlineBackup);
                            bytes.Position = 0;
                            app.Import(ConfigBackup.Read(bytes, ApplicationVersion.Parse("1.4.0")), new Dictionary<string, BackupDisplay?>());
                        }
                        bool ContainsRestoredPrice() => app.ExportContent(false, false, true, false).Collections["prices.json"]
                            .Any(row => (string?)row?["Model"] == "offline/restore");
                        Check("a stopped package can export rows awaiting import", ContainsRestoredPrice());
                        await app.SetPluginEnabled("brimdeck.usage", true);
                        Check("reenabling commits the deferred import to the package and clears the restore journal",
                            ContainsRestoredPrice() && File.Exists(Path.Combine(data, "manual-model-prices.json"))
                            && !File.Exists(Path.Combine(data, "manual-model-prices.json.restore")));
                        Check("reactivation preserves every source instance ID",
                            savedIds.SequenceEqual(app.Settings.Apps.Select(entry => entry.InstanceId)));
                        panel.OpenPageAt(0);
                        Check("standalone usage has an expanded page", panel.Expanded && app.HasContribution("brimdeck.usage.page"));
                    }
                    if (mode == "weather")
                    {
                        var weather = runtime.GetProvider<IWeatherDesktop>("brimdeck.weather.refresh")!;
                        var city = app.Settings.WeatherCities[app.Settings.WeatherSelected];
                        var key = WeatherKeys.CacheKey(city, app.Settings.Weather.SourceFor(city));
                        var now = DateTimeOffset.Now;
                        weather.SaveSnapshot(key, new WeatherSnapshot { Name = city.Name, FetchedAt = now, Current = new() { Temperature = 21, Code = 1, ObservedAt = now } }, null);
                        weather.ReleaseCachedSnapshots();
                        panel.OpenPageAt(0); panel.UpdateLayout();
                        Check("registered weather page renders the migrated city and disk snapshot offline", panel.Expanded
                            && Descendants(panel).Any(element => element.GetType().FullName == "BrimDeck.Weather.WeatherView")
                            && Descendants(panel).OfType<TextBlock>().Any(text => text.Text.Contains(city.Name, StringComparison.Ordinal)));
                        var host = weather.Panel(null);
                        host.OpenSettings();
                        var settingsWindow = app.Windows.OfType<SettingsWindow>().Single();
                        settingsWindow.UpdateLayout();
                        var group = Descendants(settingsWindow).OfType<FrameworkElement>().Single(item => item is not Button &&
                            System.Windows.Automation.AutomationProperties.GetAutomationId(item) == "brimdeck.weather.settings");
                        Check("weather settings restore original preview and city rows", Descendants(group).OfType<Border>().Any(item=>item.Height==64)
                            && Descendants(group).OfType<Border>().Any(item=>item.Height==45&&item.Tag is City));
                        bool added=false;
                        _ = app.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            group=Descendants(settingsWindow).OfType<FrameworkElement>().Single(item=>item is not Button&&AutomationProperties.GetAutomationId(item)=="brimdeck.weather.settings");
                            var dialog=app.Windows.OfType<Window>().Single(window=>window.Title==Loc.T("添加城市","Add city"));
                            var search=(TextBox)LogicalTreeHelper.FindLogicalNode(dialog,"CitySearch")!;
                            Check("first-use city navigation opens the original search dialog",dialog.Width==520&&search.Height==34);
                            var presenter=Descendants(group).First(item=>item is IDesktopSettingsNavigation);
                            var body=(StackPanel)System.Windows.Media.VisualTreeHelper.GetParent(System.Windows.Media.VisualTreeHelper.GetParent(search));
                            body.Children.Clear();
                            var fill=presenter.GetType().GetMethod("FillAddCity",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                            search=(TextBox)fill.Invoke(presenter,[body,(Action)dialog.Close,CancellationToken.None,"Fixture city",
                                new PlaceAnswer(new([new Place("Fixture city",[],"France",PlaceKind.Abroad,48.9,2.3)],[]),false)])!;
                            dialog.UpdateLayout();
                            search.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(search)!,0,System.Windows.Input.Key.Enter)
                                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
                            added=true;
                        }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        host.OpenSettings(addCity:true);
                        await app.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        Check("Enter adds the first-use city, selects it and saves it",added&&app.Settings.WeatherCities[app.Settings.WeatherSelected].Latitude==48.9);
                        var remove=Descendants(group).OfType<Button>().Single(button=>System.Windows.Automation.AutomationProperties.GetName(button)==Loc.T("删除 ","Remove ")+"Fixture city · France");
                        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        int removedSelection=app.Settings.Weather.UseLocation||app.Settings.WeatherCities.Count==0?-1:0;
                        Check("removing the selected city restores the original location-or-first-city fallback",app.Settings.WeatherSelected==removedSelection
                            &&app.Settings.WeatherCities.Contains(city));
                        var source=Descendants(group).OfType<ComboBox>().Single(box=>System.Windows.Automation.AutomationProperties.GetName(box)==Loc.T("来源","Source"));
                        source.SelectedIndex=0;
                        Check("changing the source updates global preferences",app.Settings.Weather.Source==WeatherSettings.AutoSource);
                        source.SelectedIndex=1;
                        _ = app.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            var dialog=app.Windows.OfType<Window>().Single(window=>window.Title==WeatherSources.Name(HeFengSource.Id));
                            ((TextBox)LogicalTreeHelper.FindLogicalNode(dialog,"ApiHost")!).Text="fixture.invalid";
                            ((PasswordBox)LogicalTreeHelper.FindLogicalNode(dialog,"ApiKey")!).Password="isolated-fixture-secret";
                            dialog.Close();
                        }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        Descendants(group).OfType<Button>().Single(button=>button.Content?.ToString()==Loc.T("设置","Set up"))
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check("closing QWeather setup saves encrypted credentials offline",app.Settings.Weather.HeFengHost=="fixture.invalid"
                            &&app.Secrets.Read(WeatherSecrets.KeyId)=="isolated-fixture-secret"
                            &&!store.Serialize(app.Settings).Contains("isolated-fixture-secret",StringComparison.Ordinal));
                        await app.SetPluginEnabled("brimdeck.weather", false);
                        Check("removing the last page shows the host empty panel", Descendants(panel).OfType<TextBlock>()
                            .Any(text => text.Text == Loc.T("当前没有可用的展开页", "No expanded pages available")));
                        await app.SetPluginEnabled("brimdeck.weather", true);
                        var restored = runtime.GetProvider<IWeatherDesktop>("brimdeck.weather.refresh")!;
                        Check("reactivating preserves the original fallback selection, saved city and cached reading",
                            app.Settings.WeatherSelected==removedSelection&&app.Settings.WeatherCities.Contains(city)
                            &&restored.TrySnapshot(key,out var snapshot)&&snapshot.Temperature==21);
                    }
                    if (mode == "empty")
                    {
                        app.OpenSettings();
                        var settingsWindow = app.Windows.OfType<SettingsWindow>().SingleOrDefault();
                        Check("the empty host opens its primary settings window", settingsWindow?.IsVisible == true);
                        app.OpenSettings();
                        Check("opening settings a second time reuses the window",
                            app.Windows.OfType<SettingsWindow>().Count() == 1);
                        settingsWindow!.WindowState = WindowState.Minimized;
                        app.OpenSettings();
                        Check("opening settings restores the minimized window", settingsWindow.WindowState != WindowState.Minimized);
                        settingsWindow.UpdateLayout();
                        var appearance = Descendants(settingsWindow).OfType<Button>()
                            .Single(button => AutomationProperties.GetAutomationId(button) == "settings.appearance");
                        appearance.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        settingsWindow.UpdateLayout();
                        foreach (var style in new[] { "notch", "capsule" })
                        {
                            Descendants(settingsWindow).OfType<RadioButton>().Single(button =>
                                AutomationProperties.GetAutomationId(button) == "settings.style." + style).IsChecked = true;
                            settingsWindow.UpdateLayout();
                            var ids = Descendants(settingsWindow).OfType<FrameworkElement>().Select(AutomationProperties.GetAutomationId).ToHashSet();
                            Check($"the {style} group exists before any plugins are installed", ids.Contains("settings.appearance." + style));
                            Check($"clock settings are absent from the empty {style} group", !ids.Contains("brimdeck.clock.settings"));
                        }
                        Descendants(settingsWindow).OfType<Button>()
                            .Single(button => AutomationProperties.GetAutomationId(button) == "settings.plugins")
                            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        settingsWindow.UpdateLayout();
                        Check("the sidebar mounts the official package list in the existing settings window",
                            Descendants(settingsWindow).OfType<TextBox>().Any(box => AutomationProperties.GetAutomationId(box) == "settings.plugins.filter") &&
                            Descendants(settingsWindow).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "brimdeck.clock.import"));
                        var backup = App.OpenPackage(Path.Combine(Path.GetDirectoryName(baseline)!, "profiles.brimbackup"));
                        backup.Settings.LaunchAtStartup = BrimDeck.Native.StartupRegistration.IsEnabled();
                        var imported = app.Import(backup, new Dictionary<string, BackupDisplay?>());
                        Check("the empty host imports a legacy backup and preserves a recovery copy",
                            File.Exists(imported.BackupPath) && app.Settings.Profiles.Any(profile => profile.Id == side)
                            && app.Settings.WeatherCities.Count == backup.Settings.WeatherCities.Count);
                    }
                    app.OpenSettings();
                    var existingWindow = app.Windows.OfType<SettingsWindow>().Single();
                    existingWindow.WindowState = WindowState.Minimized;
                    panel.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Loc.T("管理插件", "Manage plugins")))
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    existingWindow.UpdateLayout();
                    Check("the island opens plugin management in the existing settings window",
                        app.Windows.OfType<SettingsWindow>().Single() == existingWindow && existingWindow.WindowState != WindowState.Minimized &&
                        Descendants(existingWindow).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "settings.plugins" && Equals(button.Tag, "Selected")));
                    app.SelectManagedProfile(side);
                    Check("profile switch retained its page order", app.Settings.CurrentProfile == side && app.Settings.PageOrder[0] == DeckPage.Music);
                    if (mode == "clock")
                        Check("the side-edge profile renders the clock vertically", Descendants(panel).OfType<StackPanel>().Any(s => s.Orientation == Orientation.Vertical
                            && s.Children.OfType<FrameworkElement>().Any(v => v.GetType().Assembly.GetName().Name == "BrimDeck.Clock")));
                    app.ExitApplication();
                }
                catch (Exception ex) { failure = ex; app.Shutdown(1); }
            }, DispatcherPriority.ApplicationIdle);
            int exit = app.Run();
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            // Read with the host's release version to verify its shutdown write.
            Check("normal shutdown persisted the selected profile", exit == 0 && app.Store.Load().CurrentProfile == side);
            Check("no unhandled WPF exception", !File.Exists(Path.Combine(data, "crash.log")));
            Console.WriteLine($"{count} {mode} host checks passed."); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { temp.Delete(true); }
    }

    private static async Task<SettingsWindow> CheckNoticeDependency(App app, string page, Action<string, bool> check)
    {
        app.ShowPluginSettings(page);
        var window = app.Windows.OfType<SettingsWindow>().Single();
        async Task Verify(bool expected)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var visual = Descendants(window).ToArray();
            check($"{page} stays open in the same settings window", window.IsVisible
                && app.Windows.OfType<SettingsWindow>().Single() == window
                && visual.OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == page && Equals(button.Tag, "Selected")));
            bool hasHint = visual.OfType<TextBlock>().Any(text => text.IsVisible
                && (text.Text.Contains("通知插件", StringComparison.Ordinal) || text.Text.Contains("notifications plugin", StringComparison.Ordinal)));
            check($"{page} {(expected ? "shows" : "clears")} its dependency hint", hasHint == expected);
        }

        await Verify(true);
        await app.SetPluginEnabled("brimdeck.notices", true);
        await Verify(false);
        await app.SetPluginEnabled("brimdeck.notices", false);
        await Verify(true);
        return window;
    }

    private sealed class HttpRequestCounter : System.Diagnostics.Tracing.EventListener
    {
        public int Count;
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "System.Net.Http")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs args)
        {
            if (args.EventName == "RequestStart") Interlocked.Increment(ref Count);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    private static string FindRepository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "BrimDeck.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("BrimDeck.sln");
    }
}
