using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using static StandaloneReleaseChecks;

internal static class ClockReleaseChecks
{
    private const string Package = "brimdeck.clock", Compact = "brimdeck.clock.compact", Form = "brimdeck.clock.settings";

    internal static int Run(string mode, string release, string data, string evidence)
    {
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(evidence);
        var app = new App(data, AppContext.BaseDirectory, Guid.NewGuid().ToString("N")) { Offline = true };
        app.InitializeComponent();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var stop = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var panel = app.Windows.OfType<RegisteredPanelWindow>().Single();
                var zip = Directory.GetFiles(release, Package + "-*.zip").Single();
                if (mode is "clock-baseline" or "clock-rollback") await Baseline(app, panel, zip, evidence, mode == "clock-rollback");
                else await Candidate(app, panel, zip, mode, evidence);
                Check(!File.Exists(Path.Combine(data, "crash.log")), "clock run has no unhandled WPF exceptions");
                app.ExitApplication();
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        }, DispatcherPriority.ApplicationIdle);
        int exit = app.Run();
        if (exit == 0 && mode == "clock-baseline")
            File.Copy(app.Store.FilePath, Path.Combine(evidence, "modular-settings.json"), overwrite: true);
        return exit;
    }

    private static async Task Baseline(App app, RegisteredPanelWindow panel, string zip, string evidence, bool rollback)
    {
        Check(typeof(App).Assembly.GetType("BrimDeck.SettingsWindow") is null, "the pinned modular host has no primary settings window");
        app.OpenSettings();
        var oldSettings = app.Windows.Cast<Window>().Single(window => window.GetType().Name == "PluginManagerWindow");
        Check(oldSettings.IsVisible, "the old Settings entry opens plugin management");
        await app.InstallPluginPackageAsync(Package, zip);
        var (desk, side) = ProfilesForCheck(app);
        foreach (var (profile, notch) in new[] { (desk, true), (side, false) })
        {
            app.SelectManagedProfile(profile);
            if (!rollback)
            {
                var next = app.Settings.Copy();
                next.NotchClock = !notch;
                next.CapsuleClock = notch;
                var layout = RegistrationViews.Layout(next, Compact, create: true)!;
                layout["notch.visible"] = notch;
                layout["capsule.visible"] = !notch;
                app.UpdateSettings(next);
            }
            CheckShapes(app, panel, notch, evidence, (rollback ? "rollback-" : "before-") + (notch ? "Desk" : "Side"));
        }
        app.SelectManagedProfile(desk);
        oldSettings.UpdateLayout();
        Capture((FrameworkElement)oldSettings.Content, evidence, rollback ? "rollback-settings" : "before-settings");
    }

    private static async Task Candidate(App app, RegisteredPanelWindow panel, string zip, string mode, string evidence)
    {
        var runtime = app.Plugins!;
        if (mode == "clock-disabled")
        {
            Check(runtime.Plugins.Single().Id == Package && runtime.Plugins.Single().Status == PluginStatus.Disabled,
                "restart retained the disabled clock");
            var window = OpenAppearance(app);
            Check(!HasClockSettings(window), "disabled clock stayed out of both settings groups");
            await app.SetPluginEnabled(Package, true);
            Check(HasClockSettings(window), "reenabling remounts the settings in the open settings window");
            await app.RemovePluginPackageAsync(Package, clearData: false);
            Check(runtime.Plugins.Count == 0 && !HasClockSettings(window), "keep-data uninstall withdraws the settings");
            await app.InstallPluginPackageAsync(Package, zip);
            Check(runtime.Plugins.Single().Status == PluginStatus.Active, "the same independent ZIP reinstalls");
        }

        if (mode is "clock-fresh" or "clock-legacy" or "clock-upgrade")
        {
            Check(runtime.Plugins.Count == 0 && runtime.Contributions.Count == 0, "starts from an empty core");
            if (mode == "clock-legacy")
            {
                var backup = App.OpenPackage(Path.Combine(evidence, "profiles.brimbackup"));
                backup.Settings.LaunchAtStartup = app.Settings.LaunchAtStartup;
                app.Import(backup, new Dictionary<string, BackupDisplay?>());
            }
            if (mode == "clock-upgrade")
            {
                Check(app.Settings.NotchClock && !app.Settings.CapsuleClock, "before plugin install, the upgrade resolves Desk visibility");
                var source = Path.Combine(evidence, "modular-settings.json");
                Check(Directory.GetFiles(app.Store.DirectoryPath, "settings.before-plugins-*.json")
                    .Any(path => File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(source))), "the pre-migration settings file was kept byte for byte");
            }
            var window = OpenAppearance(app);
            Check(!HasClockSettings(window), "both original settings groups exist before clock is installed");
            Click(Find<Button>(window, "settings.plugins"));
            window.UpdateLayout();
            Check(app.Windows.OfType<SettingsWindow>().Single() == window && Find<Button>(window, Package + ".import").IsEnabled,
                "the embedded manager exposes the enabled ZIP import action in the original window");
            await app.InstallPluginPackageAsync(Package, zip);
            OpenAppearance(app);
            Check(runtime.Plugins.Single().Status == PluginStatus.Active && HasClockSettings(window), "only the clock ZIP activates and adds both controls");
            CheckClockDisclosure(window, evidence);
            await CheckClockCover(app, panel);

            if (mode == "clock-upgrade")
            {
                Check(ToggleValue(window, "NotchClock") && !ToggleValue(window, "CapsuleClock"),
                    "controls reflect the upgraded values before editing");
            }
            var (desk, side) = ProfilesForCheck(app);
            foreach (var (profile, notch) in new[] { (desk, true), (side, false) })
            {
                app.SelectManagedProfile(profile);
                ApplyPanel(app, CompactStyle.Notch);
                SetToggle(window, "NotchClock", notch);
                SetToggle(window, "CapsuleClock", !notch);
                Check(ToggleValue(window, "CapsuleClock") == !notch, "capsule settings retain their independent visibility in the original style selector");
                CheckShapes(app, panel, notch, evidence, "after-" + (notch ? "Desk" : "Side"));
            }
            app.SelectManagedProfile(desk);
            CheckShapes(app, panel, true, evidence, "after-return-Desk");
            ApplyPanel(app, CompactStyle.Line);
            panel.UpdateLayout();
            Check(!ShowsClock(panel), "the indicator has no clock face");
            panel.OpenCollapsed();
            panel.UpdateLayout();
            Check(panel.RenderStyle == CompactStyle.Notch && ShowsClock(panel) && !panel.Expanded,
                "opening an indicator first exposes its configured notch, including the live clock");
            panel.OpenCollapsed();
            panel.UpdateLayout();
            Check(panel.Expanded && !ShowsClock(panel), "a second click expands the empty page without a clock");
            panel.SetExpanded(false);
            Check(panel.RenderStyle == CompactStyle.Line, "closing the expanded panel restores the indicator");
            ApplyPanel(app, CompactStyle.Notch);
            Capture((FrameworkElement)window.Content, evidence, "after-settings");
            await app.SetPluginEnabled(Package, false);
            Check(!HasClockSettings(window) && !ShowsClock(panel), "disabling withdraws both open clock groups, previews and the active face");
        }
        else
        {
            Check(runtime.Plugins.Single().Status == PluginStatus.Active, "restart retained the reinstalled clock");
            var (desk, side) = ProfilesForCheck(app);
            app.SelectManagedProfile(desk);
            CheckShapes(app, panel, true, evidence, "restart-Desk");
            app.SelectManagedProfile(side);
            CheckShapes(app, panel, false, evidence, "restart-Side");
            app.SelectManagedProfile(desk);
        }
    }

    private static (Guid Desk, Guid Side) ProfilesForCheck(App app)
    {
        var settings = app.Settings.Copy();
        var desk = Profiles.Current(settings);
        var side = settings.Profiles.FirstOrDefault(profile => profile.Name == "Side");
        if (side is null)
        {
            desk.Name = "Desk";
            side = Profiles.Duplicate(settings, desk.Id, "Side");
            settings.Profiles.Add(side);
            app.UpdateSettings(settings);
        }
        return (desk.Id, side.Id);
    }

    private static void ApplyPanel(App app, CompactStyle style)
    {
        var settings = app.Settings.Copy();
        settings.Style = style;
        settings.LineOpens = IndicatorOpens.Notch;
        settings.Animations = false;
        settings.Maximized = settings.Borderless = settings.Exclusive = settings.Occupied = WindowBehavior.Normal;
        app.UpdateSettings(settings);
    }

    private static void CheckShapes(App app, RegisteredPanelWindow panel, bool notch, string evidence, string name)
    {
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
        {
            bool expected = style == CompactStyle.Notch ? notch : !notch;
            ApplyPanel(app, style);
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            panel.UpdateLayout();
            Console.WriteLine($"Clock frame {name}/{style}: profile={app.Settings.CurrentProfile}, notch={app.Settings.NotchClock}, capsule={app.Settings.CapsuleClock}, visible={panel.IsVisible}, clock={ShowsClock(panel)}, expanded={panel.Expanded}, rendered={panel.RenderStyle}");
            Check(ShowsClock(panel) == expected, $"{name} {style}: live clock visible = {expected}");
            Capture((FrameworkElement)panel.Content, evidence, name + "-" + style);
        }
    }

    private static SettingsWindow OpenAppearance(App app)
    {
        app.OpenSettings();
        var window = app.Windows.OfType<SettingsWindow>().Single();
        window.UpdateLayout();
        Click(Find<Button>(window, "settings.appearance"));
        window.UpdateLayout();
        SelectStyle(window, CompactStyle.Notch);
        SelectStyle(window, CompactStyle.Capsule);
        SelectStyle(window, CompactStyle.Notch);
        return window;
    }

    private static T Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);

    private static void SetToggle(SettingsWindow window, string id, bool value)
    {
        SelectStyle(window, id == "NotchClock" ? CompactStyle.Notch : CompactStyle.Capsule);
        window.UpdateLayout();
        var toggle = Find<CheckBox>(window, id);
        toggle.IsChecked = value;
        Click(toggle);
    }

    private static void Click(System.Windows.Controls.Primitives.ButtonBase button) =>
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static bool ShowsClock(RegisteredPanelWindow panel)
    {
        panel.UpdateLayout();
        return Descendants(panel).Any(item => item.GetType().Name == "ClockFace" && item is FrameworkElement { IsVisible: true });
    }

    private static bool HasClockSettings(SettingsWindow window)
    {
        var selected = Descendants(window).OfType<RadioButton>().Single(button => button.IsChecked == true &&
            AutomationProperties.GetAutomationId(button).StartsWith("settings.style.", StringComparison.Ordinal));
        string previous = AutomationProperties.GetAutomationId(selected);
        int present = 0;
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
        {
            SelectStyle(window, style);
            present += Descendants(window).OfType<FrameworkElement>().Count(item => item.IsVisible && AutomationProperties.GetAutomationId(item) == Form);
        }
        Find<RadioButton>(window, previous).IsChecked = true;
        window.UpdateLayout();
        Check(present is 0 or 2, "clock settings appear in both original style choices or neither");
        return present == 2;
    }

    private static void SelectStyle(SettingsWindow window, CompactStyle style)
    {
        Find<RadioButton>(window, "settings.style." + style.ToString().ToLowerInvariant()).IsChecked = true;
        window.UpdateLayout();
        _ = Find<FrameworkElement>(window, "settings.appearance." + style.ToString().ToLowerInvariant());
    }

    private static bool ToggleValue(SettingsWindow window, string id)
    {
        SelectStyle(window, id == "NotchClock" ? CompactStyle.Notch : CompactStyle.Capsule);
        return Find<CheckBox>(window, id).IsChecked == true;
    }

    private static void CheckClockDisclosure(SettingsWindow window, string evidence)
    {
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
        {
            SelectStyle(window, style);
            var arrow = Descendants(window).OfType<Button>().FirstOrDefault(item =>
                item.IsVisible && AutomationProperties.GetAutomationId(item) == Form + ".options");
            Check(arrow is not null, $"{style} has a time settings arrow");
            bool OptionsVisible() => Descendants(window).OfType<RadioButton>().Any(item =>
                item.IsVisible && item.Style == window.FindResource("SettingsClockTile"));
            Check(!OptionsVisible(), $"{style} time options start collapsed");
            Click(arrow!);
            window.UpdateLayout();
            Check(OptionsVisible(), $"{style} time options expand inline");
            var form = Find<FrameworkElement>(window, "clock.options");
            Check(Descendants(form).OfType<RadioButton>().Count(item =>
                item.Style == window.FindResource("SettingsClockTile")) == Enum.GetValues<ClockStyle>().Length,
                $"{style} shows all time style preview cards");
            var toggle = Find<CheckBox>(window, style == CompactStyle.Notch ? "NotchClock" : "CapsuleClock");
            bool shown = toggle.IsChecked == true;
            toggle.IsChecked = false;
            Click(toggle);
            Check(form.IsVisible && !form.IsEnabled, $"{style} switch dims the open options without collapsing them");
            toggle.IsChecked = shown;
            Click(toggle);
            window.UpdateLayout();
            Capture((FrameworkElement)window.Content, evidence, "time-settings-" + style);
            Click(arrow!);
            window.UpdateLayout();
            Check(!OptionsVisible(), $"{style} time options collapse again");
        }
    }

    private static async Task CheckClockCover(App app, RegisteredPanelWindow panel)
    {
        const string id = "fixture.clock-cover";
        var provider = new TestCover();
        var before = app.Settings.Copy();
        var settings = before.Copy();
        settings.NotchClock = settings.CapsuleClock = true;
        settings.ClockColor = ClockColor.Cover;
        app.UpdateSettings(settings);
        await app.Plugins!.AddPackageAsync(new(new(id, "1.0.0", "1.4.0", "1.4.0",
            "BrimDeck.IslandChecks.dll", nameof(TestCover), [id], []), () => provider), true);
        try
        {
            foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
            {
                ApplyPanel(app, style);
                app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Check(!ShowsCover(), $"{style} uses the theme color without cover art");
                provider.Publish(Colors.Magenta);
                Check(ShowsCover(), $"{style} draws the cover color delivered through the host");
                provider.Publish(null);
                Check(!ShowsCover(), $"{style} restores the theme color when the cover is cleared");
            }
        }
        finally
        {
            await app.Plugins.RemovePackageAsync(id);
            app.UpdateSettings(before);
        }

        bool ShowsCover()
        {
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            panel.UpdateLayout();
            var face = Descendants(panel).OfType<FrameworkElement>().Single(item => item.GetType().Name == "ClockFace" && item.IsVisible);
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(face.ActualWidth), (int)Math.Ceiling(face.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(face);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            return Enumerable.Range(0, pixels.Length / 4).Any(index =>
                pixels[4 * index] > pixels[4 * index + 1] + 40 && pixels[4 * index + 2] > pixels[4 * index + 1] + 40);
        }
    }

    private sealed class TestCover : IOfficialPlugin, IDesktopCoverSource
    {
        private Color? _color;
        private event Action<Color?>? Changed;
        public void Activate(IPluginContext context) =>
            context.Register(new("fixture.clock-cover", ContributionKind.Background, "封面色", "Cover color"));
        public Color? CurrentColor(DesktopViewRequest request) => _color;
        public IDisposable WatchColor(DesktopViewRequest request, Action<Color?> changed)
        {
            Changed += changed;
            changed(_color);
            return new Subscription(() => Changed -= changed);
        }
        public void Publish(Color? color) { _color = color; Changed?.Invoke(color); }

        private sealed class Subscription(Action close) : IDisposable
        {
            public void Dispose() => close();
        }
    }

    internal static void Capture(FrameworkElement element, string folder, string name)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }
}
