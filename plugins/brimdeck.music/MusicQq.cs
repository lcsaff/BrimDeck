using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private QqMediaConnection? _qq;
    private BitmapSource? _qqCover;
    private string? _qqCoverUrl;
    private HttpClient? _qqImages;
    private CancellationTokenSource? _qqImageRequest;

    private void StartQqTransport()
    {
        if (_environment is not { } environment || _qq != null) return;
        var connection = new QqMediaConnection();
        _qq = connection;
        connection.Changed += OnChange;
        _ = connection.StartAsync();
        _context.Track(connection.Completion);

        void OnChange()
        {
            if (environment.Dispatcher.HasShutdownStarted) return;
            environment.Dispatcher.BeginInvoke(() =>
            {
                if (_qq != connection || _lifetime == null) return;
                UpdateQqCover(connection.Snapshot?.CoverUrl);
                Changed?.Invoke();
            });
        }
    }

    private void StopQqTransport()
    {
        var connection = _qq;
        _qq = null;
        connection?.Dispose();
        _qqImageRequest?.Cancel();
        _qqImageRequest?.Dispose();
        _qqImageRequest = null;
        _qqImages?.Dispose();
        _qqImages = null;
        _qqCoverUrl = null;
        _qqCover = null;
    }

    private void MergeQqSession(List<PlaybackSource> sources)
    {
        if (_qq is not { Snapshot: { } snapshot } qq) return;
        int index = sources.FindIndex(source => source.Track.IsQqMusic && MediaRouting.SameSong(source.Track,
            new MediaTrack { Title = snapshot.Title, Artist = snapshot.Artist }));
        var system = index >= 0 ? sources[index] : null;
        if (index < 0)
        {
            // The verified QQ transport can report a new song before its Windows publisher catches up.
            // Replace an unambiguous QQ row, and use only the new song's controls, artwork and timing.
            var candidates = sources.Select((source, at) => (source, at)).Where(item => item.source.Track.IsQqMusic &&
                string.Equals(item.source.Owner.ProcessName, "QQMusic", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length == 1) index = candidates[0].at;
        }
        // A disconnected pipe can retain a stale song while QQ is open. Trust a live Windows session in this case.
        if (!qq.Ready && (index >= 0 || sources.Any(source => source.Track.IsQqMusic))) return;
        string routeId = index >= 0 ? sources[index].Track.Id : qq.Identity;
        var track = (system?.Track ?? new MediaTrack { Id = routeId, Source = "QQ 音乐", PositionKnown = false }) with
        {
            Title = snapshot.Title, Artist = snapshot.Artist, Album = snapshot.Album,
            SongId = snapshot.SongId ?? "", CurrentLyric = snapshot.CurrentLyric, CurrentLyricStart = snapshot.CurrentLyricStart,
            State = snapshot.State ?? system?.Track.State ?? MediaState.Unknown,
            CanToggle = snapshot.CanToggle || system?.Track.CanToggle == true,
            CanPrevious = snapshot.CanPrevious || system?.Track.CanPrevious == true,
            CanNext = snapshot.CanNext || system?.Track.CanNext == true,
            TimelinePending = snapshot.TimelinePending
        };
        if (snapshot is { Duration: { } duration, Position: { } position } && duration > TimeSpan.Zero && position >= TimeSpan.Zero && position <= duration)
            track = track with { Start = TimeSpan.Zero, End = duration, PositionKnown = true, PositionAt = snapshot.PositionAt ?? DateTimeOffset.UtcNow,
                ReportedPosition = position, MinSeek = TimeSpan.Zero, MaxSeek = duration, CanSeek = snapshot.CanSeek || system?.Track.CanSeek == true };
        var merged = new PlaybackSource(track, system?.Cover ?? _qqCover, new(qq.ProcessId, "QQMusic", system?.Owner.AppId ?? "QQMusic.exe"), system?.Session, qq);
        if (index >= 0) sources[index] = merged;
        else sources.Add(merged);
    }

    private Task<bool> SendAsync(PlaybackSource source, MediaCommand command)
    {
        if (_lifetime == null || source.Desktop != null && !DesktopCurrent(source.Desktop) || source.Qq != null && source.Qq != _qq) return Task.FromResult(false);
        if (command == MediaCommand.Like && source.Desktop is { } selectedNative && !DesktopSongMatches(source.Track, selectedNative.Snapshot))
            return Task.FromResult(false);
        return MediaRouting.DispatchAsync(async () => source.Desktop is { } native ? Dispatch(await native.CommandAsync(command, source.Track.State))
                : source.Qq is { } qq ? Dispatch(await qq.CommandAsync(command, source.Track.State)) : MediaDispatchResult.Unavailable,
            async () => source.Session is { } session && await SendAsync(session, command));
    }

    private Task<bool> SeekAsync(PlaybackSource source, double fraction)
    {
        if (_lifetime == null || source.Desktop != null && !DesktopCurrent(source.Desktop) || !double.IsFinite(fraction) || source.Track is not { HasTimeline: true, CanSeek: true } ||
            source.Qq != null && source.Qq != _qq) return Task.FromResult(false);
        if (source.Desktop is { } selectedNative && !DesktopSongMatches(source.Track, selectedNative.Snapshot)) return Task.FromResult(false);
        if (source.Qq?.Snapshot is { } current && (!MediaRouting.SameSong(source.Track, new MediaTrack { Title = current.Title, Artist = current.Artist }) ||
            (current.SongId is { Length: > 0 } id && source.Track.SongId.Length > 0 && source.Track.SongId != id))) return Task.FromResult(false);
        return MediaRouting.DispatchAsync(async () => source.Desktop is { } native ? Dispatch(await native.SeekAsync(TimeSpan.FromTicks(source.Track.SeekTicks(fraction)) - source.Track.Start))
                : source.Qq is { } qq ? Dispatch(await qq.SeekAsync(TimeSpan.FromTicks(source.Track.SeekTicks(fraction)) - source.Track.Start)) : MediaDispatchResult.Unavailable,
            async () => source.Session is { } session && await SeekAsync(session, source.Track, fraction));
    }

    private static MediaDispatchResult Dispatch(DesktopCommandResult result) => result switch
    {
        DesktopCommandResult.Sent => MediaDispatchResult.Sent,
        DesktopCommandResult.Uncertain => MediaDispatchResult.Uncertain,
        _ => MediaDispatchResult.Unavailable
    };

    private Task<bool> ChangePlaybackMode(PlaybackSource source, MusicPlaybackMode mode)
    {
        if (_lifetime is null || source.Desktop is { } connection && !DesktopCurrent(connection)) return Task.FromResult(false);
        return MediaRouting.DispatchAsync(async () => source.Desktop is { } native
                ? Dispatch(await native.SetPlaybackModeAsync(mode)) : MediaDispatchResult.Unavailable,
            async () => source.Session is { } session && await ModeAsync(session, source.Track, mode));
    }

    private static bool DesktopSongMatches(MediaTrack track, DesktopMediaSnapshot? current) => current is not null &&
        MediaRouting.SameSong(track, new MediaTrack { Title = current.Title, Artist = current.Artist }) &&
        (current.SongId is not { Length: > 0 } id || track.SongId.Length == 0 || track.SongId == id);

    private void UpdateQqCover(string? url)
    {
        if (url == _qqCoverUrl) return;
        _qqCoverUrl = url;
        _qqCover = null;
        _qqImageRequest?.Cancel();
        _qqImageRequest?.Dispose();
        _qqImageRequest = null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || _lifetime == null) return;
        _qqImageRequest = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _qqImageRequest.CancelAfter(TimeSpan.FromSeconds(6));
        _qqImages ??= new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        _context.Track(ReadCoverAsync(_qqImages, new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri,
            _qqImageRequest.Token, image => { _qqCover = image; Changed?.Invoke(); }));
    }

    private async Task ReadCoverAsync(HttpClient http, Uri address, CancellationToken token, Action<BitmapSource?> apply)
    {
        const int maxBytes = 16 * 1024 * 1024;
        try
        {
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > maxBytes) return;
            using var input = await response.Content.ReadAsStreamAsync(token);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await input.ReadAsync(buffer, token)) != 0)
            {
                if (output.Length + count > maxBytes) return;
                output.Write(buffer, 0, count);
            }
            var image = await Task.Run(() => DecodeCover(output.ToArray()), token);
            if (!token.IsCancellationRequested) apply(image);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException) { }
    }
}
