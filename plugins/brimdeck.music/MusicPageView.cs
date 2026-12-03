using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using JsonValue = System.Text.Json.Nodes.JsonValue;
using MediaLyrics = BrimDeck.Core.Lyrics;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private IDesktopPlatform? _desktop;

    private sealed partial class MusicPageView : Grid, IDesktopPageLayout, IDesktopPageInteraction, IDesktopNativeWheel, IDesktopSurfaceBackdrop
    {
        private const string InfoShareKey = "MusicInfoShare";
        private static readonly TimeSpan AlbumWait = TimeSpan.FromSeconds(3), LyricsWait = MusicTimelineHold.PendingHold;
        private static string SmtcHintWhy => Loc.T("开启网易云的 SMTC 后，才能在这里控制播放", "Turn on SMTC in NetEase to control playback here");
        private static string SmtcHintHow => Loc.T("位置：网易云音乐 › 设置 › 系统 › 开启 SMTC", "Where: NetEase Cloud Music › Settings › System › Enable SMTC");
        private readonly MusicPlugin _owner;
        private readonly DesktopViewRequest _request;
        private readonly DeckSettings Settings;
        private readonly MusicPageLook Look;
        private readonly Grid MusicContent = new(), _leaving = new();
        private readonly MusicPageBackdrop _backdrop = new();
        private readonly PageHandover _handover;
        private readonly PromptTimer _tick;
        private readonly MusicTimelineHold _timelineHold = new();
        private readonly MediaSeekPreview _seekPreview = new();
        private readonly LyricHold _lyricHold = new();
        private readonly HorizontalSwipe _swipe = new();
        private readonly ScaleTransform _musicCoverScale = new(1, 1);
        private readonly double[] _levels = new double[EqualizerOptions.MaximumBars];
        private readonly Dictionary<MediaCommand, (MusicTransportButton Button, string Icon)> _musicControlButtons = [];
        private PlaybackSource? _selected;
        private MediaTrack? _mediaTrack, _seekTrack, _musicSong;
        private BitmapSource? _mediaCover;
        private Color? _coverGlow;
        private MediaLyrics _lyrics = MediaLyrics.Empty;
        private MusicLyricsState _lyricsState;
        private CancellationTokenSource? _lyricsRequest;
        private string? _lyricsKey;
        private string _musicForm = "";
        private object? _musicRenderKey;
        private long _songArrived;
        private DateTimeOffset _songChangedAt, _lastBars, _lastPosition;
        private double _width, _height;
        private bool _rendered, Resizing, _musicHadLyrics, _seeking, _updatingSeek, _commandBusy, _controlStarting;
        private bool _renderingFrame;
        private Slider? _musicSeek;
        private TextBlock? _musicElapsed, _musicDuration, _lyricNext, _musicMessage, _musicSmtcHint;
        private MusicMarquee? _musicTitle, _lyricCurrent;
        private MusicEqualizer? _musicEqualizer;
        private Grid? _musicInfo;
        private Canvas? _musicControls;
        private Button? _musicFullControl;
        private (MediaCommand Id, long At)? _musicPointerClick;
        private Brush _musicAccent;
        private string? _message;
        private bool IsMusicPage => IsLoaded && IsVisible;
        private bool Animates => MotionConditions.Allowed(Settings.Animations, SystemParameters.ClientAreaAnimation, _request.HighContrast);
        public FrameworkElement SurfaceBackdrop => _backdrop;
        internal double PageWidth => _width;
        internal double PageHeight => _height;
        private bool MarqueeInkFade => Look.InkFade || !_request.HighContrast && Settings.MusicBackdrop != MusicBackdrop.None;
        private enum ControlTarget { None, NetEase, Apple, KuGou }

        public MusicPageView(MusicPlugin owner, DesktopViewRequest request, DeckSettings settings)
        {
            _owner = owner;
            _request = request;
            Settings = settings;
            Look = new(request);
            _musicAccent = MusicVisuals.Accent(null, Look);
            _handover = new(_leaving);
            _tick = new(Dispatcher, Tick) { Interval = TimeSpan.FromMilliseconds(32) };
            if (request.Options[InfoShareKey] is JsonValue existing && existing.TryGetValue<double>(out var share) && double.IsFinite(share))
                _musicInfoShare = MusicLayout.ClampInfoShare(share);
            double ReadSize(string key, double fallback) => request.Options[key] is JsonValue value && value.TryGetValue<double>(out var size) &&
                double.IsFinite(size) && size > 0 ? size : fallback;
            _width = ReadSize("page.width", settings.MusicWidth);
            _height = ReadSize("page.height", settings.MusicHeight);
            MusicPageMotion.Enable(this, Animates);
            if (request.Scale != 1) LayoutTransform = new ScaleTransform(request.Scale, request.Scale);
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck.Music;component/MusicTransportResources.xaml", UriKind.Relative) });
            ClipToBounds = true;
            Children.Add(MusicContent);
            Children.Add(_leaving);
            AttachMusicGestures();
            Loaded += (_, _) => { owner.Changed += Refresh; Refresh(); };
            Unloaded += (_, _) => { owner.Changed -= Refresh; StopPresentation(); };
            IsVisibleChanged += (_, _) => { if (IsMusicPage) Refresh(); else StopPresentation(); };
            RenderMusic();
        }

        public void ArrangePage(double width, double height, double bodyTop)
        {
            if (_width == width && _height == height) return;
            _width = width;
            _height = height;
            Resizing = true;
            try { RenderMusic(); }
            finally { Resizing = false; }
        }

        bool IDesktopPageInteraction.Holds(bool active) => active && (_seeking || _musicSplitDrag || _dragging);
        bool IDesktopPageInteraction.Escape()
        {
            if (!_seeking && !_musicSplitDrag && !_dragging) return false;
            CancelInput();
            return true;
        }
        void IDesktopPageInteraction.PressedAt(object? source) { }
        void IDesktopPageInteraction.Released() { }
        void IDesktopPageInteraction.Flush() => CancelInput();
        void IDesktopPageInteraction.Closed() => StopPresentation();

        private void CancelInput()
        {
            CancelGesture(immediate: true);
            _seeking = false;
            _seekTrack = null;
            if (_musicSeek is MusicTimelineSlider slider) { slider.Seeking = false; slider.ReleaseMouseCapture(); }
            if (_musicSplitDrag)
            {
                _musicSplitDrag = false;
                _musicInfoShare = _musicSplitStartShare;
                _musicSplitGrip?.ReleaseMouseCapture();
                _musicRenderKey = null;
                RenderMusic();
            }
            UpdateMusicPosition();
        }

        private void StopPresentation()
        {
            CancelInput();
            _tick.Stop();
            StopFrames();
            CancelLyrics();
            _owner.UpdateAudioView(this, null, false, false);
            _rendered = false;
        }

        private void Refresh()
        {
            if (!IsMusicPage || _owner._disposed) return;
            var selected = _owner.Playing(_owner.AvailableSessions());
            var track = selected?.Track;
            var old = _mediaTrack;
            var now = DateTimeOffset.UtcNow;
            if (track is not null && (old is null || old.Id != track.Id || !SameMediaSong(old, track)))
            {
                _songChangedAt = now;
                _message = null;
                if (_seeking) CancelInput();
            }
            _selected = selected;
            _mediaTrack = track;
            _timelineHold.Observe(track, now);
            if (!ReferenceEquals(_mediaCover, selected?.Cover))
            {
                _mediaCover = selected?.Cover;
                _musicAccent = MusicVisuals.Accent(_mediaCover, out _, out _coverGlow, Look);
            }
            _backdrop.Update(track, _mediaCover, _coverGlow, Look, _request.HighContrast ? MusicBackdrop.None : Settings.MusicBackdrop, Animates);
            if (_owner._desktop?.Offline != true)
                _owner.UpdateAudioView(this, selected, false, track is not null);
            if (track is not null && !_tick.IsEnabled) _tick.Start();
            if (track is null) _tick.Stop();
            QueueLyrics(track);
            RenderMusic();
        }

        private void QueueLyrics(MediaTrack? track)
        {
            if (!Settings.LyricsEnabled || track is null || track.State == MediaState.Stopped)
            {
                CancelLyrics();
                _lyrics = MediaLyrics.Empty;
                _lyricsState = MusicLyricsState.None;
                return;
            }
            string key = track.SongKey + "|" + track.EmbeddedLyrics.GetHashCode();
            if (key == _lyricsKey) return;
            CancelLyrics();
            _lyricsKey = key;
            // While a player fills in its album or song id, retain matching lyrics instead of flashing the loading message.
            bool same = _musicSong is { } kept && SameMediaSong(kept, track);
            if (!same) _lyrics = MediaLyrics.Empty;
            _lyricsState = _lyrics.Lines.Count > 0 ? MusicLyricsState.Ready : MusicLyricsState.Loading;
            _lyricsRequest = CancellationTokenSource.CreateLinkedTokenSource(_owner._context.Lifetime);
            _owner._context.Track(ReadLyrics(track, _lyricsRequest.Token));
        }

        private async Task ReadLyrics(MediaTrack track, CancellationToken token)
        {
            try
            {
                var result = _owner._desktop?.Offline == true
                    ? MediaLyrics.Parse(track.EmbeddedLyrics ?? "", null, track.Duration.TotalSeconds, track.Source)
                    : await _owner.Lyrics.FindAsync(track, Settings.LyricsEnabled, token);
                if (token.IsCancellationRequested || !IsMusicPage) return;
                _lyrics = result;
                _lyricsState = result.Offline ? MusicLyricsState.Offline :
                    result.Lines.Count == 0 && !result.Instrumental ? MusicLyricsState.None : MusicLyricsState.Ready;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (token.IsCancellationRequested) return;
                _owner._desktop?.Log(error);
                _lyricsState = MusicLyricsState.Unavailable;
            }
            RenderMusic();
        }

        private void CancelLyrics()
        {
            _lyricsRequest?.Cancel();
            _lyricsRequest?.Dispose();
            _lyricsRequest = null;
            _lyricsKey = null;
        }

        private string LyricsStatusLabel => _lyricsState switch
        {
            MusicLyricsState.Loading => Loc.T("正在加载歌词…", "Loading lyrics…"),
            MusicLyricsState.None => Loc.T("暂无歌词", "No lyrics"),
            MusicLyricsState.Unavailable => Loc.T("无法获取歌词", "Lyrics unavailable"),
            MusicLyricsState.Offline => Loc.T("未联网，无法获取歌词", "No internet connection for lyrics"),
            _ => ""
        };
        private static object LyricsForm(MediaLyrics lyrics) => lyrics.Synced && lyrics.Lines.Count > 0 ? "timed" : lyrics;
        private bool LyricsAwaitTimeline(MediaTrack track)
        {
            var now = DateTimeOffset.UtcNow;
            return !track.HasTimeline && (track.TimelinePending || _timelineHold.Holds(now)) && now - _songChangedAt < LyricsWait &&
                _lyrics.Synced && _lyrics.Lines.Count > 0;
        }
        private LyricWindow CurrentLyricWindow(MediaTrack track, int before, int after)
        {
            if (!Settings.LyricsEnabled || track.State == MediaState.Stopped) return LyricWindow.Empty;
            if (track.IsQqMusic && _lyrics.Lines.Count == 0 && !_lyrics.Instrumental) return LyricWindow.Only(track.CurrentLyric ?? "");
            if (LyricsAwaitTimeline(track)) return _lyrics.Around(0, before, after);
            return _lyrics.Around(track, DateTimeOffset.UtcNow, before, after, _lyricHold);
        }
        private bool AlbumPending(MediaTrack track) =>
            _selected?.Desktop is not null && track.Album.Length == 0 && DateTimeOffset.UtcNow - _songChangedAt < AlbumWait;

        private void Tick()
        {
            if (_mediaTrack is not { } track || !IsMusicPage) return;
            var now = DateTimeOffset.UtcNow;
            if (_musicEqualizer is { } equalizer)
            {
                bool playing = track.State == MediaState.Playing;
                bool read = playing && _owner.Levels(_levels.AsSpan(0, equalizer.Bars), Settings.EqualizerMode);
                if (read) equalizer.Show(_levels.AsSpan(0, equalizer.Bars), playing);
                else equalizer.Tick(_owner.Peak, playing, (now - _lastBars).TotalSeconds);
                _lastBars = now;
            }
            if (now - _lastPosition < TimeSpan.FromMilliseconds(180)) return;
            _lastPosition = now;
            RenderMusic();
        }

        private IReadOnlyList<LyricWord>? _karaokeWords;

        private void UpdateMusicPosition()
        {
            if (_mediaTrack is not { State: not MediaState.Stopped } track) { StopFrames(); return; }
            var now = DateTimeOffset.UtcNow;
            if (!_seeking && _musicSeek is { } slider)
            {
                _updatingSeek = true;
                slider.Value = track.Duration > TimeSpan.Zero ? Math.Clamp(_seekPreview.Position(track, now).TotalSeconds / track.Duration.TotalSeconds, 0, 1) : 0;
                _updatingSeek = false;
                UpdateSeekLabels(slider.Value);
            }
            if (_lyricCurrent is null) { StopFrames(); return; }
            var window = CurrentLyricWindow(track, _lyricBefore.Count, _lyricAfter.Count);
            var (words, sweep) = _lyrics.Karaoke(track, now, _lyricHold, Settings.MusicSimulatedKaraoke);
            _karaokeWords = words;
            UpdateTimedLyrics(window.Current, window.Before, window.After, words, sweep);
            if (Animates && IsMusicPage && track.State == MediaState.Playing && words is not null)
            {
                if (!_renderingFrame) { _renderingFrame = true; CompositionTarget.Rendering += LyricsFrame; }
            }
            else StopFrames();
        }
        private LyricSweep Animated(LyricSweep sweep) => Animates ? sweep : sweep with { Rate = 0 };
        private void LyricsFrame(object? sender, EventArgs e)
        {
            if (!IsMusicPage || _mediaTrack is not { State: MediaState.Playing } track || _lyricCurrent is null) { StopFrames(); return; }
            var (words, sweep) = _lyrics.Karaoke(track, DateTimeOffset.UtcNow, _lyricHold, Settings.MusicSimulatedKaraoke);
            if (!ReferenceEquals(words, _karaokeWords)) { UpdateMusicPosition(); return; }
            if (words is null) { StopFrames(); return; }
            _lyricCurrent.Karaoke(words, Animated(sweep));
        }
        private void StopFrames()
        {
            if (!_renderingFrame) return;
            _renderingFrame = false;
            CompositionTarget.Rendering -= LyricsFrame;
        }

        private void BeginSeek(Slider seek)
        {
            if (seek != _musicSeek || _mediaTrack is not { CanSeek: true, HasTimeline: true }) return;
            if (!_seeking) { _seeking = true; _seekTrack = _mediaTrack; }
            if (seek is MusicTimelineSlider musicSeek) musicSeek.Seeking = true;
            UpdateSeekLabels(seek.Value);
        }
        private async Task CommitSeek()
        {
            if (!_seeking || _musicSeek is null) return;
            var track = _seekTrack;
            double value = _musicSeek.Value;
            _seeking = false;
            _seekTrack = null;
            if (_musicSeek is MusicTimelineSlider slider) slider.Seeking = false;
            if (_musicSeek.IsMouseCaptured) _musicSeek.ReleaseMouseCapture();
            if (track is null || _selected is not { } source || source.Track.Id != track.Id || !SameMediaSong(track, source.Track)) return;
            var pending = _seekPreview.Begin(track, value, DateTimeOffset.UtcNow);
            UpdateMusicPosition();
            if (!await _owner.SeekAsync(source, value) && _seekPreview.Cancel(pending) && IsMusicPage && _selected?.Track.Id == track.Id)
                ShowMusicError(Loc.T("播放器未接受进度调整。", "The player did not accept the new position."));
            if (IsMusicPage) RenderMusic();
        }
        private void UpdateSeekLabels(double fraction)
        {
            if (_musicElapsed is null || _musicDuration is null) return;
            if (_mediaTrack is not { HasTimeline: true } track)
            {
                _musicElapsed.Text = _musicDuration.Text = "";
                return;
            }
            _musicElapsed.Text = MusicTime(TimeSpan.FromSeconds(track.Duration.TotalSeconds * fraction));
            _musicDuration.Text = MusicTime(track.Duration);
            AutomationProperties.SetName(_musicElapsed, Loc.T("已播放 ", "Elapsed ") + _musicElapsed.Text);
            AutomationProperties.SetName(_musicDuration, Loc.T("总时长 ", "Duration ") + _musicDuration.Text);
        }
        private static string MusicTime(TimeSpan time) => time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
        private static bool SameMediaSong(MediaTrack first, MediaTrack second) => MediaRouting.SameSong(first, second) &&
            (first.SongId.Length == 0 || second.SongId.Length == 0 || first.SongId == second.SongId);

        private Task CyclePlaybackMode(MediaTrack track) =>
            RunCommand(track, selected => _owner.ChangePlaybackMode(selected, MusicPlaybackModes.Next(selected.Track)));
        private Task RunMediaCommand(MediaTrack track, MediaCommand command) =>
            RunCommand(track, selected => _owner.SendAsync(selected, command));
        private async Task RunCommand(MediaTrack track, Func<PlaybackSource, Task<bool>> run)
        {
            if (_commandBusy || _owner._disposed || _selected is not { } selected || track.Id != selected.Track.Id || !SameMediaSong(selected.Track, track)) return;
            _commandBusy = true;
            try
            {
                if (!await run(selected) && IsMusicPage && _selected?.Track.Id == track.Id)
                    ShowMusicError(Loc.T("播放器未接受此操作，请在原应用中重试。", "The player did not accept this action. Try again in the player."));
            }
            finally { _commandBusy = false; }
        }
        private void ShowMusicError(string error) { _message = error; RenderMusic(); }

        private ControlTarget FullControlTarget()
        {
            if (_mediaTrack?.IsNeteaseLog == true || Settings.NeteaseFullControlEntry && _owner._netease is { Installed: true })
                return ControlTarget.NetEase;
            if (_selected is { } source)
            {
                if (MediaRouting.IsAppleMusic(source.Owner.AppId) && !_owner.AppleEnabled) return ControlTarget.Apple;
                if (source.Owner.ProcessName.Equals("KuGou", StringComparison.OrdinalIgnoreCase) && _owner._kugou?.Ready != true)
                    return ControlTarget.KuGou;
            }
            return ControlTarget.None;
        }
        private static IReadOnlyList<string> EntryLabels(ControlTarget target) => target switch
        {
            ControlTarget.Apple => [Loc.T("Apple Music · 完整控制", "Apple Music · Full control"), .. MusicLayout.FullControlLabels.Skip(1)],
            ControlTarget.KuGou => [Loc.T("酷狗音乐 · 完整控制", "KuGou Music · Full control"), .. MusicLayout.FullControlLabels.Skip(1)],
            _ => MusicLayout.FullControlLabels
        };

        private async Task EnableFullControl(ControlTarget target)
        {
            if (target == ControlTarget.None || _controlStarting || _owner._context.Lifetime.IsCancellationRequested) return;
            Window dialog = target switch
            {
                ControlTarget.Apple => new AppleMusicControlWindow(Settings.Theme),
                ControlTarget.KuGou => new KugouControlWindow(Settings.Theme),
                _ => new NeteaseControlWindow(Settings.Theme)
            };
            bool? enabled;
            if (_request.ShowDialog is { } modal) enabled = modal(this, dialog);
            else { dialog.Owner = Window.GetWindow(this); enabled = dialog.ShowDialog(); }
            if (enabled != true || _owner._context.Lifetime.IsCancellationRequested) return;
            _controlStarting = true;
            _message = null;
            RenderMusic();
            try
            {
                switch (target)
                {
                    case ControlTarget.Apple:
                        Save(nameof(DeckSettings.AppleMusicFullControl), true, null);
                        _owner.UpdateAppleTransport();
                        break;
                    case ControlTarget.KuGou when _owner._kugou is { } kuGou:
                        await kuGou.ChangeFileControlAsync(true, _owner._context.Lifetime);
                        if (!_owner._context.Lifetime.IsCancellationRequested)
                            Save(nameof(DeckSettings.KugouFullControl), true, null);
                        break;
                    case ControlTarget.NetEase when _owner._netease is { } netEase:
                        if (!await Task.Run(() => netEase.EnableFullControlAsync(quiet: true), _owner._context.Lifetime))
                            _message = netEase.Error ?? Loc.T("未能启用完整控制，请重试。", "Full control could not be enabled. Try again.");
                        break;
                }
            }
            catch (OperationCanceledException) when (_owner._context.Lifetime.IsCancellationRequested) { }
            catch (Exception error) when (error is not OutOfMemoryException) { _message = error.Message; }
            finally { _controlStarting = false; if (IsMusicPage) Refresh(); }
        }

        private void Save(string key, JsonNode? value, string? scope)
        {
            if (_owner._context.Lifetime.IsCancellationRequested) return;
            var data = _owner._context.ReadSettings(scope)?.AsObject() ?? [];
            data[key] = value;
            _owner._context.WriteSettings(scope, data);
        }
        private void RememberSplit() => Save(InfoShareKey, _musicInfoShare, _request.ProfileId);

        private void AttachCoverFocus(FrameworkElement art)
        {
            var press = new ScaleTransform(1, 1);
            art.RenderTransformOrigin = new Point(.5, .5);
            art.RenderTransform = new TransformGroup { Children = { art.RenderTransform, press } };
            bool down = false;
            void Press(bool active)
            {
                down = active;
                double scale = active ? PressFeedback.Scale : 1;
                MusicPageMotion.Glide(press, ScaleTransform.ScaleXProperty, scale, Animates, PressFeedback.ScaleLength(active));
                MusicPageMotion.Glide(press, ScaleTransform.ScaleYProperty, scale, Animates, PressFeedback.ScaleLength(active));
            }
            art.MouseLeftButtonDown += (_, e) =>
            {
                if (_selected is not { } selected || MediaAppWindows.Find(selected.Owner) == 0) return;
                Press(true); e.Handled = true;
            };
            art.MouseLeave += (_, _) => { if (down) Press(false); };
            _releaseCoverPress = () => { if (down) Press(false); };
            art.MouseLeftButtonUp += (_, e) =>
            {
                if (!down || _selected is not { } selected) return;
                Press(false); e.Handled = true;
                MediaAppWindows.Activate(MediaAppWindows.Find(selected.Owner));
            };
        }

        private Brush EqualizerColor => Ink(Settings.EqualizerColor, Settings.EqualizerCustomColor, "equalizer", PanelThemes.GraphicContrast);
        private Brush LyricInk => Ink(Settings.MusicLyricColor, Settings.MusicLyricCustomColor, "textPrimary", PanelThemes.TextContrast);
        private string LikedColor => Look.Hex("liked");
        private Brush Ink(ClockColor color, string custom, string token, double contrast)
        {
            Color ink = Look.ColorOf(token);
            if (!_request.HighContrast)
            {
                if (color == ClockColor.Cover && _musicAccent is SolidColorBrush accent) ink = accent.Color;
                else if (color != ClockColor.White && color != ClockColor.Gradient)
                {
                    string value = color == ClockColor.Custom ? custom : ClockColors.Preset(color);
                    if (ThemeColor.TryParse(value, out var picked)) ink = MusicPagePaint.ToColor(picked);
                }
                ink = _request.Readable(ink, contrast);
            }
            var brush = new SolidColorBrush(ink);
            brush.Freeze();
            return brush;
        }

        private TextBlock Words(string text, double font, string ink)
            => new() { Text = text, FontFamily = _request.PanelFont, FontSize = font, Foreground = Brush(ink) };
        private TextBlock Fixed(string text, double font, double line, string ink)
        {
            var block = Words(text, font, ink);
            block.Height = block.LineHeight = line;
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            block.TextTrimming = TextTrimming.CharacterEllipsis;
            return block;
        }
        private TextBlock Symbol(string text, double font, string ink)
        {
            var block = Words(text, font, ink);
            block.HorizontalAlignment = HorizontalAlignment.Center;
            block.VerticalAlignment = VerticalAlignment.Center;
            return block;
        }
        private TextBlock LyricsStatusBlock(string text, double font, double line, bool center)
        {
            var block = Fixed(text, font, line, Look.Tertiary);
            block.TextAlignment = center ? TextAlignment.Center : TextAlignment.Left;
            block.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(block, text);
            return block;
        }
        private static bool IsCut(TextBlock block)
        {
            if (block.ActualWidth <= 0) return false;
            var typeface = new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch);
            var words = new FormattedText(block.Text, Loc.Culture, block.FlowDirection, typeface, block.FontSize, Brushes.Black,
                VisualTreeHelper.GetDpi(block).PixelsPerDip);
            return words.WidthIncludingTrailingWhitespace > block.ActualWidth + .5;
        }
        private static Brush Brush(string hex) => MusicPagePaint.Brush(hex);
        private static void SetImmediate(DependencyObject visual, DependencyProperty property, double value)
        {
            if (visual is Animatable animation) animation.BeginAnimation(property, null);
            else if (visual is UIElement element) element.BeginAnimation(property, null);
            visual.SetValue(property, value);
        }
    }
}
