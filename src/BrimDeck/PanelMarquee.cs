using System.Globalization;
using System.Windows;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace BrimDeck;

internal sealed class PanelMarquee : FrameworkElement, BrimDeck.DesktopContracts.IPanelMarquee
{
    FrameworkElement BrimDeck.DesktopContracts.IPanelMarquee.Element => this;
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    private FontWeight _weight = FontWeights.Normal;
    private Typeface _typeface => Fonts.Face(UiFontRole.Panel, _weight);
    // Width of the edge fade, and the scroll speed in DIP per second.
    internal const double Edge = 6, Speed = 24;
    private readonly TranslateTransform _shift = new();
    // The ink fade's brush moves against the text, so its fades stay at the element's edges while the text glides.
    private readonly TranslateTransform _unshift = new();
    // An edge fades only while text is hidden beyond it: none on the left before the text moves,
    // none on the right once its end is in view. The first and last characters rest unfaded.
    private readonly GradientStop _left = new(Colors.White, 0), _right = new(Colors.White, 1);
    // The same fade for the tail's own color (InkFade): its stops follow the text's clocks and offsets.
    private readonly GradientStop _tailLeft = new(Colors.White, 0), _tailRight = new(Colors.White, 1);
    private string _text = "";
    private double _fontSize = 11.5, _overflow, _fadeWidth = -1;
    private FormattedText? _formatted;
    // The scroll's cycle (MarqueeCycle), null until the text first scrolls. The rests are waited out on a timer (_turn) and a
    // clock runs only while the text glides (_glide): one clock repeating the whole cycle ticked at 60 frames a second through
    // the rests too, for as long as a song played. _since is when the scroll last went on (Eased.Now), NaN while it is held;
    // _elapsed is how long the cycle had then run in all, not wrapped, so its laps can be counted (MarqueeCycle.Done).
    private MarqueeCycle? _scroll;
    private PromptTimer? _turn;
    private ClockGroup? _glide;
    private CycleStretch? _glideMove;
    private double _since = double.NaN, _elapsed;
    private bool _scrolling, _running, _hovered, _rested;
    // With Laps set (the collapsed row's title), the text scrolls that many whole cycles and then rests at its start until the
    // text changes or Replay is called; Rested starts it there. Without (the open page's lyric), it scrolls for as long as it may.
    public bool Laps { get; init; }
    public bool Rested { get => _rested; init => _rested = value; }
    // Where the text's baseline lies below the element's top, on a whole device pixel: the collapsed row's title stands on the
    // row's baseline (CompactLine), level with the figures beside it. Without one the line box is centred in the height.
    public double? Baseline { get; init; }
    public bool CenterCompactInk { get; init; }
    // Raised once the laps are done, so the window can keep the text resting when the row is built again.
    public event Action? Finished;
    // Raised when the glide's clock starts and when it lets go: while it runs, WPF draws a frame every refresh anyway.
    public event Action<bool>? Gliding;
    public bool IsGliding => _glide is not null;
    public PanelMarquee()
    {
        Loaded += (_, _) => UpdateAnimation();
        Unloaded += (_, _) => { _hovered = false; ResetAnimation(); };
        IsVisibleChanged += (_, _) => UpdateAnimation();
        MouseEnter += (_, _) => { _hovered = true; UpdateAnimation(); };
        MouseLeave += (_, _) => { _hovered = false; UpdateAnimation(); };
    }
    public string Text
    {
        get => _text;
        set { if (_text == value) return; _text = value; ResetText(); AutomationProperties.SetName(this, value); }
    }
    // For screen readers: the whole line as text, however much of it shows. The open page's title reads with its own name
    // ("Title ..." and the artist merged into the line); every other line reads as it is drawn.
    public string AccessibleName { get; init; } = "";
    internal string Reading => AccessibleName.Length > 0 ? AccessibleName : _text + Tail;
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Text, () => Reading);
    public double FontSize
    {
        get => _fontSize;
        set { if (_fontSize == value) return; _fontSize = value; ResetText(); }
    }
    // The open page's title is semibold; the collapsed row and the lyrics are regular.
    public FontWeight FontWeight { init => _weight = value; }
    // A second run after the text in its own size and color: the merged title of a short page ("title · artist"). It scrolls with
    // the text as one line. Over a gradient or scan lines (InkFade) it fades at its ends like the text, in its own color, so it
    // is the same color whether the line fits or scrolls.
    public string Tail { get; init; } = "";
    public double TailFontSize { get; init; }
    public Brush? TailForeground { get; init; }
    // Whether the text overhangs the room it was last drawn in: the window shows the whole title in a tooltip then.
    public bool Overflows => _overflow > 0;
    public bool CenterWhenFits { get; init; } = true;
    // The edge fade's width; the collapsed row scales it with its height. The scroll speed does not change.
    public double EdgeWidth { get; init; } = Edge;
    // False when the region is too narrow for a meaningful stretch of text: the text then rests at its start, cut at the edge.
    public bool ScrollAllowed { get; init; } = true;
    // The open page's current lyric may wrap (2–3 rows) instead of scrolling; karaoke still sweeps each character.
    public bool Wrap { get; init; }
    public int WrapLines { get; init; } = 2;
    // How much of the width each wrapped row leaves free at its right, from the first row: the row beside the equalizer at the
    // top right of the column layout keeps clear of it, and the rows under it have the whole width.
    private double[]? _rowInsets;
    public double[]? RowInsets
    {
        get => _rowInsets;
        set
        {
            if (_rowInsets is null ? value is null : value is not null && _rowInsets.SequenceEqual(value)) return;
            _rowInsets = value; ResetText();
        }
    }
    // The width the text was wrapped at (Format), so it is wrapped again only at another width, and the width the draw under way
    // has: the drawing child renders during this element's arrange, before this element's own width is set, so the first draw
    // of a new line wrapped it at no width at all and the line ran on in one row past the window.
    private double _wrapWidth = -1, _drawWidth;
    private void WrapAt(FormattedText text, double width)
    {
        text.MaxTextWidth = width;
        text.MaxLineCount = Math.Max(1, WrapLines);
        text.Trimming = TextTrimming.WordEllipsis;
        if (_rowInsets is { Length: > 0 } insets && insets.Any(inset => inset > 0))
            text.SetMaxTextWidths([.. Enumerable.Range(0, Math.Max(1, WrapLines)).Select(row => Math.Max(1, width - insets[Math.Min(row, insets.Length - 1)]))]);
    }
    // How tall the wrapped line is at `width` (capped by WrapLines), so the lyrics host can sit tight above the next line.
    public double MeasureWrapHeight(double width)
    {
        if (!Wrap || width <= 0 || Text.Length == 0) return 0;
        var text = new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            _typeface, FontSize, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        WrapAt(text, width);
        return text.Height;
    }
    // Without a color of its own, the primary text color of the panel it is drawn in.
    private Brush? _foreground;
    public Brush Foreground
    {
        get => _foreground ?? UI.Brush(Look.Primary);
        set
        {
            if (ReferenceEquals(_foreground, value)) return;
            _foreground = value;
            // The cached text carries the old brush, and with InkFade so do the faded ends: both are made again on the next draw.
            _formatted = null;
            if (_inkFade) _fadeWidth = -1;
            Painter.InvalidateVisual();
        }
    }
    // With a backdrop, the text is drawn by a child that re-enables ClearType below this element's clip, and the edge fades are
    // drawn over the text in the backdrop color instead of an opacity mask. A clip or a mask on the drawing element forces grayscale.
    public Color? Backdrop
    {
        get => _backdrop;
        init
        {
            _backdrop = value;
            if (value is not { } color) return;
            _left.Color = _right.Color = Color.FromArgb(0, color.R, color.G, color.B);
            _glyphs = new Glyphs(this);
            AddVisualChild(_glyphs); ClipToBounds = true;
        }
    }
    private readonly Color? _backdrop;
    // Over a surface with a gradient or scan lines no single color can paint the fades, so the text itself fades: its brush is
    // the foreground with transparent ends. The text is still drawn by the child, with no opacity mask and no intermediate
    // layer, which a mask would need on every frame of the scroll.
    private readonly bool _inkFade;
    public bool InkFade
    {
        get => _inkFade;
        init
        {
            if (!value || _glyphs is not null) return;
            _inkFade = true;
            _glyphs = new Glyphs(this);
            AddVisualChild(_glyphs); ClipToBounds = true;
        }
    }
    private Brush? _ink;
    private readonly Glyphs? _glyphs;
    private Brush? _fade;
    private UIElement Painter => _glyphs ?? (UIElement)this;
    private sealed class Glyphs(PanelMarquee owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => owner.Draw(dc, RenderSize);
    }
    protected override int VisualChildrenCount => _glyphs is null ? 0 : 1;
    protected override Visual GetVisualChild(int index) => _glyphs ?? throw new ArgumentOutOfRangeException(nameof(index));
    protected override Size MeasureOverride(Size availableSize) { _glyphs?.Measure(availableSize); return default; }
    protected override Size ArrangeOverride(Size finalSize) { _glyphs?.Arrange(new Rect(finalSize)); return finalSize; }
    private Brush? _tailInk;
    private FormattedText Formatted
    {
        get
        {
            // Laid out in the font of its day: another font sets it again.
            if (_formattedFont != Fonts.Version) { _formatted = null; _formattedFont = Fonts.Version; }
            return _formatted ??= Format();
        }
    }
    private int _formattedFont = -1;
    private FormattedText Format()
    {
        var text = new FormattedText(Text + Tail, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            _typeface, FontSize, _ink ?? Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (Wrap)
        {
            double width = _drawWidth > 0 ? _drawWidth : ActualWidth > 0 ? ActualWidth : RenderSize.Width;
            if (width > 0) WrapAt(text, width);
            else { text.MaxLineCount = Math.Max(1, WrapLines); text.Trimming = TextTrimming.WordEllipsis; }
            _wrapWidth = width > 0 ? width : -1;
            text.TextAlignment = CenterWhenFits ? TextAlignment.Center : TextAlignment.Left;
        }
        if (Tail.Length > 0)
        {
            text.SetFontWeight(FontWeights.Normal, Text.Length, Tail.Length);
            if (TailFontSize > 0) text.SetFontSize(TailFontSize, Text.Length, Tail.Length);
            if (_ink is not null && _tailInk is not null) text.SetForegroundBrush(_tailInk, Text.Length, Tail.Length);
            else if (_ink is null && TailForeground is not null) text.SetForegroundBrush(TailForeground, Text.Length, Tail.Length);
        }
        return text;
    }
    public void SetScrolling(bool enabled) { _scrolling = Wrap ? false : enabled; UpdateAnimation(); }
    private void ResetText() { _formatted = null; _rested = false; ResetAnimation(); Painter.InvalidateVisual(); }
    // Scrolls the laps again from the start (the panel closed and the row shows again).
    public void Replay()
    {
        if (!_rested) return;
        _rested = false; ResetAnimation(); UpdateAnimation();
    }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    { base.OnDpiChanged(oldDpi, newDpi); ResetText(); }
    private double EdgeStop => _fadeWidth > 0 ? Math.Min(.5, EdgeWidth / _fadeWidth) : 0;
    private void ResetAnimation()
    {
        _turn?.Stop(); ReleaseGlide(); ShowGliding();
        _scroll = null; _running = false; _since = double.NaN; _elapsed = 0;
        _shift.X = 0; _unshift.X = 0; _left.Offset = _tailLeft.Offset = 0; _right.Offset = _tailRight.Offset = 1 - EdgeStop;
    }
    private void UpdateAnimation()
    {
        bool running = _scrolling && ScrollAllowed && IsLoaded && IsVisible && !_hovered && !_rested && _overflow > 0 && _formatted is not null;
        // Rest, glide to the end, rest, start again (MarqueeCycle).
        if (_scroll is null && running) { _scroll = new MarqueeCycle(_overflow, Speed, EdgeWidth, EdgeStop); _elapsed = 0; }
        if (_scroll is not null && _running != running)
        {
            // Held, the text stays where the cycle stood, with no clock or timer left behind.
            double now = Eased.Now;
            if (running) _since = now;
            else { _elapsed = Position(now); _since = double.NaN; }
            _running = running;
            Turn();
        }
        // Scrolling text takes the animated quality, which follows fractional offsets smoothly; otherwise WPF chooses, so resting
        // text gets the static quality and the island's scaling still counts as motion. The mode is a composition flag and does not
        // draw the text again.
        TextOptions.SetTextHintingMode(Painter, _running ? TextHintingMode.Animated : TextHintingMode.Auto);
    }

    // How long the cycle has run at a time, in seconds from its first start (not wrapped).
    private double At(double now) => _scroll is null ? 0 : double.IsNaN(_since) ? _elapsed : _elapsed + now - _since;
    // The same, taken from the glide's clock while it runs: that is where the text is on screen (CycleTurn.Where).
    private double Position(double now)
    {
        double at = At(now);
        if (_scroll is not { } cycle || _glide is null || _glideMove is not { } move) return at;
        double within = cycle.Wrap(at);
        return at - within + CycleTurn.Where(within, move, MoveClockOf(_glide), _glide.CurrentTime?.TotalSeconds ?? double.NaN);
    }

    // Shows where the cycle stands and, while it runs, waits for its next turn: a rest shows its still values with no clock
    // running, and just before it ends the glide starts on a clock of its own (CycleTurn.Lead), which lets go at the next turn.
    private void Turn() { TurnClock(); ShowGliding(); }
    private void TurnClock()
    {
        if (_scroll is not { } cycle) { _turn?.Stop(); return; }
        // The time counted here follows the glide's clock, so the two never drift apart.
        double now = Eased.Now, played = Position(now), at = cycle.Wrap(played);
        _elapsed = played; if (_running) _since = now;
        _turn ??= new PromptTimer(Dispatcher, Turn);
        if (_running && _glide is not null && _glideMove is { } gliding && CycleTurn.Holds(MoveClockOf(_glide), at, gliding))
        {
            // Woken while the clock still glides: it finishes on its own, and the turn comes back for its end.
            _turn.Interval = TimeSpan.FromSeconds(gliding.End - at + .005); _turn.Start();
            return;
        }
        ReleaseGlide();
        // Its laps done, the text rests at its start with no clock or timer left.
        bool done = Laps && _running && cycle.Done(played);
        if (done) at = cycle.Played(played);
        _shift.X = cycle.Shift(at); _unshift.X = cycle.Unshift(at); _left.Offset = _tailLeft.Offset = cycle.Left(at); _right.Offset = _tailRight.Offset = cycle.Right(at);
        if (done)
        {
            _rested = true; _running = false; _since = double.NaN; _elapsed = 0; _turn.Stop();
            TextOptions.SetTextHintingMode(Painter, TextHintingMode.Auto);
            Finished?.Invoke();
            return;
        }
        if (!_running) { _turn?.Stop(); return; }
        var stretch = cycle.StretchAt(at);
        var turn = CycleTurn.Plan(stretch, cycle.StretchAt(stretch.End), at);
        if (turn.Move is { } move) { Glide(cycle, -turn.Into); _glideMove = move; }
        // A hair past the turn; a timer that still lands short of it only waits out what is left.
        _turn.Interval = TimeSpan.FromSeconds(turn.Wait + .005);
        _turn.Start();
    }

    // The glide from the start to the end of the text, beginning in `delay` seconds (negative: that far into it), on WPF's render
    // cadence: a background DispatcherTimer can be delayed by input and must not drive text motion. Each track holds its last
    // value until the next turn takes it off; the keyframes are the cycle's own between its two rests.
    private void Glide(MarqueeCycle cycle, double delay)
    {
        double travel = cycle.Travel, ramp = cycle.Ramp, edge = cycle.EdgeStop;
        static KeyTime At(double seconds) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));
        var duration = TimeSpan.FromSeconds(travel);
        DoubleAnimationUsingKeyFrames Track(params DoubleKeyFrame[] frames)
        { var track = new DoubleAnimationUsingKeyFrames { Duration = duration }; foreach (var frame in frames) track.KeyFrames.Add(frame); return track; }
        var glide = new ParallelTimeline { Duration = duration, BeginTime = TimeSpan.FromSeconds(delay), FillBehavior = FillBehavior.HoldEnd };
        glide.Children.Add(Track(new DiscreteDoubleKeyFrame(0, At(0)), new LinearDoubleKeyFrame(-cycle.Overflow, At(travel))));
        glide.Children.Add(Track(new DiscreteDoubleKeyFrame(0, At(0)), new LinearDoubleKeyFrame(edge, At(ramp)), new DiscreteDoubleKeyFrame(edge, At(travel))));
        glide.Children.Add(Track(new DiscreteDoubleKeyFrame(1 - edge, At(0)), new DiscreteDoubleKeyFrame(1 - edge, At(travel - ramp)), new LinearDoubleKeyFrame(1, At(travel))));
        glide.Children.Add(Track(new DiscreteDoubleKeyFrame(0, At(0)), new LinearDoubleKeyFrame(cycle.Overflow, At(travel))));
        _glide = (ClockGroup)glide.CreateClock(true);
        _shift.ApplyAnimationClock(TranslateTransform.XProperty, (AnimationClock)_glide.Children[0]);
        _left.ApplyAnimationClock(GradientStop.OffsetProperty, (AnimationClock)_glide.Children[1]);
        _right.ApplyAnimationClock(GradientStop.OffsetProperty, (AnimationClock)_glide.Children[2]);
        // The tail's fade shares the clocks (a clock may drive several stops).
        _tailLeft.ApplyAnimationClock(GradientStop.OffsetProperty, (AnimationClock)_glide.Children[1]);
        _tailRight.ApplyAnimationClock(GradientStop.OffsetProperty, (AnimationClock)_glide.Children[2]);
        _unshift.ApplyAnimationClock(TranslateTransform.XProperty, (AnimationClock)_glide.Children[3]);
    }
    private void ReleaseGlide()
    {
        if (_glide is null) return;
        _glide.Controller?.Remove(); _glide = null; _glideMove = null;
        _shift.ApplyAnimationClock(TranslateTransform.XProperty, null);
        _unshift.ApplyAnimationClock(TranslateTransform.XProperty, null);
        _left.ApplyAnimationClock(GradientStop.OffsetProperty, null);
        _right.ApplyAnimationClock(GradientStop.OffsetProperty, null);
        _tailLeft.ApplyAnimationClock(GradientStop.OffsetProperty, null);
        _tailRight.ApplyAnimationClock(GradientStop.OffsetProperty, null);
    }
    // Gliding is raised once a turn has settled, and only when whether a clock glides has changed: a turn that lets one clock go
    // and starts the next (a new room for the text) raised it twice, and the bars' timer was stopped and started again for it.
    private bool _glidingShown;
    private void ShowGliding()
    {
        bool gliding = _glide is not null;
        if (gliding == _glidingShown) return;
        _glidingShown = gliding;
        Gliding?.Invoke(gliding);
    }
    protected override void OnRender(DrawingContext dc) { if (_glyphs is null) Draw(dc, RenderSize); }
    // The size comes from the element that draws: the child renders during this element's arrange, before its own size is set.
    private void Draw(DrawingContext dc, Size size)
    {
        if (size.Width <= 0) return;
        _drawWidth = size.Width;
        if (Wrap && (_formatted is null || Math.Abs(_wrapWidth - size.Width) > .5))
            _formatted = null;
        var text = Formatted;
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Snap(double value) => Math.Round(value * scale) / scale;
        // Whole device pixels for the scroll distance, the centred start and the baseline, so resting glyphs are not split across
        // pixels at 150 %. The small allowance keeps rounding noise from starting a one-pixel scroll. Wrapped lyrics do not scroll.
        double overflow = Wrap ? 0 : TextOverflow.Overflow(text.Width, size.Width, scale);
        double fadeWidth = overflow > 0 ? size.Width : 0;
        if (_fadeWidth != fadeWidth)
        {
            _fadeWidth = fadeWidth;
            if (_inkFade)
            {
                // The text's own brush fades at the ends (see InkFade).
                var ink = (Foreground as SolidColorBrush)?.Color ?? Colors.White;
                _left.Color = _right.Color = ink;
                var clear = Color.FromArgb(0, ink.R, ink.G, ink.B);
                _ink = fadeWidth > 0 ? new LinearGradientBrush(new GradientStopCollection { new(clear, 0), _left, _right, new(clear, 1) },
                    new Point(0, 0), new Point(fadeWidth, 0)) { MappingMode = BrushMappingMode.Absolute, Transform = _unshift } : null;
                // The tail fades in its own color (TailForeground, as it is drawn when the line fits); its stops take the same offsets.
                var tailColor = (TailForeground as SolidColorBrush)?.Color ?? ink;
                _tailLeft.Color = _tailRight.Color = tailColor;
                var tailClear = Color.FromArgb(0, tailColor.R, tailColor.G, tailColor.B);
                _tailInk = fadeWidth > 0 && Tail.Length > 0 ? new LinearGradientBrush(new GradientStopCollection { new(tailClear, 0), _tailLeft, _tailRight, new(tailClear, 1) },
                    new Point(0, 0), new Point(fadeWidth, 0)) { MappingMode = BrushMappingMode.Absolute, Transform = _unshift } : null;
                _formatted = null; text = Formatted;
            }
            else
            {
                // Coordinates from this element's own width, like MusicVisuals.Fade.
                var edge = _backdrop ?? Colors.Transparent;
                var fade = fadeWidth > 0 ? new LinearGradientBrush(new GradientStopCollection { new(edge, 0), _left, _right, new(edge, 1) },
                    new Point(0, 0), new Point(fadeWidth, 0)) { MappingMode = BrushMappingMode.Absolute } : null;
                if (_glyphs is null) OpacityMask = fade; else _fade = fade;
            }
        }
        if (_overflow != overflow) { _overflow = overflow; ResetAnimation(); }
        // Cover the whole box, as the carousel's background does, so the mask layer's edge is not the text's edge.
        if (overflow > 0) dc.DrawRectangle(Brushes.Transparent, null, new Rect(size));
        if (_glyphs is null) dc.PushClip(new RectangleGeometry(new Rect(size)));
        dc.PushTransform(_shift);
        double x = Wrap || overflow > 0 || !CenterWhenFits ? 0 : Snap((size.Width - text.Width) / 2);
        // Wrapped lyrics are as tall as their rows (MeasureWrapHeight), so the next line sits tight underneath; a single row is
        // shorter than the line it stands in and is centred in it, as the lines around it are, so it keeps the same gap above
        // and below. Other marquees stay vertically centred, or on the row's baseline when one is given.
        double y = Wrap ? Snap(Math.Max(0, (size.Height - text.Height) / 2))
            : (Baseline ?? Snap((size.Height - text.Height) / 2 + text.Baseline)) - text.Baseline;
        if (CenterCompactInk && !Wrap && Tail.Length == 0)
            CompactText.Draw(dc, this, Text, _typeface, FontSize, _ink ?? Foreground, x, Math.Round(size.Height * scale / 2, MidpointRounding.AwayFromZero) / scale, scale);
        else dc.DrawText(text, new Point(x, y));
        dc.Pop();
        if (_glyphs is null) dc.Pop(); else if (_fade is not null) dc.DrawRectangle(_fade, null, new Rect(size));
        UpdateAnimation();
    }

    private static MoveClock MoveClockOf(System.Windows.Media.Animation.Clock clock) => clock.CurrentState switch
    {
        ClockState.Active => MoveClock.Active,
        ClockState.Filling => MoveClock.Filling,
        _ => clock.CurrentTime is null ? MoveClock.Waiting : MoveClock.None
    };
}
