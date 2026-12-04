using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using Windows.Media;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IDesktopBinding, IMusicDesktop,
    IDesktopViewFactory, IDesktopSettingsPlacement, IDesktopSettingsPages, IDesktopSettingsSearch, IDesktopIndicatorVisibility, IPluginViews, IDisposable
{
    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.MusicWidth = double.IsFinite(settings.MusicWidth) ? Math.Clamp(settings.MusicWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : 440;
        settings.MusicHeight = double.IsFinite(settings.MusicHeight) ? Math.Clamp(settings.MusicHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : 200;
        if (!Enum.IsDefined(settings.MusicText)) settings.MusicText = CompactMusicText.None;
        if (!Enum.IsDefined(settings.MusicLyricsLayout)) settings.MusicLyricsLayout = MusicLyricsLayout.Columns;
        if (!Enum.IsDefined(settings.MusicLyricsAlign)) settings.MusicLyricsAlign = MusicLyricsAlign.Left;
        if (!Enum.IsDefined(settings.MusicCaptionOrder)) settings.MusicCaptionOrder = MusicCaptionOrder.TitleArtist;
        if (!Enum.IsDefined(settings.MusicCompactBackdrop)) settings.MusicCompactBackdrop = MusicBackdrop.None;
        if (!Enum.IsDefined(settings.MusicBackdrop)) settings.MusicBackdrop = MusicBackdrop.None;
        settings.IgnoredMediaApps = (settings.IgnoredMediaApps ?? []).OfType<IgnoredMediaApp>().Where(app => !string.IsNullOrWhiteSpace(app.AppId))
            .Select(app => new IgnoredMediaApp(app.AppId.Trim(), (app.Name ?? "").Trim(), (app.Path ?? "").Trim()))
            .DistinctBy(app => app.AppId, StringComparer.OrdinalIgnoreCase).Take(AppPresets.MaximumIgnoredMediaApps).ToList();
        settings.EqualizerMode = settings.EqualizerMode;
        settings.EqualizerBars = settings.EqualizerBars;
        settings.MusicEqualizerBars = settings.MusicEqualizerBars;
        settings.MusicPausedHide = settings.MusicPausedHide;
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        contributionId == Equalizer ? settings.ShowsEqualizer(style) : settings.ShowsMusic(style);

    internal const string Page = "brimdeck.music.page", Compact = "brimdeck.music.compact", Equalizer = "brimdeck.music.equalizer",
        SettingsId = "brimdeck.music.settings", Service = "brimdeck.music.sessions", Indicator = "brimdeck.music.indicator";

    IReadOnlyList<DesktopSettingsPlacement> IDesktopSettingsPlacement.SettingsPlacements(string contributionId) =>
        contributionId == SettingsId ? [new("settings.appearance", "indicator")] : [];

    IReadOnlyList<DesktopSettingsPage> IDesktopSettingsPages.SettingsPages(string contributionId) =>
        contributionId == SettingsId ?
        [
            new(SettingsId + ".style", "样式", "Style", "style", ["legacy:5"]),
            new(SettingsId + ".players", "播放器", "Players", "players", ["legacy:6"]),
            new(SettingsId + ".gestures", "快捷操作", "Quick actions", "gestures", ["legacy:15"])
        ] : [];

    IReadOnlyList<DesktopSettingsSearchItem> IDesktopSettingsSearch.SettingsSearchItems(string contributionId) =>
        contributionId == SettingsId ?
        [
            new(SettingsId + ".style", "显示歌词", "Show lyrics", nameof(DeckSettings.LyricsEnabled), "歌词 歌词显示 lyrics"),
            new(SettingsId + ".style", "律动方式", "Equalizer mode", nameof(DeckSettings.EqualizerMode), "频谱 spectrum"),
            new(SettingsId + ".style", "背景", "Backdrop", nameof(DeckSettings.MusicBackdrop), "封面 cover")
        ] : [];

    bool IDesktopIndicatorVisibility.IsIndicatorVisible(string contributionId, DeckSettings settings) =>
        contributionId == Indicator && settings.MusicIndicatorProgress;
    private sealed class Source(Session session, string? inheritedId = null)
    {
        public Session Session { get; } = session;
        public string App { get; } = session.SourceAppUserModelId;
        public string Id { get; set; } = inheritedId ?? "system:" + Guid.NewGuid().ToString("N");
        public MediaTrack? Track;
        public BitmapSource? Cover;
        public byte[]? CoverBytes;
        public MediaRouting.WholeSecondStart? WholeSeconds;
        public DateTimeOffset SeekAt;
        public bool Metadata = true, Dirty = true, Reading;
        public int Revision;
    }

    private IPluginContext _context = null!;
    private MusicEnvironment? _environment;
    private LyricsService? _lyrics;
    private AudioLevelMeter? _meter;
    private DispatcherTimer? _refresh, _recovery;
    private readonly Dictionary<Session, Source> _sources = [];
    private readonly List<(Source Source, DateTimeOffset Until)> _departed = [];
    private bool _listDirty = true;
    private readonly HashSet<(string,string)> _visible = [];
    private CancellationTokenSource? _lifetime;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private Task? _request;
    private bool _disposed;
    public bool Monitoring => _lifetime != null;
    public Task AudioReleased { get; private set; } = Task.CompletedTask;
    public bool Capturing => _meter?.Capturing == true;
    public IReadOnlyList<SystemMusicTrack> Sessions => [.. _sources.Values.Where(s => s.Track != null).Select(s => new SystemMusicTrack(s.Session, DisplayTrack(s), s.Cover))];
    public Session? Preferred { get; private set; }
    public LyricsService Lyrics => _lyrics ?? throw new InvalidOperationException("Music has not been bound.");
    public string? Error { get; private set; }
    public event Action? Changed;

    public void Attach(IDesktopPlatform desktop)
    {
        if (_desktop is null) Changed += TrackNoticeChanged;
        _desktop = desktop;
        Bind(new(desktop.Dispatcher, desktop.DataDirectory, () => desktop.Settings));
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        LibcefFile.OpenSetup = () => context.OpenExternalFile("helpers/BrimDeck.Music.Setup.exe");
        context.Own(context.Lifetime.Register(() =>
        {
            // Track notices can keep monitoring after the last view closes. Signal all
            // workers before the host waits for them, and stop the UI timers on their dispatcher.
            _environment?.Dispatcher.InvokeAsync(Stop, DispatcherPriority.Send);
        }));
        context.Register(new(Page, ContributionKind.Page, "音乐", "Music"));
        context.Register(new(Compact, ContributionKind.Compact, "正在播放的音乐", "Music now playing"));
        context.Register(new(Equalizer, ContributionKind.Compact, "律动条", "Equalizer"));
        context.Register(new(Indicator, ContributionKind.Indicator, "播放进度", "Playback progress"));
        context.Register(new(SettingsId, ContributionKind.Settings, "音乐设置", "Music settings"));
        context.Register(new(Service, ContributionKind.Background, "系统媒体会话", "System media sessions"));
    }

    public void Bind(MusicEnvironment environment)
    {
        if (_disposed) return;
        _environment = environment;
        _lyrics ??= new LyricsService(appleLyricsFile: Path.Combine(environment.DataDirectory, "apple-music-lyrics.json"),
            kugouLyricFolder: LyricsService.KugouLyricFolder);
        _ = ApplyDemand();
    }

    public void VisibilityChanged(PluginView view)
    {
        if (view.ContributionId is not (Page or Compact or Equalizer or Indicator)) return;
        var key = (view.ContributionId, view.WindowId);
        if (view.Visible) _visible.Add(key); else _visible.Remove(key);
        _ = ApplyDemand();
    }

    private Task ApplyDemand()
    {
        if (_disposed || _environment == null || _desktop?.Offline == true ||
            _context is not { } context || context.Lifetime.IsCancellationRequested)
            return Task.CompletedTask;
        if (_visible.Count == 0 && _coverWatchCount == 0 && !NeedsTrackNotices) { Stop(); return Task.CompletedTask; }
        if (_lifetime != null) return _request ?? Task.CompletedTask;
        var dispatcher = _environment.Dispatcher;
        _lifetime = new();
        _refresh = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        _refresh.Tick += RefreshTick;
        _recovery = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(30) };
        _recovery.Tick += Retry;
        _recovery.Start();
        StartQqTransport();
        StartDesktopTransports();
        _request = RequestAsync(_lifetime.Token);
        context.Track(_request);
        return _request;
    }

    private async Task RequestAsync(CancellationToken token)
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(token);
            if (token.IsCancellationRequested) return;
            _manager = manager;
            manager.SessionsChanged += SessionsChanged;
            manager.CurrentSessionChanged += CurrentChanged;
            Error = null;
            Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) { Error = ex.Message; Changed?.Invoke(); } }
    }

    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager manager, SessionsChangedEventArgs args) => Schedule(topology: true);
    private void CurrentChanged(GlobalSystemMediaTransportControlsSessionManager manager, CurrentSessionChangedEventArgs args) => Schedule();
    private void MetadataChanged(Session session, MediaPropertiesChangedEventArgs args) => Schedule(session, true);
    private void PlaybackChanged(Session session, PlaybackInfoChangedEventArgs args) => Schedule(session);
    private void TimelineChanged(Session session, TimelinePropertiesChangedEventArgs args) => Schedule(session);
    private void Schedule(Session? session = null, bool metadata = false, bool topology = false)
    {
        if (_disposed || _environment is not { } environment || environment.Dispatcher.HasShutdownStarted) return;
        environment.Dispatcher.BeginInvoke(() =>
        {
            if (_lifetime == null || _refresh == null) return;
            if (topology) _listDirty = true;
            if (session != null && _sources.TryGetValue(session, out var source))
            { source.Dirty = true; if (metadata) { source.Metadata = true; source.Revision++; } }
            if (!_refresh.IsEnabled) _refresh.Start();
        });
    }
    private void RefreshTick(object? sender, EventArgs args) { _refresh?.Stop(); Refresh(); }
    private void Retry(object? sender, EventArgs args)
    {
        if (_lifetime == null || _context.Lifetime.IsCancellationRequested) return;
        if (_manager == null)
        {
            if (_request?.IsCompleted != false)
            {
                _request = RequestAsync(_lifetime.Token);
                _context.Track(_request);
            }
            return;
        }
        _listDirty = true;
        foreach (var source in _sources.Values) source.Dirty = source.Metadata = true;
        Refresh();
    }

    private void Refresh()
    {
        if (_manager == null || _lifetime == null || _context.Lifetime.IsCancellationRequested) return;
        try
        {
            bool changed = false;
            if (_listDirty)
            {
                _listDirty = false;
                var sessions = _manager.GetSessions().ToArray();
                var now = DateTimeOffset.UtcNow;
                _departed.RemoveAll(item => item.Until <= now);
                foreach (var stale in _sources.Keys.Except(sessions).ToArray())
                {
                    _departed.Add((_sources[stale], now.AddSeconds(4)));
                    Detach(stale); _sources.Remove(stale); changed = true;
                }
                foreach (var session in sessions.Where(s => !_sources.ContainsKey(s)))
                {
                    _sources[session] = new Source(session);
                    session.MediaPropertiesChanged += MetadataChanged; session.PlaybackInfoChanged += PlaybackChanged; session.TimelinePropertiesChanged += TimelineChanged;
                }
            }
            UpdateAppleTransport();
            foreach (var source in _sources.Values.ToArray())
                if (source.Dirty && !source.Reading) _context.Track(Read(source, _lifetime.Token));
            var current = _manager.GetCurrentSession();
            if (!Equals(current, Preferred)) { Preferred = current; changed = true; }
            if (changed) Changed?.Invoke();
        }
        catch (Exception error) { Error = error.Message; Changed?.Invoke(); }
    }

    private void Detach(Session session)
    { session.MediaPropertiesChanged -= MetadataChanged; session.PlaybackInfoChanged -= PlaybackChanged; session.TimelinePropertiesChanged -= TimelineChanged; }
    private async Task Read(Source source, CancellationToken token)
    {
        int revision = source.Revision;
        bool metadata = source.Metadata;
        source.Metadata = source.Dirty = false;
        source.Reading = true;
        try
        {
            var track = source.Track ?? new MediaTrack { PositionKnown = false };
            var cover = source.Cover;
            var coverBytes = source.CoverBytes;
            if (metadata)
            {
                var properties = await source.Session.TryGetMediaPropertiesAsync().AsTask(token);
                var (artist, album) = MediaRouting.SessionArtistAlbum(source.App, properties.Artist ?? "", properties.AlbumTitle ?? "");
                var updated = track with { Title = properties.Title ?? "", Artist = artist, Album = album };
                if (!MediaRouting.SameSong(track, updated)) { cover = null; coverBytes = null; }
                track = updated;
                if (properties.Thumbnail is { } thumbnail)
                {
                    try
                    {
                        using var stream = await thumbnail.OpenReadAsync().AsTask(token);
                        if (stream.Size is > 0 and < 16_777_216)
                        {
                            using var reader = new Windows.Storage.Streams.DataReader(stream);
                            await reader.LoadAsync((uint)stream.Size).AsTask(token);
                            var bytes = new byte[(int)stream.Size]; reader.ReadBytes(bytes);
                            // Unchanged artwork keeps its image, so periodic rereads do not rebuild the page.
                            // Decoding a large cover took tens of milliseconds on the UI thread; the frozen image is made on the pool.
                            if (coverBytes is null || !bytes.AsSpan().SequenceEqual(coverBytes)) { cover = await Task.Run(() => DecodeCover(bytes)); coverBytes = bytes; }
                        }
                    }
                    catch { /* Artwork failure must not suppress controls. */ }
                }
            }
            var playback = source.Session.GetPlaybackInfo(); var controls = playback.Controls;
            var timeline = source.Session.GetTimelineProperties();
            var state = playback.PlaybackStatus switch
            {
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaState.Playing,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => MediaState.Paused,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => MediaState.Stopped,
                _ => MediaState.Unknown
            };
            bool known = timeline.EndTime > timeline.StartTime && timeline.LastUpdatedTime.Year > 1601 &&
                timeline.Position >= timeline.StartTime && timeline.Position <= timeline.EndTime;
            if (token.IsCancellationRequested || revision != source.Revision || !_sources.ContainsValue(source)) return;
            source.Cover = cover; source.CoverBytes = coverBytes;
            var read = track with
            {
                Id = source.Id, State = state, Source = MediaAppTarget.DisplayName(source.App, AppIdentity.RegisteredName),
                PositionKnown = known, Start = timeline.StartTime, End = timeline.EndTime,
                ReportedPosition = timeline.Position, PositionAt = timeline.LastUpdatedTime,
                MinSeek = timeline.MinSeekTime, MaxSeek = timeline.MaxSeekTime, Rate = playback.PlaybackRate ?? 1,
                CanToggle = controls.IsPlayPauseToggleEnabled || (state == MediaState.Playing ? controls.IsPauseEnabled : controls.IsPlayEnabled),
                CanPrevious = controls.IsPreviousEnabled, CanNext = controls.IsNextEnabled,
                CanSeek = known && controls.IsPlaybackPositionEnabled,
                CanShuffle = controls.IsShuffleEnabled, CanRepeat = controls.IsRepeatEnabled, Shuffle = playback.IsShuffleActive == true,
                Repeat = playback.AutoRepeatMode switch { MediaPlaybackAutoRepeatMode.Track => MediaRepeat.Track, MediaPlaybackAutoRepeatMode.List => MediaRepeat.List, _ => MediaRepeat.None }
            };
            if (MediaRouting.IsAppleMusic(source.App))
            {
                (read, source.WholeSeconds) = MediaRouting.FromWholeSeconds(source.WholeSeconds, read);
                if (source.Track is { } prior && MediaRouting.SettlingAfterSeek(prior, read, source.SeekAt, DateTimeOffset.UtcNow))
                    read = read with { State = MediaState.Playing, Start = prior.Start, ReportedPosition = prior.ReportedPosition, PositionAt = prior.PositionAt };
            }
            if (source.Track == null)
            {
                var previous = _departed.FindIndex(item => item.Until > DateTimeOffset.UtcNow && item.Source.App == source.App
                    && item.Source.Track is { } known && MediaRouting.SameSong(known, read));
                if (previous >= 0)
                {
                    source.Id = _departed[previous].Source.Id;
                    _departed.RemoveAt(previous); read = read with { Id = source.Id };
                }
            }
            source.Track = read; Changed?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            Error = Loc.T("Windows 媒体读取失败：", "Reading Windows media failed: ") + ex.Message;
            if (source.Track is { } previous) source.Track = previous with { State = MediaState.Unknown, PositionKnown = false,
                CanToggle = false, CanPrevious = false, CanNext = false, CanSeek = false, CanRepeat = false, CanShuffle = false };
        }
        finally { source.Reading = false; if (source.Dirty && !token.IsCancellationRequested) Schedule(); }
    }

    private const int CoverPixels = 512;
    internal static BitmapSource? DecodeCover(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            try { return Decode(BitmapCreateOptions.None); }
            // An empty EXIF block in some QQ covers makes WIC's color-context read fail.
            // Decode the pixels without that metadata, while keeping normal color handling first.
            catch (IOException) { return Decode(BitmapCreateOptions.IgnoreColorProfile); }
        }
        catch { return null; }

        // At most CoverPixels wide, and never wider than the picture itself: a smaller cover is not enlarged into a larger bitmap.
        BitmapSource Decode(BitmapCreateOptions options)
        {
            using var memory = new MemoryStream(bytes);
            int width = BitmapDecoder.Create(memory, options | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            memory.Position = 0;
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = options;
            image.DecodePixelWidth = Math.Clamp(width, 1, CoverPixels); image.StreamSource = memory; image.EndInit(); image.Freeze(); return image;
        }
    }

    private static async Task<bool> SystemCommandAsync(Session? session, MediaCommand command)
    {
        if (session is null) return false;
        var info = session.GetPlaybackInfo(); var controls = info.Controls;
        return command switch
        {
            // The system media session has no command for liking a song.
            MediaCommand.Like => false,
            MediaCommand.Previous => controls.IsPreviousEnabled && await session.TrySkipPreviousAsync(),
            MediaCommand.Next => controls.IsNextEnabled && await session.TrySkipNextAsync(),
            MediaCommand.Shuffle => controls.IsShuffleEnabled && await session.TryChangeShuffleActiveAsync(info.IsShuffleActive != true),
            MediaCommand.Repeat => controls.IsRepeatEnabled && await session.TryChangeAutoRepeatModeAsync(info.AutoRepeatMode switch
            { MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List, MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track, _ => MediaPlaybackAutoRepeatMode.None }),
            _ => controls.IsPlayPauseToggleEnabled ? await session.TryTogglePlayPauseAsync()
                : info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    ? controls.IsPauseEnabled && await session.TryPauseAsync() : controls.IsPlayEnabled && await session.TryPlayAsync()
        };
    }
    public async Task<bool> SendAsync(Session session, MediaCommand command)
    {
        if (_lifetime == null || !_sources.TryGetValue(session, out var source)) return false;
        var token = _lifetime.Token;
        try
        {
            if (command is (MediaCommand.Shuffle or MediaCommand.Repeat) && AppleControlsAvailable(source) &&
                await RunAppleCommand((transport, cancellation) => transport.SendAsync(command, cancellation))) return true;
            token.ThrowIfCancellationRequested();
            var operation = SystemCommandAsync(session, command);
            _context.Track(operation);
            return await operation.WaitAsync(TimeSpan.FromSeconds(2), token);
        }
        catch (Exception) { return false; }
        finally { Schedule(session); }
    }
    public async Task<bool> SeekAsync(Session session, MediaTrack track, double fraction)
    {
        if (_lifetime == null || !_sources.TryGetValue(session, out var source) || source.Track is null ||
            DisplayTrack(source) is not { HasTimeline: true, CanSeek: true } current || !double.IsFinite(fraction)
            || !MediaRouting.SameSong(current, track)) return false;
        var token = _lifetime.Token;
        try
        {
            long ticks = current.SeekTicks(fraction);
            if (AppleControlsAvailable(source) && _appleState?.CanSeek == true)
            {
                source.SeekAt = DateTimeOffset.UtcNow;
                if (await RunAppleCommand((transport, cancellation) => transport.SeekAsync(TimeSpan.FromTicks(ticks) - current.Start, cancellation)))
                {
                    if (!token.IsCancellationRequested && source.Track is { } latest && MediaRouting.SameSong(latest, current))
                    {
                        source.Track = latest with { ReportedPosition = TimeSpan.FromTicks(ticks), PositionAt = DateTimeOffset.UtcNow };
                        Changed?.Invoke();
                    }
                    return true;
                }
                source.SeekAt = default;
            }
            return source.Track?.CanSeek == true && await session.TryChangePlaybackPositionAsync(ticks).AsTask(token).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception) { return false; }
        finally { Schedule(session); }
    }
    public async Task<bool> ModeAsync(Session session, MediaTrack current, MusicPlaybackMode mode)
    {
        if (_lifetime == null || !_sources.TryGetValue(session, out var source) || source.Track is not { } track || !MediaRouting.SameSong(track, current)
            || !MusicPlaybackModes.Supported(track).Contains(mode)) return false;
        try
        {
            var token = _lifetime.Token;
            var info = session.GetPlaybackInfo();
            bool shuffle = mode == MusicPlaybackMode.Shuffle;
            if ((info.IsShuffleActive == true) != shuffle &&
                !await session.TryChangeShuffleActiveAsync(shuffle).AsTask(token).WaitAsync(TimeSpan.FromSeconds(2))) return false;
            if (shuffle || !current.CanRepeat) return true;
            var repeat = mode switch { MusicPlaybackMode.List => MediaPlaybackAutoRepeatMode.List, MusicPlaybackMode.Track => MediaPlaybackAutoRepeatMode.Track, _ => MediaPlaybackAutoRepeatMode.None };
            return info.AutoRepeatMode == repeat || await session.TryChangeAutoRepeatModeAsync(repeat).AsTask(token).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception) { return false; }
        finally { Schedule(session); }
    }

    private TimeSpan _linger;
    public TimeSpan MeterLinger { set { _linger = value; if (_meter != null) _meter.Linger = value; } }
    public float Peak => _meter?.Peak ?? 0;
    public bool Levels(Span<double> levels, EqualizerMode mode) => _meter?.TryFill(levels, mode) ?? false;
    public void SetAudio(MediaAppOwner? owner, bool player, bool system, bool standIn)
    {
        if (_disposed || _lifetime == null) return;
        if (_meter == null && (player || system))
        {
            _meter = new AudioLevelMeter { Linger = _linger };
            _context.Track(_meter.Released);
        }
        _meter?.SetSource(owner, player, system, standIn);
    }

    private void Stop()
    {
        ClearTrackNotice();
        if (_lifetime == null) return;
        _lifetime.Cancel();
        StopAppleTransport();
        StopQqTransport();
        StopDesktopTransports();
        _refresh?.Stop(); _recovery?.Stop(); _refresh = _recovery = null;
        _selectionRecheck?.Stop(); _selectionRecheck=null; _selectionDue=null;
        if (_manager != null) { _manager.SessionsChanged -= SessionsChanged; _manager.CurrentSessionChanged -= CurrentChanged; }
        foreach (var session in _sources.Keys) Detach(session);
        _audioViews.Clear(); _sources.Clear(); _departed.Clear(); _listDirty = true; _manager = null; Preferred = null; _request = null;
        if (_meter != null) { _meter.Dispose(); AudioReleased = _meter.Released; _meter = null; }
        _lifetime.Dispose(); _lifetime = null;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; Stop();
        LibcefFile.OpenSetup = null;
        _lyrics?.Dispose(); _lyrics = null; _visible.Clear();
        _compactTrackTitles.Clear();
        Changed = null; _environment = null;
    }
}
