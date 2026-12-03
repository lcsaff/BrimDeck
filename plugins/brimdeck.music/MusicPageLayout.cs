using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private sealed partial class MusicPageView
    {
        private BitmapSource? _musicCoverShown;
        // A new cover fades in over the picture it replaces, which stays under it until the fade ends (null: there was none, or
        // the cover was cleared, and the whole cover fades in). The page is rebuilt several times while a song arrives (its
        // timeline, its lyrics); each rebuild continues the fade from where it is rather than cutting it short.
        private long _coverFadeAt;
        private BitmapSource? _coverFadeUnder;
        private bool CoverFading => Animates && _coverFadeAt != 0 && Environment.TickCount64 - _coverFadeAt < MusicPageMotion.Move;
        private BitmapSource? CoverUnder => CoverFading ? _coverFadeUnder : null;
        // A cover that comes while one still fades in (the session's thumbnail, then the log's picture of the same song) takes
        // the place of the fading one: the picture under it and the timing stay, so it does not start over from the old song.
        // A cleared cover starts a fade of its own, without the old picture under it, which would otherwise stay on screen.
        private void StartCoverFade(BitmapSource? from, BitmapSource? to)
        {
            if (CoverFading && to is not null) return;
            _coverFadeAt = Environment.TickCount64; _coverFadeUnder = to is null ? null : from;
        }
        private void FadeCover(Border art)
        {
            if (!CoverFading) return;
            double done = Math.Clamp((Environment.TickCount64 - _coverFadeAt) / (double)MusicPageMotion.Move, 0, 1);
            var fade = MusicPageMotion.Fade(Curves.Follow(done), 1, (int)Math.Max(1, MusicPageMotion.Move * (1 - done)), MusicPageMotion.Follow);
            fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
            // Over the previous picture only the new one fades in (MusicVisuals.Cover puts it in Tag), and the previous one is
            // taken away once it has, so it does not show through a cover with transparent parts.
            fade.Completed += (_, _) => MusicVisuals.DropUnder(art);
            (art.Tag as UIElement ?? art).BeginAnimation(OpacityProperty, fade);
        }
        // The titles of a new song rise into place. A rebuild during the change continues it from where it is.
        private void RiseIn(FrameworkElement titles)
        {
            if (!Animates) return;
            double done = Math.Clamp((Environment.TickCount64 - _songArrived) / (double)MusicPageMotion.Move, 0, 1), start = Curves.Follow(done);
            int left = (int)Math.Max(1, MusicPageMotion.Move * (1 - done));
            var shift = new TranslateTransform();
            titles.RenderTransform = shift;
            var rise = MusicPageMotion.Fade(8 * (1 - start), 0, left, MusicPageMotion.Follow); rise.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
            var fade = MusicPageMotion.Fade(start, 1, left, MusicPageMotion.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
            shift.BeginAnimation(TranslateTransform.YProperty, rise);
            titles.BeginAnimation(OpacityProperty, fade);
        }
        private void RenderMusic()
        {
            // Only a page that was on screen hands over; one that arrives by the page switch or with the panel opening comes in whole.
            bool shown = _rendered && IsLoaded && IsVisible;
            _rendered = true;
            double h = _height, w = _width;
            var track = _mediaTrack;
            if (_seeking && _seekTrack is { } seeking && track is not null && SameMediaSong(seeking, track))
            { UpdateMusicPosition(); return; }
            bool playerLyrics = track?.IsQqMusic == true && _lyrics.Lines.Count == 0 && !_lyrics.Instrumental;
            bool hasPlayerLyric = playerLyrics && Settings.LyricsEnabled && !string.IsNullOrWhiteSpace(track?.CurrentLyric) && track?.State != MediaState.Stopped;
            bool hasLyrics = playerLyrics ? hasPlayerLyric : (_lyrics.Lines.Count > 0 || _lyrics.Instrumental) && Settings.LyricsEnabled;
            // Loading / none / unavailable take the lyric slot when lyrics are on and there is nothing to show yet.
            string lyricsStatus = Settings.LyricsEnabled && track is not null && !hasLyrics ? LyricsStatusLabel : "";
            bool lyricsArea = hasLyrics || lyricsStatus.Length > 0;
            bool logMode = track?.IsNeteaseLog == true;
            var target = FullControlTarget();
            bool restarting = _controlStarting || _owner._netease?.Restarting == true;
            bool showSmtcHint = logMode && track is { CanToggle: false, CanPrevious: false, CanNext: false } &&
                !restarting && _owner._netease?.Error is null;
            string message = _controlStarting ? Loc.T("正在启用完整控制…", "Enabling full control…") :
                _owner._netease?.Restarting == true ? Loc.T("正在重启网易云…", "Restarting NetEase Cloud Music…") :
                _message ?? _owner.Error ?? "";
            var modes = track is null ? [] : MusicPlaybackModes.Supported(track);
            // While the timeline is held (MusicTimelineHold) the bar stays in its place, empty and without times.
            bool timeline = track?.HasTimeline == true || track is not null && _timelineHold.Holds(DateTimeOffset.UtcNow);
            var layout = MusicLayout.Calculate(w, h, lyricsArea, timeline, message.Length > 0, target != ControlTarget.None, transport: !showSmtcHint,
                lyricsExpected: Settings.LyricsEnabled);
            var c = layout.Metrics;
            bool animate = Animates;
            // In the column layout the lyrics, or a message, take a column of their own right of the titles; with neither the titles
            // have the width.
            // With neither the cover nor the lyrics the page has only the titles, and no layout to choose: they are centred, the
            // equalizer under them, as the column layout draws them without a lyrics column (bare).
            bool bare = !Settings.MusicPageCover && !Settings.LyricsEnabled;
            bool splitLyrics = Settings.MusicLyricsLayout == MusicLyricsLayout.Columns && !bare;
            bool lyricColumn = splitLyrics && (lyricsArea || message.Length > 0);
            bool albumPending = (splitLyrics || bare) && track is not null && AlbumPending(track);
            var key = (track?.Id, track?.SongKey, track?.Title, track?.Artist, track?.Album, track?.State,
                track?.CanToggle, track?.CanPrevious, track?.CanNext, track?.CanSeek, track?.CanRepeat, track?.CanShuffle,
                track?.Shuffle, track?.Repeat, track?.SeparateModes, track?.CanLike, track?.Liked, track?.HasTimeline, timeline,
                target, restarting, albumIn: track is not null && AlbumPending(track), hasLyrics, playerLyrics, _lyricsState,
                lyricForm: LyricsForm(_lyrics), awaitTimeline: track is not null && LyricsAwaitTimeline(track), message, _mediaCover, w, h);
            object? renderKey = key;
            if (Equals(_musicRenderKey, renderKey)) { UpdateMusicPosition(); return; }
            _musicRenderKey = renderKey;
            // Lyrics that arrive after the song, or come and go with the player's line, only fade in their own lines (lyricsArrive):
            // the form counts the lyric lines the room holds, not whether lyrics are there.
            // The stacked layout's lyric room is part of its form; the column layout lays its lines out on its own (Columns) and does
            // not morph when the stacked room changes.
            string form = $"{track is null}|{(splitLyrics || bare ? -1 : layout.LyricRoom)}|{layout.MergeTitle}|{layout.ShowFullControl}|{layout.ShowMessage}|{Settings.LyricsEnabled}|{Settings.MusicPageCover}|{Settings.MusicLyricsLayout}|{lyricColumn}|{showSmtcHint}|{timeline}|{albumPending}";
            bool lyricsShown = hasLyrics;
            bool lyricsArrive = shown && lyricsShown && !_musicHadLyrics && Animates;
            _musicHadLyrics = lyricsShown;
            // A new song changes the titles and perhaps the cover; the rest of the page is the same and stays still. The titles
            // rise into place (RiseIn) and a new cover fades in. A player announces a song in a few updates (title, artist, and a
            // timeline that may go and come back); the first starts the change and the rest carry it on instead of starting it
            // again, and a form that changes during it is taken at once rather than morphed twice.
            if (shown && animate && !ReferenceEquals(_mediaCover, _musicCoverShown)) StartCoverFade(_musicCoverShown, _mediaCover);
            _musicCoverShown = _mediaCover;
            // The same song filled in later (its album, its full artist list, its id, its length) is not a new song: its titles do not
            // rise again.
            bool newSong = track is not null && (_musicSong is not { } before || before.Id != track.Id || !SameMediaSong(before, track));
            if (shown && newSong && Environment.TickCount64 - _songArrived >= MusicPageMotion.Move) _songArrived = Environment.TickCount64;
            long sinceSong = Environment.TickCount64 - _songArrived;
            bool songChanging = sinceSong < MusicPageMotion.Move;
            // A slow player may bring the timeline back a little after the move: the form is not morphed for twice its length.
            var motion = shown && form != _musicForm && sinceSong >= 2 * MusicPageMotion.Move ? Handover.Morph : Handover.None;
            _musicSong = track; _musicForm = form;
            // Transport buttons that stay glide to their new places. While the panel is dragged they follow it frame by frame like
            // the rest of the page, and glide only when its form changes.
            bool glide = shown && animate && (!Resizing || motion != Handover.None);
            // Keep the transport layer attached: replacing a hovered button restarts
            // hit testing and its fade-in on every metadata, artwork or lyric update.
            _handover.Hold(MusicContent, keep: _musicControls);
            _musicSeek = null; _musicElapsed = null; _musicDuration = null; _musicEqualizer = null; _musicTitle = null; _lyricCurrent = null; _lyricNext = null; _lyricBefore.Clear(); _lyricAfter.Clear(); _lyricView = null; _lyricStack = null; _lyricLeaving = null; _musicMessage = null; _musicInfo = null;
            MusicContent.Margin = new Thickness(c.Side, 0, c.Side, track is null ? c.Bottom : 0);
            if (track is null)
            {
                MusicContent.Children.Clear(); _musicControls = null; _musicFullControl = null; _musicSmtcHint = null; _musicControlButtons.Clear();
                var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = Math.Max(200, w - 60) };
                var icon = MusicVisuals.Icon("music", 26, look: Look); icon.Margin = new Thickness(0, 0, 0, 8); empty.Children.Add(icon);
                empty.Children.Add(Fixed(Loc.T("没有正在播放的媒体", "Nothing is playing"), 14, 22, Look.Secondary));
                if (_owner.Error is { } error)
                {
                    var hint = Words(error, 11.5, Look.Tertiary); hint.TextWrapping = TextWrapping.Wrap; hint.TextAlignment = TextAlignment.Center; empty.Children.Add(hint);
                }
                MusicContent.Children.Add(empty); _handover.Release(empty, motion); return;
            }
            var body = new Grid();
            bool synchronized = playerLyrics || _lyrics.CanSynchronize(track) || LyricsAwaitTimeline(track);
            if (splitLyrics || bare) MusicColumns(body, layout, track, lyricColumn, hasLyrics, synchronized, playerLyrics, message, lyricsStatus, shown && songChanging, lyricsArrive);
            else
            {
                // Without the cover the titles' column can sit against the page's left edge or be centred (MusicLyricsAlign).
                bool centered = !Settings.MusicPageCover && Settings.MusicLyricsAlign == MusicLyricsAlign.Center;
                var upper = new Grid { Height = layout.Cover, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.CoverY, 0, 0) };
                upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Settings.MusicPageCover ? layout.Cover : 0) });
                upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Settings.MusicPageCover ? c.Gap : 0) });
                upper.ColumnDefinitions.Add(new ColumnDefinition());
                body.Children.Add(upper);
                var art = MusicVisuals.Cover(_mediaCover, layout.Cover, layout.CoverRadius, outlined: true, look: Look, under: CoverUnder);
                art.Visibility = Settings.MusicPageCover ? Visibility.Visible : Visibility.Collapsed;
                art.RenderTransformOrigin = new Point(.5, .5); art.RenderTransform = _musicCoverScale;
                MusicPageMotion.Glide(_musicCoverScale, ScaleTransform.ScaleXProperty, track.State == MediaState.Paused ? .94 : 1, animate, MusicPageMotion.Move);
                MusicPageMotion.Glide(_musicCoverScale, ScaleTransform.ScaleYProperty, track.State == MediaState.Paused ? .94 : 1, animate, MusicPageMotion.Move);
                AutomationProperties.SetName(art, Loc.T("专辑封面", "Album cover")); upper.Children.Add(art);
                AttachCoverFocus(art);
                FadeCover(art);
                var right = new Grid(); Grid.SetColumn(right, 2); upper.Children.Add(right);
                int lyricLines = playerLyrics ? Math.Min(1, layout.LyricLines) : layout.LyricLines;
                // With the lyrics switched off no line comes under the titles, so they stand at the middle of the upper part's height
                // instead of its top; a message, when one shows, has its line under them. With the lyrics on the titles keep the top
                // whether or not a song has lyrics, so they do not move when the lyrics arrive. The equalizer keeps the top right
                // corner either way, and the title the room left of it.
                bool alone = !Settings.LyricsEnabled;
                right.RowDefinitions.Add(new RowDefinition { Height = alone ? new GridLength(1, GridUnitType.Star) : new GridLength(layout.HeaderHeight) });
                right.RowDefinitions.Add(new RowDefinition { Height = alone ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
                double equalizerWidth = MusicEqualizerWidth(c);
                var header = new Grid();
                // Centred, the titles take the page's whole width, so their centre is the page's, and the equalizer stands over the
                // end of the title's line. The title keeps clear of it and leaves as much room free at its left (MusicTitleFit
                // .CenteredRoom), so it stays centred and scrolls within what is left; the artist's line, below the bars, has the
                // whole width. At the middle of the height the titles may stand lower than the equalizer, and then they have the
                // whole width as well: the title's room is cut only where the two share a line (their top is taken as if a message
                // had its line under them, which raises them a little).
                bool sharesLine = !alone || (layout.Cover - layout.HeaderHeight - c.MiddleGap - c.LyricLine) / 2 < (c.TitleLine + c.Equalizer) / 2 + 2;
                if (!centered && sharesLine)
                {
                    header.ColumnDefinitions.Add(new ColumnDefinition());
                    header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(equalizerWidth + MusicTitleFit.EqualizerGap) });
                }
                var titles = new StackPanel { VerticalAlignment = alone ? VerticalAlignment.Center : VerticalAlignment.Top };
                // The title shares its line with the equalizer, so its room shrinks as the bars grow (MusicTitleFit); it rests when it
                // fits and scrolls when it does not. The merged title of a short page carries the artist as a second run.
                var title = PageTitle(track, c, center: centered, merge: layout.MergeTitle); titles.Children.Add(title);
                if (centered) title.Margin = new Thickness(MusicTitleFit.CenteredInset(equalizerWidth), 0, MusicTitleFit.CenteredInset(equalizerWidth), 0);
                if (!layout.MergeTitle)
                {
                    string artist = string.Join(" · ", new[] { track.Artist, track.Album }.Where(s => s.Length > 0));
                    var line = Fixed(artist, c.Artist, c.ArtistLine, Look.Secondary); line.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left; titles.Children.Add(line);
                    ShowCutText(line, artist);
                }
                header.Children.Add(titles);
                if (shown && songChanging) RiseIn(titles);
                _musicEqualizer = new MusicEqualizer { Bars = Settings.MusicEqualizerBars, Width = equalizerWidth, Height = c.Equalizer, Color = EqualizerColor, HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (c.TitleLine - c.Equalizer) / 2, 0, 0) };
                if (header.ColumnDefinitions.Count > 0) Grid.SetColumn(_musicEqualizer, 1); else Panel.SetZIndex(_musicEqualizer, 1);
                header.Children.Add(_musicEqualizer); right.Children.Add(header);

                var middle = new Grid(); Grid.SetRow(middle, 1); right.Children.Add(middle); _musicInfo = middle;
                if (hasLyrics && lyricLines > 0 && synchronized)
                {
                    var align = centered ? TextAlignment.Center : TextAlignment.Left;
                    // The lyrics take the room under the titles, as MusicLayout.Calculate counts their lines.
                    double room = layout.MiddleHeight - c.MiddleGap;
                    var (font, line, wrap) = MusicLayout.CurrentLyricMetrics(c, room, lyrics: true);
                    middle.Children.Add(BuildTimedLyrics(c, font, line, wrap, room, align, layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible));
                }
                else if (hasLyrics && lyricLines > 0)
                {
                    var text = Words(_lyrics.Instrumental && _lyrics.Lines.Count == 0 ? "♪" : string.Join("\n", _lyrics.Lines.Select(line => line.Text)), c.Lyric, Look.Secondary);
                    text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left;
                    text.LineHeight = c.LyricLine; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    var lyrics = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        VerticalAlignment = VerticalAlignment.Center, Height = lyricLines * c.LyricLine, CanContentScroll = false, Visibility = layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible };
                    AutomationProperties.SetName(lyrics, Loc.T("歌词", "Lyrics")); middle.Children.Add(lyrics);
                }
                else if (lyricsStatus.Length > 0 && lyricLines > 0)
                {
                    var status = LyricsStatusBlock(lyricsStatus, c.Lyric, c.LyricLine, centered);
                    status.Visibility = layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible;
                    middle.Children.Add(status);
                }
                if (lyricsArrive) { var fade = MusicPageMotion.Fade(0, 1, MusicPageMotion.Move, MusicPageMotion.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop; middle.BeginAnimation(OpacityProperty, fade); }
                if (layout.MiddleHeight >= c.MiddleGap + c.LyricLine)
                {
                    // One line; a longer message (a failed full control connection) is read whole in its tooltip, like a cut title.
                    _musicMessage = Fixed(message, c.Lyric, c.LyricLine, Look.Tertiary); ShowCutText(_musicMessage, message);
                    _musicMessage.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left;
                    if (alone) _musicMessage.Margin = new Thickness(0, c.MiddleGap, 0, 0);
                    _musicMessage.Visibility = layout.ShowMessage ? Visibility.Visible : Visibility.Collapsed; middle.Children.Add(_musicMessage);
                }
            }
            if (timeline)
            {
                var times = new Grid { Height = c.TimeLine, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.TimesY, 0, 0), IsHitTestVisible = false };
                _musicElapsed = Fixed("", c.Time, c.TimeLine, Look.Secondary); times.Children.Add(_musicElapsed);
                _musicDuration = Fixed("", c.Time, c.TimeLine, Look.Secondary); _musicDuration.HorizontalAlignment = HorizontalAlignment.Right; times.Children.Add(_musicDuration);
                foreach (var time in new[] { _musicElapsed, _musicDuration }) Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
                body.Children.Add(times);
                _musicSeek = new MusicTimelineSlider { Style = (Style)FindResource("MusicSeek"), Dark = Look.Current.IsDark, Minimum = 0, Maximum = 1, SmallChange = .01, IsMoveToPointEnabled = true, RestHeight = c.Bar, HoverHeight = c.BarHover, BarHeight = c.Bar,
                    Accent = ((SolidColorBrush)_musicAccent).Color, DurationSeconds = track.Duration.TotalSeconds, Height = c.SeekRow, AnimationsEnabled = animate, IsEnabled = track.CanSeek && track.HasTimeline,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.ProgressY, 0, 0) };
                AutomationProperties.SetName(_musicSeek, Loc.T("播放进度", "Playback position"));
                // Slider handles move-to-point before instance handlers; observe that handled event too.
                _musicSeek.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((sender, _) =>
                {
                    var seek = (Slider)sender; BeginSeek(seek);
                    var sliderTrack = seek.Template.FindName("PART_Track", seek) as System.Windows.Controls.Primitives.Track;
                    // Track clicks do not capture in WPF. Keep the release even if it is outside the bar.
                    if (_seeking && Mouse.LeftButton == MouseButtonState.Pressed && sliderTrack?.Thumb.IsMouseOver != true) seek.CaptureMouse();
                }), true);
                _musicSeek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((sender, _) => BeginSeek((Slider)sender)), true);
                _musicSeek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(async (_, e) =>
                {
                    if (e.Canceled) { _seeking = false; _seekTrack = null; if (_musicSeek is MusicTimelineSlider slider) slider.Seeking = false; UpdateMusicPosition(); }
                    else await CommitSeek();
                }), true);
                _musicSeek.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler(async (_, _) => await CommitSeek()), true);
                _musicSeek.LostMouseCapture += async (_, _) => { if (_seeking && _musicSeek?.IsMouseCaptureWithin == false) await CommitSeek(); };
                _musicSeek.ValueChanged += (_, _) => { if (!_updatingSeek && _seeking) UpdateSeekLabels(_musicSeek.Value); };
                _musicSeek.PreviewKeyUp += async (_, e) => { if (e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.PageDown or Key.PageUp) { _seekTrack = _mediaTrack; _seeking = true; await CommitSeek(); } };
                body.Children.Add(_musicSeek);
            }
            if (_musicControls is null)
            {
                _musicControls = new Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                MusicContent.Children.Add(_musicControls);
            }
            var controls = _musicControls;
            controls.Width = layout.BodyWidth; controls.Height = c.Play;
            controls.Margin = new Thickness(0, layout.ControlsY, 0, 0);
            var visibleControls = new HashSet<MediaCommand>();
            void Add(MediaCommand id, string name, string glyph, double size, double x, bool enabled, Func<Task> command, bool mode = false, bool single = false, string? color = null)
            {
                visibleControls.Add(id);
                if (!_musicControlButtons.TryGetValue(id, out var slot))
                {
                    var created = new MusicTransportButton { Style = (Style)FindResource("MusicControl"), AnimationsEnabled = animate };
                    created.Click += async (_, _) =>
                    {
                        if (InputManager.Current.MostRecentInputDevice is MouseDevice or StylusDevice or TouchDevice) _musicPointerClick = (id, Environment.TickCount64);
                        if (created.Tag is Func<Task> execute) await execute();
                    };
                    slot = (created, ""); controls.Children.Add(created);
                }
                var button = slot.Button;
                string iconKey = $"{glyph}|{size}|{mode}|{single}|{color}|{Look.Generation}";
                if (slot.Icon != iconKey)
                {
                    UIElement icon = MusicVisuals.Icon(glyph, size, Brush(color ?? (mode ? Look.Secondary : Look.Primary)), Look);
                    if (single)
                    {
                        var container = new Grid { Width = size, Height = size }; container.Children.Add(icon);
                        var singleLabel = Symbol("1", c.Mode <= 14 ? 7 : c.Mode >= 22 ? 10 : 9, Look.Secondary);
                        singleLabel.HorizontalAlignment = HorizontalAlignment.Center;
                        container.Children.Add(singleLabel); icon = container;
                    }
                    // A glyph changed by a click on it (play and pause, the playback mode, the heart) grows into place from nearly its
                    // size instead of switching (motion-review F10); one changed by a media key, the keyboard or the player itself
                    // switches at once.
                    bool clicked = _musicPointerClick is { } click && click.Id == id && GlyphGrowth.Grows(click.At, Environment.TickCount64);
                    if (clicked) _musicPointerClick = null;
                    if (glide && clicked && button.IsVisible && slot.Icon.Length > 0 && icon is FrameworkElement grown)
                    {
                        var scale = new ScaleTransform(GlyphGrowth.From, GlyphGrowth.From);
                        grown.RenderTransformOrigin = new Point(.5, .5); grown.RenderTransform = scale;
                        var grow = MusicPageMotion.Fade(GlyphGrowth.From, 1, GlyphGrowth.Milliseconds); grow.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
                        var fade = MusicPageMotion.Fade(0, 1, GlyphGrowth.Milliseconds); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
                        scale.ScaleX = scale.ScaleY = 1;
                        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                        grown.BeginAnimation(OpacityProperty, fade);
                    }
                    button.Content = icon;
                }
                _musicControlButtons[id] = (button, iconKey);
                button.Width = size + 16; button.Height = size + 16;
                button.IsEnabled = enabled; button.Tag = command;
                bool moves = glide && button.IsVisible;
                PageHandover.Glide(button, Canvas.LeftProperty, x - 8, moves);
                PageHandover.Glide(button, Canvas.TopProperty, (c.Play - size) / 2 - 8, moves);
                AutomationProperties.SetName(button, name);
            }
            if (track is { SeparateModes: true })
            {
                // Two switches instead of the mode button: shuffle in its place left of previous, repeat in the heart's place
                // right of next. A switch that is on is drawn in the primary color, one that is off in the tertiary.
                string On(bool on) => on ? Look.Primary : Look.Tertiary;
                Add(MediaCommand.Shuffle, Loc.T("随机播放 · ", "Shuffle · ") + (track.Shuffle ? Loc.T("开", "on") : Loc.T("关", "off")), "shuffle",
                    c.Mode, layout.ModeX, track.CanShuffle, () => RunMediaCommand(track, MediaCommand.Shuffle), true, color: On(track.Shuffle));
                Add(MediaCommand.Repeat, Loc.T("重复 · ", "Repeat · ") + (track.Repeat switch
                    { MediaRepeat.List => Loc.T("全部", "all"), MediaRepeat.Track => Loc.T("单曲", "one"), _ => Loc.T("关", "off") }), "repeat",
                    c.Mode, layout.TripletX + layout.TripletWidth + (layout.TripletX - layout.ModeX - c.Mode), track.CanRepeat,
                    () => RunMediaCommand(track, MediaCommand.Repeat), true, track.Repeat == MediaRepeat.Track, On(track.Repeat != MediaRepeat.None));
            }
            else if (modes.Count > 0)
            {
                var mode = MusicPlaybackModes.Current(track);
                Add(MediaCommand.Repeat, Loc.T("播放模式 · ", "Playback mode · ") + MusicPlaybackModes.Label(mode), mode == MusicPlaybackMode.Shuffle ? "shuffle" : mode == MusicPlaybackMode.Order ? "sequential" : "repeat",
                    c.Mode, layout.ModeX, true, () => CyclePlaybackMode(track), true, mode == MusicPlaybackMode.Track);
            }
            // The full-control entry never moves the transport. It shortens its label step by step to the room it is given.
            double EntryWidth(string label)
            {
                var probe = new TextBlock { Text = label, FontFamily = _request.PanelFont, FontSize = c.Time };
                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return Math.Ceiling(probe.DesiredSize.Width) + MusicLayout.FullControlChrome;
            }
            string? entryLabel = null; double entryWidth = 0;
            if (showSmtcHint)
            {
                // Without SMTC the transport cannot do anything, so its row carries the explanation instead of three dead glyphs.
                // The wording is fixed; the row is fitted by trying the full entry label first, then smaller type, then the short label.
                if (_musicSmtcHint is null)
                {
                    _musicSmtcHint = new TextBlock { FontFamily = _request.PanelFont, TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
                    AutomationProperties.SetName(_musicSmtcHint, Loc.T("SMTC 提示", "SMTC hint")); controls.Children.Add(_musicSmtcHint);
                }
                var hint = _musicSmtcHint; hint.Visibility = Visibility.Visible; hint.Inlines.Clear();
                hint.Inlines.Add(new Run(SmtcHintWhy) { Foreground = Brush(Look.Tertiary) });
                hint.Inlines.Add(new LineBreak());
                hint.Inlines.Add(new Run(SmtcHintHow) { Foreground = Brush(Look.Secondary) });
                var sizes = Enumerable.Range(0, 4).Select(step => c.Time - step * .5).Where(size => size >= 9.5);
                bool fitted = false;
                foreach (var label in layout.ShowFullControl ? EntryLabels(target) : [""])
                {
                    double reserve = label.Length > 0 ? EntryWidth(label) : 0;
                    foreach (double size in sizes)
                    {
                        double width = layout.BodyWidth - (reserve > 0 ? reserve + MusicLayout.FullControlGap : 0);
                        hint.FontSize = size; hint.LineHeight = Math.Max(12, Math.Round(size * 1.25)); hint.Width = width;
                        hint.Measure(new Size(width, double.PositiveInfinity));
                        if (hint.DesiredSize.Height <= c.Play + 2) { fitted = true; break; }
                    }
                    if (label.Length > 0) { entryLabel = label; entryWidth = reserve; }
                    if (fitted) break;
                }
                Canvas.SetLeft(hint, 0); Canvas.SetTop(hint, Math.Floor((c.Play - hint.DesiredSize.Height) / 2));
            }
            else
            {
                if (_musicSmtcHint is not null) _musicSmtcHint.Visibility = Visibility.Collapsed;
                double gx = layout.TripletX;
                Add(MediaCommand.Previous, Loc.T("上一首", "Previous"), "previous", c.Skip, gx, track.CanPrevious, () => RunMediaCommand(track, MediaCommand.Previous)); gx += c.Skip + layout.ControlGap;
                Add(MediaCommand.PlayPause, track.State == MediaState.Playing ? Loc.T("暂停", "Pause") : Loc.T("播放", "Play"), track.State == MediaState.Playing ? "pause" : "play", c.Play, gx, track.CanToggle, () => RunMediaCommand(track, MediaCommand.PlayPause)); gx += c.Play + layout.ControlGap;
                Add(MediaCommand.Next, Loc.T("下一首", "Next"), "next", c.Skip, gx, track.CanNext, () => RunMediaCommand(track, MediaCommand.Next));
                // The heart mirrors the mode button: right of next, as far from it as the mode button is from previous. Only
                // full control offers it, and the full-control entry, which shares this side, appears only without full control.
                if (track.CanLike)
                    Add(MediaCommand.Like, track.Liked ? Loc.T("取消喜欢", "Unlike") : Loc.T("喜欢", "Like"), track.Liked ? "liked" : "like", c.Mode,
                        layout.TripletX + layout.TripletWidth + (layout.TripletX - layout.ModeX - c.Mode), true, () => RunMediaCommand(track, MediaCommand.Like), mode: true, color: track.Liked ? LikedColor : null);
                if (layout.ShowFullControl)
                    foreach (var label in EntryLabels(target))
                        if ((entryWidth = EntryWidth(label)) <= layout.FullControlRoom) { entryLabel = label; break; }
            }
            foreach (var (id, slot) in _musicControlButtons)
                slot.Button.Visibility = visibleControls.Contains(id) ? Visibility.Visible : Visibility.Collapsed;
            if (entryLabel is not null)
            {
                if (_musicFullControl is null)
                {
                    _musicFullControl = new Button { Style = TryFindResource("PanelTextButton") as Style, FontFamily = _request.PanelFont, Padding = new Thickness(6, 2, 6, 2),
                        Height = 26, HorizontalContentAlignment = HorizontalAlignment.Right };
                    AutomationProperties.SetName(_musicFullControl, MusicLayout.FullControlLabels[0]);
                    _musicFullControl.Click += (_, _) => _owner._context.Track(EnableFullControl(FullControlTarget()));
                    controls.Children.Add(_musicFullControl);
                }
                var enable = _musicFullControl; enable.IsEnabled = !restarting;
                // The app-wide TextBlock style wraps; pixel snapping must never push the last character to a second line.
                enable.Width = entryWidth;
                enable.Content = new TextBlock { Text = entryLabel, FontFamily = _request.PanelFont, FontSize = c.Time, TextWrapping = TextWrapping.NoWrap };
                Canvas.SetLeft(enable, layout.BodyWidth - entryWidth); Canvas.SetTop(enable, (c.Play - 26) / 2);
            }
            if (_musicFullControl is not null) _musicFullControl.Visibility = entryLabel is not null ? Visibility.Visible : Visibility.Collapsed;
            MusicContent.Children.Insert(0, body); _handover.Release(body, motion); UpdateMusicPosition();
        }
        private double MusicEqualizerWidth(MusicMetrics c) => MusicTitleFit.EqualizerWidth(c.Equalizer, Settings.MusicEqualizerBars);
        // The open page's title: one MusicMarquee, the collapsed row's, so a title that does not fit its room scrolls the same way. Its
        // name for screen readers is the whole title; a tooltip shows it whole while it overhangs.
        private MusicMarquee PageTitle(MediaTrack track, MusicMetrics c, bool center, bool merge)
        {
            string head = track.Title, tail = "";
            if (merge && track.Artist.Length > 0)
            {
                if (Settings.MusicCaptionOrder == MusicCaptionOrder.ArtistTitle) { head = track.Artist; tail = " · " + track.Title; }
                else tail = " · " + track.Artist;
            }
            var title = new MusicMarquee { PanelFont = _request.PanelFont, Foreground = Brush(Look.Primary), Text = head, Tail = tail, AccessibleName = MusicTitleFit.ReadAs(head, tail), TailFontSize = c.Artist, TailForeground = Brush(Look.Secondary), FontSize = c.Title,
                FontWeight = FontWeights.SemiBold, Height = c.TitleLine, CenterWhenFits = center, EdgeWidth = Math.Max(MusicMarquee.Edge, Math.Round(c.Title * .6)),
                Backdrop = MarqueeInkFade ? null : Look.MarqueeBackdrop, InkFade = MarqueeInkFade };
            AutomationProperties.SetName(title, MusicTitleFit.ReadAs(head, tail));
            ShowCutText(title, head + tail);
            _musicTitle = title; title.SetScrolling(Animates);
            return title;
        }
        // The upper part in the column layout (MusicLayout.Columns): the cover above the titles when the column is tall enough for it,
        // beside them when it is not, and the lyrics or the message right of a divider, in a column of their own. The current lyric is
        // larger and in its own color, the others dim, so the lyrics do not read as more titles. Without a lyrics column the titles are
        // centred across the width, and a message that comes later (ShowMusicError) appears below them. Without the cover the
        // equalizer is under the titles, in the middle of their column, where the height holds it. With the cover, or in a part too
        // short for that, it stands at the upper part's top right corner, as in the one-column layout, and what would run under it
        // keeps clear of it: a lyric line at its height ends before it, and a title at its height leaves its width free at both ends
        // (or at the right, read from the left). The page with neither the cover nor the lyrics is drawn here too, as the titles
        // alone.
        private void MusicColumns(Grid body, MusicLayout layout, MediaTrack track, bool lyricColumn, bool hasLyrics, bool synchronized, bool playerLyrics,
            string message, string lyricsStatus, bool rise, bool lyricsArrive)
        {
            var c = layout.Metrics;
            var columns = layout.Columns(lyricColumn, Settings.MusicPageCover, lyricColumn ? _musicInfoShare : null);
            // Where the equalizer stands at the top right, and the room it and its gap take of a line that reaches it.
            double barsWidth = MusicEqualizerWidth(c), barsTop = (c.TitleLine - c.Equalizer) / 2, barsRoom = MusicTitleFit.CenteredInset(barsWidth);
            bool MeetsBars(double top, double height) => !columns.EqualizerBelow && top < barsTop + c.Equalizer + 2 && top + height > barsTop - 2;
            var upper = new Grid { Height = columns.Height, VerticalAlignment = VerticalAlignment.Top };
            body.Children.Add(upper);
            _musicSplitInfo = null; _musicSplitLyrics = null; _musicSplitGrip = null; _musicSplitBarsClear = 0; _musicSplitTitles = null;
            _musicSplitCover = (columns.Cover, columns.SideCover);
            // The cover stands above the titles, or beside them in a part too short for that (MusicLayout.Columns sizes it and says
            // which); the divider and the lyrics' column stay where they are, and beside the cover the titles take the room it
            // leaves of the information column.
            double artSize = columns.Cover, sideArt = columns.SideCover;
            bool beside = sideArt > 0, coverAbove = artSize > 0;
            var info = new StackPanel { Width = columns.InfoWidth, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            FrameworkElement Art(double size, bool over)
            {
                var art = MusicVisuals.Cover(_mediaCover, size, layout.CoverRadius, outlined: true, look: Look, under: CoverUnder);
                art.HorizontalAlignment = over ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                art.VerticalAlignment = over ? VerticalAlignment.Top : VerticalAlignment.Center;
                if (over) art.Margin = new Thickness(0, 0, 0, c.MiddleGap);
                AutomationProperties.SetName(art, Loc.T("专辑封面", "Album cover"));
                AttachCoverFocus(art);
                FadeCover(art);
                return art;
            }
            if (coverAbove) info.Children.Add(Art(artSize, over: true));
            // The titles are centred under the cover, or across the width without one; with the cover moved beside them they read
            // from the left.
            var titles = new StackPanel();
            var title = PageTitle(track, c, center: !beside, merge: false); titles.Children.Add(title);
            // An album on its way keeps its line, empty (AlbumPending), so the titles do not move when it comes.
            bool keepAlbum = columns.ShowAlbum && AlbumPending(track);
            var details = (columns.ShowAlbum ? new[] { (Text: track.Artist, Color: Look.Secondary, Keep: false), (Text: track.Album, Color: Look.Tertiary, Keep: keepAlbum) }
                : [(Text: string.Join(" · ", new[] { track.Artist, track.Album }.Where(text => text.Length > 0)), Color: Look.Secondary, Keep: false)])
                .Where(detail => detail.Text.Length > 0 || detail.Keep).ToList();
            foreach (var (text, color, _) in details)
            {
                var line = Fixed(text, c.Artist, c.ArtistLine, color); line.TextAlignment = beside ? TextAlignment.Left : TextAlignment.Center;
                ShowCutText(line, text); titles.Children.Add(line);
            }
            _musicEqualizer = new MusicEqualizer { Bars = Settings.MusicEqualizerBars, Width = barsWidth, Height = c.Equalizer, Color = EqualizerColor };
            if (columns.EqualizerBelow)
            {
                _musicEqualizer.HorizontalAlignment = HorizontalAlignment.Center; _musicEqualizer.Margin = new Thickness(0, columns.EqualizerGap, 0, 0);
                titles.Children.Add(_musicEqualizer);
            }
            else
            {
                _musicEqualizer.HorizontalAlignment = HorizontalAlignment.Right; _musicEqualizer.VerticalAlignment = VerticalAlignment.Top;
                _musicEqualizer.Margin = new Thickness(0, barsTop, 0, 0);
            }
            // Without a lyrics column the titles reach the page's right edge, where the equalizer is: the title's top follows from
            // what stands in the column, which is centred in the upper part's height.
            double over = coverAbove ? artSize + c.MiddleGap : 0;
            double titleTop = (columns.Height - over - c.TitleLine - details.Count * c.ArtistLine) / 2 + over;
            bool titleMeetsBars = !lyricColumn && MeetsBars(titleTop, c.TitleLine);
            if (titleMeetsBars && !beside) title.Margin = new Thickness(barsRoom, 0, barsRoom, 0);
            if (beside)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(Art(sideArt, over: false));
                _musicSplitTitlesTrim = sideArt + c.MiddleGap + (titleMeetsBars ? barsRoom : 0);
                titles.Width = Math.Max(0, columns.InfoWidth - _musicSplitTitlesTrim); _musicSplitTitles = titles;
                titles.Margin = new Thickness(c.MiddleGap, 0, 0, 0);
                titles.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(titles); info.Children.Add(row);
            }
            else info.Children.Add(titles);
            upper.Children.Add(info); _musicSplitInfo = info;
            if (!columns.EqualizerBelow) upper.Children.Add(_musicEqualizer);
            if (rise) RiseIn(info);
            var middle = new Grid { VerticalAlignment = VerticalAlignment.Center }; _musicInfo = middle;
            _musicMessage = Fixed(message, c.Lyric, c.LyricLine, Look.Tertiary); ShowCutText(_musicMessage, message);
            _musicMessage.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!lyricColumn)
            {
                // The gap is the message's own, so it takes no room while there is none: the titles fill the part's height with the
                // cover, and a gap kept for a message that is not there pushed the cover past the part's top.
                _musicMessage.TextAlignment = beside ? TextAlignment.Left : TextAlignment.Center; _musicMessage.Margin = new Thickness(0, c.MiddleGap, 0, 0);
                middle.Children.Add(_musicMessage); info.Children.Add(middle); return;
            }
            double inset = Math.Min(c.MiddleGap, columns.Height / 4);
            // Drag grip between the player column and the lyrics; the thin line is the visible divider.
            upper.Children.Add(MusicLyricsSplitGrip(layout, columns, inset, Settings.MusicPageCover));
            // When the equalizer sits at the upper-right, untimed lyrics and the lookup's status end before its bars. Timed lyrics
            // have the whole width: only their lines and rows level with the bars keep clear of them (BuildTimedLyrics), and so
            // does a message that is.
            bool timed = hasLyrics && synchronized;
            _musicSplitBarsClear = columns.EqualizerBelow || timed ? 0 : barsRoom;
            if (timed && MeetsBars((columns.Height - c.LyricLine) / 2, c.LyricLine)) _musicMessage.Margin = new Thickness(0, 0, barsRoom, 0);
            middle.HorizontalAlignment = HorizontalAlignment.Left;
            middle.Width = Math.Max(0, columns.LyricsWidth - _musicSplitBarsClear);
            middle.Margin = new Thickness(columns.LyricsX, 0, 0, 0);
            upper.Children.Add(middle); _musicSplitLyrics = middle;
            var lyricsVisibility = message.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            if (timed)
            {
                middle.Children.Add(BuildTimedLyrics(c, columns.CurrentLyric, columns.CurrentLine, columns.WrapLines, columns.Height, TextAlignment.Left, lyricsVisibility,
                    columns.Height, (top, height) => !columns.EqualizerBelow && top < barsTop + c.Equalizer && top + height > barsTop, barsRoom));
            }
            else if (hasLyrics)
            {
                var text = Words(_lyrics.Instrumental && _lyrics.Lines.Count == 0 ? "♪" : string.Join("\n", _lyrics.Lines.Select(line => line.Text)), c.Lyric, Look.Secondary);
                text.TextWrapping = TextWrapping.Wrap; text.LineHeight = c.LyricLine; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                var lyrics = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalAlignment = VerticalAlignment.Center, Height = Math.Max(1, Math.Floor(columns.Height / c.LyricLine)) * c.LyricLine, CanContentScroll = false, Visibility = lyricsVisibility };
                AutomationProperties.SetName(lyrics, Loc.T("歌词", "Lyrics")); middle.Children.Add(lyrics);
            }
            else if (lyricsStatus.Length > 0)
            {
                var status = LyricsStatusBlock(lyricsStatus, c.Lyric, c.LyricLine, center: false);
                status.Visibility = lyricsVisibility;
                middle.Children.Add(status);
            }
            middle.Children.Add(_musicMessage);
            if (lyricsArrive) { var fade = MusicPageMotion.Fade(0, 1, MusicPageMotion.Move, MusicPageMotion.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop; middle.BeginAnimation(OpacityProperty, fade); }
        }
        // The page suppresses tooltips. A line cut off by its ellipsis (an artist, a long message) still shows its whole
        // text on hover. A later text goes in ToolTip alone: whether it is cut is checked when the tooltip would open.
        // The scrolling title does the same while it overhangs its room.
        private static void ShowCutText(MusicMarquee title, string text)
        {
            title.ToolTip = text.Length > 0 ? text : null;
            title.ToolTipOpening += (_, e) => { if (!title.Overflows) e.Handled = true; };
        }
        private static void ShowCutText(TextBlock block, string text)
        {
            block.ToolTip = text.Length > 0 ? text : null;
            block.ToolTipOpening += (_, e) => { if (!IsCut(block)) e.Handled = true; };
        }
    }
}
