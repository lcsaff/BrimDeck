using BrimDeck.Core;
using BrimDeck.Native;
using BrimDeck.DesktopContracts;
using System.IO;
using System.Windows.Media.Imaging;
using System.Net.Http;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private NeteaseSource? _netease;
    private KugouCdpConnection? _kugou;
    private readonly Dictionary<IMediaPlayerConnection, (byte[] Bytes, BitmapSource Image)> _desktopCovers = [];
    private readonly Dictionary<IMediaPlayerConnection, string?> _desktopCoverUrls = [];
    private readonly Dictionary<IMediaPlayerConnection, BitmapSource?> _desktopRemoteCovers = [];

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (!NeedsTrackNotices) ClearTrackNotice(resetSource: false);
        _ = ApplyDemand();
        if (_netease is not { } source || _environment is not { } environment) return;
        source.AutoFullControl = environment.Settings().NeteaseAutoFullControl;
        source.FileFullControl = environment.Settings().NeteaseFullControl;
        if (_kugou is { } kugou) kugou.FileFullControl = environment.Settings().KugouFullControl;
    }

    private bool DesktopCurrent(IMediaPlayerConnection connection) => ReferenceEquals(connection, _netease) || ReferenceEquals(connection, _kugou);

    private void StartDesktopTransports()
    {
        if (_environment is not { } environment || _netease != null) return;
        _netease = new NeteaseSource
        {
            AutoFullControl = environment.Settings().NeteaseAutoFullControl,
            FileFullControl = environment.Settings().NeteaseFullControl
        };
        _kugou = new KugouCdpConnection { FileFullControl = environment.Settings().KugouFullControl };
        foreach (var connection in new IMediaPlayerConnection[] { _netease, _kugou })
        {
            connection.Changed += ChangedSource;
            _ = connection.StartAsync();
        }
        _context.Track(_netease.Completion());
        _context.Track(_kugou.Completion());
    }

    private void ChangedSource()
    {
        if (_environment is not { } environment || environment.Dispatcher.HasShutdownStarted) return;
        environment.Dispatcher.InvokeAsync(() => { if (_lifetime != null && !_disposed) Changed?.Invoke(); });
    }

    private void StopDesktopTransports()
    {
        foreach (var connection in new IMediaPlayerConnection?[] { _netease, _kugou })
        {
            if (connection is null) continue;
            connection.Changed -= ChangedSource;
            connection.Dispose();
        }
        _netease = null;
        _kugou = null;
        _desktopCovers.Clear();
        _desktopCoverUrls.Clear();
        _desktopRemoteCovers.Clear();
    }

    private void MergeDesktopSessions(List<PlaybackSource> sources)
    {
        if (_netease is { } netease) Merge(netease, "cloudmusic", "网易云音乐");
        if (_kugou is { } kugou) Merge(kugou, "KuGou", "酷狗音乐");
        return;

        void Merge(IMediaPlayerConnection connection, string process, string caption)
        {
            if (connection.Snapshot is not { Title.Length: > 0 } snapshot) return;
            var candidates = sources.Select((source, index) => (source, index)).Where(item =>
                string.Equals(item.source.Owner.ProcessName, process, StringComparison.OrdinalIgnoreCase)).ToArray();
            var same = candidates.FirstOrDefault(item => MediaRouting.SameSong(item.source.Track,
                new MediaTrack { Title = snapshot.Title, Artist = snapshot.Artist }));
            int index = same.source is not null ? same.index : candidates.Length == 1 ? candidates[0].index : -1;
            var system = index >= 0 ? sources[index] : null;
            var track = new MediaTrack
            {
                Id = system?.Track.Id ?? process + ":" + connection.ProcessId,
                Source = caption, Title = snapshot.Title, Artist = snapshot.Artist, Album = snapshot.Album,
                SongId = snapshot.SongId ?? "", State = snapshot.State ?? MediaState.Unknown,
                CanToggle = snapshot.CanToggle, CanNext = snapshot.CanNext, CanPrevious = snapshot.CanPrevious,
                CanSeek = snapshot.CanSeek, CanShuffle = snapshot.CanShuffle, CanRepeat = snapshot.CanRepeat,
                CanLike = snapshot.CanLike, Liked = snapshot.Liked,
                Rate = snapshot.Rate, TimelinePending = snapshot.TimelinePending,
                IsNeteaseLog = snapshot.IsNeteaseLog, PreviousRestricted = snapshot.PreviousRestricted,
                EmbeddedLyrics = snapshot.SyncedLyrics ?? "",
                Shuffle = snapshot.Shuffle == true, Repeat = snapshot.Repeat ?? MediaRepeat.None,
                CurrentLyric = snapshot.CurrentLyric, CurrentLyricStart = snapshot.CurrentLyricStart,
                PositionKnown = snapshot.Position.HasValue && snapshot.Duration > TimeSpan.Zero,
                Start = TimeSpan.Zero, End = snapshot.Duration ?? TimeSpan.Zero,
                ReportedPosition = snapshot.Position ?? TimeSpan.Zero, PositionAt = snapshot.PositionAt ?? DateTimeOffset.UtcNow,
                MinSeek = TimeSpan.Zero, MaxSeek = snapshot.Duration ?? TimeSpan.Zero
            };
            if (snapshot.IsNeteaseLog) track = MediaRouting.PreferSystem(track, system?.Track);
            ReadDesktopCover(connection, snapshot.CoverUrl);
            bool nativeSong = MediaRouting.SameSong(track, new MediaTrack { Title = snapshot.Title, Artist = snapshot.Artist });
            bool systemSong = system is not null && MediaRouting.SameSong(track, system.Track);
            var cover = (systemSong ? system?.Cover : null) ?? (nativeSong ? DesktopCover(connection, snapshot.Cover)
                ?? _desktopRemoteCovers.GetValueOrDefault(connection) : null);
            var merged = new PlaybackSource(track, cover, new(connection.ProcessId, process,
                system?.Owner.AppId ?? process + ".exe"), system?.Session, Desktop: connection);
            if (index >= 0) sources[index] = merged;
            else sources.Add(merged);
        }
    }

    private void ReadDesktopCover(IMediaPlayerConnection connection, string? url)
    {
        if (_desktopCoverUrls.TryGetValue(connection, out var previous) && previous == url) return;
        _desktopCoverUrls[connection] = url;
        _desktopRemoteCovers.Remove(connection);
        if (_lifetime is null || !Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")) return;
        var http = _qqImages ??= new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var lifetime = _lifetime.Token;
        _context.Track(Read());
        return;

        async Task Read()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            await ReadCoverAsync(http, address, timeout.Token, image =>
            {
                if (!DesktopCurrent(connection) || _desktopCoverUrls.GetValueOrDefault(connection) != url) return;
                _desktopRemoteCovers[connection] = image;
                Changed?.Invoke();
            });
        }
    }

    private BitmapSource? DesktopCover(IMediaPlayerConnection connection, byte[]? bytes)
    {
        if (bytes is not { Length: > 0 }) { _desktopCovers.Remove(connection); return null; }
        if (_desktopCovers.TryGetValue(connection, out var cached) && ReferenceEquals(cached.Bytes, bytes)) return cached.Image;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            _desktopCovers[connection] = (bytes, image);
            return image;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException)
        {
            _desktopCovers.Remove(connection);
            return null;
        }
    }
}
