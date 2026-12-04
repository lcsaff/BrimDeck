using System.IO;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Music;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Exception? failure = null;
        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (args is ["--publish", var wav, var title, var alternateFolder]) await Publish(wav, title, Path.Combine(alternateFolder, "stop"));
                else if (args is ["--qq", var qqWav, var stateFolder]) await PublishQq(qqWav, stateFolder);
                else if (args is ["--apple", var appleWav, var appleFolder]) await PublishApple(appleWav, appleFolder);
                else if(args is ["--visuals"]) VisualRegressionChecks();
                else if(args is ["--demand"]) DemandChecks();
                else if(args is ["--settings"]) await SettingsChecks();
                else if(args is ["--routing"]) RoutingChecks();
                else if(args is ["--retirement"]) await Run(retirementOnly: true);
                else await Run();
            }
            catch (Exception error) { failure = error; }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        });
        Dispatcher.Run();
        if (failure != null) { Console.Error.WriteLine(failure); return 1; }
        return 0;
    }

    private static async Task Run(bool retirementOnly = false)
    {
        var temp = Directory.CreateTempSubdirectory("BrimDeckMusic-");
        try
        {
            await RetirementChecks(temp.FullName);
            if (!retirementOnly) await Verify(temp.FullName);
        }
        finally { temp.Delete(recursive: true); }
    }

    private static async Task Verify(string folder)
    {
        int count = 0;
        void Assert(bool pass, string name)
        {
            if (!pass) throw new Exception(name);
            Console.WriteLine("PASS " + name); count++;
        }
        const string id = "brimdeck.music", page = id + ".page";
        var settings = new DeckSettings { LyricsEnabled = false, MusicPage = true };
        var store = new Store(settings);
        using var localLyricsHttp = new HttpClient(new FixtureLyricsHandler());
        await using var host = new PluginRuntime(new Version(1, 4, 0), store);
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "music.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        host.Load([new(manifest, () => new MusicPlugin())]);
        var service = host.GetProvider<IMusicDesktop>(id + ".sessions")!;
        service.Bind(new(Dispatcher.CurrentDispatcher, folder, () => settings));
        var music = (MusicPlugin)service;
        music.Lyrics.Dispose();
        typeof(MusicPlugin).GetField("_lyrics", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(music, new LyricsService(localLyricsHttp, appleCacheRoots: () => []));
        Assert(!service.Monitoring && !service.Capturing, "activation without a displayed music view opens no media or audio source");
        var font = new FontFamily("Segoe UI");
        var theme = PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var formControls = new MusicFormControls();
        FrameworkElement SettingsForm(string group) => host.GetProvider<IDesktopViewFactory>(id + ".settings")!.CreateView(id + ".settings",
            new DesktopViewRequest(JsonSerializer.SerializeToNode(settings)!.AsObject(), 1, theme, false, null, (color, _) => color, font, _ => font)
            { Group = group, ProfileId = "fixture-profile", Controls = formControls })!;
        var players = SettingsForm("players");
        var appleControl = Descendants<CheckBox>(players).Last(control =>
            AutomationProperties.GetName(control) == Loc.T("始终启用完整控制", "Always enable full control"));
        appleControl.IsChecked = true;
        Assert(store.Read(id, null)?[nameof(DeckSettings.AppleMusicFullControl)]?.GetValue<bool>() == true && store.Read(id, "fixture-profile") == null,
            "Apple Music window controls persist across profiles");
        var style = SettingsForm("style");
        var simulated = Descendants<CheckBox>(style).Single(control =>
            AutomationProperties.GetName(control) == Loc.T("模拟逐字高亮", "Simulate word highlighting"));
        simulated.IsChecked = true;
        Assert(store.Read(id, "fixture-profile")?[nameof(DeckSettings.MusicSimulatedKaraoke)]?.GetValue<bool>() == true,
            "simulated karaoke is exposed and persists in the selected profile");
        var pageBars = Descendants<Slider>(style).ElementAt(1);
        double chosenBars = pageBars.Value == 7 ? 9 : 7;
        pageBars.Value = chosenBars;
        Assert(store.Read(id, "fixture-profile")?[nameof(DeckSettings.MusicEqualizerBars)]?.GetValue<int>() == chosenBars,
            "expanded audio bar setting persists independently of compact bars");
        Assert(Descendants<CheckBox>(players).Any(control =>
            AutomationProperties.GetName(control) == Loc.T("始终显示“启用完整控制”按钮", "Always show \"Enable full control\"")),
            "settings expose the separate one-time NetEase full control entry");
        const string equalizer = id + ".equalizer";
        var meterView = (StackPanel)host.GetProvider<IDesktopViewFactory>(equalizer)!.CreateView(equalizer,
            new(new() { [nameof(DeckSettings.EqualizerBars)] = 7 }, 1, theme, false, null, (color, _) => color, font, _ => font))!;
        var meter = meterView.Children.OfType<FrameworkElement>().Single();
        Assert(meter.GetType().GetProperty("Bars")?.GetValue(meter) is 7 && meter.Width == CompactMusicLayout.BarsWidth(7, 1),
            "the original compact equalizer drawing honors its configured bar count and width");
        host.SetViewVisible(page, "fixture-1", null, true);
        host.SetViewVisible(page, "fixture-2", null, true);
        Assert(service.Monitoring, "two visible windows acquire the shared session monitor");
        var title = "BrimDeck test " + Guid.NewGuid().ToString("N");
        string wav = Path.Combine(folder, "silent.wav");
        using (var data = new BinaryWriter(File.Create(wav)))
        {
            var samples = new byte[8000 * 2 * 30];
            void Word(string word) => data.Write(Encoding.ASCII.GetBytes(word));
            Word("RIFF"); data.Write(samples.Length + 36); Word("WAVE"); Word("fmt "); data.Write(16);
            data.Write((short)1); data.Write((short)1); data.Write(8000); data.Write(16000); data.Write((short)2); data.Write((short)16);
            Word("data"); data.Write(samples.Length); data.Write(samples);
        }
        using (var source = MediaSource.CreateFromUri(new Uri(wav)))
        using (var player = new Windows.Media.Playback.MediaPlayer { Source = source, Volume = 0 })
        {
            player.CommandManager.IsEnabled = false;
            var smtc = player.SystemMediaTransportControls;
            smtc.IsEnabled = true; smtc.IsPlayEnabled = true; smtc.IsPauseEnabled = true; smtc.IsNextEnabled = true;
            var display = smtc.DisplayUpdater;
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = title; display.MusicProperties.Artist = "Fixture";
            var coverFile = Path.Combine(folder, "cover.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null,
                new byte[] { 0,0,255,255, 0,0,255,255, 0,0,255,255, 0,0,255,255 }, 8)));
            using (var picture = File.Create(coverFile)) encoder.Save(picture);
            display.Thumbnail = RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(coverFile));
            display.Update(); player.Play(); smtc.PlaybackStatus = MediaPlaybackStatus.Playing;
            for (int i = 0; i < 120 && !service.Sessions.Any(s => s.Track.Title == title); ++i) await Task.Delay(60);
            var seen = service.Sessions.SingleOrDefault(s => s.Track.Title == title);
            Assert(seen?.Track.Artist == "Fixture", "a real Windows GSMTC publisher supplies its title and artist to the plugin");
            Assert(seen!.Cover is { PixelWidth: 2, PixelHeight: 2, IsFrozen: true }, "Windows thumbnail is decoded and frozen inside the plugin");
            var coverSource = host.GetProvider<IDesktopCoverSource>(page)!;
            Color? clockColor = null;
            using (coverSource.WatchColor(Request(new()), color => clockColor = color))
            {
                Assert(clockColor is { } red && red.R > red.G && red.R > red.B, "clock receives the selected track's red cover accent");
                host.SetViewVisible(page, "fixture-1", null, false);
                host.SetViewVisible(page, "fixture-2", null, false);
                Assert(service.Monitoring, "the clock keeps cover monitoring active without a music view");
                smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
                for (int i = 0; i < 120 && clockColor is not null; ++i) await Task.Delay(60);
                Assert(clockColor is null, "stopping playback clears the clock cover accent");
                smtc.PlaybackStatus = MediaPlaybackStatus.Playing;
                host.SetViewVisible(page, "fixture-1", null, true);
                host.SetViewVisible(page, "fixture-2", null, true);
            }
            var embedded = seen.Track with { EmbeddedLyrics = "[00:00.00]Local fixture line" };
            var lyrics = await ((MusicPlugin)service).Lyrics.FindAsync(embedded, true, CancellationToken.None);
            Assert(lyrics.Lines.Any(line => line.Text == "Local fixture line"), "plugin lyrics service reads the source's own timed lyrics offline");
            bool next = false;
            smtc.ButtonPressed += (_, e) => { if (e.Button == SystemMediaTransportControlsButton.Next) Volatile.Write(ref next, true); };
            Assert(await service.SendAsync(seen!.Session, MediaCommand.Next), "next-track command reaches the fixture publisher");
            for (int i = 0; i < 40 && !Volatile.Read(ref next); ++i) await Task.Delay(20);
            Assert(Volatile.Read(ref next), "the fixture receives the Next button through Windows");
            var columns = MusicView(MusicLyricsLayout.Columns, MusicBackdrop.Glow, MusicCaptionOrder.ArtistTitle);
            var columnWindow = ViewWindow(columns, 440, 200);
            columnWindow.Show();
            try
            {
                await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                ((IDesktopPageLayout)columns).ArrangePage(440, 200, 36);
                columnWindow.UpdateLayout();
                Assert(HasTitle(columns, title), "the expanded music page shows the real Windows track in its marquee");
                Assert(Descendants<FrameworkElement>(columns).Any(element =>
                    AutomationProperties.GetName(element).StartsWith("Fixture", StringComparison.Ordinal) &&
                    AutomationProperties.GetName(element).Contains(title, StringComparison.Ordinal)) ||
                    Descendants<TextBlock>(columns).Any(element => element.Text == "Fixture"),
                    "the music page presents the artist beside or above the title");
                var grip = Descendants<Border>(columns).Single(element => element.Cursor == System.Windows.Input.Cursors.SizeWE);
                var oldColumn = grip.Margin.Left;
                ((IDesktopPageLayout)columns).ArrangePage(760, 300, 36);
                Assert(Descendants<Border>(columns).Single(element => element.Cursor == System.Windows.Input.Cursors.SizeWE).Margin.Left > oldColumn,
                    "resizing keeps the lyrics divider aligned to the configured column share");
                var controls = Descendants<Button>(columns).Where(button => button.Visibility == Visibility.Visible)
                    .Select(AutomationProperties.GetName).ToArray();
                Assert(controls.Contains(Loc.T("暂停", "Pause")) && controls.Contains(Loc.T("下一首", "Next")),
                    "the retained expanded transport exposes the source's Play and Next controls");
                var wash = ((IDesktopSurfaceBackdrop)columns).SurfaceBackdrop;
                Assert(Descendants<System.Windows.Shapes.Rectangle>(wash).Any(shape => shape.Fill is RadialGradientBrush),
                    "the expanded glow uses the source cover in a surface backdrop");
            }
            finally { columnWindow.Close(); }

            var stacked = MusicView(MusicLyricsLayout.Stacked, MusicBackdrop.Cover);
            var stackedWindow = ViewWindow(stacked, 440, 200);
            stackedWindow.Show();
            try
            {
                await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert(!Descendants<Border>(stacked).Any(element => element.Cursor == System.Windows.Input.Cursors.SizeWE),
                    "the stacked lyrics layout has no column divider");
                Assert(Descendants<Image>(((IDesktopSurfaceBackdrop)stacked).SurfaceBackdrop).Any(image => image.Source is BitmapSource),
                    "the stacked layout can show the blurred cover in its separate backdrop");
            }
            finally { stackedWindow.Close(); }
            var otherTitle = title + " B";
            var alternate = StartFixture(folder, "BrimDeckAltMediaFixture", "--publish", wav, otherTitle);
            using var second = alternate.Process;
            try
            {
            for (int i = 0; i < 120 && !service.Sessions.Any(s => s.Track.Title == otherTitle); i++) await Task.Delay(60);
            var switchView = MusicView(MusicLyricsLayout.Columns, MusicBackdrop.None);
            ContextMenu? menu = null;
            var toolbar = Toolbar(switchView, opened => menu = opened);
            var window = ViewWindow(new DockPanel { Children = { toolbar, switchView } }, 440, 200);
            DockPanel.SetDock(toolbar, Dock.Top);
            window.Show();
            try
            {
                await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert(service.Sessions.Any(s => s.Track.Id == seen.Track.Id), "Windows exposes both fixture sessions and preserves route identity");
                var choices = Sources(toolbar, () => menu);
                Source(choices, title).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert(HasTitle(switchView, title), "the toolbar menu selects the first live player");
                choices = Sources(toolbar, () => menu);
                Source(choices, otherTitle).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert(HasTitle(switchView, otherTitle), "the toolbar menu selects the second live player");
                var pinned = Source(Sources(toolbar, () => menu), otherTitle);
                pinned.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert(Equals(Source(Sources(toolbar, () => menu), otherTitle).Tag, "pinned"),
                    "the toolbar menu retains its pinned player");
                pinned = Source(Sources(toolbar, () => menu), otherTitle);
                pinned.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert(!Equals(Source(Sources(toolbar, () => menu), otherTitle).Tag, "pinned"),
                    "the toolbar menu returns to automatic playback after unpinning");
                var options = new DeckSettings { MusicDragRight = MusicGestureAction.NextPlayer };
                var direction = MusicGestures.Direction([(0,0), (24,1), (56,1)]);
                await service.GestureAsync(MusicGestures.Drag(options, direction));
                Assert(HasTitle(switchView, title), "configured drag switches the active player through the same gesture dispatcher");
                var viewType = switchView.GetType();
                const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
                var drag = viewType.GetField("_dragging", privateInstance)!;
                void Trail()
                {
                    drag.SetValue(switchView, true);
                    viewType.GetMethod("StartTrail", privateInstance)!.Invoke(switchView, [new Point(36, 55)]);
                    viewType.GetMethod("TrackTrail", privateInstance)!.Invoke(switchView, [new Point(112, 58)]);
                }
                Trail();
                var interaction = (IDesktopPageInteraction)switchView;
                Assert(interaction.Holds(true) && Descendants<System.Windows.Shapes.Polyline>(switchView).Any(line => line.Points.Count == 2) &&
                    Descendants<TextBlock>(switchView).Any(label => label.Text == Loc.T("下一个播放器", "Next player")),
                    "the active drag holds the music page and draws its trail and action label");
                Assert(interaction.Escape() && !interaction.Holds(true) && HasTitle(switchView, title),
                    "Escape clears the trail and leaves the source selected");
                Trail();
                viewType.GetMethod("FinishTrail", privateInstance)!.Invoke(switchView, [new Point(112, 58)]);
                Assert(!interaction.Holds(true) && HasTitle(switchView, otherTitle),
                    "releasing the recognized page drag switches to the adjacent source and releases the hold");
                Assert(((IDesktopSurfaceBackdrop)switchView).SurfaceBackdrop.Opacity == 0,
                    "the disabled backdrop leaves the dock surface clear");
            }
            finally { window.Close(); }
            }
            finally
            {
                File.WriteAllText(Path.Combine(alternate.Directory, "stop"), "");
                await second.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
            }
            player.Pause(); smtc.IsEnabled = false;
        }
        if (FixtureAvailable("AppleMusic"))
        {
            settings.AppleMusicFullControl = true;
            var fixture = StartFixture(folder, "AppleMusic", "--apple", wav);
            using var apple = fixture.Process;
            try
            {
                SystemMusicTrack? song = null;
                for (int i = 0; i < 180; ++i)
                {
                    song = service.Sessions.FirstOrDefault(s => s.Track.Title == "Fixture Apple player" && s.Track.SeparateModes && s.Track.CanSeek);
                    if (song != null || apple.HasExited) break;
                    await Task.Delay(60);
                }
                Assert(song?.Track is { CanShuffle: true, CanRepeat: true }, "Apple Music's accessible transport supplies shuffle, repeat and seek to its Windows session");
                Assert(await service.SendAsync(song!.Session, MediaCommand.Shuffle), "Apple Music's accessible shuffle control accepts the toggle");
                Assert(await service.SendAsync(song.Session, MediaCommand.Repeat), "Apple Music's accessible repeat control accepts the click");
                Assert(await service.SeekAsync(song.Session, song.Track, .3), "Apple Music's accessible scrubber accepts the seek");
                var shufflePath = Path.Combine(fixture.Directory, "shuffle");
                var repeatPath = Path.Combine(fixture.Directory, "repeat");
                var seekPath = Path.Combine(fixture.Directory, "seek");
                for (int i = 0; i < 80 && !(File.Exists(shufflePath) && File.Exists(repeatPath) && File.Exists(seekPath)); ++i) await Task.Delay(25);
                Assert(File.Exists(shufflePath) && File.Exists(repeatPath) && File.Exists(seekPath) && File.ReadAllText(seekPath) == "9",
                    "the UI Automation fixture receives shuffle, repeat and seek for the chosen track");
                settings.AppleMusicFullControl = false;
                for (int i = 0; i < 80 && service.Sessions.Any(s => s.Track.Title == "Fixture Apple player" && s.Track.SeparateModes); ++i) await Task.Delay(20);
                Assert(service.Sessions.Any(s => s.Track.Title == "Fixture Apple player" && !s.Track.SeparateModes),
                    "disabling Apple window controls keeps its Windows media session active");
            }
            finally
            {
                File.WriteAllText(Path.Combine(fixture.Directory, "stop"), "");
                await apple.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
            }
        }
        if (FixtureAvailable("QQMusic"))
        {
            var fixture = StartFixture(folder, "QQMusic", "--qq", wav);
            using var qq = fixture.Process;
            var qqPanel = MusicView(MusicLyricsLayout.Stacked, MusicBackdrop.None);
            ContextMenu? menu = null;
            var toolbar = Toolbar(qqPanel, opened => menu = opened);
            var qqWindow = ViewWindow(new DockPanel { Children = { toolbar, qqPanel } }, 440, 200);
            DockPanel.SetDock(toolbar, Dock.Top);
            qqWindow.Show();
            try
            {
                MenuItem? fixtureItem = null;
                for (int i = 0; i < 160; ++i)
                {
                    fixtureItem = Sources(toolbar, () => menu).FirstOrDefault(item => Describes(item, "Fixture QQ player"));
                    if (fixtureItem != null) break;
                    await Task.Delay(60);
                }
                fixtureItem?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert(fixtureItem != null && HasTitle(qqPanel, "Fixture QQ player") && service.Sessions.All(s => s.Track.Title != "Fixture QQ player"),
                    "QQ Music's transport exposes a source without a Windows media session");
                var next = Descendants<Button>(qqPanel).Single(button => AutomationProperties.GetName(button) == Loc.T("下一首", "Next"));
                next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                string command = Path.Combine(fixture.Directory, "command");
                for (int i = 0; i < 60 && !File.Exists(command); ++i) await Task.Delay(20);
                Assert(File.Exists(command) && File.ReadAllText(command) == "next", "next-track reaches the QQ Music transport fixture");
                File.WriteAllText(Path.Combine(fixture.Directory, "start-system"), "");
                for (int i = 0; i < 120 && !service.Sessions.Any(s => s.Track.Title == "Old QQ system track"); ++i)
                    await Task.Delay(40);
                var merged = Sources(toolbar, () => menu);
                Assert(service.Sessions.Any(s => s.Track.Title == "Old QQ system track") &&
                    merged.Count(item => Describes(item, "Fixture QQ player")) == 1 &&
                    !merged.Any(item => Describes(item, "Old QQ system track")),
                    "an older QQ Windows session and the current dedicated transport remain one source in the menu");
                // The existing visible views keep the pipe connected until their shared plugin monitor stops below.
                Assert(!qq.HasExited, "QQ Music transport remains connected while the music view is active");
                await VerifyRelease();
                string disconnected = Path.Combine(fixture.Directory, "disconnected");
                for (int i = 0; i < 80 && !File.Exists(disconnected); ++i) await Task.Delay(25);
                Assert(File.Exists(disconnected), "closing the last music view closes the active QQ Music transport pipe");
            }
            finally
            {
                qqWindow.Close();
                File.WriteAllText(Path.Combine(fixture.Directory, "stop"), "");
                await qq.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
            }
        }
        else await VerifyRelease();
        host.SetViewVisible(page, "fixture-2", null, true);
        await host.SetEnabledAsync(id, false);
        Assert(!service.Monitoring && !service.Capturing && host.GetProvider<IMusicDesktop>(page) == null, "disabling music removes the active service and registrations");
        Console.WriteLine($"{count} music plugin checks passed.");

        DesktopViewRequest Request(JsonObject options) => new(options, 1, theme, false, null, (color, _) => color, font, _ => font)
        {
            ProfileId = "fixture-profile"
        };
        FrameworkElement MusicView(MusicLyricsLayout layout, MusicBackdrop backdrop, MusicCaptionOrder order = MusicCaptionOrder.TitleArtist) =>
            host.GetProvider<IDesktopViewFactory>(page)!.CreateView(page, Request(new()
            {
                [nameof(DeckSettings.Animations)] = false,
                [nameof(DeckSettings.LyricsEnabled)] = true,
                [nameof(DeckSettings.MusicLyricsLayout)] = (int)layout,
                [nameof(DeckSettings.MusicBackdrop)] = (int)backdrop,
                [nameof(DeckSettings.MusicCaptionOrder)] = (int)order,
                [nameof(DeckSettings.MusicDragRight)] = (int)MusicGestureAction.NextPlayer,
                [nameof(DeckSettings.MusicEqualizerBars)] = 7,
                ["MusicInfoShare"] = .45
            }))!;
        Button Toolbar(FrameworkElement related, Action<ContextMenu> opened) =>
            (Button)host.GetProvider<IDesktopViewFactory>(page)!.CreateView(page, Request(new()) with
            {
                Group = "toolbar.right", RelatedView = related,
                ShowToolbarMenu = (_, menu, fit) => { fit?.Invoke(); opened(menu); }
            })!;
        static Window ViewWindow(FrameworkElement view, double width, double height) => new()
        {
            Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
            Width = width, Height = height, Content = view
        };
        static bool HasTitle(FrameworkElement view, string title) => Descendants<FrameworkElement>(view).Any(element =>
            element is IPanelMarquee && AutomationProperties.GetName(element).Contains(title, StringComparison.Ordinal));
        static bool Describes(MenuItem item, string title) =>
            AutomationProperties.GetName(item).Contains(" · " + title + " · ", StringComparison.Ordinal);
        static MenuItem Source(IEnumerable<MenuItem> menu, string title) => menu.Single(item => Describes(item, title));
        static MenuItem[] Sources(Button toolbar, Func<ContextMenu?> current)
        {
            toolbar.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            return current()?.Items.OfType<MenuItem>().Where(item => item.Header is Grid).ToArray() ?? [];
        }

        async Task VerifyRelease()
        {
            service.SetAudio(null, false, true, false);
            Assert(service.Capturing, "an active audio visualization acquires its own audio meter");
            host.RemoveWindow("fixture-1");
            Assert(service.Monitoring, "closing the first window preserves the other window's session monitor");
            host.RemoveWindow("fixture-2");
            await service.AudioReleased.WaitAsync(TimeSpan.FromSeconds(6));
            Assert(!service.Monitoring && !service.Capturing && service.Sessions.Count == 0, "closing the last view releases GSMTC, audio, tracks and cover references");
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    private static bool FixtureAvailable(string name)
    {
        var running = Process.GetProcessesByName(name);
        foreach (var process in running) process.Dispose();
        return running.Length == 0;
    }

    private static (Process Process, string Directory) StartFixture(string folder, string name, string mode, params string[] arguments)
    {
        var fixture = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory)) File.Copy(file, Path.Combine(fixture, Path.GetFileName(file)));
        string executable = Path.Combine(fixture, name + ".exe");
        File.Move(Path.Combine(fixture, "BrimDeck.MusicTests.exe"), executable);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(mode);
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add(fixture);
        return (Process.Start(start) ?? throw new Exception("Could not start media fixture."), fixture);
    }

    private static async Task Publish(string wav, string title, string stop)
    {
        SetCurrentProcessExplicitAppUserModelID("BrimDeck.Tests.AlternatePlayer");
        using var source = MediaSource.CreateFromUri(new Uri(wav));
        using var player = new Windows.Media.Playback.MediaPlayer { Source = source, Volume = 0 };
        player.CommandManager.IsEnabled = false;
        var controls = player.SystemMediaTransportControls;
        controls.IsEnabled = true; controls.IsPlayEnabled = true;
        controls.DisplayUpdater.Type = MediaPlaybackType.Music;
        controls.DisplayUpdater.MusicProperties.Title = title; controls.DisplayUpdater.Update();
        player.Play(); controls.PlaybackStatus = MediaPlaybackStatus.Playing;
        for (int i = 0; i < 200 && !File.Exists(stop); ++i) await Task.Delay(100);
        player.Pause(); controls.IsEnabled = false;
    }

    private static async Task PublishQq(string wav, string folder)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(19));
        var token = lifetime.Token;
        using var pipe = new NamedPipeServerStream(@"y.qq.com\QQMusicTransportServer", PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync(token);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var login = JsonDocument.Parse(await reader.ReadLineAsync(token) ?? "{}");
        if (!login.RootElement.TryGetProperty("cmd", out var type) || type.GetString() != "login") throw new InvalidDataException("Missing media handshake.");
        await writer.WriteLineAsync("""{"reply":"login","code":0}""");
        await writer.WriteLineAsync("""{"notify":"song","data":{"title":"Fixture QQ player","singer":"QQ Fixture","mid":"AbCdEf1234"}}""");
        await writer.WriteLineAsync("""{"notify":"status","data":{"value":3}}""");
        await writer.WriteLineAsync("""{"notify":"progress","data":{"duration":90000,"playtime":5000}}""");
        var line = await reader.ReadLineAsync(token);
        if (line != null)
        {
            using var command = JsonDocument.Parse(line);
            File.WriteAllText(Path.Combine(folder, "command"), command.RootElement.GetProperty("cmd").GetString());
        }
        string stop = Path.Combine(folder, "stop");
        if (line == null) return;
        while (!File.Exists(Path.Combine(folder, "start-system")) && !File.Exists(stop)) await Task.Delay(40, token);
        if (File.Exists(stop)) return;
        using var source = MediaSource.CreateFromUri(new Uri(wav));
        using var player = new Windows.Media.Playback.MediaPlayer { Source = source, Volume = 0 };
        player.CommandManager.IsEnabled = false;
        var system = player.SystemMediaTransportControls;
        system.IsEnabled = true;
        system.IsPlayEnabled = true;
        system.DisplayUpdater.Type = MediaPlaybackType.Music;
        system.DisplayUpdater.MusicProperties.Title = "Old QQ system track";
        system.DisplayUpdater.Update();
        player.Play();
        system.PlaybackStatus = MediaPlaybackStatus.Playing;
        using var finalRead = CancellationTokenSource.CreateLinkedTokenSource(token);
        var disconnect = reader.ReadLineAsync(finalRead.Token).AsTask();
        while (!File.Exists(stop) && !disconnect.IsCompleted) await Task.Delay(80, token);
        if (disconnect.IsCompletedSuccessfully && disconnect.Result == null) File.WriteAllText(Path.Combine(folder, "disconnected"), "");
        else finalRead.Cancel();
        player.Pause();
        system.IsEnabled = false;
    }

    private static async Task PublishApple(string wav, string folder)
    {
        SetCurrentProcessExplicitAppUserModelID("BrimDeck.Tests.AppleMusic");
        var transport = new StackPanel();
        var transportGroup = new GroupBox { Header = "Playback", Content = transport };
        AutomationProperties.SetAutomationId(transportGroup, "TransportBar");
        var shuffle = new CheckBox { Content = "Shuffle" };
        AutomationProperties.SetAutomationId(shuffle, "ShuffleButton");
        shuffle.Checked += (_, _) => File.WriteAllText(Path.Combine(folder, "shuffle"), "on");
        transport.Children.Add(shuffle);
        var repeat = new Button { Content = "Repeat" };
        AutomationProperties.SetAutomationId(repeat, "RepeatButton");
        repeat.Click += (_, _) => File.WriteAllText(Path.Combine(folder, "repeat"), "clicked");
        transport.Children.Add(repeat);
        var progress = new Slider { Minimum = 0, Maximum = 30 };
        AutomationProperties.SetAutomationId(progress, "LCDScrubber");
        progress.ValueChanged += (_, e) => File.WriteAllText(Path.Combine(folder, "seek"), e.NewValue.ToString(System.Globalization.CultureInfo.InvariantCulture));
        transport.Children.Add(progress);
        var window = new Window { Width = 180, Height = 130, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, Content = transportGroup };
        window.Show();
        try
        {
            using var source = MediaSource.CreateFromUri(new Uri(wav));
            using var player = new Windows.Media.Playback.MediaPlayer { Source = source, Volume = 0 };
            player.CommandManager.IsEnabled = false;
            var smtc = player.SystemMediaTransportControls;
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = true;
            smtc.IsPauseEnabled = true;
            smtc.DisplayUpdater.Type = MediaPlaybackType.Music;
            smtc.DisplayUpdater.MusicProperties.Title = "Fixture Apple player";
            smtc.DisplayUpdater.Update();
            player.Play();
            smtc.PlaybackStatus = MediaPlaybackStatus.Playing;
            for (int i = 0; i < 190 && !File.Exists(Path.Combine(folder, "stop")); i++)
            {
                var timeline = new SystemMediaTransportControlsTimelineProperties
                {
                    StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, EndTime = TimeSpan.FromSeconds(30),
                    MaxSeekTime = TimeSpan.FromSeconds(30), Position = TimeSpan.FromSeconds(2 + i / 10)
                };
                smtc.UpdateTimelineProperties(timeline);
                await Task.Delay(100);
            }
            player.Pause();
            smtc.IsEnabled = false;
        }
        finally { window.Close(); }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private sealed class Store(DeckSettings settings) : IPluginSettingsStore
    {
        private readonly Dictionary<(string, string?), JsonNode?> _values = [];
        public JsonNode? Read(string id, string? profile) => _values.GetValueOrDefault((id, profile));
        public void Write(string id, string? profile, JsonNode? value)
        {
            _values[(id, profile)] = value;
            if (profile == null && value is JsonObject global) PluginSettings.Write(settings, id, null, global);
        }
    }

    private sealed class FixtureLyricsHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
