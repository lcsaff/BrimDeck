using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

internal static partial class SettingsParityChecks
{
    internal static int Run(string? renderDirectory = null, string? builtHost = null, bool lifecycle = false, bool usageDetails = false, bool navigationSearch = false)
    {
        var temp = Directory.CreateTempSubdirectory("BrimDeck-settings-parity-");
        string data = Path.Combine(temp.FullName, "data"), install = Path.Combine(temp.FullName, "install"), suffix = Guid.NewGuid().ToString("N");
        if (builtHost is not null)
            foreach (string source in Directory.EnumerateFiles(Path.Combine(builtHost, "plugins"), "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(install, "plugins", Path.GetRelativePath(Path.Combine(builtHost, "plugins"), source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(source, target);
            }
        if (renderDirectory is not null)
        {
            Directory.CreateDirectory(data);
            var fixture = Path.Combine(Environment.CurrentDirectory, "artifacts", "dev-reference-6b1be599", "upstream-fixture.json");
            if (File.Exists(fixture)) File.Copy(fixture, Path.Combine(data, "settings.json"));
            var renderStore = new SettingsStore(data, "1.4.0-alpha.2");
            var rendering = renderStore.Load(); rendering.Animations = false;
            if (builtHost is not null)
                foreach (string id in File.ReadAllLines(Path.Combine(Environment.CurrentDirectory, "plugins", "official.txt")).Where(id => id.StartsWith("brimdeck.")))
                    rendering.SetPluginEnabled(id.Trim(), true);
            rendering.SettingsWindowWidth = 960; rendering.SettingsWindowHeight = 780; rendering.SettingsWindowMaximized = false;
            renderStore.Save(rendering);
        }
        var app = new App(data, install, suffix) { Offline = true };
        app.InitializeComponent();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var stop = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (navigationSearch) app.Updates = new AppUpdates(new PendingUpdate(), data);
                app.OpenSettings();
                var window = app.Windows.OfType<SettingsWindow>().Single();
                window.UpdateLayout();
                CheckNavigationOrder(window, builtHost is not null);
                if (builtHost is not null)
                {
                    if(navigationSearch)await CheckNavigationSearch(app,window,renderDirectory!);
                    else if(usageDetails)await CaptureUsageDetails(app,window,renderDirectory!,builtHost);
                    else if(lifecycle)await SettingsLifecycleChecks.Check(app,window);
                    else await CaptureFullSettings(app, window, renderDirectory!, builtHost);
                    app.Shutdown(); return;
                }
                Check(window.Content is Border { BorderThickness: var outline } && outline == new Thickness(1),
                    "dev settings shell retains its one-DIP window outline");
                Check(Find<DockPanel>(window, "settings.main").Margin == new Thickness(32, 56, 32, 22)
                    && Find<ScrollViewer>(window, "settings.contentScroll").Padding == new Thickness(0, 0, 4, 0)
                    && Find<ScrollViewer>(window, "settings.contentScroll").Margin == new Thickness(0, 0, -16, 0),
                    "dev content margins reserve the focus inset and fixed scrollbar column");
                Check(Descendants(window).OfType<FrameworkElement>().Count(row => Equals(row.Tag, "settings.row") && (row.MinHeight == 44 || row.Height == 44)) >= 10
                    && Descendants(window).OfType<Grid>().Where(row => Equals(row.Tag, "settings.row")).All(row => row.ColumnDefinitions.Count == 2 && row.ColumnDefinitions[1].Width.IsAuto),
                    "settings controls use dev rows with right-aligned editors and a 44-DIP minimum height");
                var memory = Descendants(window).OfType<RadioButton>().Where(option => option.GroupName == nameof(DeckSettings.MemoryMode)).ToArray();
                memory.Single(option => option.Content?.ToString() == Loc.T("流畅", "Smooth")).IsChecked = true;
                Check(app.Settings.MemoryMode == MemoryMode.Smooth, "the restored memory segment saves its actual selection");
                window.OpenSettingsRoute("settings.appearance", null);
                window.UpdateLayout();
                Check(Find<Button>(window, "settings.reset").ActualWidth > 0 && Find<Button>(window, "settings.reset").IsVisible,
                    "collapsed settings retain the visible original page reset action");
                Find<RadioButton>(window, "settings.style.capsule").IsChecked = true;
                await Task.Delay(350);
                window.UpdateLayout();
                Check(app.Settings.Style == CompactStyle.Capsule && Find<StackPanel>(window, "settings.appearance.capsule").IsVisible
                    && !Descendants(window).OfType<FrameworkElement>().Any(item => AutomationProperties.GetAutomationId(item) == "settings.appearance.notch" && item.IsVisible),
                    "dev style cards select the real shape and show only that shape's options");
                window.OpenSettingsRoute("settings.general", null);
                window.OpenSettingsRoute("settings.profiles", null);
                window.UpdateLayout();
                Check(Descendants(window).OfType<Button>().Count(button => button.Style == window.FindResource("SettingsJoinedButton")) == 2,
                    "dev profiles page restores joined create and duplicate controls");
                window.OpenSettingsRoute("settings.about", null);
                window.UpdateLayout();
                Check(Descendants(window).OfType<TextBlock>().Any(text => text.Text == "Apache License 2.0"),
                    "dev about page restores project information beside software update");
                window.OpenSettingsRoute("settings.expanded", null);
                window.UpdateLayout();
                Check(Find<ComboBox>(window, "settings.openingPage").Items.Count == 2,
                    "the empty core keeps last-page and hover-region opening choices");
                window.OpenSettingsRoute("settings.general", null);
                if (renderDirectory is not null)
                {
                    Directory.CreateDirectory(renderDirectory);
                    foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
                    {
                        var appearance = app.Settings.Copy(); appearance.Theme = theme == SettingsTheme.Dark && SettingsPalette.IsDark(SettingsTheme.System) ? SettingsTheme.System : theme;
                        appearance.MemoryMode = MemoryMode.Balanced;
                        appearance.Style = CompactStyle.Notch;
                        app.UpdateSettings(appearance);
                        foreach (var page in new[] { ("settings.general", "general"), ("settings.appearance", "collapsed"), ("settings.expanded", "expanded"),
                            ("settings.theme", "theme"), ("settings.hotkeys", "hotkeys"), ("settings.profiles", "profiles"), ("settings.about", "about") })
                        {
                            window.OpenSettingsRoute(page.Item1, null);
                            window.UpdateLayout();
                            // Button content templates and ink centring settle after Loaded/Render, as on the real window.
                            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                            await Task.Delay(40);
                            window.UpdateLayout();
                            Render(window, Path.Combine(renderDirectory, $"candidate-settings-{page.Item2}-{theme.ToString().ToLowerInvariant()}.png"));
                        }
                    }
                    File.WriteAllText(Path.Combine(renderDirectory, "candidate-render-metadata.json"), System.Text.Json.JsonSerializer.Serialize(new
                    { capture = "WPF RenderTargetBitmap of actual RootVisual; excludes OS compositor, pointer, popup HWND and nonclient chrome", width = 960, height = 780,
                        dpi = VisualTreeHelper.GetDpi(window).DpiScaleX * 96, configuration = "upstream fixture migrated in isolated data; Balanced; Notch; animations off; no packages installed",
                        reference = "upstream/dev 6b1be599" }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    app.Shutdown();
                    return;
                }
                var search = Find<TextBox>(window, "settings.search");
                search.Text = "开机";
                window.UpdateLayout();
                Check(Find<Button>(window, "settings.search.result.settings.general.LaunchAtStartup").IsVisible, "Chinese startup search finds the General setting");
                Check(window.OpenSettingsRoute("settings.expanded", nameof(DeckSettings.MouseWheel)), "core deep link accepts the expanded group");
                window.UpdateLayout();
                Check(search.Text.Length == 0 && Find<Button>(window, "settings.expanded").Tag?.ToString() == "Selected",
                    "deep linking clears the search and restores target navigation");
                app.ShowPluginSettings("settings.expanded", nameof(DeckSettings.MouseWheel));
                Check(app.Windows.OfType<SettingsWindow>().Single() == window && Find<Button>(window, "settings.expanded").Tag?.ToString() == "Selected",
                    "stable core routes open the matching main settings group");

                var edited = app.Settings.Copy();
                edited.PanelScale = 150;
                edited.Style = CompactStyle.Capsule;
                edited.LineLength = 333;
                edited.GripDoubleClick = GripDoubleClick.Off;
                edited.ClickThroughPanel = true;
                edited.ClickThroughKeyboard = true;
                edited.PluginValues["test.absent"] = new JsonObject { ["future"] = 17 };
                var other = Profiles.Duplicate(edited, edited.CurrentProfile, "Other");
                edited.Profiles.Add(other);
                app.UpdateSettings(edited);
                var before = app.Store.Serialize(app.Settings);
                Check(!window.ResetCorePage("settings.appearance", confirmed: false) && app.Store.Serialize(app.Settings) == before,
                    "canceling a page reset preserves all settings");
                Check(window.ResetCorePage("settings.appearance", confirmed: true), "the collapsed page exposes reset");
                Check(app.Settings.Style == new DeckSettings().Style && app.Settings.LineLength == new DeckSettings().LineLength
                    && app.Settings.GripDoubleClick == new DeckSettings().GripDoubleClick
                    && Profiles.For(app.Settings, other.Id).LineLength == 333,
                    "collapsed reset changes the edited profile and preserves the other profile");
                Check((int?)app.Settings.PluginValues["test.absent"]?["future"] == 17,
                    "core reset preserves absent plugin data");
                Check(window.ResetCorePage("settings.general", confirmed: true) && app.Settings.PanelScale == new DeckSettings().PanelScale
                    && app.Settings.ClickThroughPanel == new DeckSettings().ClickThroughPanel
                    && app.Settings.ClickThroughKeyboard == new DeckSettings().ClickThroughKeyboard,
                    "General reset restores core defaults");
                Check((int?)app.Settings.PluginValues["test.absent"]?["future"] == 17,
                    "General reset preserves business preferences");
                Check(!window.ResetCorePage("brimdeck.clock.settings", confirmed: true), "the host delegates plugin reset ownership");

                window.OpenSettingsRoute("settings.general", null);
                window.UpdateLayout();
                string maximizedGroup = "Behavior" + Loc.T("有窗口最大化时", "When a window is maximized");
                string occupiedGroup = "Behavior" + Loc.T("有窗口与 BrimDeck 重叠时", "When a window overlaps BrimDeck");
                Check(Descendants(window).OfType<RadioButton>().Any(option => option.GroupName == maximizedGroup && option.IsVisible)
                    && Descendants(window).OfType<RadioButton>().Any(option => option.GroupName == occupiedGroup && option.IsVisible),
                    "General exposes maximized and overlap window rules");
                Descendants(window).OfType<RadioButton>().Single(option => option.GroupName == maximizedGroup
                    && option.Content?.ToString() == SettingsWindow.BehaviorName(WindowBehavior.Hide)).IsChecked = true;
                Check(app.Settings.Maximized == WindowBehavior.Hide, "the window behavior control updates the actual panel rule");
                Check(window.ResetCorePage("settings.general", true) && app.Settings.Maximized == new DeckSettings().Maximized,
                    "General reset restores window behavior");

                var hotkeys = app.Settings.Copy();
                hotkeys.SettingsHotkey = "Ctrl+Alt+Shift+F20";
                app.UpdateSettings(hotkeys);
                Check(app.StatusOf(HotkeyKind.OpenSettings) == HotkeyStatus.Active, "the settings gesture registers with Windows");
                window.Close();
                SendSettingsHotkey(app);
                window = app.Windows.OfType<SettingsWindow>().Single();
                Check(window.IsVisible, "WM_HOTKEY opens the main settings entry");
                window.WindowState = WindowState.Minimized;
                SendSettingsHotkey(app);
                Check(window.WindowState != WindowState.Minimized, "WM_HOTKEY restores minimized main settings");
                app.ShowPluginManager();
                window.Activate();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(app.Windows.OfType<SettingsWindow>().Single() == window && Find<TextBox>(window, "settings.plugins.filter").IsVisible
                    && Equals(Find<Button>(window, "settings.plugins").Tag, "Selected"), "opening plugin management reuses the main settings window");
                SendSettingsHotkey(app);
                Check(!app.Windows.OfType<SettingsWindow>().Any(), "the settings gesture closes the active management page with its window");

                var tray = GetField(app, "_tray") ?? throw new InvalidOperationException("The isolated host did not create its tray callback.");
                var source = (HwndSource)GetField(tray, "_source")!;
                SendMessage(source.Handle, 0x8001, IntPtr.Zero, new IntPtr(0x203));
                Check(app.Windows.OfType<SettingsWindow>().Single().IsVisible, "the tray callback opens main settings");
                app.Windows.OfType<SettingsWindow>().Single().Close();
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
                foreach (var argument in new[] { "settings-relaunch", data, install, suffix }) start.ArgumentList.Add(argument);
                using var relaunched = Process.Start(start)!;
                await relaunched.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                for (int attempt = 0; attempt < 40 && !app.Windows.OfType<SettingsWindow>().Any(); attempt++) await Task.Delay(25);
                Check(relaunched.ExitCode == 0 && app.Windows.OfType<SettingsWindow>().Single().IsVisible,
                    "a second process signals the original main settings window");

                var shape = app.Settings.Copy();
                shape.Style = CompactStyle.Line;
                shape.LineOpens = IndicatorOpens.Capsule;
                app.UpdateSettings(shape);
                var panel = app.Windows.OfType<RegisteredPanelWindow>().Single();
                panel.OpenCollapsed();
                Check(!panel.Expanded && panel.RenderStyle == CompactStyle.Capsule, "an empty indicator first exposes the configured capsule");
                panel.OpenCollapsed();
                Check(panel.Expanded, "the second click opens the empty expanded panel");
                panel.SetExpanded(false);
                Check(panel.RenderStyle == CompactStyle.Line, "closing the empty expanded panel restores the indicator");
                app.ExitApplication();
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        }, DispatcherPriority.ApplicationIdle);
        try { return app.Run(); }
        finally { temp.Delete(recursive: true); }
    }

    internal static int Relaunch(string data, string install, string suffix)
    {
        var app = new App(data, install, suffix) { Offline = true };
        app.InitializeComponent();
        return app.Run();
    }

    internal static void CheckNavigationOrder(SettingsWindow window, bool full)
    {
        string[] core = ["settings.general", "settings.appearance", "settings.expanded", "settings.theme", "settings.hotkeys", "settings.profiles", "settings.plugins"];
        string[] plugins = ["brimdeck.usage.settings", "brimdeck.usage.prices", "brimdeck.music.settings.style", "brimdeck.music.settings.players",
            "brimdeck.music.settings.gestures", "brimdeck.monitor.settings.display", "brimdeck.monitor.settings.sensors",
            "brimdeck.shelf.settings.layout", "brimdeck.shelf.settings.clipboard", "brimdeck.shelf.settings.transfer", "brimdeck.sync.settings",
            "brimdeck.devices.settings", "brimdeck.notices.settings.general", "brimdeck.notices.settings.apps", "brimdeck.agent.settings",
            "brimdeck.mail.settings", "brimdeck.agenda.settings", "brimdeck.weather.settings"];
        var actual = Descendants(window).OfType<Button>().Where(button => button.Style == window.FindResource("SettingsNav"))
            .Select(AutomationProperties.GetAutomationId).ToArray();
        Check(actual.SequenceEqual(core.Concat(full ? plugins : []).Append("settings.about")),
            $"The {(full ? "full" : "empty")} sidebar starts with the seven ordered host pages, then registered plugin pages, then About. Actual: {string.Join(", ", actual)}");
        var nav = (Panel)Find<ScrollViewer>(window, "settings.navigationScroll").Content;
        var headings = nav.Children.OfType<TextBlock>().Select(text => text.Text).ToArray();
        string[] expectedHeadings = full
            ? [Loc.T("宿主核心", "Host core"), Loc.T("插件设置", "Plugin settings"), Loc.T("AI 用量", "AI usage"),
                Loc.T("音乐", "Music"), Loc.T("系统监控", "System monitor"), Loc.T("中转站", "Shelf"),
                Loc.T("设备电量", "Device batteries"), Loc.T("通知", "Notices"), Loc.T("计划", "Planner")]
            : [Loc.T("宿主核心", "Host core")];
        Check(headings.SequenceEqual(expectedHeadings),
            $"The middle list retains the registered sections in order and hides the plugin group on an empty host. Actual: {string.Join(", ", headings)}");
    }

    private static object? GetField(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner);

    private static async Task CaptureFullSettings(App app, SettingsWindow window, string output, string builtHost)
    {
        Directory.CreateDirectory(output);
        foreach (var error in app.PackageErrors) Console.Error.WriteLine($"PACKAGE {error.Key}: {error.Value}");
        var settings = app.Settings.Copy(); settings.Theme = SettingsTheme.Dark; settings.MemoryMode = MemoryMode.Balanced;
        settings.Style = CompactStyle.Notch; settings.PanelScale = 100; app.UpdateSettings(settings);
        string[] pages = ["general", "collapsed", "expanded", "usage", "model-prices", "music-style", "players", "about", "theme", "monitor", "sensors",
            "shortcuts", "devices", "clipboard", "transfer", "music-gestures", "profiles", "shelf-layout", "clipboard-sync", "notices", "notice-apps", "agents", "mail", "agenda", "weather"];
        var failures = new List<string>();
        for (int index = 0; index < pages.Length; index++)
        {
            try
            {
                app.ShowPluginSettings("legacy:" + index);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(80); window.UpdateLayout();
                if (app.Windows.OfType<SettingsWindow>().Single() != window || Equals(Find<Button>(window, "settings.plugins").Tag, "Selected"))
                    throw new InvalidOperationException("Legacy route missed its page in the original settings window");
                Render(window, Path.Combine(output, $"settings-{index:00}-{pages[index]}.png"));
            }
            catch (Exception error)
            {
                failures.Add($"legacy:{index} {pages[index]}: {error}"); Console.Error.WriteLine(failures[^1]);
            }
        }
        File.WriteAllText(Path.Combine(output, "candidate-render-metadata.json"), System.Text.Json.JsonSerializer.Serialize(new
        { capture = "WPF RenderTargetBitmap of actual RootVisual; excludes OS compositor, pointer, popup HWND and nonclient chrome", width = window.Width, height = window.Height,
            dpi = VisualTreeHelper.GetDpi(window).DpiScaleX * 96, configuration = "upstream fixture migrated in isolated data; Balanced, Notch, dark, animations off; all official packages enabled",
            packageSource = Path.GetFullPath(builtHost), failedRoutes = failures, pages = pages.Length, runtimeErrors=app.Plugins!.Plugins.Where(plugin=>plugin.Error is not null).Select(plugin=>new{plugin.Id,plugin.Error}).ToArray() }));
        if(app.Plugins!.Plugins.Any(plugin=>plugin.Error is not null))throw new InvalidOperationException("Settings capture encountered plugin view errors: "+string.Join(" | ",app.Plugins.Plugins.Where(plugin=>plugin.Error is not null).Select(plugin=>plugin.Id+": "+plugin.Error)));
        if (failures.Count > 0) throw new InvalidOperationException($"{failures.Count} settings routes failed; remaining pages were captured");
    }

    private static async Task CaptureUsageDetails(App app,SettingsWindow window,string output,string builtHost)
    {
        Directory.CreateDirectory(output);var settings=app.Settings.Copy();settings.Theme=SettingsTheme.Dark;settings.MemoryMode=MemoryMode.Balanced;
        settings.Style=CompactStyle.Notch;settings.PanelScale=100;settings.UsageAutoSync=false;
        settings.Apps=
        [
            new(){InstanceId=Guid.Parse("10000000-0000-0000-0000-000000000001"),QuotaSource=ProviderId.Claude,UsageSource=ProviderId.Claude,Enabled=false,QuotaOnline=true},
            new(){InstanceId=Guid.Parse("10000000-0000-0000-0000-000000000002"),QuotaSource=ProviderId.VolcengineArk,UsageSource=ProviderId.Codex,Enabled=false},
            new(){InstanceId=Guid.Parse("10000000-0000-0000-0000-000000000003"),QuotaSource=ProviderId.Custom,UsageSource=ProviderId.Codex,Enabled=false,Script="function fetchUsage(ctx) {\n  return [{ title: 'Fixture quota', percent: 25 }];\n}"}
        ];
        app.UpdateSettings(settings);string[] names=["claude-online","volcengine-aksk","custom-script"];
        foreach(var (entry,index) in app.Settings.Apps.Select((entry,index)=>(entry,index)))
        {
            app.ShowPluginSettings("legacy:3",null);await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Task.Delay(160);
            var body=(FrameworkElement)GetField(window,"_settingsBody")!;var scroll=(ScrollViewer)GetField(window,"_settingsScroll")!;
            if(!Descendants(window).OfType<Expander>().Any())
            {
                Console.Error.WriteLine("SOURCE PACKAGES "+System.Text.Json.JsonSerializer.Serialize(app.PackageErrors)); Console.Error.WriteLine("SOURCE RUNTIME "+System.Text.Json.JsonSerializer.Serialize(app.Plugins!.Plugins));
                Console.Error.WriteLine("SOURCE CONTENT "+string.Join(" | ",Descendants(window).OfType<TextBlock>().Select(item=>item.Text)));
            }
            var details=Descendants(window).OfType<Expander>().Single(item=>AutomationProperties.GetAutomationId(item)=="usage.source."+entry.InstanceId.ToString("N"));
            details.IsExpanded=true;window.UpdateLayout();await Task.Delay(100);
            var row=Descendants(window).OfType<Border>().Single(item=>AutomationProperties.GetAutomationId(item)=="usage.source.row."+entry.InstanceId.ToString("N"));
            scroll.ScrollToVerticalOffset(Math.Max(0,row.TranslatePoint(new Point(),body).Y-20));await Task.Delay(100);window.UpdateLayout();
            Render(window,Path.Combine(output,"usage-source-"+names[index]+".png"));
        }
        File.WriteAllText(Path.Combine(output,"candidate-usage-details-metadata.json"),System.Text.Json.JsonSerializer.Serialize(new
        {capture="WPF RenderTargetBitmap of actual RootVisual; excludes OS compositor, pointer, popup HWND and nonclient chrome",width=window.Width,height=window.Height,dpi=VisualTreeHelper.GetDpi(window).DpiScaleX*96,
            configuration="Same isolated three disabled sources as upstream usage-details fixture; Balanced, Notch, dark, animations off; no credentials and no network",packageSource=Path.GetFullPath(builtHost),packageErrors=app.PackageErrors,runtimeErrors=app.Plugins!.Plugins.Where(plugin=>plugin.Error is not null).Select(plugin=>new{plugin.Id,plugin.Error}).ToArray()}));
    }

    private static void Render(Window window, string path)
    {
        var surface = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth), (int)Math.Ceiling(surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(surface);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path); png.Save(file);
        Console.WriteLine("RENDER " + Path.GetFullPath(path));
    }

    private static void SendSettingsHotkey(App app)
    {
        var hotkeys = GetField(app, "_hotkeys")!;
        var source = (HwndSource)GetField(hotkeys, "_source")!;
        SendMessage(source.Handle, 0x0312, new IntPtr(0xB100 + (int)HotkeyKind.OpenSettings * 8), IntPtr.Zero);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    private static void Check(bool pass, string label)
    {
        if (!pass) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }

    private static T Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
}
