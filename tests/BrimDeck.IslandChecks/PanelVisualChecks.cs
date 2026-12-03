using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginHost;

internal static class PanelVisualChecks
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X; public int Y; }
    [DllImport("user32.dll", EntryPoint = "GetCursorPos", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadCursor(out CursorPoint point);
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Baseline = "artifacts/dev-reference-6b1be599";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static int Run(string builtHost, string output, bool promptsOnly = false, bool musicOnly = false, bool promptMotion = false,
        bool attentionOnly = false, bool searchMotion = false, bool noticeAddonOnly = false)
    {
        string repository = Repository();
        string upstream = Path.GetFullPath(Path.Combine(repository, Baseline));
        output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        if (string.Equals(output, upstream, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The candidate captures must use a separate directory.", nameof(output));
        Directory.CreateDirectory(output);
        builtHost = Path.GetFullPath(builtHost);
        string fixture = Path.Combine(upstream, "upstream-fixture.json");
        string host = Path.Combine(builtHost, "BrimDeck.dll");
        string assemblyHash = Hash(typeof(App).Assembly.Location);
        if (Hash(host) != assemblyHash)
            throw new InvalidOperationException("The test assembly and builtHost must use the same BrimDeck build.");
        bool originalWindowsMotion = SystemParameters.ClientAreaAnimation;
        if ((promptMotion || searchMotion) && !originalWindowsMotion)
        {
            // Only this disposable test process sees the enabled-animation branch. Do not change the user's Windows setting.
            var cached = typeof(SystemParameters).GetField("_clientAreaAnimation", BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("WPF's process-local motion cache could not be found.");
            cached.SetValue(null, true);
            if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
                throw new InvalidOperationException("The prompt-motion fixture requires motion and standard contrast in its own WPF process.");
        }
        var temporary = Directory.CreateTempSubdirectory("BrimDeck-panel-render-");
        try
        {
            string data = Path.Combine(temporary.FullName, "data");
            string install = Path.Combine(temporary.FullName, "install");
            Directory.CreateDirectory(data);
            File.Copy(fixture, Path.Combine(data, "settings.json"));
            string packages = Path.Combine(builtHost, "plugins");
            foreach (var source in Directory.EnumerateFiles(packages, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(install, "plugins", Path.GetRelativePath(packages, source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }
            var store = new SettingsStore(data, "1.4.0-alpha.2");
            var settings = store.Load();
            settings.Animations = promptMotion || searchMotion;
            settings.ClipboardRecord = settings.LanClipboardSync = settings.WeTypeClipboardSync = settings.DoubaoClipboardSync = false;
            settings.UsageAutoSync = false;
            settings.NoticeIsland = false;
            settings.NoticeSoundVolume = 0;
            settings.Maximized = settings.Borderless = settings.Exclusive = settings.Occupied = WindowBehavior.Normal;
            settings.FullscreenRules = [];
            store.Save(settings);

            var app = new App(data, install, Guid.NewGuid().ToString("N")) { Offline = true };
            app.InitializeComponent();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(85));
            using var stop = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
            app.Dispatcher.InvokeAsync(async () =>
            {
                var frames = new List<object>();
                var errors = new List<string>();
                object? attentionIconAssets = null;
                try
                {
                    while (app.MainWindow is not RegisteredPanelWindow { IsLoaded: true }) await Task.Delay(40, timeout.Token);
                    var panel = (RegisteredPanelWindow)app.MainWindow;
                    var shell = Field<RegisteredPanelShell>(panel, "_shell");
                    var interaction = Field<PanelInteraction>(panel, "_interaction");
                    Field<DispatcherTimer>(panel, "_pointerTimer").Stop();
                    var watch = Field<WindowsHost>(panel, "_windowsHost");
                    watch.Dispose();
                    Array.Clear(Field<IntPtr[]>(watch, "_hooks"));
                    if (panel.GetType().GetField("_taskbarMirror", PrivateInstance)?.GetValue(panel) is IDisposable mirror) mirror.Dispose();
                    NotePackageErrors(app, errors);
                    if (musicOnly)
                    {
                        app.Plugins?.GetProvider<INoticesDesktop>()?.WindowsSource.Stop();
                        await VerifyPopulatedMusic();
                        NotePackageErrors(app, errors);
                        return;
                    }
                    if (promptsOnly)
                    {
                        app.Plugins?.GetProvider<INoticesDesktop>()?.WindowsSource.Stop();
                        await VerifyNoticeOverlays();
                        NotePackageErrors(app, errors);
                        return;
                    }
                    if (attentionOnly)
                    {
                        app.Plugins?.GetProvider<INoticesDesktop>()?.WindowsSource.Stop();
                        await VerifyCompactAttention();
                        await VerifyAgentSessionPage();
                        await VerifyQuotaNotice();
                        await VerifySpecialNoticeMarks();
                        await VerifyNoticeReplyEditor();
                        await VerifyVerificationCodeStrip();
                        await VerifyNoticeLiveClock();
                        NotePackageErrors(app, errors);
                        return;
                    }
                    if (searchMotion)
                    {
                        var sample = app.Settings.Copy();
                        sample.Style = CompactStyle.Line;
                        sample.LineOpens = IndicatorOpens.Panel;
                        sample.NoticesPage = true;
                        app.UpdateSettings(sample);
                        app.Plugins?.GetProvider<INoticesDesktop>()?.WindowsSource.Stop();
                        await VerifyPopulatedNotices();
                        NotePackageErrors(app, errors);
                        return;
                    }
                    if (noticeAddonOnly)
                    {
                        app.Plugins?.GetProvider<INoticesDesktop>()?.WindowsSource.Stop();
                        await VerifyNoticeAgendaAddon();
                        NotePackageErrors(app, errors);
                        return;
                    }
                    var usage = ContributionIds.Pages[DeckPage.Usage];
                    foreach (var style in Enum.GetValues<CompactStyle>())
                    {
                        panel.SetExpanded(false);
                        var sample = app.Settings.Copy();
                        sample.Style = style;
                        sample.LineOpens = IndicatorOpens.Panel;
                        app.UpdateSettings(sample);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        string name = style.ToString().ToLowerInvariant();
                        Capture($"panel-{name}-collapsed", style, false);
                        panel.OpenFromHotkey(usage);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        Capture($"panel-{name}-expanded", style, true, usage);
                    }

                    var allPages = app.Settings.Copy();
                    allPages.UsagePage = allPages.MusicPage = allPages.MonitorPage = allPages.ClipboardPage = true;
                    allPages.DevicesPage = allPages.WeatherPage = allPages.NoticesPage = allPages.AgendaPage = true;
                    app.UpdateSettings(allPages);
                    // The comparison has no live Windows notification source, as in the upstream fixture.
                    app.Plugins?.GetProvider<INoticesDesktop>()?.WindowsSource.Stop();
                    foreach (var page in DeckPages.Order)
                    {
                        string id = ContributionIds.Pages[page];
                        panel.OpenFromHotkey(id);
                        if (page == DeckPage.Devices && app.Plugins?.GetProvider<IDevicesDesktop>() is { } devices)
                            for (int attempt = 0; attempt < 50 && !devices.Batteries.Settled; attempt++)
                                await Task.Delay(200, timeout.Token);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        Capture($"panel-expanded-page-{page.ToString().ToLowerInvariant()}", CompactStyle.Line, true, id);
                    }
                    await VerifyPopulatedShelf();

                    panel.SetExpanded(false);
                    var peek = app.Settings.Copy();
                    peek.Style = CompactStyle.Line;
                    peek.LineOpens = IndicatorOpens.Notch;
                    app.UpdateSettings(peek);
                    await SettleAsync(app.Dispatcher, timeout.Token);
                    interaction.PressCompact();
                    var action = interaction.ReleaseCompact(Environment.TickCount64, new(InsideCompact: true),
                        new(ClickToExpand: true, LineOpensPeek: true));
                    if (action != PanelInteractionAction.OpenPeek) throw new InvalidOperationException($"Expected peek, received {action}.");
                    Method(panel, "ApplyInteraction").Invoke(panel, [action, false]);
                    await SettleAsync(app.Dispatcher, timeout.Token);
                    Capture("panel-line-peek-notch", CompactStyle.Notch, false, peeking: true);
                    panel.OpenFromHotkey(ContributionIds.Pages[DeckPage.Devices]);
                    await SettleAsync(app.Dispatcher, timeout.Token);
                    Capture("panel-line-peek-notch-expanded", CompactStyle.Notch, true, ContributionIds.Pages[DeckPage.Devices], true);
                    await VerifyPopulatedNotices();
                    await VerifyNoticeOverlays();
                    NotePackageErrors(app, errors);

                    async Task VerifyPopulatedMusic()
                    {
                        var package = app.Plugins?.GetProvider<IMusicDesktop>() ?? throw new InvalidOperationException("The music package is absent.");
                        var packageType = package.GetType();
                        var sourceType = packageType.Assembly.GetType("BrimDeck.Native.NeteaseSource", throwOnError: true)!;
                        var snapshotType = packageType.Assembly.GetType("BrimDeck.Native.DesktopMediaSnapshot", throwOnError: true)!;
                        var sourceField = packageType.GetField("_netease", PrivateInstance)!;
                        if (package.Monitoring || sourceField.GetValue(package) is not null)
                            throw new InvalidOperationException("The isolated music host must not observe actual player sessions.");
                        using var source = (IDisposable)Activator.CreateInstance(sourceType, nonPublic: true)!;
                        var snapshotField = sourceType.GetField("_snapshot", PrivateInstance)!;
                        var changed = packageType.GetField("Changed", PrivateInstance)!;
                        byte[] cover = MusicCover();
                        const string lyrics = "[01:00.00]寄到你窗前的那棵树\n[01:08.00]如果它轻轻敲你的窗\n[01:16.00]那是我在说晚安\n[01:24.00]海浪替我盖上邮戳\n[01:32.00]星星在信纸上排成一行\n[01:40.00]不必急着拆开回信";
                        sourceField.SetValue(package, source);
                        try
                        {
                            foreach (var (kind, width, height) in new[] { ("stacked", 440d, 200d), ("columns", 440d, 200d),
                                ("columns", 760d, 300d), ("entry", 440d, 140d), ("hint", 440d, 140d), ("plain", 440d, 140d) })
                            {
                                bool log = kind is "entry" or "hint", transport = kind != "hint", timeline = kind != "plain";
                                var sample = app.Settings.Copy();
                                sample.UsagePage = sample.MusicPage = sample.MonitorPage = sample.ClipboardPage = true;
                                sample.DevicesPage = sample.WeatherPage = sample.NoticesPage = sample.AgendaPage = true;
                                sample.LyricsEnabled = kind != "plain";
                                sample.MusicPageCover = true;
                                sample.MusicDragRight = MusicGestureAction.NextTrack;
                                sample.MusicLyricsLayout = kind == "columns" ? MusicLyricsLayout.Columns : MusicLyricsLayout.Stacked;
                                sample.MusicWidth = width;
                                sample.MusicHeight = height;
                                sample.NeteaseAutoFullControl = sample.NeteaseFullControl = sample.KugouFullControl = false;
                                app.UpdateSettings(sample);
                                var snapshot = Activator.CreateInstance(snapshotType,
                                [
                                    "晚风邮局", "纸灯乐队", "海边来信",
                                    timeline ? (TimeSpan?)TimeSpan.FromSeconds(83) : null, timeline ? (TimeSpan?)TimeSpan.FromSeconds(232) : null,
                                    Enum.Parse(Nullable.GetUnderlyingType(snapshotType.GetConstructors().Single().GetParameters()[5].ParameterType)!, "Playing"), transport, transport, transport, transport && timeline && !log,
                                    "demo:" + kind, cover, !log, !log, false, Enum.Parse(Nullable.GetUnderlyingType(snapshotType.GetConstructors().Single().GetParameters()[15].ParameterType)!, "List"), null,
                                    sample.LyricsEnabled ? lyrics : "", DateTimeOffset.UtcNow, false, 0d, log, false, null, null, !log, !log
                                ]);
                                snapshotField.SetValue(source, snapshot);
                                panel.OpenFromHotkey(ContributionIds.Pages[DeckPage.Music]);
                                (changed.GetValue(package) as Action)?.Invoke();
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                var elements = Visuals(shell.PageHost).OfType<FrameworkElement>().ToArray();
                                bool Has(string name) => elements.Any(element => element.IsVisible && AutomationProperties.GetName(element) == name);
                                if (!Has(Loc.T("专辑封面", "Album cover")) || !Has("晚风邮局") && !elements.Any(e =>
                                    AutomationProperties.GetName(e).Contains("晚风邮局", StringComparison.Ordinal)))
                                    errors.Add($"{kind} {width}: populated view did not show the fixture artwork and title.");
                                if (Has(Loc.T("播放进度", "Playback position")) != timeline)
                                    errors.Add($"{kind} {width}: the seek row disagrees with the selected source's timeline.");
                                if (Has(Loc.T("SMTC 提示", "SMTC hint")) != (kind == "hint"))
                                    errors.Add($"{kind} {width}: the SMTC instructions were shown on the wrong source.");
                                if (log && !Has(Loc.T("启用完整控制", "Enable full control")))
                                    errors.Add($"{kind} {width}: the full-control entry is missing.");
                                if (kind == "columns" && !Has(Loc.T("调整歌词栏宽度", "Resize lyrics column")))
                                    errors.Add($"{kind} {width}: the original adjustable lyrics divider is missing.");
                                int sourceCount = ((Array)Method(package, "AvailableSessions").Invoke(package, null)!).Length;
                                bool entryAvailable = sample.NeteaseFullControlEntry &&
                                    sourceType.GetProperty("Installed")?.GetValue(source) is true;
                                Capture($"music-{kind}-{width:0}x{height:0}", panel.RenderStyle, true, ContributionIds.Pages[DeckPage.Music],
                                    detail: new { sourceCount, entryAvailable });
                                if (kind == "stacked")
                                {
                                    var view = elements.FirstOrDefault(element => element is IDesktopPageInteraction);
                                    var seek = elements.OfType<Slider>().SingleOrDefault(slider =>
                                        AutomationProperties.GetName(slider) == Loc.T("播放进度", "Playback position"));
                                    if (view is not IDesktopPageInteraction input || seek is null)
                                    {
                                        errors.Add("The seek interaction is unavailable in the populated music page.");
                                        continue;
                                    }
                                    Method(view, "BeginSeek").Invoke(view, [seek]);
                                    seek.Value = .8;
                                    if (!input.Holds(true) || !input.Escape() || input.Holds(true) || Math.Abs(seek.Value - .8) < .02)
                                        errors.Add("Escape did not cancel the active music seek and restore the track position.");
                                    var actualView = view.GetType();
                                    if (actualView.GetMethod("StartTrail", PrivateInstance) is not { } startTrail)
                                    {
                                        errors.Add("The built music package has no expanded drag trail. Subsequent visual samples still use this package.");
                                        continue;
                                    }
                                    actualView.GetField("_dragging", PrivateInstance)!.SetValue(view, true);
                                    startTrail.Invoke(view, [new Point(36, 60)]);
                                    Method(view, "TrackTrail").Invoke(view, [new Point(98, 57)]);
                                    Method(view, "TrackTrail").Invoke(view, [new Point(178, 64)]);
                                    panel.UpdateLayout();
                                    if (!input.Holds(true) || !Visuals(view).OfType<System.Windows.Shapes.Polyline>().Any(trail => trail.Points.Count == 3) ||
                                        !Visuals(view).OfType<TextBlock>().Any(label => label.Text == Loc.T("下一首", "Next song")))
                                        errors.Add("The configured drag did not render its path and action label in the registered music page.");
                                    Capture("music-stacked-gesture-trail", panel.RenderStyle, true, ContributionIds.Pages[DeckPage.Music]);
                                    if (!input.Escape() || input.Holds(true) || Visuals(view).OfType<System.Windows.Shapes.Polyline>().Any())
                                        errors.Add("Escape did not remove the drag trail and release its hold on the registered page.");
                                }
                            }
                            if (packageType.GetMethod("TrackNoticeChanged", PrivateInstance) is not null)
                                await VerifyCompactMusic();

                            async Task VerifyCompactMusic()
                            {
                                const string longLine = "为岛上歌词保留整行文字和移动中的逐字高亮";
                                var sample = app.Settings.Copy();
                                sample.Style = CompactStyle.Notch;
                                sample.NotchAutoWidth = false;
                                sample.NotchWidth = 260;
                                sample.ClickToExpand = true;
                                sample.NotchMusic = sample.MusicCompactCover = sample.MusicSimulatedKaraoke = true;
                                sample.MusicText = CompactMusicText.Lyrics;
                                sample.MusicTrackNotice = false;
                                sample.MusicTrackNoticeInPart = false;
                                panel.SetExpanded(false);
                                app.UpdateSettings(sample);
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                SetSong("长歌词", "long");
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                var marquee = Marquee();
                                if (marquee is null || ((IPanelMarquee)marquee).Text != longLine ||
                                    marquee.GetType().GetField("_words", PrivateInstance)?.GetValue(marquee) is null)
                                    errors.Add("The registered compact music slot lost its whole caption or simulated word timings.");
                                Capture("music-compact-karaoke", CompactStyle.Notch, false);

                                sample = sample.Copy();
                                sample.MusicTrackNotice = true;
                                sample.MusicTrackNoticeInPart = true;
                                app.UpdateSettings(sample);
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                SetSong("区域切歌", "inline");
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                if (Marquee() is not IPanelMarquee title || !title.Text.Contains("区域切歌", StringComparison.Ordinal) || TrackWindow() is not null)
                                    errors.Add("An in-part cue did not temporarily replace the lyric with the new song title.");
                                Capture("music-compact-track-in-part", CompactStyle.Notch, false);
                                for (int retry = 0; retry < 25 && (Marquee() as IPanelMarquee)?.Text != longLine; ++retry)
                                    await Task.Delay(200, timeout.Token);
                                if ((Marquee() as IPanelMarquee)?.Text != longLine)
                                    errors.Add("The compact lyric did not return when the in-part track cue expired.");

                                sample = sample.Copy();
                                sample.MusicTrackNoticeInPart = false;
                                app.UpdateSettings(sample);
                                await app.Plugins!.SetEnabledAsync("brimdeck.notices", false);
                                if (app.Plugins.GetProvider<INoticesDesktop>() is not null)
                                    errors.Add("The music cue fixture could not isolate itself from the notices package.");
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                SetSong("全岛切歌", "island");
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                if (TrackWindow() is not { } prompt || shell.HoverZone.Visibility != Visibility.Hidden)
                                    errors.Add("The whole-island music cue did not take the registered compact surface.");
                                else if (VisualTreeHelper.GetChild(prompt, 0) is FrameworkElement overlay)
                                {
                                    string file = "music-compact-track-island.png";
                                    string path = Path.Combine(output, file);
                                    var bitmap = Render(overlay);
                                    using (var stream = File.Create(path))
                                    {
                                        var encoder = new PngBitmapEncoder();
                                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                                        encoder.Save(stream);
                                    }
                                    frames.Add(new { file, width = bitmap.PixelWidth, height = bitmap.PixelHeight, hash = Hash(path) });
                                    Console.WriteLine($"PASS {file} ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
                                }
                                for (int retry = 0; retry < 25 && TrackWindow() is not null; ++retry)
                                    await Task.Delay(200, timeout.Token);
                                if (TrackWindow() is not null || shell.HoverZone.Visibility != Visibility.Visible)
                                    errors.Add("The whole-island track cue did not retire and restore the compact window.");

                                sample = app.Settings.Copy();
                                sample.MusicTrackNotice = false;
                                sample.MusicText = CompactMusicText.None;
                                app.UpdateSettings(sample);
                                await SettleAsync(app.Dispatcher, timeout.Token);
                                var coverOnly = Visuals(shell.CompactHost).OfType<FrameworkElement>().OfType<IDesktopCompactLeadingView>().Single();
                                if (coverOnly.LeadingCompactView is not { ActualWidth: > 0, ActualHeight: > 0 } leadingCover || Marquee() is not null)
                                    errors.Add("The cover-only Notch did not retain its cover apart from the disabled caption.");
                                else
                                {
                                    var point = leadingCover.TranslatePoint(new Point(leadingCover.ActualWidth / 2, leadingCover.ActualHeight / 2), shell.Stage);
                                    var hit = Method(panel, "HoveredCompactPart").Invoke(panel, [point]);
                                    if (hit is not ValueTuple<List<List<FrameworkElement>>, string?> hovered || hovered.Item2 != ContributionIds.Pages[DeckPage.Music])
                                        errors.Add("The standalone music cover must target the music page when hovered.");
                                    var surfaceType = typeof(RegisteredPanelWindow).GetNestedType("PromptSurface", BindingFlags.NonPublic)!;
                                    var promptSurface = (IDesktopPromptSurface)Activator.CreateInstance(surfaceType,
                                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [panel], null)!;
                                    if (promptSurface.CompactBounds("brimdeck.music.compact") is not null)
                                        errors.Add("The standalone music cover must stay outside the contextual prompt span.");
                                    Capture("music-compact-cover-only", CompactStyle.Notch, false);
                                }

                                FrameworkElement? Marquee() => Visuals(shell.CompactHost).OfType<FrameworkElement>().FirstOrDefault(item => item is IPanelMarquee);
                                Window? TrackWindow() => app.Windows.OfType<Window>().FirstOrDefault(window => window.Title == "BrimDeck music" && window.IsVisible);
                                void SetSong(string title, string songId)
                                {
                                    var next = Activator.CreateInstance(snapshotType,
                                    [
                                        title, "纸灯乐队", "海边来信", (TimeSpan?)TimeSpan.FromSeconds(83), (TimeSpan?)TimeSpan.FromSeconds(232),
                                        Enum.Parse(Nullable.GetUnderlyingType(snapshotType.GetConstructors().Single().GetParameters()[5].ParameterType)!, "Playing"), true, true, true, true, "demo:" + songId, cover, true, true,
                                        false, Enum.Parse(Nullable.GetUnderlyingType(snapshotType.GetConstructors().Single().GetParameters()[15].ParameterType)!, "List"), null, "[01:20.00]" + longLine + "\n[02:10.00]下一行", DateTimeOffset.UtcNow,
                                        false, 0d, false, false, null, null, true, true
                                    ]);
                                    snapshotField.SetValue(source, next);
                                    (changed.GetValue(package) as Action)?.Invoke();
                                }
                            }
                        }
                        finally { sourceField.SetValue(package, null); }
                    }

                    async Task VerifyCompactAttention()
                    {
                        var notices = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        var agents = app.Plugins?.GetProvider<IAgentDesktop>() ?? throw new InvalidOperationException("The agent package is absent.");
                        var now = DateTimeOffset.UtcNow;
                        var sample = app.Settings.Copy();
                        sample.Style = CompactStyle.Notch;
                        sample.NotchEdge = ScreenEdge.Top;
                        sample.NotchAutoWidth = true;
                        sample.NoticesPage = sample.NotchNotices = sample.NoticeStripAgents = sample.NoticeStripIcons = true;
                        sample.NoticeAgentsMerged = false;
                        panel.SetExpanded(false);
                        app.UpdateSettings(sample);
                        var sessions = new AgentSession[]
                        {
                            new("codex", "Codex", "compare-codex", AgentState.Working, "Release build", "", "", now.AddMinutes(-2), now) { Since = now.AddMinutes(-2) },
                            new("cursor", "Cursor", "compare-cursor", AgentState.Done, "Docs", "", "", now.AddMinutes(-4), now.AddSeconds(-20)),
                            new("claude", "Claude Code", "compare-claude", AgentState.Working, "QA", "", "", now.AddMinutes(-3), now.AddSeconds(-5))
                        };
                        agents.Restore(sessions);
                        foreach (string name in new[] { "Build", "Mail", "Tests", "CI", "Calendar", "Reviews" })
                            notices.Post(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal(name),
                                AppName = name, InstanceKey = "compact-" + name, Title = name + " changed", Category = NoticeCategory.Info });
                        var icons = app.Plugins?.GetProvider<IDesktopIconSource>();
                        string[] references = [.. sessions.Select(session => "agent:" + session.Harness).Distinct(StringComparer.Ordinal)];
                        for (int attempt = 0; attempt < 30 && references.Any(reference => icons?.GetIcon(reference, out _) is null); attempt++)
                            await Task.Delay(65, timeout.Token);
                        attentionIconAssets = references.Select(reference => new
                        {
                            reference, decoded = icons?.GetIcon(reference, out _) is not null
                        }).ToArray();
                        await SettleAsync(app.Dispatcher, timeout.Token);

                        FrameworkElement Attention()
                        {
                            var slots = Visuals(shell.CompactHost).OfType<FrameworkElement>().ToArray();
                            if (slots.Any(element => element.GetType().Name == "AgentCompactPanel"))
                                errors.Add("The generic Agent shortcut remained visible beside the merged attention provider.");
                            return slots.Single(element => element.GetType().Name == "NoticeCompactPanel");
                        }
                        Canvas[] Stacks(FrameworkElement attention) => Visuals(attention).OfType<Canvas>().Where(canvas => !canvas.IsHitTestVisible).ToArray();
                        void Require(bool condition, string result)
                        {
                            if (condition) Console.WriteLine("PASS " + result);
                            else errors.Add(result);
                        }
                        var separate = Attention();
                        var views = Stacks(separate);
                        Require(views.Length == 2 && views[0].Children.Count == 3 && views[1].Children.Count == 5,
                            "separate attention contains three session icons and the five newest application icons");
                        Require(Visuals(separate).OfType<FrameworkElement>().Count(element => element.GetType().Name == "AttentionWords") == 2,
                            "separate attention describes the running sessions and displays the unread total");
                        Capture("attention-apart", CompactStyle.Notch, false);

                        var metrics = ((IDesktopCompactView)separate).CompactMetrics;
                        var provider = (IDesktopCompactView)separate;
                        provider.ArrangeCompactRow(metrics.PreferredWidth - 1);
                        Require(Stacks(separate).Length == 2 && Stacks(separate)[0].Children.Count == 3 &&
                            Visuals(separate).OfType<FrameworkElement>().Count(element => element.GetType().Name == "AttentionWords") == 1,
                            "the middle attention level keeps all icons and gives up the agent wording first");
                        provider.ArrangeCompactRow(metrics.MinimumWidth);
                        Require(Stacks(separate).Length == 2 && Stacks(separate).All(stack => stack.Children.Count == 1),
                            "the last separate attention level retains one icon per group and the unread total");
                        provider.ArrangeCompactRow(double.PositiveInfinity);
                        sample = app.Settings.Copy();
                        sample.NoticeAgentsMerged = true;
                        app.UpdateSettings(sample);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var merged = Attention();
                        Require(Stacks(merged).Length == 1 && Stacks(merged)[0].Children.Count == 5, "merged attention is one five-icon stack");
                        Capture("attention-merged", CompactStyle.Notch, false);

                        using (var payload = JsonDocument.Parse("""{"session_id":"compare-claude","hook_event_name":"PermissionRequest","tool_name":"Read","tool_input":{"file_path":"fixture.txt"}}"""))
                        {
                            var hook = BrimDeck.Protocol.AgentHook.Plan(BrimDeck.Protocol.AgentHookFormats.Claude, "claude", "Claude Code", payload.RootElement, chinese: true);
                            var receipt = await agents.HandleAsync(hook.Report!, timeout.Token);
                            await SettleAsync(app.Dispatcher, timeout.Token);
                            var words = Visuals(Attention()).OfType<FrameworkElement>().Single(item => item.GetType().Name == "AttentionWords");
                            var runs = Field<System.Collections.IList>(words, "_runs");
                            var first = (runs[0] as System.Runtime.CompilerServices.ITuple)?[0] as string;
                            Require(receipt.Reply.Result == BrimDeck.Protocol.NoticeResults.Accepted && first is "待批准" or "Approval",
                                "a real agent permission report puts the waiting state ahead of the unread total in the merged stack");
                            Capture("attention-merged-waiting", CompactStyle.Notch, false);
                        }

                        sample = app.Settings.Copy();
                        sample.NotchHeight = 38;
                        app.UpdateSettings(sample);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        Require(((IDesktopCompactView)Attention()).CompactMetrics.Height > metrics.Height, "a tall Notch scales attention ink and rings");
                        Capture("attention-merged-tall", CompactStyle.Notch, false);

                        sample = app.Settings.Copy();
                        sample.NotchHeight = 32;
                        sample.NotchSummary = sample.NotchMusic = sample.NotchEqualizer = sample.NotchClock = sample.NotchTransfer = false;
                        sample.NotchAgenda = sample.NotchWeather = sample.NotchDevices = sample.NotchMonitor = false;
                        sample.NotchAutoWidth = false;
                        sample.NotchWidth = CollapsedLimits.NotchWidthMin;
                        app.UpdateSettings(sample);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        Require(Stacks(Attention()).Length == 1 && Stacks(Attention())[0].Children.Count == 1,
                            "a fixed narrow Notch applies the one-icon level through the host's actual row allocation");
                        panel.UpdateLayout();
                        int idleLayoutPasses = 0;
                        EventHandler layout = (_, _) => idleLayoutPasses++;
                        shell.Stage.LayoutUpdated += layout;
                        try { await Task.Delay(600, timeout.Token); }
                        finally { shell.Stage.LayoutUpdated -= layout; }
                        Require(idleLayoutPasses <= 3, $"fixed-width attention settles when idle ({idleLayoutPasses} layout passes in 600 ms)");
                        Capture("attention-narrow-notch", CompactStyle.Notch, false, detail: new { idleLayoutPasses, sampleMilliseconds = 600 });

                        sample = app.Settings.Copy();
                        sample.NotchEdge = ScreenEdge.Left;
                        app.UpdateSettings(sample);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        Require(Stacks(Attention()).Length == 1 && Stacks(Attention())[0].Children.Count == 1,
                            "side Notch compresses the stack to a single icon beside the unread number");
                        Capture("attention-side-notch", CompactStyle.Notch, false);
                    }

                    async Task VerifyNoticeAgendaAddon()
                    {
                        var plugins = app.Plugins!;
                        var notices = plugins.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        var agenda = plugins.GetProvider<IAgendaDesktop>()?.Data ?? throw new InvalidOperationException("The agenda package is absent.");
                        var sample = app.Settings.Copy();
                        sample.Style = CompactStyle.Notch;
                        sample.NotchEdge = ScreenEdge.Top;
                        sample.NoticesPage = sample.AgendaPage = sample.AgendaFromNotices = true;
                        sample.NoticeIsland = false;
                        sample.NoticesWidth = 760; sample.NoticesHeight = 280;
                        app.UpdateSettings(sample);
                        var date = DateTime.Today.AddDays(2);
                        var posted = notices.Post(new NoticeInput
                        {
                            Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("fixture-event"), AppName = "Meeting fixture",
                            InstanceKey = "notice-agenda-addon-fixture", Title = "发布评审会议",
                            Body = $"{date.Month}月{date.Day}日 下午3点召开会议，复查发布计划。"
                        });
                        var notice = posted.Notice ?? throw new InvalidOperationException("The synthetic calendar note was not accepted.");
                        string route = ContributionIds.Pages[DeckPage.Notices];
                        const string agendaPackage = "brimdeck.agenda";
                        string pencilName = Loc.T("修改日期和时间", "Change the date and time");
                        Button? Button(string name) => Visuals(shell.PageHost).OfType<Button>()
                            .FirstOrDefault(button => button.IsVisible && AutomationProperties.GetName(button) == name);
                        FrameworkElement? Editor() => Visuals(shell.PageHost).OfType<FrameworkElement>()
                            .FirstOrDefault(element => element.IsVisible && element.GetType().Name == "NoticeAgendaForm");
                        IDesktopPageInteraction View() => Visuals(shell.PageHost).OfType<IDesktopPageInteraction>().Single();
                        panel.OpenFromHotkey(route);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (Button(pencilName) is not { } edit)
                        { errors.Add("The actual registered Notices page did not mount the Agenda time strip."); return; }
                        Capture("notice-agenda-strip", CompactStyle.Notch, true, route);
                        edit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (Editor() is not { } form || !View().Holds(true))
                        { errors.Add("The Agenda pencil did not mount the original shared form or hold the panel while editing."); return; }
                        var noticeView = (FrameworkElement)View();
                        var focus = Field<Border>(noticeView, "_focus");
                        if (Visuals(focus).OfType<FrameworkElement>().Any(element => element.IsVisible &&
                            (element is TextBlock block && block.Text == notice.Title || element is TextBox box && box.Text == notice.Title)))
                            errors.Add("The Agenda form in a short panel should take the place of the hero.");
                        Capture("notice-agenda-editor-short", CompactStyle.Notch, true, route);
                        var title = Visuals(form).OfType<TextBox>().FirstOrDefault(box => box.IsVisible && box.Focusable &&
                            (box.Text.Contains(notice.Title, StringComparison.Ordinal) || box.Text.Contains("复查发布计划", StringComparison.Ordinal)));
                        if (title is null)
                        { errors.Add("The day planner form lost the notification's original title."); return; }
                        title.Text = "Fixture calendar event";
                        var add = Button(Loc.T("加入日程", "Add event"));
                        if (add is null) { errors.Add("The real event editor has no submit action."); return; }
                        add.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (Editor() is not null || !agenda.Book.Events.Any(item => item.Title == "Fixture calendar event" &&
                            item.Source?.NoticeId == notice.Id && item.Start.Date == date && item.Start.Hour == 15))
                            errors.Add("The Agenda form did not save the recognized time, edited name and original source in the independent package book.");
                        Capture("notice-agenda-added", CompactStyle.Notch, true, route);
                        var undo = Button(Loc.T("撤销加入日程", "Remove the added event"));
                        if (undo is null) errors.Add("The added event should expose an undo action.");
                        else
                        {
                            undo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                            await SettleAsync(app.Dispatcher, timeout.Token);
                            if (agenda.Book.Events.Any(item => item.Source?.NoticeId == notice.Id))
                                errors.Add("Undo should remove the event linked to the notification.");
                        }
                        panel.SetExpanded(false);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        panel.OpenFromHotkey(route);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (Button(pencilName) is null) errors.Add("A retained Notices page must reacquire its Agenda addon when reopened.");

                        await app.SetPluginEnabled(agendaPackage, false);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (Button(pencilName) is not null) errors.Add("Disabling Agenda should remove its widgets from the still-open Notices page.");
                        await app.SetPluginEnabled(agendaPackage, true);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (Button(pencilName) is null) errors.Add("Reenabling Agenda should restore its widgets in the still-open Notices page.");
                        panel.SetExpanded(false);
                    }

                    async Task VerifyAgentSessionPage()
                    {
                        var notices = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        var agents = app.Plugins?.GetProvider<IAgentDesktop>() ?? throw new InvalidOperationException("The agent package is absent.");
                        var sample = app.Settings.Copy();
                        sample.NotchEdge = ScreenEdge.Top;
                        sample.NoticesWidth = 760;
                        sample.NoticesHeight = 310;
                        app.UpdateSettings(sample);
                        var now = DateTimeOffset.UtcNow;
                        var session = new AgentSession("codex", "Codex", "compare-turns", AgentState.Done, "Release branch",
                            "Verify the documentation", "The current turn passed.", now.AddMinutes(-12), now)
                        {
                            Title = "Release documentation review",
                            Turns =
                            [
                                new AgentTurn("Earlier review", now.AddMinutes(-10), now.AddMinutes(-8), AgentTurnEnd.Done, "The older turn passed."),
                                new AgentTurn("Verify the documentation", now.AddMinutes(-3), now, AgentTurnEnd.Done, "The current turn passed.")
                            ]
                        };
                        agents.Restore([session, .. agents.All]);
                        string key = "agent-session:codex:compare-turns";
                        notices.Post(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("fixture-agent"),
                            AppName = "Codex", InstanceKey = "compare-turn-report", ReplaceKey = BrimDeck.Protocol.AgentKeysWire.Done("codex", "compare-turns"),
                            Title = "This hook belongs to the session", Body = "It should not get its own row", Category = NoticeCategory.Success });
                        string route = ContributionIds.Pages[DeckPage.Notices];
                        panel.OpenFromHotkey(route);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var list = Visuals(shell.PageHost).OfType<ListBox>().Single();
                        Notice? ListNotice(object item) => item.GetType().GetProperty("Notice")?.GetValue(item) as Notice;
                        var items = list.Items.Cast<object>().ToArray();
                        var row = items.SingleOrDefault(item => ListNotice(item)?.Id == key);
                        if (row is null || items.Any(item => ListNotice(item)?.InstanceKey == "compare-turn-report"))
                        {
                            errors.Add("The live session should replace its hook notices in the original grouped list.");
                            panel.SetExpanded(false);
                            return;
                        }
                        list.SelectedItem = row;
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (!Visuals(shell.PageHost).OfType<TextBox>().Any(part => part.Text == "The current turn passed."))
                            errors.Add("The current session focus did not show the most recent turn reply.");
                        Capture("agent-session-current", CompactStyle.Notch, true, route);

                        var turns = Visuals(shell.PageHost).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "notices.session.turns");
                        turns.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var earlier = Visuals(shell.PageHost).OfType<Button>().SingleOrDefault(button => AutomationProperties.GetAutomationId(button) == "notices.session.turn.1");
                        if (earlier is null) errors.Add("The turns action did not replace the list with its newest-first history.");
                        else
                        {
                            earlier.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            await SettleAsync(app.Dispatcher, timeout.Token);
                            if (!Visuals(shell.PageHost).OfType<TextBox>().Any(part => part.Text == "The older turn passed."))
                                errors.Add("Selecting an earlier turn did not show its stored reply.");
                            Capture("agent-session-earlier-turn", CompactStyle.Notch, true, route);
                        }
                        var page = Visuals(shell.PageHost).OfType<IDesktopPageInteraction>().Single();
                        if (!page.Escape() || !Visuals(shell.PageHost).OfType<ListBox>().Any())
                            errors.Add("Escape did not return from turn history to the same session in the notices list.");
                        var delete = Visuals(shell.PageHost).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "notices.session.delete");
                        delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (agents.All.Any(item => item.Id == "compare-turns") ||
                            notices.Hub.Notices.Any(item => item.InstanceKey == "compare-turn-report"))
                            errors.Add("Deleting a session must remove the session and its associated hook notices.");
                        panel.SetExpanded(false);
                    }

                    async Task VerifyPopulatedNotices()
                    {
                        var notices = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        panel.SetExpanded(false);
                        string noticePage = ContributionIds.Pages[DeckPage.Notices];
                        panel.OpenFromHotkey(noticePage);
                        notices.Post(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("comparison"), AppName = "Build monitor",
                            InstanceKey = "compare-build", Title = "构建通过", Body = "完整的离线包已生成。", Category = NoticeCategory.Info });
                        notices.Post(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("comparison"), AppName = "Build monitor",
                            InstanceKey = "compare-check", Title = "部署检查", Body = "仅运行本机固定数据验证。", Category = NoticeCategory.Info });
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var list = Visuals(shell.PageHost).OfType<ListBox>().Single();
                        bool HasTitle() => Visuals(shell.PageHost).Any(element => element switch
                        {
                            TextBlock { FontSize: 19, Text: "部署检查" } => true,
                            TextBox { FontSize: 19, Text: "部署检查", IsReadOnly: true } => true,
                            _ => false
                        });
                        if (list.Items.Count != 2 || !HasTitle())
                            errors.Add("The notices page did not show its newest notice in the focus and both notices in the list.");
                        Capture("panel-notices-populated", CompactStyle.Line, true, noticePage);
                        var search = Visuals(shell.ToolbarHost).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "notices.search");
                        var page = Visuals(shell.PageHost).OfType<FrameworkElement>().Single(element => element.GetType().Name == "NoticePageView");
                        var focus = Field<Border>(page, "_focus").Child;
                        search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var query = Visuals(shell.ToolbarHost).OfType<TextBox>().Single(text => AutomationProperties.GetAutomationId(text) == "notices.search.query");
                        if (searchMotion)
                        {
                            var host = Field<Grid>(page, "_searchHost");
                            double target = (double)host.GetAnimationBaseValue(FrameworkElement.WidthProperty);
                            double largest = 0;
                            for (int i = 0; i < 8 && largest < target - 2; i++)
                            {
                                await Task.Delay(15, timeout.Token);
                                largest = Math.Max(largest, host.ActualWidth);
                                if (largest > NoticeToolbarFit.SearchButton + 6) break;
                            }
                            if (!(largest > NoticeToolbarFit.SearchButton + 2 && largest < target - 2))
                                errors.Add($"The notice search did not sample the original growth from the magnifier ({largest:0.0} of {target:0.0} DIPs).");
                            Method(page, "CloseSearch").Invoke(page, null);
                            double moment = host.ActualWidth;
                            await Task.Delay(25, timeout.Token);
                            if (host.ActualWidth > moment + .5)
                                errors.Add("Closing an in-flight search box did not start shrinking from its current width.");
                            Method(page, "OpenSearch").Invoke(page, null);
                            await SettleAsync(app.Dispatcher, timeout.Token);
                            if (!ReferenceEquals(Field<TextBox>(page, "_search"), query))
                                errors.Add("Reversing a search transition must keep the same IME-capable editor.");
                        }
                        query.Text = "构建";
                        query.Text = "部署";
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (list.Items.Count != 1 || !ReferenceEquals(focus, Field<Border>(page, "_focus").Child)
                            || !HasTitle())
                            errors.Add("Searching should filter the list while leaving the current notice in focus.");
                        Console.WriteLine($"Search focus: loaded={query.IsLoaded}, visible={query.IsVisible}, enabled={query.IsEnabled}, focusable={query.Focusable}, owner={ReferenceEquals(Window.GetWindow(query),panel)}, active={panel.IsActive}, expanded={panel.Expanded}, toolbar={query.IsDescendantOf(shell.ToolbarHost)}, focused={System.Windows.Input.Keyboard.FocusedElement?.GetType().FullName}, search={Field<bool>(page, "_searching")}");
                        if (!query.IsKeyboardFocusWithin)
                        {
                            Console.WriteLine($"Search focus diagnostic: Activate()={panel.Activate()}, cursorReadable={ReadCursor(out _)}");
                            errors.Add("Opening the search did not give the real editor input focus.");
                        }
                        if (!Visuals(list).OfType<TextBlock>().SelectMany(text => text.Inlines.OfType<System.Windows.Documents.Run>())
                            .Any(run => run.Text == "部署" && run.Background is not null))
                            errors.Add("The search results did not highlight the matched characters.");
                        Capture("panel-notices-search", CompactStyle.Line, true, noticePage);
                        var clear = Visuals(shell.ToolbarHost).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "notices.search.clear");
                        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (!ReferenceEquals(Field<TextBox>(page, "_search"), query) || query.Text.Length != 0 || list.Items.Count != 2)
                            errors.Add("Clear must empty the editor and restore the list while retaining the search field.");
                        ((IDesktopPageInteraction)page).PressedAt(list);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (!search.IsVisible || !panel.Expanded)
                            errors.Add("Pressing outside an empty search must restore the magnifier without closing the notices page.");
                    }

                    async Task VerifyPopulatedShelf()
                    {
                        var workspace = app.Plugins?.GetProvider<IShelfDesktop>()?.Workspace
                            ?? throw new InvalidOperationException("The shelf package is absent.");
                        var sample = app.Settings.Copy();
                        sample.ShelfShown = ShelfShown.Both;
                        sample.ShelfArrangement = ShelfArrangement.Split;
                        sample.ShelfClipView = ClipView.Three;
                        sample.ShelfFileView = FileView.Two;
                        sample.ClipboardWidth = 680; sample.ClipboardHeight = 280;
                        app.UpdateSettings(sample);
                        const string phrase = "发布说明已完成";
                        const string transfer = "Release-notes.txt";
                        var now = DateTimeOffset.UtcNow;
                        var clipCategory = new ShelfCategory { Name = "发布笔记", Color = "#9CB9FF" };
                        var fileCategory = new ShelfCategory { Name = "交付材料", Color = "#98DBB0" };
                        workspace.Data.ClipCategories.Add(clipCategory);
                        workspace.Data.FileCategories.Add(fileCategory);
                        workspace.Data.Clips.AddRange(
                        [
                            new ClipEntry { Text = phrase, Kind = ClipKind.Text, Copied = now, Manual = true, Categories = [ShelfData.Favorites, clipCategory.Id] },
                            new ClipEntry { Text = "https://docs.example.invalid/releases", Kind = ClipKind.Link, Copied = now.AddMinutes(-5), Categories = [clipCategory.Id] },
                            new ClipEntry { Text = "dotnet test", Kind = ClipKind.Code, Copied = now.AddMinutes(-10), Categories = [ShelfData.Favorites] }
                        ]);
                        string[] files = [Path.Combine(temporary.FullName, transfer), Path.Combine(temporary.FullName, "Validation-summary.txt")];
                        foreach (string file in files) File.WriteAllText(file, "fixture-only transfer document");
                        workspace.AddFiles(files, fileCategory.Id);
                        workspace.Edited();
                        string page = ContributionIds.Pages[DeckPage.Clipboard];
                        panel.OpenFromHotkey(page);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var words = Visuals(shell.PageHost).OfType<TextBlock>().Where(block => block.IsVisible && block.ActualWidth > 0 && block.ActualHeight > 0)
                            .Select(block => new System.Windows.Documents.TextRange(block.ContentStart,block.ContentEnd).Text).ToArray();
                        bool transferRow = Visuals(shell.PageHost).OfType<Border>().Any(row => row.IsVisible && row.ActualWidth > 0 &&
                            AutomationProperties.GetName(row) == transfer && Visuals(row).OfType<TextBlock>()
                                .Where(block => block.IsVisible).Select(block => new System.Windows.Documents.TextRange(block.ContentStart,block.ContentEnd).Text)
                                .Any(value => value == Path.GetFileNameWithoutExtension(transfer)) && Visuals(row).OfType<TextBlock>()
                                .Any(block => block.IsVisible && block.Text == Path.GetExtension(transfer)));
                        if (!words.Any(value => value.Contains(phrase, StringComparison.Ordinal)) || !transferRow)
                            errors.Add("The populated Shelf did not show clipboard phrases and files in the actual panel.");
                        Capture("panel-shelf-populated-split", CompactStyle.Line, true, page,
                            detail: new { shelfArrangement = "split", clips = workspace.Data.Clips.Count, files = workspace.Data.Files.Count });
                    }

                    async Task VerifyQuotaNotice()
                    {
                        var plugins = app.Plugins!;
                        var notices = plugins.GetProvider<INoticesDesktop>()!;
                        var usage = plugins.GetProvider<IDesktopNoticeMarkSource>()
                            ?? throw new InvalidOperationException("The Usage package did not register its quota notification visual.");
                        var quota = new AppEntry { DisplayName = "Fixture Quota", QuotaSource = ProviderId.Claude, Enabled = false };
                        var sample = app.Settings.Copy();
                        sample.Apps.Add(quota);
                        sample.QuotaRingRemaining = false;
                        sample.NotchEdge = ScreenEdge.Top;
                        sample.NotchAutoWidth = true;
                        sample.NoticeIsland = sample.NoticesPage = true;
                        sample.NoticeStripIcons = sample.NotchNotices = true;
                        sample.NoticeAgentsMerged = sample.NoticeRespectFocus = false;
                        foreach (var previous in notices.Hub.Notices.ToArray()) notices.Delete(previous);
                        app.UpdateSettings(sample);
                        await SettleAsync(app.Dispatcher, timeout.Token);

                        var postQuota = Method(usage, "PostQuotaNotice");
                        var riseType = postQuota.GetParameters()[0].ParameterType;
                        var metricType = riseType.GetConstructors().Single().GetParameters()[1].ParameterType;
                        var metricKind = metricType.GetConstructors().Single().GetParameters()[0].ParameterType;
                        var metric = Activator.CreateInstance(metricType, Enum.Parse(metricKind, "Percent"), "Quota window")!;
                        var rise = Activator.CreateInstance(riseType, quota, metric, 42d)!;
                        postQuota.Invoke(usage, [rise, app.Settings]);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        string expectedIcon = $"quota:{quota.InstanceId:N}:42";
                        var notice = notices.Hub.Notices.SingleOrDefault(item => item.IconRef == expectedIcon);
                        if (notice is null) throw new InvalidOperationException("The quota producer dropped the source reference or its used share.");

                        bool HasMark(DependencyObject parent, string slot) => Visuals(parent).Any(candidate =>
                            AutomationProperties.GetAutomationId(candidate) == "usage.quota.notice.mark." + slot);
                        var overlay = app.Windows.OfType<Window>().SingleOrDefault(window => window.Title == "BrimDeck notices" && window.IsVisible);
                        if (overlay?.Content is not FrameworkElement stage || !HasMark(stage, "island"))
                            errors.Add("The Usage ring was absent from the whole-island quota notice.");
                        else
                        {
                            string file = "quota-notice-island.png";
                            string path = Path.Combine(output, file);
                            var bitmap = Render((FrameworkElement)VisualTreeHelper.GetChild(overlay, 0));
                            using (var stream = File.Create(path))
                            {
                                var encoder = new PngBitmapEncoder();
                                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                                encoder.Save(stream);
                            }
                            frames.Add(new { file, width = bitmap.PixelWidth, height = bitmap.PixelHeight, hash = Hash(path) });
                            Console.WriteLine("PASS " + file);
                        }
                        notices.DismissPresentation(notice.InstanceKey);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        // Withdraw closes the attention visual; a new unread record verifies the persistent compact badge.
                        notices.Post(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = notice.AppKey, AppName = notice.AppName,
                            InstanceKey = "quota-compact-fixture", IconRef = expectedIcon, Title = notice.Title, Level = NoticeLevel.Silent });
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (!HasMark(shell.CompactHost, "compact")) errors.Add("The Usage ring was absent from the compact unread stack.");
                        Capture("quota-notice-compact", CompactStyle.Notch, false);
                        string page = ContributionIds.Pages[DeckPage.Notices];
                        panel.OpenFromHotkey(page);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (!HasMark(shell.PageHost, "page")) errors.Add("The Usage ring was absent from the Notifications page.");
                        Capture("quota-notice-page", CompactStyle.Notch, true, page);
                    }

                    async Task VerifyNoticeReplyEditor()
                    {
                        var notice = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        var desktop = Field<IDesktopPlatform>(notice, "_desktop");
                        var type = notice.GetType().Assembly.GetType("BrimDeck.Notices.NoticeReplyEditor", throwOnError: true)!;
                        string? sent = null;
                        int sends = 0;
                        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                        Func<string, Task<string?>> transport = words => { sends++; sent = words; return result.Task; };
                        Action noop = () => { };
                        var editor = Activator.CreateInstance(type, PrivateInstance, null,
                            [desktop.Controls(null), "Release Room", transport, noop, noop, (Action<Exception>)(ex => errors.Add(ex.Message))], null)!;
                        T Property<T>(object owner, string name) => (T)owner.GetType().GetProperty(name, PrivateInstance)!.GetValue(owner)!;
                        var root = Property<Grid>(editor, "Root");
                        var box = Property<TextBox>(editor, "Box");
                        var note = Property<TextBlock>(editor, "Note");
                        root.Width = 310;
                        root.Measure(new Size(310, 110));
                        root.Arrange(new Rect(0, 0, 310, root.DesiredSize.Height));
                        var send = Visuals(root).OfType<Button>().Single();
                        if (box.AcceptsReturn || box.MinHeight != 32 || box.MaxHeight != 70 || box.MaxLength != 2000 ||
                            send.Width != 32 || send.IsEnabled)
                            errors.Add("The original reply field must be 32–70 DIPs, single-enter and 2,000 characters, with the 32-DIP disabled glyph pill.");
                        box.Text = "  Test draft from this fixture  ";
                        var task = (Task)Method(editor, "SendAsync").Invoke(editor, null)!;
                        await (Task)Method(editor, "SendAsync").Invoke(editor, null)!;
                        if (!box.IsReadOnly || send.IsEnabled || root.Opacity != .6 || sends != 1 || sent != "Test draft from this fixture")
                            errors.Add("A pending reply must lock entry and prevent duplicate sends.");
                        result.SetResult("Fixture send failure");
                        await task;
                        if (box.IsReadOnly || !send.IsEnabled || box.Text != "  Test draft from this fixture  " ||
                            note.Text != "Fixture send failure" || note.Visibility != Visibility.Visible)
                            errors.Add("A failed reply must show its status and keep the draft available for retry.");

                        root.Measure(new Size(310, 110));
                        root.Arrange(new Rect(0, 0, 310, root.DesiredSize.Height));
                        string file = "notice-reply-failed-draft.png", path = Path.Combine(output, file);
                        var bitmap = Render(root);
                        using (var stream = File.Create(path))
                        {
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(bitmap));
                            encoder.Save(stream);
                        }
                        frames.Add(new { file, width = bitmap.PixelWidth, height = bitmap.PixelHeight, hash = Hash(path), state = "isolated actual reply editor with synthetic transport" });

                        result = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        task = (Task)Method(editor, "SendAsync").Invoke(editor, null)!;
                        result.SetResult(null);
                        await task;
                        if (box.Text.Length != 0 || box.IsReadOnly || send.IsEnabled || note.Text != Loc.T("已发送", "Sent") || note.Visibility != Visibility.Visible)
                            errors.Add("Successful delivery must clear the reply and retain the status once the field is unlocked.");

                        string route = ContributionIds.Pages[DeckPage.Notices];
                        panel.OpenFromHotkey(route);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var page = Visuals(shell.PageHost).OfType<FrameworkElement>().Single(element => element.GetType().Name == "NoticePageView");
                        var findEditor = Method(page, "ReplyEditor");
                        var first = findEditor.Invoke(page, ["Release Room"])!;
                        Property<TextBox>(first, "Box").Text = "draft for Release Room";
                        var other = findEditor.Invoke(page, ["Build Room"])!;
                        var back = findEditor.Invoke(page, ["Release Room"])!;
                        if (ReferenceEquals(first, other) || !ReferenceEquals(first, back) ||
                            Property<TextBox>(other, "Box").Text.Length != 0 || Property<TextBox>(back, "Box").Text != "draft for Release Room")
                            errors.Add("Reply drafts belong to the chat even when the selected message in that chat changes.");
                        panel.SetExpanded(false);
                    }

                    async Task VerifyVerificationCodeStrip()
                    {
                        var notices = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        const string code = "973204";
                        var clipboard = notices.GetType().Assembly.GetType("BrimDeck.Notices.NoticeCodeClipboard", throwOnError: true)!;
                        var format = (DataObject)clipboard.GetMethod("Prepare", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [code])!;
                        int Flag(string key) => format.GetData(key) is MemoryStream stream ? BitConverter.ToInt32(stream.ToArray()) : -1;
                        if (format.GetText(TextDataFormat.UnicodeText) != code ||
                            Flag("ExcludeClipboardContentFromMonitorProcessing") != 1 ||
                            Flag("CanIncludeInClipboardHistory") != 0 || Flag("CanUploadToCloudClipboard") != 0)
                            errors.Add("A copied verification code must carry the original clipboard monitor, history and sync exclusions.");
                        var sample = app.Settings.Copy();
                        sample.NoticesWidth = 940;
                        sample.NoticesHeight = 320;
                        sample.NoticeCodeCopy = sample.NoticeCodes = true;
                        sample.NoticeIsland = false;
                        app.UpdateSettings(sample);
                        var posted = notices.Post(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("otp-fixture"),
                            AppName = "Fixture service", InstanceKey = "otp-fixture", Title = "账户身份验证", Body = "您的验证码是 " + code + "，请勿转告他人。" });
                        string route = ContributionIds.Pages[DeckPage.Notices];
                        panel.OpenFromHotkey(route);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var page = Visuals(shell.PageHost).OfType<FrameworkElement>().Single(element => element.GetType().Name == "NoticePageView");
                        Method(page, "Reveal").Invoke(page, [posted.Notice!.Id]);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        FrameworkElement Strip() => Visuals(shell.PageHost).OfType<FrameworkElement>()
                            .Single(element => AutomationProperties.GetAutomationId(element) == "notices.code.strip");
                        var wide = Strip();
                        static string RenderedWords(TextBlock block)=>new System.Windows.Documents.TextRange(block.ContentStart,block.ContentEnd).Text;
                        var wideWords = Visuals(wide).OfType<TextBlock>().Select(RenderedWords).ToArray();
                        Console.WriteLine($"OTP wide strip width={wide.ActualWidth:0.##}; rendered={JsonSerializer.Serialize(wideWords)}");
                        bool Exposed(DependencyObject visual) => visual switch
                        {
                            TextBlock block => RenderedWords(block).Contains(code, StringComparison.Ordinal),
                            TextBox box => box.Text.Contains(code, StringComparison.Ordinal),
                            _ => false
                        };
                        if (wide.ActualWidth < 300 || !wideWords.Any(value => value.Contains("••••••", StringComparison.Ordinal)) ||
                            Visuals(shell.PageHost).Any(Exposed))
                            errors.Add("The wide masked verification strip should show six dots without disclosing the code in the other page labels.");
                        Capture("notice-code-masked-wide", CompactStyle.Notch, true, route);
                        sample = app.Settings.Copy();
                        sample.NoticesWidth = 460;
                        app.UpdateSettings(sample);
                        if (!panel.Expanded) panel.OpenFromHotkey(route);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var narrow = Strip();
                        var copy = Visuals(narrow).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "notices.code.copy");
                        if (narrow.ActualWidth >= 300 || AutomationProperties.GetName(copy) != Loc.T("复制", "Copy") ||
                            Visuals(narrow).OfType<TextBlock>().Any(block => RenderedWords(block).Contains('•')))
                            errors.Add("The narrow masked code strip should shorten the copy pill and give up the dots.");
                        Capture("notice-code-masked-narrow", CompactStyle.Notch, true, route);
                        panel.SetExpanded(false);
                    }

                    async Task VerifyNoticeLiveClock()
                    {
                        var notices = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        var sample = app.Settings.Copy();
                        sample.NoticeIsland = false;
                        sample.NoticesWidth = 760;
                        app.UpdateSettings(sample);
                        var now = DateTimeOffset.UtcNow;
                        var outcome = notices.Post(new NoticeInput
                        {
                            Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("clock-fixture"), AppName = "Clock fixture",
                            InstanceKey = "notice-stopwatch-fixture", Title = "Fixture stopwatch",
                            Timing = new NoticeTiming { Kind = NoticeTimeKind.Stopwatch, StartsAt = now.AddMinutes(-2) }
                        });
                        string route = ContributionIds.Pages[DeckPage.Notices];
                        panel.OpenFromHotkey(route);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var page = Visuals(shell.PageHost).OfType<FrameworkElement>().Single(element => element.GetType().Name == "NoticePageView");
                        Method(page, "Reveal").Invoke(page, [outcome.Notice!.Id]);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        string prefix = Loc.T("已计时 ", "Running ");
                        var focus = Field<Border>(page, "_focus");
                        var list = Visuals(shell.PageHost).OfType<ListBox>().Single();
                        var line = Visuals(focus).OfType<TextBlock>().SingleOrDefault(text => text.Text.StartsWith(prefix, StringComparison.Ordinal));
                        var row = Visuals(list).OfType<TextBlock>().SelectMany(text => text.Inlines.OfType<System.Windows.Documents.Run>())
                            .FirstOrDefault(run => run.Text.StartsWith(prefix, StringComparison.Ordinal));
                        string? oldFocus = line?.Text, oldRow = row?.Text;
                        await Task.Delay(1350, timeout.Token);
                        if (line is null || line.Text == oldFocus || !Visuals(focus).Contains(line))
                            errors.Add("The live stopwatch in the focus must update in place without reconstructing the page.");
                        if (row is null || row.Text == oldRow)
                            errors.Add("The live stopwatch in the notification list must update alongside its focus.");
                        Capture("notice-live-stopwatch", CompactStyle.Notch, true, route);
                        panel.SetExpanded(false);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var unread = notices.Post(new NoticeInput
                        {
                            Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("hidden-notice-fixture"), AppName = "Fixture",
                            InstanceKey = "notice-after-closed-fixture", Title = "A notice after closing", Category = NoticeCategory.Info
                        });
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        if (unread.Notice is not { Viewed: false })
                            errors.Add("A retained but collapsed Notifications page must never mark a newly arrived notice as seen.");
                    }

                    async Task VerifySpecialNoticeMarks()
                    {
                        var notices = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        panel.SetExpanded(false);
                        await SettleAsync(app.Dispatcher, timeout.Token);
                        var items = new (NoticeInput Input, string Marker)[]
                        {
                            (new()
                            {
                                Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("devices"), AppName = "Devices",
                                InstanceKey = "battery-mark-fixture", Title = "Fixture keyboard", Body = "56%",
                                IconRef = "device:Keyboard:56:1:fixture-battery", Level = NoticeLevel.Plain, Unlisted = true
                            }, "devices.notice.battery.mark"),
                            (new()
                            {
                                Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("fixture-calls"), AppName = "Fixture call",
                                InstanceKey = "call-mark-fixture", Title = "Fixture call", Level = NoticeLevel.Plain, Call = true, Transient = true
                            }, "notices.call.ringing"),
                            (new()
                            {
                                Origin = NoticeOrigin.Test, AppKey = NoticeKeys.Internal("test"), AppName = "Claude Code",
                                InstanceKey = "approval-mark-fixture", Title = "Fixture approval", Level = NoticeLevel.Plain, Transient = true,
                                IconRef = "agent:claude", Awaited = true, ReplaceKey = BrimDeck.Protocol.AgentKeysWire.For("claude", "fixture-approval")
                            }, "notices.agent.state.approval")
                        };
                        foreach (var (input, marker) in items)
                        {
                            var outcome = notices.Post(input);
                            Window? Overlay() => app.Windows.OfType<Window>().SingleOrDefault(window => window.Title == "BrimDeck notices" && window.IsVisible);
                            for (int i = 0; i < 20 && Overlay() is null; i++) await Task.Delay(40, timeout.Token);
                            var overlay = Overlay();
                            if (overlay?.Content is not FrameworkElement stage ||
                                !Visuals(stage).Any(element => AutomationProperties.GetAutomationId(element) == marker))
                            {
                                errors.Add($"Missing contributed island mark {marker} for the {outcome.Receipt} notice.");
                            }
                            else
                            {
                                string file = input.InstanceKey + ".png", path = Path.Combine(output, file);
                                var bitmap = Render((FrameworkElement)VisualTreeHelper.GetChild(overlay, 0));
                                using (var stream = File.Create(path))
                                {
                                    var encoder = new PngBitmapEncoder();
                                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                                    encoder.Save(stream);
                                }
                                frames.Add(new { file, width = bitmap.PixelWidth, height = bitmap.PixelHeight, hash = Hash(path) });
                                Console.WriteLine("PASS " + file);
                            }
                            notices.DismissPresentation(input.InstanceKey);
                            if (outcome.Notice is { } notice) notices.Delete(notice);
                            for (int i = 0; i < 20 && Overlay() is not null; i++) await Task.Delay(40, timeout.Token);
                        }
                    }

                    async Task VerifyNoticeOverlays()
                    {
                        var notices = app.Plugins?.GetProvider<INoticesDesktop>() ?? throw new InvalidOperationException("The notices package is absent.");
                        var cases = new (CompactStyle Style, ScreenEdge Edge)[]
                        {
                            (CompactStyle.Notch, ScreenEdge.Top), (CompactStyle.Notch, ScreenEdge.Bottom),
                            (CompactStyle.Notch, ScreenEdge.Left), (CompactStyle.Notch, ScreenEdge.Right),
                            (CompactStyle.Capsule, ScreenEdge.Top), (CompactStyle.Line, ScreenEdge.Bottom),
                            (CompactStyle.Line, ScreenEdge.Right)
                        };
                        if (promptMotion) cases = [(CompactStyle.Notch, ScreenEdge.Top), (CompactStyle.Capsule, ScreenEdge.Top), (CompactStyle.Line, ScreenEdge.Bottom)];
                        panel.SetExpanded(false);
                        var sample = app.Settings.Copy();
                        sample.NoticeIsland = true;
                        sample.NoticesPage = true;
                        sample.NoticeRespectFocus = false;
                        sample.NoticesPausedUntil = null;
                        if (promptMotion)
                        {
                            sample.NoticeStyles.Flash.Liquid = true;
                            sample.NoticeStyles.Flash.Light = true;
                            sample.NoticeStyles.Flash.Seconds = 4;
                        }
                        sample.NotchAutoWidth = sample.CapsuleAutoWidth = false;
                        sample.CapsuleWidth = 198;
                        sample.CapsuleTop = 400;
                        foreach (var (style, edge) in cases)
                        {
                            sample = sample.Copy();
                            sample.Style = style;
                            sample.NotchEdge = sample.LineEdge = edge;
                            sample.NotchWidth = edge is ScreenEdge.Left or ScreenEdge.Right ? 172 : 226;
                            app.UpdateSettings(sample);
                            await Task.Delay(250, timeout.Token);
                            string name = $"notice-overlay-{style}-{edge}".ToLowerInvariant();
                            var posted = notices.Post(new NoticeInput
                            {
                                Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("comparison-prompt"),
                                AppName = "QQ", InstanceKey = name, Title = "产品群",
                                Body = "小林：评审会改到下午三点", Category = NoticeCategory.Info, Level = NoticeLevel.Glow, Transient = true,
                                IconRef = "glyph:build"
                            });
                            for (int retry = 0; retry < 20 && (Overlay() is null || shell.HoverZone.Visibility != Visibility.Hidden); retry++)
                                await Task.Delay(60, timeout.Token);
                            var overlay = Overlay();
                            if (overlay is null)
                            {
                                string problem = $"{name}: the package overlay did not open. Receipt {posted.Receipt}, present {posted.Present}, level {posted.Notice?.Level}, panel {panel.IsVisible}/{panel.Expanded}/{panel.RenderStyle}.";
                                errors.Add(problem);
                                Console.Error.WriteLine(problem);
                                notices.DismissPresentation(name);
                                continue;
                            }
                            if (overlay.Content is not FrameworkElement stage || overlay.Content is not Canvas)
                                throw new InvalidOperationException("The original layered canvas is missing.");
                            overlay.UpdateLayout();
                            var visual = (FrameworkElement)VisualTreeHelper.GetChild(overlay, 0);
                            var handle = new WindowInteropHelper(overlay).Handle;
                            if (!GetWindowRect(handle, out var bounds)) throw new InvalidOperationException("Could not measure the overlay HWND.");
                            var (frame, shape, screen, dpi) = ((EdgeFrame, CollapsedShape, Rect, double))
                                Method(panel, "Geometry").Invoke(panel, [panel.Settings, style])!;
                            var island = frame.ToScreen(shape.Surface);
                            if (bounds.Left > screen.Left + island.X * dpi + 1 || bounds.Top > screen.Top + island.Y * dpi + 1 ||
                                bounds.Right < screen.Left + island.Right * dpi - 1 || bounds.Bottom < screen.Top + island.Bottom * dpi - 1)
                                errors.Add($"{name}: Overlay HWND does not contain the host island's visual bounds.");
                            var counts = Visuals(stage).OfType<TextBlock>().Count();
                            if ((counts > 0) != (style != CompactStyle.Line))
                                errors.Add($"{name}: the overlay showed {counts} text elements in {style}.");
                            if (!Equals(shell.HoverZone.Visibility, Visibility.Hidden))
                                errors.Add($"{name}: whole-island attention did not hold the panel's own hover zone.");
                            string CaptureFrame(string suffix)
                            {
                                string file = name + suffix + ".png";
                                string path = Path.Combine(output, file);
                                var bitmap = Render(visual);
                                using (var stream = File.Create(path))
                                {
                                    var encoder = new PngBitmapEncoder();
                                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                                    encoder.Save(stream);
                                }
                                string hash = Hash(path);
                                frames.Add(new { file, width = bitmap.PixelWidth, height = bitmap.PixelHeight, hash,
                                    nativeBoundsPixels = new { x = bounds.Left, y = bounds.Top, width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top },
                                    stageVisiblePixels = VisiblePixels(bitmap), state = new { style, edge, island, dpi, textElements = counts,
                                        phase = promptMotion ? Field<double>(overlay, "_t") : (double?)null } });
                                Console.WriteLine($"PASS {file} ({bitmap.PixelWidth}x{bitmap.PixelHeight}, {counts} text elements)");
                                return hash;
                            }

                            if (promptMotion)
                            {
                                var phases = new HashSet<string>(StringComparer.Ordinal);
                                foreach (double goal in new[] { .15, .42, .72 })
                                {
                                    for (int retry = 0; retry < 30 && Field<double>(overlay, "_t") < goal; ++retry)
                                        await Task.Delay(16, timeout.Token);
                                    double actual = Field<double>(overlay, "_t");
                                    if (actual < goal) errors.Add($"{name}: live animation did not reach {goal:F2}s. The last phase was {actual:F2}s.");
                                    phases.Add(CaptureFrame($"-{Math.Round(goal * 1000):000}ms"));
                                }
                                if (phases.Count < 2) errors.Add($"{name}: live animation output did not change over the sampled phases.");
                            }
                            else CaptureFrame("");
                            notices.DismissPresentation(name);
                            for (int retry = 0; retry < 20 && overlay.IsVisible; retry++)
                                await Task.Delay(60, timeout.Token);
                            if (overlay.IsVisible || shell.HoverZone.Visibility != Visibility.Visible)
                                errors.Add($"{name}: withdrawing did not give compact hover back or release its HWND.");
                        }

                        Window? Overlay() => app.Windows.OfType<Window>().SingleOrDefault(window => window.Title == "BrimDeck notices" && window.IsVisible);
                    }

                    void Capture(string name, CompactStyle style, bool expanded, string? page = null, bool peeking = false, object? detail = null)
                    {
                        if (panel.RenderStyle != style || panel.Expanded != expanded || panel.SelectedPageId != page || interaction.PeekActive != peeking)
                            throw new InvalidOperationException($"{name}: actual state was {panel.RenderStyle}, expanded {panel.Expanded}, {panel.SelectedPageId}, peek {interaction.PeekActive}.");
                        panel.UpdateLayout();
                        var stage = shell.Stage;
                        var surface = shell.Surface;
                        var (frame, shape, _, dpi) = ((EdgeFrame, CollapsedShape, Rect, double))Method(panel, "Geometry").Invoke(panel, [panel.Settings, style])!;
                        var surfaceBox = surface.TransformToAncestor(stage).TransformBounds(new Rect(surface.RenderSize));
                        var native = new WindowInteropHelper(panel).Handle;
                        if (!GetWindowRect(native, out var bounds)) throw new InvalidOperationException("Could not read the test panel bounds.");
                        var toolbar = expanded ? InspectToolbar(shell, page == ContributionIds.Pages[DeckPage.Music] && surfaceBox.Width <= 480, name, errors) : null;
                        string file = name + ".png";
                        string path = Path.Combine(output, file);
                        var bitmap = Render(stage);
                        using (var stream = File.Create(path))
                        {
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(bitmap));
                            encoder.Save(stream);
                        }
                        frames.Add(new
                        {
                            file, width = bitmap.PixelWidth, height = bitmap.PixelHeight,
                            dpi = new { x = bitmap.DpiX, y = bitmap.DpiY }, hash = Hash(path),
                            nativeBoundsPixels = new { x = bounds.Left, y = bounds.Top, width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top },
                            stageVisiblePixels = VisiblePixels(bitmap),
                            state = new
                            {
                                style = style.ToString(), currentPage = panel.SelectedPageId, expanded, peek = peeking,
                                edge = frame.Edge.ToString(), layoutDpiScale = dpi,
                                surface = Box(surfaceBox), radius = surface.CornerRadius, shoulder = surface.ShoulderRadius,
                                geometry = shape.Surface, toolbarHeight = shell.ToolbarHost.ActualHeight,
                                pageBodyHeight = shell.PageHost.ActualHeight, pageHeight = shell.ExpandedHost.ActualHeight, toolbar, detail
                            }
                        });
                        Console.WriteLine($"PASS {file} beside {style}, page {page ?? "closed"}, {Box(surfaceBox)}");
                    }
                }
                catch (Exception error) { errors.Add(error.ToString()); Console.Error.WriteLine(error); }
                finally
                {
                    File.WriteAllText(Path.Combine(output, "candidate-render-metadata.json"), JsonSerializer.Serialize(new
                    {
                        capture = promptsOnly ? "WPF RenderTargetBitmap of the actual plugin notice overlay. Native overlay bounds are measured separately."
                            : "WPF RenderTargetBitmap of the actual registered Stage. Native window bounds are measured separately; the PNG excludes the desktop composition, pointer and popup HWNDs.",
                        windowsMotion = originalWindowsMotion,
                        processLocalMotionOverride = (promptMotion || searchMotion) && !originalWindowsMotion,
                        fixture, fixtureSha256 = Hash(fixture), host, hostSha256 = assemblyHash, frames, errors, attentionIconAssets,
                        packages = app.Plugins?.Plugins, packageErrors = app.PackageErrors,
                        measuredPackage = musicOnly ? PackageHash(builtHost, "brimdeck.music", "BrimDeck.Music.dll")
                            : promptsOnly ? PackageHash(builtHost, "brimdeck.notices", "BrimDeck.Notices.dll") : null
                    }, Json));
                    app.Shutdown(errors.Count == 0 ? 0 : 1);
                }
            }, DispatcherPriority.ApplicationIdle);
            int code = app.Run();
            Console.WriteLine($"Isolated WPF host exit code {code}.");
            return code;
        }
        finally
        {
            string crashLog = Path.Combine(temporary.FullName, "data", "crash.log");
            if (File.Exists(crashLog)) File.Copy(crashLog, Path.Combine(output, "test-host-crash.log"), overwrite: true);
            string tempRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (temporary.Parent?.FullName.Equals(tempRoot, StringComparison.OrdinalIgnoreCase) == true && temporary.Name.StartsWith("BrimDeck-panel-render-", StringComparison.Ordinal))
                try { temporary.Delete(true); } catch (IOException) { }
        }
    }

    private static void NotePackageErrors(App app, List<string> errors)
    {
        if (app.Plugins is not { } runtime) throw new InvalidOperationException("The test host did not initialize packages.");
        var current = app.PackageErrors.Select(error => $"{error.Key}: {error.Value}")
            .Concat(runtime.Plugins.Where(info => info.Status is PluginStatus.Failed or PluginStatus.Stopping || info.Error is not null)
                .Select(info => $"{info.Id}: {info.Status} {info.Error}"));
        foreach (var error in current)
            if (!errors.Contains(error, StringComparer.Ordinal)) { errors.Add(error); Console.Error.WriteLine(error); }
    }

    private static object InspectToolbar(RegisteredPanelShell shell, bool narrowMusic, string name, List<string> errors)
    {
        var host = shell.ToolbarHost;
        var central = host.Children.OfType<Grid>().SelectMany(grid => grid.Children.OfType<TextBlock>())
            .FirstOrDefault(text => TimeOnly.TryParseExact(text.Text, "HH:mm", out _) && text.IsVisible);
        var buttons = Visuals(host).OfType<Button>().Where(button => button.IsVisible).ToArray();
        int direct = buttons.Count(button => AutomationProperties.GetAutomationId(button).StartsWith("panel.page.brimdeck.", StringComparison.Ordinal));
        bool overflow = buttons.Any(button => AutomationProperties.GetAutomationId(button) == "panel.page.more");
        bool gear = buttons.Any(button => AutomationProperties.GetAutomationId(button) == "panel.settings");
        if (central is null || central.ActualWidth <= 0 || central.ActualHeight <= 0)
            errors.Add($"{name}: registered toolbar clock has no visible layout.");
        var centerBounds = central?.TransformToAncestor(host).TransformBounds(new Rect(central.RenderSize));
        if (centerBounds is { } clock && Math.Abs(clock.X + clock.Width / 2 - host.ActualWidth / 2) > 1.5)
            errors.Add($"{name}: toolbar clock is off center.");
        if (!gear || direct == 0 && !overflow) errors.Add($"{name}: toolbar controls are missing.");
        if (narrowMusic && (!overflow || direct >= DeckPages.Order.Count)) errors.Add($"{name}: the narrow eight-page toolbar does not expose its overflow switch.");
        return new { clock = central?.Text, clockBounds = centerBounds is { } box ? Box(box) : null, direct, overflow, gear };
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Visuals(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private static async Task SettleAsync(Dispatcher dispatcher, CancellationToken token)
    {
        await Task.Delay(200, token);
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle, token);
    }

    private static RenderTargetBitmap Render(FrameworkElement visual)
    {
        var dpi = VisualTreeHelper.GetDpi(visual);
        int width = (int)Math.Ceiling(visual.ActualWidth * dpi.DpiScaleX), height = (int)Math.Ceiling(visual.ActualHeight * dpi.DpiScaleY);
        if (width <= 0 || height <= 0) throw new InvalidOperationException("The WPF panel stage has no layout size.");
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    // The fictional album cover used by the upstream ReadmeMedia integration fixture.
    private static byte[] MusicCover()
    {
        const int size = 512;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var sky = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0x2A, 0x2D, 0x52), 0), new(Color.FromRgb(0x7C, 0x4E, 0x78), .45),
                new(Color.FromRgb(0xE8, 0x8F, 0x6E), .72), new(Color.FromRgb(0xF4, 0xC0, 0x8A), .78)
            }, new Point(0, 0), new Point(0, 1));
            dc.DrawRectangle(sky, null, new Rect(0, 0, size, size));
            var glow = new RadialGradientBrush(Color.FromArgb(0x90, 0xFF, 0xD9, 0xA8), Color.FromArgb(0, 0xFF, 0xD9, 0xA8))
            { RadiusX = .5, RadiusY = .5 };
            dc.DrawEllipse(glow, null, new Point(size * .5, size * .66), 190, 150);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xE2, 0xB6)), null, new Point(size * .5, size * .66), 70, 70);
            var sea = new LinearGradientBrush(Color.FromRgb(0x3A, 0x3F, 0x6E), Color.FromRgb(0x18, 0x1B, 0x33), 90);
            dc.DrawRectangle(sea, null, new Rect(0, size * .7, size, size * .3));
            var shine = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xD2, 0xA0));
            double[] widths = [110, 84, 60, 40, 26, 14];
            for (int i = 0; i < widths.Length; i++)
                dc.DrawRoundedRectangle(shine, null, new Rect(size * .5 - widths[i] / 2, size * .72 + i * 14, widths[i], 4), 2, 2);
            var hill = new StreamGeometry();
            using (var contour = hill.Open())
            {
                contour.BeginFigure(new Point(0, size * .7), true, true);
                contour.BezierTo(new Point(size * .08, size * .6), new Point(size * .2, size * .58), new Point(size * .3, size * .7), true, true);
            }
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x24, 0x22, 0x40)), null, hill);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static object VisiblePixels(BitmapSource bitmap)
    {
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (pixels[(y * width + x) * 4 + 3] < 8) continue;
                left = Math.Min(left, x); top = Math.Min(top, y);
                right = Math.Max(right, x); bottom = Math.Max(bottom, y);
            }
        if (right < left) throw new InvalidOperationException("The WPF panel capture is transparent.");
        return new { x = left, y = top, width = right - left + 1, height = bottom - top + 1 };
    }

    private static object Box(Rect box) => new { x = box.X, y = box.Y, width = box.Width, height = box.Height };
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static object PackageHash(string host, string id, string name)
    {
        string binary = Path.Combine(host, "plugins", id, name);
        return new { id, binary, hash = Hash(binary) };
    }
    private static T Field<T>(object owner, string name) => (T)(owner.GetType().GetField(name, PrivateInstance)?.GetValue(owner)
        ?? throw new MissingFieldException(owner.GetType().FullName, name));
    private static MethodInfo Method(object owner, string name) => owner.GetType().GetMethod(name, PrivateInstance)
        ?? throw new MissingMethodException(owner.GetType().FullName, name);

    private static string Repository()
    {
        for (var folder = new DirectoryInfo(Environment.CurrentDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "plugins", "official.txt"))) return folder.FullName;
        throw new DirectoryNotFoundException("Repository root");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBounds { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeBounds bounds);
}
