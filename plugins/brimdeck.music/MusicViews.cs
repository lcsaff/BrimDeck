using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using MediaState = BrimDeck.Core.MediaState;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin : IDesktopCoverSource
{
    private sealed record PlaybackSource(MediaTrack Track, System.Windows.Media.Imaging.BitmapSource? Cover, MediaAppOwner Owner,
        Session? Session, QqMediaConnection? Qq = null, IMediaPlayerConnection? Desktop = null);

    private string? _selected, _pinnedSource, _pinnedSourceName, _lastCurrent;
    private MediaTrack[] _previousTracks = [];
    private readonly MediaPlaybackStack _stack = new();
    private DispatcherTimer? _selectionRecheck;
    private DateTimeOffset? _selectionDue;
    private readonly Dictionary<object, (MediaAppOwner? Owner, bool Playing, bool Always)> _audioViews = [];
    private int _coverWatchCount;

    Color? IDesktopCoverSource.CurrentColor(DesktopViewRequest request) =>
        ReadCoverColor(CurrentCover(), new MusicPageLook(request));

    IDisposable IDesktopCoverSource.WatchColor(DesktopViewRequest request, Action<Color?> changed)
    {
        var look = new MusicPageLook(request);
        BitmapSource? previous = null;
        bool first = true;
        void Refresh()
        {
            var cover = CurrentCover();
            if (!first && ReferenceEquals(cover, previous)) return;
            first = false;
            previous = cover;
            changed(ReadCoverColor(cover, look));
        }

        Changed += Refresh;
        _coverWatchCount++;
        _ = ApplyDemand();
        Refresh();
        return new CoverWatch(() =>
        {
            Changed -= Refresh;
            if (--_coverWatchCount == 0 && _environment is { } environment && !_disposed)
                environment.Dispatcher.InvokeAsync(() => { _ = ApplyDemand(); }, DispatcherPriority.Background);
        });
    }

    private BitmapSource? CurrentCover() =>
        !_disposed && _environment is not null && Playing(AvailableSessions()) is { Track.State: not MediaState.Stopped } current
            ? current.Cover : null;

    private static Color? ReadCoverColor(BitmapSource? cover, MusicPageLook look)
    {
        if (cover is null) return null;
        MusicVisuals.Accent(cover, out var color, out _, look);
        return color;
    }

    private sealed class CoverWatch(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    private void UpdateAudioView(object key, PlaybackSource? current, bool always, bool visible)
    {
        if (visible) _audioViews[key] = (current?.Owner, current?.Track.State == MediaState.Playing, always);
        else _audioViews.Remove(key);
        var active = _audioViews.Values.FirstOrDefault(v => v.Playing);
        bool system = _audioViews.Values.Any(v => v.Always);
        SetAudio(active.Owner, active.Playing, !active.Playing && system, system);
    }

    private PlaybackSource[] AvailableSessions()
    {
        var available = Sessions.Select(session =>
        {
            string app = session.Session.SourceAppUserModelId;
            return new PlaybackSource(session.Track, session.Cover, new(null, MediaAppTarget.ProcessName(app), app), session.Session);
        }).ToList();
        MergeQqSession(available);
        MergeDesktopSessions(available);
        var ignored = _environment!.Settings().IgnoredMediaApps;
        return available.Where(source => !MediaAppTarget.Ignores(ignored, source.Owner.AppId, source.Owner.ProcessName)).ToArray();
    }

    private PlaybackSource? Playing(PlaybackSource[] all)
    {
        var preferred = all.FirstOrDefault(s => Equals(s.Session, Preferred));
        var tracks=all.Select(source=>source.Track).ToArray();
        if(_selected is not null && tracks.All(track=>track.Id!=_selected))_selected=null;
        _pinnedSource=MediaPlaybackStack.FollowPin(_pinnedSource,_pinnedSourceName,tracks,_previousTracks);
        if(_pinnedSource is null)_pinnedSourceName=null;
        var now=DateTimeOffset.UtcNow;
        var decision = _stack.Update(tracks, now, preferred?.Track.Id, _lastCurrent);
        RecheckPlaybackSelection(decision.RecheckAt);
        if(decision.Started is {} started && started!=_selected)_selected=null;
        var current=all.FirstOrDefault(source=>source.Track.Id==_pinnedSource) ?? all.FirstOrDefault(source=>source.Track.Id==_selected)
            ?? all.FirstOrDefault(source=>source.Track.Id==decision.Current) ?? preferred ?? all.FirstOrDefault();
        _lastCurrent=current?.Track.Id;_previousTracks=tracks;
        if(current is {Track.State:MediaState.Stopped} && _stack.BrieflyStopped(current.Track.Id,now))
            current=current with {Track=current.Track with {State=MediaState.Paused}};
        return current;
    }

    private void RecheckPlaybackSelection(DateTimeOffset? due)
    {
        if(_lifetime is null || _environment is null || _disposed)due=null;
        if(due==_selectionDue)return;
        _selectionDue=due;_selectionRecheck?.Stop();
        if(due is null)return;
        if(_selectionRecheck is null)
        {
            _selectionRecheck=new DispatcherTimer(DispatcherPriority.Background,_environment!.Dispatcher);
            _selectionRecheck.Tick+=(_,_)=>
            {
                _selectionRecheck.Stop();_selectionDue=null;
                if(_lifetime is not null && !_disposed)Changed?.Invoke();
            };
        }
        _selectionRecheck.Interval=TimeSpan.FromMilliseconds(Math.Max(1,(due.Value-DateTimeOffset.UtcNow).TotalMilliseconds));
        _selectionRecheck.Start();
    }

    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
    {
        if (_disposed || _environment == null) return null;
        var options = ViewSettings(request);
        if (contributionId == SettingsId) return SettingsView(request, options);
        if (contributionId == Page && request.Group == "toolbar.right") return CreateSourceToolbar(request, options);
        if (contributionId == Indicator) return IndicatorProgress(request);
        if (contributionId == Page) return new MusicPageView(this, request, options);
        if (contributionId is not (Compact or Equalizer)) return null;
        return contributionId == Equalizer ? CreateCompactEqualizer(request, options) : CreateCompactTitle(request, options);
    }

    private FrameworkElement CreateCompactEqualizer(DesktopViewRequest request, DeckSettings options)
    {
        var panel = new MusicCompactPanel(options, request.Scale) { Orientation = Orientation.Horizontal };
        double scale = request.Scale;
        var equalizer = new MusicEqualizer
        {
            Bars = options.EqualizerBars, Width = CompactMusicLayout.BarsWidth(options.EqualizerBars, scale),
            Height = CompactGeometry.Whole(14 * scale), BarWidth = Math.Max(1, CompactGeometry.Whole(3 * scale)),
            VerticalAlignment = VerticalAlignment.Center, OnRowLine = true
        };
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        var amplitudes = new double[equalizer.Bars];
        bool playing = false;
        panel.Children.Add(equalizer);

        void Tick()
        {
            if (Levels(amplitudes, options.EqualizerMode)) equalizer.Show(amplitudes, playing);
            else equalizer.Tick(Peak, playing);
        }
        void Refresh()
        {
            if (_disposed || _environment == null) { timer.Stop(); return; }
            var selected = Playing(AvailableSessions());
            bool live = panel.IsLoaded && panel.IsVisible;
            playing = options.EqualizerAlways || selected?.Track.State == MediaState.Playing;
            equalizer.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
            if (live && equalizer.Visibility == Visibility.Visible) timer.Start(); else timer.Stop();
            Color color = MusicInk(request, "equalizer", options.EqualizerColor, options.EqualizerCustomColor, selected?.Cover);
            var ink = new SolidColorBrush(color);
            ink.Freeze();
            equalizer.Color = ink;
            if (_desktop?.Offline != true) UpdateAudioView(panel, selected, options.EqualizerAlways, live);
            Tick();
        }
        panel.Loaded += (_, _) => { Changed += Refresh; Refresh(); };
        panel.Unloaded += (_, _) => { Changed -= Refresh; timer.Stop(); UpdateAudioView(panel, null, false, false); };
        panel.IsVisibleChanged += (_, _) => Refresh();
        timer.Tick += (_, _) => Tick();
        Refresh();
        return panel;
    }

    private static Color MusicInk(DesktopViewRequest request, string token, ClockColor choice, string custom, BitmapSource? cover)
    {
        Color color = MusicPagePaint.ToColor(request.Palette[token]);
        if (request.HighContrast) return color;
        if (choice == ClockColor.Cover) color = request.CoverColor ?? CoverSample(cover) ?? color;
        else if (choice is not (ClockColor.White or ClockColor.Gradient) &&
            ThemeColor.TryParse(choice == ClockColor.Custom ? custom : ClockColors.Preset(choice), out var own))
            color = MusicPagePaint.ToColor(own);
        return request.Readable(color, PanelThemes.TextContrast);
    }

    private static Color? CoverSample(BitmapSource? cover)
    {
        if (cover == null || cover.PixelWidth == 0 || cover.PixelHeight == 0) return null;
        var pixel = new byte[4];
        var sample = new TransformedBitmap(cover, new ScaleTransform(1d / cover.PixelWidth, 1d / cover.PixelHeight));
        var converted = new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0);
        converted.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private void AttachGestures(Panel panel, DeckSettings options)
    {
        var points = new List<(double X, double Y)>();
        panel.PreviewMouseLeftButtonDown += (_, e) =>
        {
            points.Clear();
            for (var item = e.OriginalSource as DependencyObject; item != null && item != panel; item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
                if (item is ButtonBase or RangeBase or ComboBox) return;
            var p = e.GetPosition(panel); points.Add((p.X,p.Y));
        };
        panel.PreviewMouseMove += (_, e) =>
        {
            if (points.Count == 0 || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(panel); points.Add((p.X,p.Y));
        };
        panel.PreviewMouseLeftButtonUp += async (_, e) =>
        {
            var direction = MusicGestures.Direction(points); points.Clear();
            if (direction == GestureDirection.None) return;
            var action = MusicGestures.Drag(options, direction);
            if (action == MusicGestureAction.None) return;
            e.Handled = true;
            await GestureAsync(action);
        };
        panel.ManipulationModeForSwipes(async direction => await GestureAsync(MusicGestures.Swipe(options, direction)));
    }

    public async Task GestureAsync(MusicGestureAction action)
    {
        if (_environment == null) return;
        if (action == MusicGestureAction.None || _disposed) return;
        var sessions = AvailableSessions();
        var current = Playing(sessions);
        if (MusicGestures.IsVolume(action))
        {
            using IVolumeLevel? volume = MusicGestures.IsSystemVolume(action) ? SystemVolume.Open() : current == null ? null : PlayerVolume.Open(current.Owner);
            if (volume != null) volume.Level = (float)Math.Clamp(volume.Level + (action is MusicGestureAction.VolumeDown or MusicGestureAction.PlayerVolumeDown ? -.1 : .1), 0, 1);
            return;
        }
        if (current == null) return;
        if (action is MusicGestureAction.NextPlayer or MusicGestureAction.PreviousPlayer)
        {
            int at = Array.FindIndex(sessions, s => s.Track.Id == current.Track.Id);
            if (at >= 0) { SelectPlaybackSource(sessions[(at + sessions.Length + (action == MusicGestureAction.NextPlayer ? 1 : -1)) % sessions.Length].Track.Id); }
        }
        else await SendAsync(current, action switch
        { MusicGestureAction.NextTrack => MediaCommand.Next, MusicGestureAction.PreviousTrack => MediaCommand.Previous, _ => MediaCommand.PlayPause });
    }

    private StackPanel SettingsView(DesktopViewRequest request, DeckSettings settings)
    {
        if (request.Group is "style" or "gestures" or "players" && request.Controls is not null) return new MusicSettingsForm(this, request, settings).Build();
        var form = new StackPanel();
        if (request.Group is "" or "indicator")
            Add(Loc.T("显示播放进度", "Show playback progress"), nameof(DeckSettings.MusicIndicatorProgress), settings.MusicIndicatorProgress);
        if (request.Group == "indicator") return form;
        if (request.Group is "" or "style") StyleSettings();
        if (request.Group is "" or "players") PlayerSettings();
        if (request.Group is "" or "gestures") GestureSettings();
        return form;

        void Section(string title)
        {
            var label = request.Controls?.Label(title) ?? new TextBlock { Text = title };
            label.Margin = new Thickness(0, form.Children.Count == 0 ? 0 : 20, 0, 7);
            form.Children.Add(label);
        }

        void StyleSettings()
        {
            Section(Loc.T("通用", "General"));
            var colors = Enum.GetValues<ClockColor>().Where(c => c != ClockColor.Gradient).Select(c => (c, c switch
            { ClockColor.White => Loc.T("主题文字", "Theme text"), ClockColor.Cover => Loc.T("封面颜色", "Cover color"), ClockColor.Custom => Loc.T("自定义", "Custom"), _ => c.ToString() })).ToArray();
            Choose(Loc.T("律动方式", "Equalizer mode"), nameof(DeckSettings.EqualizerMode), settings.EqualizerMode,
                [(EqualizerMode.Flow, Loc.T("流动", "Flow")), (EqualizerMode.Spectrum, Loc.T("频谱", "Spectrum"))]);
            Choose(Loc.T("律动条颜色", "Equalizer color"), nameof(DeckSettings.EqualizerColor), settings.EqualizerColor, colors);
            ColorSetting(Loc.T("自定义律动条颜色", "Custom equalizer color"), nameof(DeckSettings.EqualizerCustomColor), settings.EqualizerCustomColor);
            Length(Loc.T("收起时律动条长度", "Collapsed equalizer length"), nameof(DeckSettings.EqualizerBars), settings.EqualizerBars);
            Length(Loc.T("展开时律动条长度", "Expanded equalizer length"), nameof(DeckSettings.MusicEqualizerBars), settings.MusicEqualizerBars, settings.MusicPage);
            Choose(Loc.T("收起时律动条显示时机", "Collapsed equalizer shown"), nameof(DeckSettings.EqualizerAlways), settings.EqualizerAlways,
                [(false, Loc.T("播放音乐时", "While music plays")), (true, Loc.T("始终显示", "Always"))]);
            Add(Loc.T("模拟逐字高亮", "Simulate word highlighting"), nameof(DeckSettings.MusicSimulatedKaraoke), settings.MusicSimulatedKaraoke);
            Choose(Loc.T("歌名与歌手顺序", "Title and artist order"), nameof(DeckSettings.MusicCaptionOrder), settings.MusicCaptionOrder,
                [(MusicCaptionOrder.TitleArtist, Loc.T("歌名 · 歌手", "Title · Artist")), (MusicCaptionOrder.ArtistTitle, Loc.T("歌手 · 歌名", "Artist · Title"))]);

            var backdrops = new[] { (MusicBackdrop.None, Loc.T("无", "None")), (MusicBackdrop.Cover, Loc.T("模糊封面", "Blurred cover")), (MusicBackdrop.Glow, Loc.T("封面色晕", "Cover glow")) };
            Section(Loc.T("收起时", "When collapsed"));
            Choose(Loc.T("中间文字", "Middle text"), nameof(DeckSettings.MusicText), settings.MusicText,
                [(CompactMusicText.None, Loc.T("无", "None")), (CompactMusicText.Title, Loc.T("歌名", "Title")), (CompactMusicText.Lyrics, Loc.T("歌词", "Lyrics"))]);
            if (settings.MusicText == CompactMusicText.Lyrics)
            {
                Add(Loc.T("纯音乐时显示歌名", "Show the title for instrumentals"), nameof(DeckSettings.MusicInstrumentalTitle), settings.MusicInstrumentalTitle);
                Add(Loc.T("歌词区域随歌词长度变化", "Lyric area follows the line length"), nameof(DeckSettings.MusicLyricAutoWidth), settings.MusicLyricAutoWidth);
        }
        else if (settings.MusicText == CompactMusicText.Title)
            Add(Loc.T("歌名区域随歌名长度变化", "Title area follows the title length"), nameof(DeckSettings.MusicTitleAutoWidth), settings.MusicTitleAutoWidth);
        Choose(Loc.T("暂停时隐藏", "Hide while paused"), nameof(DeckSettings.MusicPausedHide), settings.MusicPausedHide,
            [(PausedMusicHide.None, Loc.T("不隐藏", "Nothing")), (PausedMusicHide.Text, Loc.T("文字", "Text")), (PausedMusicHide.Cover, Loc.T("封面", "Cover")),
                (PausedMusicHide.Both, Loc.T("全部", "Both"))]);
        Add(Loc.T("切歌时短暂显示歌名", "Briefly show the title on a track change"), nameof(DeckSettings.MusicTrackNotice), settings.MusicTrackNotice);
        if (settings.MusicTrackNotice)
            Add(Loc.T("在音乐区域显示切歌提示", "Show track changes in the music area"), nameof(DeckSettings.MusicTrackNoticeInPart), settings.MusicTrackNoticeInPart);
        Add(Loc.T("显示封面", "Show cover"), nameof(DeckSettings.MusicCompactCover), settings.MusicCompactCover);
        Choose(Loc.T("背景", "Backdrop"), nameof(DeckSettings.MusicCompactBackdrop), settings.MusicCompactBackdrop, backdrops);

        Section(Loc.T("展开时", "When expanded"));
        Add(Loc.T("显示封面", "Show cover"), nameof(DeckSettings.MusicPageCover), settings.MusicPageCover);
        Add(Loc.T("显示歌词", "Show lyrics"), nameof(DeckSettings.LyricsEnabled), settings.LyricsEnabled);
        Choose(Loc.T("当前歌词颜色", "Current lyric color"), nameof(DeckSettings.MusicLyricColor), settings.MusicLyricColor, colors);
        ColorSetting(Loc.T("自定义歌词颜色", "Custom lyric color"), nameof(DeckSettings.MusicLyricCustomColor), settings.MusicLyricCustomColor);
        Choose(Loc.T("背景", "Backdrop"), nameof(DeckSettings.MusicBackdrop), settings.MusicBackdrop, backdrops);
        Choose(Loc.T("歌词布局", "Lyric layout"), nameof(DeckSettings.MusicLyricsLayout), settings.MusicLyricsLayout,
            [(MusicLyricsLayout.Stacked, Loc.T("上下排列", "Stacked")), (MusicLyricsLayout.Columns, Loc.T("分栏", "Columns"))]);
        Choose(Loc.T("歌词对齐", "Lyric alignment"), nameof(DeckSettings.MusicLyricsAlign), settings.MusicLyricsAlign,
            [(MusicLyricsAlign.Left, Loc.T("靠左", "Left")), (MusicLyricsAlign.Center, Loc.T("居中", "Center"))]);
        }
        void PlayerSettings()
        {
            Section(Loc.T("播放来源", "Playback sources"));
            AddIgnoredPlayers();
            Section(Loc.T("网易云音乐", "NetEase Cloud Music"));
            form.Children.Add(request.Controls?.Label(Loc.T("在网易云音乐的设置中开启 SMTC，即可控制播放。", "Turn on SMTC in NetEase Cloud Music's settings to control playback."))
                ?? new TextBlock { Text = Loc.T("请开启 SMTC。", "Turn on SMTC.") });
            Add(Loc.T("显示网易云音乐单次完整控制入口", "Show NetEase full control entry"), nameof(DeckSettings.NeteaseFullControlEntry), settings.NeteaseFullControlEntry, global: true);
            Add(Loc.T("自动启用网易云完整控制", "Automatically enable NetEase full control"), nameof(DeckSettings.NeteaseAutoFullControl),
                settings.NeteaseAutoFullControl, global: true);
            PlayerFileControls(Loc.T("网易云音乐完整控制", "NetEase full control"), nameof(DeckSettings.NeteaseFullControl),
                settings.NeteaseFullControl, token => ChangeNeteaseFile(true, token), token => ChangeNeteaseFile(false, token));
            Section(Loc.T("酷狗音乐", "KuGou Music"));
            form.Children.Add(request.Controls?.Label(Loc.T("在酷狗的播放设置中打开系统播放控件。", "Turn on system playback controls in KuGou's playback settings."))
                ?? new TextBlock { Text = Loc.T("请开启系统播放控件。", "Turn on system playback controls.") });
            PlayerFileControls(Loc.T("酷狗音乐完整控制", "KuGou full control"), nameof(DeckSettings.KugouFullControl),
                settings.KugouFullControl, token => ChangeKugouFile(true, token), token => ChangeKugouFile(false, token));
            Section("Apple Music");
            var apple = Add(Loc.T("始终启用完整控制", "Always enable full control"), nameof(DeckSettings.AppleMusicFullControl), settings.AppleMusicFullControl, global: true);
            apple.ToolTip = Loc.T("Apple Music 的窗口须保持打开。", "Keep the Apple Music window open.");
            Section(Loc.T("QQ 音乐", "QQ Music"));
            form.Children.Add(request.Controls?.Label(Loc.T("无需任何设置。", "Needs no setup.")) ?? new TextBlock { Text = Loc.T("无需任何设置。", "Needs no setup.") });
            Section(Loc.T("汽水音乐", "Soda Music"));
            form.Children.Add(request.Controls?.Label(Loc.T("无需任何设置。", "Needs no setup.")) ?? new TextBlock { Text = Loc.T("无需任何设置。", "Needs no setup.") });
        }
        void GestureSettings()
        {
            Section(Loc.T("鼠标拖动", "Mouse drag"));
            Choice(Loc.T("向左拖动", "Drag left"), nameof(DeckSettings.MusicDragLeft), settings.MusicDragLeft);
            Choice(Loc.T("向右拖动", "Drag right"), nameof(DeckSettings.MusicDragRight), settings.MusicDragRight);
            Choice(Loc.T("向上拖动", "Drag up"), nameof(DeckSettings.MusicDragUp), settings.MusicDragUp);
            Choice(Loc.T("向下拖动", "Drag down"), nameof(DeckSettings.MusicDragDown), settings.MusicDragDown);
            Section(Loc.T("触控板", "Touchpad"));
            Choice(Loc.T("双指左滑", "Two-finger swipe left"), nameof(DeckSettings.MusicSwipeLeft), settings.MusicSwipeLeft);
            Choice(Loc.T("双指右滑", "Two-finger swipe right"), nameof(DeckSettings.MusicSwipeRight), settings.MusicSwipeRight);
        }
        async Task ChangeNeteaseFile(bool enabled, CancellationToken token)
        {
            var connection = new NeteaseSource();
            using var cancellation = token.Register(connection.Dispose);
            try
            {
                if (enabled) await connection.StartAsync();
                string? error = await (enabled ? connection.EnableFileControlAsync() : connection.DisableFileControlAsync());
                token.ThrowIfCancellationRequested();
                if (error != null) throw new InvalidOperationException(error);
            }
            finally { connection.Dispose(); await connection.Completion(); }
        }
        async Task ChangeKugouFile(bool enabled, CancellationToken token)
        {
            using var connection = new KugouCdpConnection();
            await connection.ChangeFileControlAsync(enabled, token);
        }
        void ColorSetting(string title, string key, string value)
        {
            var input = new TextBox { Text = value, MaxLength = 9, MinWidth = 90 };
            System.Windows.Automation.AutomationProperties.SetAutomationId(input, key);
            input.LostKeyboardFocus += (_, _) =>
            {
                try { _ = ColorConverter.ConvertFromString(input.Text); }
                catch (FormatException) { input.Text = value; return; }
                if (_disposed) return;
                var data = _context.ReadSettings(request.ProfileId)?.AsObject() ?? [];
                data[key] = input.Text; _context.WriteSettings(request.ProfileId, data);
            };
            form.Children.Add(request.Controls is { } controls ? controls.Row(title, input) : new StackPanel { Children = { new TextBlock { Text = title }, input } });
        }
        void Length(string title, string key, int value, bool enabled = true)
        {
            var slider = new Slider { Minimum = EqualizerOptions.MinimumBars, Maximum = EqualizerOptions.MaximumBars, Value = value,
                TickFrequency = 1, IsSnapToTickEnabled = true, Width = 160, IsEnabled = enabled };
            if (request.Controls is { } controls) slider.Style = controls.Style("SettingsSlider");
            System.Windows.Automation.AutomationProperties.SetAutomationId(slider, key);
            System.Windows.Automation.AutomationProperties.SetName(slider, title);
            var count = new TextBlock { Text = value.ToString(), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (_, _) => { count.Text = ((int)slider.Value).ToString(); SaveProfile(key, (int)slider.Value); };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, count } };
            form.Children.Add(request.Controls?.Row(title, row) ?? new StackPanel { Children = { new TextBlock { Text = title }, row } });
        }
        void AddIgnoredPlayers()
        {
            var players = new StackPanel();
            var ignored = new List<IgnoredMediaApp>(settings.IgnoredMediaApps);
            var add = new Button { Content = Loc.T("添加应用", "Add app"), HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += (_, _) =>
            {
                var menu = new ContextMenu { PlacementTarget = add };
                foreach (var source in AvailableSessions().DistinctBy(source => source.Owner.AppId, StringComparer.OrdinalIgnoreCase))
                {
                    var app = new IgnoredMediaApp(source.Owner.AppId, source.Track.Source);
                    if (app.AppId.Length == 0 || ignored.Any(item => Same(item, app))) continue;
                    var item = new MenuItem { Header = app.Name.Length == 0 ? app.AppId : app.Name };
                    item.Click += (_, _) => Hide(app);
                    menu.Items.Add(item);
                }
                var browse = new MenuItem { Header = Loc.T("选择应用…", "Choose app…") };
                browse.Click += (_, _) =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("应用程序|*.exe", "Applications|*.exe") };
                    if (dialog.ShowDialog() == true)
                        Hide(new(System.IO.Path.GetFileName(dialog.FileName), System.IO.Path.GetFileNameWithoutExtension(dialog.FileName), dialog.FileName));
                };
                menu.Items.Add(browse);
                menu.IsOpen = true;
            };
            Draw();
            form.Children.Add(request.Controls?.Row(Loc.T("忽略的应用", "Ignored apps"), players) ?? players);

            static bool Same(IgnoredMediaApp a, IgnoredMediaApp b) => string.Equals(a.AppId, b.AppId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
            void Hide(IgnoredMediaApp app)
            {
                if (ignored.Any(item => Same(item, app))) return;
                SetSourceHidden(app, hidden: true);
                ignored.Add(app);
                Draw();
            }
            void Draw()
            {
                players.Children.Clear();
                foreach (var app in ignored)
                {
                    string name = app.Name.Length > 0 ? app.Name : app.AppId;
                    var restore = new Button { Content = Loc.IsEnglish ? $"Show {name} again" : $"重新显示 {name}", Margin = new Thickness(0, 3, 0, 0) };
                    restore.Click += (_, _) => { SetSourceHidden(app, hidden: false); ignored.Remove(app); Draw(); };
                    players.Children.Add(restore);
                }
                players.Children.Add(add);
            }
        }
        void PlayerFileControls(string title, string key, bool enabled, Func<CancellationToken, Task> enable, Func<CancellationToken, Task> disable)
        {
            var row = new StackPanel();
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var toggle = new CheckBox { Content = title, IsChecked = enabled };
            System.Windows.Automation.AutomationProperties.SetAutomationId(toggle, key);
            toggle.Click += (_, _) => _context.Track(Apply());
            async Task Apply()
            {
                bool next = toggle.IsChecked == true;
                if (MessageBox.Show(Loc.T("此操作将修改播放器文件，可能需要关闭或重启播放器。是否继续？", "This changes player files and may close or restart the player. Continue?"),
                    title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                { toggle.IsChecked = !next; return; }
                var binding = _environment;
                var netease = key == nameof(DeckSettings.NeteaseFullControl) ? _netease : null;
                var kugou = key == nameof(DeckSettings.KugouFullControl) ? _kugou : null;
                bool previous = key == nameof(DeckSettings.NeteaseFullControl) ? binding?.Settings().NeteaseFullControl == true : binding?.Settings().KugouFullControl == true;
                bool committed = false;
                // Stop automatic repair before restoring a player's file.
                if (netease != null) netease.FileFullControl = false;
                if (kugou != null) kugou.FileFullControl = false;
                toggle.IsEnabled = false;
                try
                {
                    await Task.Run(async () =>
                    {
                        if (netease != null)
                        {
                            string? error = await (next ? netease.EnableFileControlAsync() : netease.DisableFileControlAsync());
                            if (error != null) throw new InvalidOperationException(error);
                        }
                        else if (kugou != null) await kugou.ChangeFileControlAsync(next, _context.Lifetime);
                        else await (next ? enable : disable)(_context.Lifetime);
                    }, _context.Lifetime);
                    if (_context.Lifetime.IsCancellationRequested || _disposed || !ReferenceEquals(binding, _environment)) return;
                    var data = _context.ReadSettings(null)?.AsObject() ?? [];
                    data[key] = next;
                    _context.WriteSettings(null, data);
                    committed = true;
                    if (toggle.IsLoaded) status.Text = netease?.Error ?? (next ? Loc.T("已启用完整控制。", "Full control enabled.") : Loc.T("下次启动播放器时生效。", "Applies when the player next starts."));
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    // A player may fail to restart after its file was successfully written.
                    // Preserve the actual disk state rather than report the opposite setting.
                    LibcefPatchState? state = null;
                    try
                    {
                        state = await Task.Run(() => key == nameof(DeckSettings.NeteaseFullControl) ? NeteaseInstall.State() : KugouInstall.Inspect().State);
                    }
                    catch (Exception) { }
                    if (!_disposed && ReferenceEquals(binding, _environment) && !_context.Lifetime.IsCancellationRequested &&
                        state is LibcefPatchState.Patched or LibcefPatchState.Original)
                    {
                        next = state == LibcefPatchState.Patched;
                        var data = _context.ReadSettings(null)?.AsObject() ?? [];
                        data[key] = next; _context.WriteSettings(null, data); committed = true;
                    }
                    if (!_disposed && toggle.IsLoaded && ReferenceEquals(binding, _environment))
                    { toggle.IsChecked = committed ? next : previous; status.Text = error.Message; }
                }
                finally
                {
                    if (ReferenceEquals(netease, _netease) && netease != null) netease.FileFullControl = committed ? next : previous;
                    if (ReferenceEquals(kugou, _kugou) && kugou != null) kugou.FileFullControl = committed ? next : previous;
                    if (!_disposed && toggle.IsLoaded && ReferenceEquals(binding, _environment)) toggle.IsEnabled = !_context.Lifetime.IsCancellationRequested;
                }
            }
            row.Children.Add(toggle);
            row.Children.Add(status);
            form.Children.Add(row);
        }
        void Choice(string title, string key, MusicGestureAction value)
        {
            var choices = Enum.GetValues<MusicGestureAction>().Select(a => (a, a switch
            {
                MusicGestureAction.None => Loc.T("无", "None"), MusicGestureAction.NextTrack => Loc.T("下一首", "Next track"),
                MusicGestureAction.PreviousTrack => Loc.T("上一首", "Previous track"), MusicGestureAction.NextPlayer => Loc.T("下一个播放器", "Next player"),
                MusicGestureAction.PreviousPlayer => Loc.T("上一个播放器", "Previous player"), MusicGestureAction.PlayPause => Loc.T("播放或暂停", "Play or pause"),
                MusicGestureAction.VolumeUp => Loc.T("调高系统音量", "Raise system volume"), MusicGestureAction.VolumeDown => Loc.T("调低系统音量", "Lower system volume"),
                MusicGestureAction.PlayerVolumeUp => Loc.T("调高播放器音量", "Raise player volume"), _ => Loc.T("调低播放器音量", "Lower player volume")
            })).ToArray();
            var combo = new ComboBox { Width = 160, IsEnabled = settings.MusicPage, ItemsSource = choices.Select(c => c.Item2).ToArray(),
                SelectedIndex = Array.FindIndex(choices, c => c.Item1 == value) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(combo, key);
            System.Windows.Automation.AutomationProperties.SetName(combo, title);
            combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) SaveProfile(key, choices[combo.SelectedIndex].Item1); };
            request.Controls?.StylePopup(combo);
            form.Children.Add(request.Controls?.Row(title, combo) ?? new StackPanel { Children = { new TextBlock { Text = title }, combo } });
        }
        void SaveProfile<T>(string key, T value)
        {
            if (_disposed) return;
            var data = _context.ReadSettings(request.ProfileId)?.AsObject() ?? [];
            data[key] = JsonSerializer.SerializeToNode(value);
            _context.WriteSettings(request.ProfileId, data);
        }
        void Choose<T>(string title, string key, T value, (T Value, string Label)[] choices) where T : notnull
        {
            if (request.Controls is { } controls && choices.Length <= 4) form.Children.Add(controls.Choice(title, value, choices, choice => SaveProfile(key, choice), request.Group + key));
            else
            {
                var box = new ComboBox { ItemsSource = choices.Select(c => c.Label).ToArray(), SelectedIndex = Array.FindIndex(choices, c => EqualityComparer<T>.Default.Equals(c.Value, value)) };
                System.Windows.Automation.AutomationProperties.SetAutomationId(box, key);
                System.Windows.Automation.AutomationProperties.SetName(box, title);
                request.Controls?.StylePopup(box);
                box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) SaveProfile(key, choices[box.SelectedIndex].Value); };
                form.Children.Add(request.Controls?.Row(title, box) ?? new StackPanel { Children = { new TextBlock { Text = title }, box } });
            }
        }
        FrameworkElement Add(string title, string key, bool value, bool global = false)
        {
            FrameworkElement? control = null;
            void Save(bool enabled)
            {
                if (_disposed) return;
                if (enabled && key == nameof(DeckSettings.NeteaseAutoFullControl) && MessageBox.Show(
                    Loc.T("网易云以普通方式启动后，BrimDeck 会重启它一次，并在 127.0.0.1 打开本机调试端口以控制播放。同意自动启用？",
                        "BrimDeck will restart NetEase after a normal launch and open a local debugging port on 127.0.0.1 to control playback. Enable automatically?"),
                    title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    if (control is ToggleButton toggle) toggle.IsChecked = false;
                    return;
                }
                var profile = global ? null : request.ProfileId;
                var data = _context.ReadSettings(profile)?.AsObject() ?? [];
                data[key] = enabled; _context.WriteSettings(profile, data);
                if (key == nameof(DeckSettings.AppleMusicFullControl)) UpdateAppleTransport();
            }
            if (request.Controls is { } controls) control = controls.Toggle(title, value, Save);
            else
            {
                var box = new CheckBox { Content = title, IsChecked = value };
                box.Click += (_, _) => Save(box.IsChecked == true);
                control = box;
            }
            System.Windows.Automation.AutomationProperties.SetAutomationId(control, key);
            form.Children.Add(control);
            return control;
        }
    }

    private FrameworkElement IndicatorProgress(DesktopViewRequest request)
    {
        bool vertical = request.Group == "vertical";
        var fill = new ScaleTransform();
        var color = request.Palette["indicatorProgress"];
        var bar = new Border { RenderTransform = fill, IsHitTestVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)) };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        MediaTrack? track = null;
        void Read()
        {
            track = Playing(AvailableSessions())?.Track;
            Paint();
            if (track?.State == MediaState.Playing && track.PositionKnown && track.Duration > TimeSpan.Zero) timer.Start();
            else timer.Stop();
        }
        void Paint()
        {
            double progress = track is { PositionKnown: true } && track.Duration > TimeSpan.Zero
                ? Math.Clamp(track.Position(DateTimeOffset.UtcNow).TotalSeconds / track.Duration.TotalSeconds, 0, 1) : 0;
            fill.ScaleX = vertical ? 1 : progress;
            fill.ScaleY = vertical ? progress : 1;
        }
        timer.Tick += (_, _) => Paint();
        bar.Loaded += (_, _) => { if (!_disposed) { Changed += Read; Read(); } };
        bar.Unloaded += (_, _) => { Changed -= Read; timer.Stop(); };
        return bar;
    }

    private void SetSourceHidden(IgnoredMediaApp app, bool hidden)
    {
        if (_disposed) return;
        const string key = nameof(DeckSettings.IgnoredMediaApps);
        var data = _context.ReadSettings(null)?.AsObject() ?? [];
        var ignored = data[key]?.Deserialize<List<IgnoredMediaApp>>() ?? [.. _environment!.Settings().IgnoredMediaApps];
        ignored.RemoveAll(item => string.Equals(item.AppId, app.AppId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.Path, app.Path, StringComparison.OrdinalIgnoreCase));
        if (hidden) ignored.Add(app);
        data[key] = JsonSerializer.SerializeToNode(ignored);
        _context.WriteSettings(null, data);
        Changed?.Invoke();
    }
}

internal static class MusicTouch
{
    internal static void ManipulationModeForSwipes(this Panel panel, Func<GestureDirection,Task> swipe)
    {
        panel.IsManipulationEnabled = true;
        panel.ManipulationStarting += (_, e) => e.Mode = ManipulationModes.TranslateX;
        panel.ManipulationCompleted += async (_, e) =>
        {
            var delta = e.TotalManipulation.Translation.X;
            if (Math.Abs(delta) < MusicGestures.DragDistance) return;
            e.Handled = true; await swipe(delta < 0 ? GestureDirection.Left : GestureDirection.Right);
        };
    }
}
