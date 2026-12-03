using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private FrameworkElement CreateCompactTitle(DesktopViewRequest request, DeckSettings settings)
    {
        double scale = request.Scale;
        var metrics = CompactMusicLayout.Calculate(CompactMusicLayout.TextSlot * scale, scale, media: false, rings: 0, text: true, clockFace: 0);
        var look = new MusicPageLook(request);
        bool motion = MotionConditions.Allowed(settings.Animations, SystemParameters.ClientAreaAnimation, request.HighContrast);
        bool inkFade = look.InkFade || !request.HighContrast && settings.MusicCompactBackdrop != MusicBackdrop.None;
        var view = new MusicCompactPanel(settings, scale) { Orientation = Orientation.Horizontal };
        var title = new MusicMarquee
        {
            PanelFont = request.PanelFont, HighContrast = request.HighContrast, HighContrastTertiary = look.ColorOf("textTertiary"), FontSize = metrics.TextFont, Height = metrics.TextHeight,
            EdgeWidth = metrics.TextEdge, Baseline = null, CenterCompactInk = true, Laps = true,
            InkFade = inkFade, Backdrop = inkFade ? null : look.MarqueeBackdrop,
            Foreground = MusicPagePaint.Brush(look.Primary), VerticalAlignment = VerticalAlignment.Center
        };
        double artSize = CompactGeometry.Whole(20 * scale);
        var art = new Image
        {
            Width = artSize, Height = artSize, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, CompactGeometry.Gap(scale), 0), Clip = new RectangleGeometry(new Rect(0, 0, artSize, artSize),
                look.Corner(4 * scale), look.Corner(4 * scale))
        };
        if (settings.MusicCompactCover) view.Children.Add(art);
        if (settings.MusicText != CompactMusicText.None) view.Children.Add(title);
        view.ConfigureTitle(title, motion);
        AttachGestures(view, settings);

        var position = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        var hold = new LyricHold();
        PlaybackSource? current = null;
        BrimDeck.Core.Lyrics words = BrimDeck.Core.Lyrics.Empty;
        MusicLyricsState lyricsState = default;
        CancellationTokenSource? pending = null;
        bool showTrackTitle = false;
        string? lyricKey = null;
        bool frames = false;
        bool showsLyrics = settings.MusicText == CompactMusicText.Lyrics;
        bool Mounted() => view.IsLoaded && view.IsVisible && !_disposed;

        void StopLyrics()
        {
            pending?.Cancel();
            pending?.Dispose();
            pending = null;
            lyricKey = null;
            words = BrimDeck.Core.Lyrics.Empty;
            lyricsState = default;
            hold = new LyricHold();
        }
        void Frames(bool wanted)
        {
            if (frames == wanted) return;
            frames = wanted;
            if (wanted) CompositionTarget.Rendering += Frame;
            else CompositionTarget.Rendering -= Frame;
        }
        void Frame(object? sender, EventArgs e) => DrawTitle();
        void Refresh()
        {
            var previous = current?.Track;
            current = _disposed ? null : Playing(AvailableSessions());
            var track = current?.Track;
            bool changed = track is not null && (previous is null || previous.Id != track.Id || !MediaRouting.SameSong(previous, track));
            if (changed) StopLyrics();
            bool shown = track is { State: not MediaState.Stopped };
            bool paused = track?.State == MediaState.Paused;
            art.Source = current?.Cover;
            art.Visibility = shown && art.Source is not null && !(paused && settings.MusicPausedHide is PausedMusicHide.Cover or PausedMusicHide.Both)
                ? Visibility.Visible : Visibility.Collapsed;
            bool showText = shown && settings.MusicText != CompactMusicText.None && !(paused && settings.MusicPausedHide is PausedMusicHide.Text or PausedMusicHide.Both);
            title.Visibility = showText ? Visibility.Visible : Visibility.Collapsed;
            view.UpdateBackdrop(track, current?.Cover, request);
            if (Mounted() && showText && track is not null && showsLyrics)
            {
                string key = track.SongKey + "|" + track.EmbeddedLyrics;
                if (key != lyricKey)
                {
                    StopLyrics();
                    lyricKey = key;
                    lyricsState = MusicLyricsState.Loading;
                    pending = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
                    _context.Track(Read(track, pending.Token));
                }
                position.Start();
            }
            else { StopLyrics(); position.Stop(); }
            DrawTitle();
            view.RefreshCompactMetrics();
        }
        async Task Read(MediaTrack track, CancellationToken token)
        {
            try
            {
                var ready = _desktop?.Offline == true
                    ? BrimDeck.Core.Lyrics.Parse(track.EmbeddedLyrics ?? "", null, track.Duration.TotalSeconds, track.Source)
                    : await Lyrics.FindAsync(track, true, token);
                if (token.IsCancellationRequested) return;
                words = ready;
                lyricsState = ready.Offline ? MusicLyricsState.Offline : ready.Lines.Count > 0 || ready.Instrumental
                    ? MusicLyricsState.Ready : MusicLyricsState.None;
                DrawTitle();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                lyricsState = MusicLyricsState.Unavailable;
                _desktop?.Log(ex);
                DrawTitle();
            }
        }
        void DrawTitle()
        {
            if (current?.Track is not { State: not MediaState.Stopped } track || title.Visibility != Visibility.Visible)
            {
                title.Text = "";
                title.Karaoke(null, default);
                Frames(false);
                return;
            }
            var now = DateTimeOffset.UtcNow;
            bool lyric = showsLyrics && !showTrackTitle;
            string line = !lyric ? "" : track.IsQqMusic && words.Lines.Count == 0 && !words.Instrumental
                ? track.CurrentLyric ?? "" : words.At(track, now, hold).Current;
            string caption = track.CaptionFor(settings.MusicCaptionOrder);
            string text = line.Length > 0 ? line : lyric && !(words.Instrumental && settings.MusicInstrumentalTitle) && CompactLyricStatus(lyricsState) is { Length: > 0 } label
                ? label : caption;
            if (title.Text != text)
            {
                title.Text = text;
                view.RefreshCompactMetrics();
            }
            Color color = line.Length > 0 ? MusicInk(request, "textPrimary", settings.MusicLyricColor, settings.MusicLyricCustomColor, current.Cover) : look.ColorOf("textPrimary");
            if (title.Foreground is not SolidColorBrush ink || ink.Color != color)
            {
                ink = new SolidColorBrush(color);
                ink.Freeze();
                title.Foreground = ink;
            }
            var (timing, sweep) = line.Length > 0 ? words.Karaoke(track, now, hold, settings.MusicSimulatedKaraoke) : default;
            title.Karaoke(timing, motion ? sweep : sweep with { Rate = 0 });
            Frames(Mounted() && motion && track.State == MediaState.Playing && timing is not null);
        }
        void Stop()
        {
            Frames(false);
            position.Stop();
            StopLyrics();
            showTrackTitle = false;
        }
        view.Loaded += (_, _) =>
        {
            if (settings.MusicText != CompactMusicText.None)
                _compactTrackTitles[view] = visible => { showTrackTitle = visible; DrawTitle(); };
            Changed += Refresh;
            title.Replay();
            Refresh();
        };
        view.Unloaded += (_, _) => { _compactTrackTitles.Remove(view); Changed -= Refresh; Stop(); };
        view.IsVisibleChanged += (_, _) => { if (Mounted()) { title.Replay(); Refresh(); } else Stop(); };
        position.Tick += (_, _) => DrawTitle();
        Refresh();
        return view;
    }

    private static string CompactLyricStatus(MusicLyricsState state) => state switch
    {
        MusicLyricsState.Loading => Loc.T("正在加载歌词…", "Loading lyrics…"),
        MusicLyricsState.None => Loc.T("暂无歌词", "No lyrics"),
        MusicLyricsState.Unavailable => Loc.T("无法获取歌词", "Lyrics unavailable"),
        MusicLyricsState.Offline => Loc.T("未联网，无法获取歌词", "No internet connection for lyrics"),
        _ => ""
    };
}
