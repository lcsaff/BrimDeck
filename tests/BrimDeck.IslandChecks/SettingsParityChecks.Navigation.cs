using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

internal static partial class SettingsParityChecks
{
    private sealed class PendingUpdate : IAppUpdateBackend
    {
        public string CurrentVersion => "1.0.0";
        public bool CanInstall => false;
        public AppRelease PendingRelease => new("1.1.0", "Fixture update", 0);
        public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => Task.FromResult<AppRelease?>(PendingRelease);
        public Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation) => throw new NotSupportedException();
        public void PrepareRestart() => throw new NotSupportedException();
    }

    private static async Task CheckNavigationSearch(App app, SettingsWindow window, string output)
    {
        Directory.CreateDirectory(output);
        window.WindowState = WindowState.Normal;
        window.Height = window.MinHeight;
        await Settle();
        var search = Find<TextBox>(window, "settings.search");
        var navigation = Find<ScrollViewer>(window, "settings.navigationScroll");
        var content = Find<ScrollViewer>(window, "settings.contentScroll");
        var about = Find<Button>(window, "settings.about");
        var badge = Descendants(about).OfType<Border>().Single(item =>
            AutomationProperties.GetName(item) == Loc.T("有新版本可用", "A new version is available"));
        var searchBounds = Bounds(search, window);
        var aboutBounds = Bounds(about, window);
        navigation.ScrollToEnd();
        await Settle();
        var middle = Bounds(navigation, window);
        Check(navigation.VerticalOffset > 0 && Math.Abs(navigation.VerticalOffset - navigation.ScrollableHeight) < 1
            && searchBounds == Bounds(search, window) && aboutBounds == Bounds(about, window)
            && search.IsVisible && searchBounds.Top >= 0 && searchBounds.Bottom <= middle.Top + 1
            && about.IsVisible && aboutBounds.Top >= middle.Bottom - 1 && aboutBounds.Bottom <= window.ActualHeight
            && badge.IsVisible && aboutBounds.Contains(Bounds(badge, window)),
            "At minimum height the search, About button and update badge stay visible while the middle scrolls to the last plugin");
        Render(window, Path.Combine(output, "sidebar-minimum-scrolled.png"));
        app.OpenUpdateSettings();
        await Settle();
        Check(Equals(Find<Button>(window, "settings.about").Tag, "Selected"), "The update entry selects the fixed About button");

        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
        {
            var settings = app.Settings.Copy();
            settings.Theme = theme;
            settings.Language = Loc.Chinese;
            app.UpdateSettings(settings);
            window.Height = 780;
            window.OpenSettingsRoute("settings.general", null);
            navigation.ScrollToTop();
            await Settle();
            string suffix = theme.ToString().ToLowerInvariant() + ".png";
            Render(window, Path.Combine(output, "sidebar-" + suffix));
            app.ShowPluginManager();
            await Settle();
            var filter = Find<TextBox>(window, "settings.plugins.filter");
            Check(filter != search && filter.IsVisible && Equals(Find<Button>(window, "settings.plugins").Tag, "Selected"),
                "The embedded manager has its own visible filter alongside the global search");
            Render(window, Path.Combine(output, "management-" + suffix));
            search.Text = "歌词";
            await Settle();
            Check(Results().Any(button => Id(button).StartsWith("settings.search.result.brimdeck.music.settings.style", StringComparison.Ordinal)),
                "Music contributes a lyrics result in both themes");
            Render(window, Path.Combine(output, "search-" + suffix));
            search.Text = "lyrics";
            await Settle();
            Check(Results().Any(button => Id(button).StartsWith("settings.search.result.brimdeck.music.settings.style", StringComparison.Ordinal)),
                "The Chinese interface also indexes English setting labels");
            search.Clear();
        }

        window.Height = window.MinHeight;
        // A partial key pair is a real pending draft: losing focus cannot save it without the second half.
        var sourceId = Guid.NewGuid();
        var usage = app.Settings.Copy();
        usage.UsageAutoSync = false;
        usage.Apps = [new AppEntry { InstanceId = sourceId, QuotaSource = ProviderId.VolcengineArk, UsageSource = ProviderId.Codex, Enabled = false }];
        app.UpdateSettings(usage);
        app.ShowPluginSettings("legacy:3");
        await Settle();
        Find<Expander>(window, $"usage.source.{sourceId:N}").IsExpanded = true;
        await Settle();
        string draftId = $"ak-{sourceId:N}";
        var draft = Find<TextBox>(window, draftId);
        draft.Focus();
        draft.Text = "pending fixture ID";
        search.Focus();
        content.ScrollToEnd();
        await Settle();
        double offset = content.VerticalOffset;
        search.Text = "a-no-match-85ec";
        await Settle();
        Check(Results().Length == 0 && Find<TextBlock>(window, "settings.search.empty").Text == "未找到相关设置"
            && Find<Button>(window, "settings.about").IsVisible, "An unmatched query replaces the middle list with localized feedback and keeps About accessible");
        Check(Find<TextBox>(window, draftId) == draft && draft.Text == "pending fixture ID" && app.Settings.Entry(sourceId)?.SecretRevision == Guid.Empty
            && offset > 0 && Math.Abs(content.VerticalOffset - offset) < 1,
            "Searching preserves the plugin editor instance, its pending text and its nonzero content scroll position");

        search.Text = "开机";
        await Settle();
        const string startupResult = "settings.search.result.settings.general.LaunchAtStartup";
        var previousLabel = AutomationProperties.GetName(Find<Button>(window, startupResult));
        var english = app.Settings.Copy();
        english.Language = Loc.English;
        app.UpdateSettings(english);
        await Settle();
        var translatedResult = Find<Button>(window, startupResult);
        Check(search.Text == "开机" && AutomationProperties.GetName(translatedResult) != previousLabel,
            "Changing the interface language relabels matches without losing a Chinese query");
        translatedResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle();
        var startup = Find<CheckBox>(window, "LaunchAtStartup");
        Check(search.Text.Length == 0 && Equals(Find<Button>(window, "settings.general").Tag, "Selected")
            && Bounds(content, window).IntersectsWith(Bounds(startup, window)),
            "Activating the Chinese startup result in English opens General and scrolls its checkbox into view");
        search.Text = "安装插件";
        await Settle();
        Results().First(button => Id(button).StartsWith("settings.search.result.settings.plugins", StringComparison.Ordinal))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle();
        Check(Find<TextBox>(window, "settings.plugins.filter").IsVisible, "The install-plugins query opens plugin management");

        search.Text = "歌词";
        await Settle();
        bool HasLyrics() => Results().Any(button => Id(button).StartsWith("settings.search.result.brimdeck.music.settings.style", StringComparison.Ordinal));
        Check(HasLyrics(), "The English interface finds the Chinese lyrics query");
        await app.SetPluginEnabled("brimdeck.music", false);
        await Settle();
        Check(search.Text == "歌词" && !HasLyrics(), "Withdrawing Music removes its results while the query is still displayed");
        await app.SetPluginEnabled("brimdeck.music", true);
        await Settle();
        Check(HasLyrics(), "Reactivating Music restores its search results without retyping");

        var handle = new WindowInteropHelper(window).Handle;
        for (int attempt = 0; attempt < 10 && (!window.IsActive || GetForegroundWindow() != handle); attempt++)
        {
            window.Activate();
            await Task.Delay(100);
        }
        Check(window.IsActive && GetForegroundWindow() == handle, "The settings window owns the desktop keyboard for the native input checks");
        search.Text = "music";
        Find<TextBox>(window, "settings.plugins.filter").Focus();
        await KeyStroke(Key.F, control: true);
        Check(search.IsKeyboardFocused && search.SelectedText == "music", "Ctrl+F focuses and selects the current global query");
        var matches = Results();
        Check(matches.Length >= 2 && Equals(matches[0].Tag, "Selected"), "A new query initially selects its first result");
        await KeyStroke(Key.Down);
        Check(search.IsKeyboardFocused && Equals(matches[1].Tag, "Selected"), "Down selects the next result and retains typing focus");
        await KeyStroke(Key.Up);
        Check(Equals(matches[0].Tag, "Selected"), "Up restores the preceding selection");
        search.Text = "brimdeck.music.settings";
        await Settle();
        // This route prefix matches the three stable page IDs, independently of translated labels.
        var secondRoute = Id(Results()[1])["settings.search.result.".Length..];
        await KeyStroke(Key.Down);
        await KeyStroke(Key.Enter);
        Check(search.Text.Length == 0 && Equals(Find<Button>(window, secondRoute).Tag, "Selected"),
            "Enter opens the page selected with the arrow key, including a result after the first");
        app.ShowPluginManager();
        await Settle();
        search.Focus();
        search.Text = "music";
        await KeyStroke(Key.Escape);
        Check(search.IsVisible && search.Text.Length == 0 && Results().Length == 0, "Escape clears the query and keeps search visible");
        CheckNavigationOrder(window, full: true);

        search.Text = "开机";
        await Settle();
        var composition = new TextComposition(InputManager.Current, search, "", TextCompositionAutoComplete.Off);
        TextCompositionManager.StartComposition(composition);
        var enter = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search), Environment.TickCount, Key.Enter)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        search.RaiseEvent(enter);
        Check(!enter.Handled && search.Text == "开机" && Find<TextBox>(window, "settings.plugins.filter").IsVisible,
            "An active WPF composition retains Enter and the currently edited page");
        TextCompositionManager.CompleteComposition(composition);
        search.Text = "开机";
        await KeyStroke(Key.Enter);
        Check(Find<CheckBox>(window, "LaunchAtStartup").IsKeyboardFocusWithin, "After composition ends, Enter moves keyboard focus to the startup control");
        if (Environment.GetEnvironmentVariable("BRIMDECK_TEST_NATIVE_IME") == "1") await SettingsImeChecks.Check(window);

        Button[] Results() => Descendants(navigation).OfType<Button>()
            .Where(button => Id(button).StartsWith("settings.search.result.", StringComparison.Ordinal)).ToArray();
        static string Id(Button button) => AutomationProperties.GetAutomationId(button);
        static Rect Bounds(FrameworkElement element, Window owner) =>
            element.TransformToAncestor(owner).TransformBounds(new Rect(element.RenderSize));
        async Task Settle()
        {
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }
        async Task KeyStroke(Key key, bool control = false)
        {
            if (GetForegroundWindow() != new WindowInteropHelper(window).Handle)
                throw new InvalidOperationException("The isolated settings window lost foreground keyboard ownership.");
            byte vk = checked((byte)KeyInterop.VirtualKeyFromKey(key));
            if (control) keybd_event(0x11, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
            if (control) keybd_event(0x11, 0, 2, UIntPtr.Zero);
            await Task.Delay(75);
            await Settle();
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte virtualKey, byte scan, uint flags, UIntPtr extraInfo);
}
