using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private sealed record CompactSlot(RegisteredContribution Entry, FrameworkElement View, DesktopCompactMetrics Metrics,
        string? Part = null, FrameworkElement? Owner = null)
    {
        public string Key => Entry.Contribution.Id + Part;
        public FrameworkElement HitOwner => Owner ?? View;
    }
    private readonly Dictionary<IDesktopCompactView, EventHandler> _compactMetricsSubscriptions = [];
    private readonly Dictionary<string, CompactViewport> _compactViewports = [];
    private readonly Dictionary<string, TimeSpan> _compactElapsed = [];
    private readonly Dictionary<FrameworkElement, List<FrameworkElement>> _compactHitRegions = [];
    private readonly Dictionary<FrameworkElement, List<FrameworkElement>> _compactNoticeHitRegions = [];
    private bool _compactRelayoutQueued, _compactHooksAttached, _compactPointerInside;

    private void RenderCompactContributions(Func<RegisteredContribution, double, string, FrameworkElement> viewFactory,
        Action<RegisteredContribution, FrameworkElement> visible)
    {
        var initial = Geometry(Settings, RenderStyle);
        bool column = initial.Frame.Across && RenderStyle == CompactStyle.Notch;
        double scale = CompactGeometry.SafeScale(initial.Shape.Scale), dpi = initial.Dpi;
        foreach (var pair in _compactViewports)
        { _compactElapsed[pair.Key] = pair.Value.Elapsed; pair.Value.SetRunning(false, false); }
        _compactViewports.Clear(); _compactHitRegions.Clear(); _compactNoticeHitRegions.Clear();
        _shell.CompactHost.Children.Clear();
        if (!_compactHooksAttached) { _compactHooksAttached = true; Closed += (_, _) => DisposeCompactLayout(); }
        var slots = new List<CompactSlot>();
        var leadingSlots = new List<CompactSlot>();
        foreach (var entry in Entries(ContributionKind.Compact))
        {
            var view = viewFactory(entry, scale, column ? "compact.column" : "compact.row");
            Detach(view); view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (view is IDesktopCompactLeadingView leading && leading.LeadingCompactView is { } first)
            {
                Detach(first);
                leadingSlots.Add(new(entry, first, leading.LeadingCompactMetrics, ".leading", view));
            }
            var metrics = ReadCompactMetrics(view);
            slots.Add(new(entry, view, metrics)); visible(entry, view);
            if (view is IDesktopCompactView provider && !_compactMetricsSubscriptions.ContainsKey(provider))
            {
                EventHandler changed = (_, _) => QueueCompactRelayout();
                provider.CompactMetricsChanged += changed; _compactMetricsSubscriptions[provider] = changed;
            }
        }
        slots.InsertRange(0, leadingSlots);
        var active = slots.Select(slot => slot.View).OfType<IDesktopCompactView>().ToHashSet();
        foreach (var provider in _compactMetricsSubscriptions.Keys.Where(provider => !active.Contains(provider)).ToArray())
        { provider.CompactMetricsChanged -= _compactMetricsSubscriptions[provider]; _compactMetricsSubscriptions.Remove(provider); }
        if (column) BuildCompactColumn(slots, scale, dpi);
        else
        {
            var live = slots.Where(slot => slot.Metrics.PreferredWidth > 0).ToArray();
            var regions = live.Select(slot => Region(slot.Metrics)).ToArray();
            double gap = CompactGeometry.Gap(scale);
            _compactDesiredWidth = DevicePixels.Up(CompactRegions.NaturalWidth(regions, gap), dpi);
            _compactRequiredWidth = DevicePixels.Up(CompactRegions.RequiredWidth(regions, gap), dpi);
            _compactColumnWidth = 0;
            var row = new CompactRowPanel(this, slots, scale, dpi) { Height = CompactGeometry.Whole(24 * scale), VerticalAlignment = VerticalAlignment.Center };
            _shell.CompactHost.Children.Add(row);
        }
    }
    private static CompactRegion Region(DesktopCompactMetrics metrics,int fitOrder=-1) => new(metrics.PreferredWidth, metrics.MinimumWidth,
        metrics.ItemWidths, metrics.ItemGap, metrics.FlexibleText, metrics.PrimaryItems, metrics.NaturalLeadingGap,fitOrder);
    private static DesktopCompactMetrics ReadCompactMetrics(FrameworkElement view)
    {
        if (view is IDesktopCompactView provider) return provider.CompactMetrics;
        var desired = view.DesiredSize;
        return new(Math.Max(0, desired.Width), Math.Max(0, desired.Width), Math.Max(0, desired.Height), ColumnPreferredWidth: Math.Max(0, desired.Width));
    }
    private void QueueCompactRelayout()
    {
        if (_compactRelayoutQueued || _app.Exiting) return;
        _compactRelayoutQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _compactRelayoutQueued = false;
            if (!_app.Exiting && !_suppressed && !Expanded) RefreshContributions();
        });
    }
    private CompactViewport CompactWindow(string key, FrameworkElement view, double naturalWidth, double height,
        double window, double travel, double edge, bool vertical = false)
    {
        var viewport = new CompactViewport(view, naturalWidth, height, window, travel, edge,
            _compactElapsed.GetValueOrDefault(key), Soft.For(Settings), vertical);
        _compactViewports[key] = viewport;
        viewport.SetRunning(true, _compactPointerInside || ResizeHolding);
        return viewport;
    }
    // Hover frames follow the visible viewport, not the offscreen extent of its retained strip.
    private FrameworkElement CompactHitElement(FrameworkElement view) => CompactHitElements(view).First();
    private IEnumerable<FrameworkElement> CompactHitElements(FrameworkElement view)
        => _compactHitRegions.TryGetValue(view, out var windows) ? windows : [view];
    private IEnumerable<FrameworkElement> CompactNoticeHitElements(FrameworkElement view)
        => _compactNoticeHitRegions.TryGetValue(view, out var windows) ? windows : [view];
    private void AddCompactHit(CompactSlot slot, FrameworkElement viewport)
    {
        if (!_compactHitRegions.TryGetValue(slot.HitOwner, out var windows)) _compactHitRegions[slot.HitOwner] = windows = [];
        windows.Add(viewport);
        if (slot.Part is null)
        {
            if (!_compactNoticeHitRegions.TryGetValue(slot.HitOwner, out var notices))
                _compactNoticeHitRegions[slot.HitOwner] = notices = [];
            notices.Add(viewport);
        }
    }
    private void UpdateCompactPointer(bool inside)
    {
        _compactPointerInside = inside;
        foreach (var viewport in _compactViewports.Values)
            viewport.SetRunning(!Expanded && RenderStyle != CompactStyle.Line, inside || ResizeHolding);
    }
    private void DisposeCompactLayout()
    {
        foreach (var pair in _compactMetricsSubscriptions) pair.Key.CompactMetricsChanged -= pair.Value;
        _compactMetricsSubscriptions.Clear();
        foreach (var viewport in _compactViewports.Values) viewport.SetRunning(false, false);
        _compactViewports.Clear(); _compactElapsed.Clear(); _compactHitRegions.Clear(); _compactNoticeHitRegions.Clear();
    }
    private void BuildCompactColumn(IReadOnlyList<CompactSlot> slots, double scale, double dpi)
    {
        double gap = CompactGeometry.Gap(scale);
        double width = DevicePixels.Up(Math.Max(36 * scale, slots.Select(slot => slot.Metrics.ColumnPreferredWidth > 0
            ? slot.Metrics.ColumnPreferredWidth : slot.Metrics.FlexibleText ? 36 * scale : slot.Metrics.PreferredWidth).DefaultIfEmpty(0).Max()), dpi);
        _compactColumnWidth = width;
        var stack = new StackPanel { Width = width };
        double tallest = 0;
        foreach (var slot in slots)
        {
            int line = 0;
            if (slot.View is IDesktopCompactView provider)
                provider.ArrangeCompactColumn(width, (content, metrics) =>
                {
                    Detach(content);
                    double lineTravel = Math.Max(0, metrics.PreferredWidth - width);
                    double lineEdge = lineTravel > 0 ? Math.Min(6 * scale, gap) : 0;
                    var holder = CompactWindow(slot.Key + ".line." + line++, content, metrics.PreferredWidth,
                        metrics.Height, width, lineTravel, lineEdge);
                    holder.Margin = new Thickness(-lineEdge, 0, -lineEdge, 0);
                    return holder;
                });
            slot.View.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double height = slot.View.DesiredSize.Height;
            double natural = slot.View.DesiredSize.Width;
            if (slot.Metrics.PreferredWidth <= 0)
            { stack.Children.Add(new Grid { Width = 0, Height = 0, ClipToBounds = true, Children = { slot.View } }); continue; }
            double travel = Math.Max(0, natural - width), edge = travel > 0 ? Math.Min(6 * scale, gap) : 0;
            var holder = CompactWindow(slot.Key, slot.View, natural, height, width, travel, edge);
            holder.Margin = new Thickness(-edge, stack.Children.Count > 0 ? gap : 0, -edge, 0);
            stack.Children.Add(holder); AddCompactHit(slot, holder);
            tallest = Math.Max(tallest, slot.Metrics.Height);
        }
        stack.Measure(new Size(width, double.PositiveInfinity));
        _compactDesiredWidth = DevicePixels.Up(stack.DesiredSize.Height, dpi);
        _compactRequiredWidth = DevicePixels.Up(tallest, dpi);
        var column = new CompactColumnPanel(this, stack, width, stack.DesiredSize.Height, scale);
        _shell.CompactHost.Children.Add(column);
    }

    private sealed class CompactRowPanel : Panel
    {
        private readonly RegisteredPanelWindow _owner;
        private readonly CompactSlot[] _slots;
        private readonly CompactViewport[] _windows;
        private readonly double _scale, _dpi;
        private readonly RowFlow _flow = new();
        private double _lastWidth = double.NaN;
        private double[]? _rest;
        private readonly Dictionary<string,(double Room,double Width)> _fitCache=[];
        private bool _hooked;
        public CompactRowPanel(RegisteredPanelWindow owner, IEnumerable<CompactSlot> slots, double scale, double dpi)
        {
            _owner = owner; _slots = slots.ToArray(); _scale = scale; _dpi = dpi;
            _windows = _slots.Select(slot => owner.CompactWindow(slot.Key, slot.View,
                slot.Metrics.PreferredWidth, slot.Metrics.Height, slot.Metrics.PreferredWidth, 0, 0)).ToArray();
            foreach (var window in _windows) Children.Add(window);
            for (int i = 0; i < _slots.Length; i++) owner.AddCompactHit(_slots[i], _windows[i]);
            _flow.Restart(Eased.Now);
            Unloaded += (_, _) => StopFlow();
        }
        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children.OfType<UIElement>()) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return new(0, Height);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            var indices = Enumerable.Range(0, _slots.Length).Where(i => _slots[i].Metrics.PreferredWidth > 0).ToArray();
            double now = Eased.Now;
            if (double.IsFinite(_lastWidth) && Math.Abs(finalSize.Width - _lastWidth) > .5) _flow.NoteChange(now);
            _lastWidth = finalSize.Width;
            _flow.Advance(now, _owner.ResizeHolding, Soft.For(_owner.Settings));
            var regions = indices.Select(i => Region(_slots[i].Metrics,
                _slots[i].View is IDesktopCompactView {ReflowsCompactRow:true} fitting ? fitting.CompactRowFitPriority : -1)).ToArray();
            if(!_owner.Settings.CompactAutoWidth(_owner.RenderStyle))
                regions=CompactRegions.Fit(regions,finalSize.Width,CompactGeometry.Gap(_scale),(index,room)=>FitView(_slots[indices[index]],room));
            else regions=regions.Select(region=>region with {FitOrder=-1}).ToArray();
            var plan = CompactRegions.Arrange(regions, finalSize.Width, CompactGeometry.Gap(_scale), _scale, _dpi, _flow.Eased, _rest);
            if (_flow.Eased <= 0) _rest = plan.Room.ToArray();
            var active = indices.ToHashSet();
            for (int i = 0; i < _slots.Length; i++) if (!active.Contains(i)) _windows[i].Arrange(new Rect(0, 0, 0, 0));
            for (int at = 0; at < indices.Length; at++)
            {
                int i = indices[at]; var metrics = _slots[i].Metrics;
                var provider=_slots[i].View as IDesktopCompactView;
                provider?.ArrangeCompactRow(plan.Room[at]);
                bool reflows=provider?.ReflowsCompactRow==true;
                double travel=reflows?0:plan.Travel[at],cut=reflows?0:plan.Cut[at];
                double edge = travel > 0 || cut > 0 ? Math.Min(6 * _scale, plan.Placement.Gap) : 0;
                double natural = metrics.FlexibleText || reflows ? plan.Room[at] : metrics.PreferredWidth;
                if (metrics.FlexibleText || reflows) _slots[i].View.Width = plan.Room[at];
                _windows[i].Configure(natural, metrics.Height, plan.Room[at], travel, edge, cut);
                _windows[i].SetRunning(true, _owner._compactPointerInside || _owner.ResizeHolding);
                double top = metrics.CenteredInk ? CompactLine.TopOfCentred(finalSize.Height, metrics.Height, _dpi) : CompactLine.Top(finalSize.Height, metrics.Height, _dpi);
                _windows[i].Measure(new Size(_windows[i].Width, _windows[i].Height));
                _windows[i].Arrange(new Rect(plan.Placement.Left[at] - edge, top, _windows[i].Width, _windows[i].Height));
            }
            if (_flow.Moving(_owner.ResizeHolding) || _flow.Holding) StartFlow(); else StopFlow();
            return finalSize;
        }
        private double FitView(CompactSlot slot,double room)
        {
            var provider=(IDesktopCompactView)slot.View;
            double owned=provider.FitCompactRow(room);
            if(double.IsFinite(owned))return owned;
            if(_fitCache.TryGetValue(slot.Key,out var cached)&&Math.Abs(cached.Room-room)<.01)return cached.Width;
            // Last frame's arranged width must not masquerade as the natural width of
            // the newly chosen level. Restore it after probing; Arrange sets the final window.
            object width=slot.View.ReadLocalValue(FrameworkElement.WidthProperty);
            var binding=System.Windows.Data.BindingOperations.GetBindingBase(slot.View,FrameworkElement.WidthProperty);
            slot.View.ClearValue(FrameworkElement.WidthProperty);
            provider.ArrangeCompactRow(room);
            slot.View.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            double selected=slot.View.DesiredSize.Width;
            if(binding is not null)System.Windows.Data.BindingOperations.SetBinding(slot.View,FrameworkElement.WidthProperty,binding);
            else if(width is double fixedWidth)slot.View.SetValue(FrameworkElement.WidthProperty,fixedWidth);
            _fitCache[slot.Key]=(room,selected);
            return selected;
        }
        private void StartFlow() { if (_hooked) return; _hooked = true; CompositionTarget.Rendering += FlowFrame; }
        private void StopFlow() { if (!_hooked) return; _hooked = false; CompositionTarget.Rendering -= FlowFrame; }
        private void FlowFrame(object? sender, EventArgs args) => InvalidateArrange();
    }
    private sealed class CompactColumnPanel : Panel
    {
        private readonly CompactViewport _viewport;
        private readonly double _natural, _width, _edge;
        public CompactColumnPanel(RegisteredPanelWindow owner, FrameworkElement stack, double width, double natural, double scale)
        {
            _width = width; _natural = natural; _edge = Math.Min(6 * scale, CollapsedLimits.ColumnPad * scale);
            _viewport = owner.CompactWindow("column", stack, width, natural, natural, 0, 0, vertical: true); Children.Add(_viewport);
        }
        protected override Size MeasureOverride(Size availableSize) { _viewport.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return new(_width, 0); }
        protected override Size ArrangeOverride(Size finalSize)
        {
            double travel = Math.Max(0, _natural - finalSize.Height), edge = travel > 0 ? _edge : 0;
            _viewport.Configure(_width, _natural, finalSize.Height, travel, edge);
            _viewport.Measure(new Size(_width, _viewport.Height));
            _viewport.Arrange(new Rect(0, -edge, _width, _viewport.Height)); return finalSize;
        }
    }
}

// A retained strip in a device-pixel-sized window. The fades sit outside the
// complete-item rests, exactly as the original rings/readings/column carousels.
internal sealed class CompactViewport : CompactGlide
{
    private readonly Grid _body = new();
    private readonly Canvas _canvas = new();
    private readonly bool _vertical;
    private (double Width, double Height, double Window, double Travel, double Edge, double Cut) _layout;
    public CompactViewport(FrameworkElement content, double width, double height, double window, double travel, double edge, TimeSpan elapsed, bool animate, bool vertical)
    {
        _vertical = vertical; ClipToBounds = true; _body.RenderTransform = new TranslateTransform();
        _body.HorizontalAlignment = HorizontalAlignment.Left; _body.VerticalAlignment = VerticalAlignment.Top;
        _body.Children.Add(content); _canvas.Children.Add(_body); Children.Add(_canvas);
        Configure(width, height, window, travel, edge);
        Glide(_body, travel, elapsed, animate, vertical); SetRunning(true, false);
    }
    public void Configure(double width, double height, double window, double travel, double edge, double cut = 0)
    {
        var next = (Math.Max(0, width), Math.Max(0, height), Math.Max(0, window), Math.Max(0, travel), Math.Max(0, edge), Math.Max(0, cut));
        if (_layout == next) return;
        bool retarget = _layout.Travel != next.Item4;
        _layout = next;
        _body.Width = next.Item1; _body.Height = next.Item2;
        Width = _vertical ? next.Item1 : next.Item3 + 2 * next.Item5;
        Height = _vertical ? next.Item3 + 2 * next.Item5 : next.Item2;
        Canvas.SetLeft(_body, _vertical ? 0 : next.Item5 + Math.Max(0, (next.Item3 - next.Item1) / 2));
        Canvas.SetTop(_body, _vertical ? next.Item5 + Math.Max(0, (next.Item3 - next.Item2) / 2) : 0);
        Rotates = next.Item4 > 0;
        if ((Rotates || next.Item6 > 0) && next.Item5 > 0)
        {
            double length = _vertical ? Height : Width;
            double right = (length - next.Item5 - next.Item6) / Math.Max(1, length);
            OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0),
                new(Colors.White, next.Item5 / Math.Max(1, length)), new(Colors.White, Math.Max(0, right)), new(Colors.Transparent, 1) },
                new Point(0, 0), _vertical ? new Point(0, length) : new Point(length, 0)) { MappingMode = BrushMappingMode.Absolute };
            Background = Brushes.Transparent;
        }
        else { OpacityMask = null; Background = null; }
        if (retarget) Retarget(next.Item4);
    }
}

internal abstract class CompactGlide : Grid
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    internal const double StartHold = GlideCycle.StartHold, EndHold = GlideCycle.EndHold, Speed = GlideCycle.Speed, Fade = GlideCycle.Fade, FadeEdge = 3;
    private FrameworkElement? _strip;
    // The cycle (GlideCycle), null while there is no travel. The rests are waited out on a timer (_turn) and an animation clock
    // runs only while the strip moves (_move: the glide, or the fade back to the start): a storyboard repeating forever kept
    // WPF's animation clock ticking at 60 frames a second through the rests too, and so did its discrete keyframes with
    // animations off. _since is when the cycle last went on (Eased.Now), NaN while it is held; _elapsed is where it stood then.
    private GlideCycle? _cycle;
    private PromptTimer? _turn;
    private ClockGroup? _move;
    private CycleStretch? _moving;
    private bool _discrete, _enabled, _paused;
    private double _since = double.NaN;
    private TimeSpan _elapsed;
    public bool Rotates { get; protected set; }
    public double Travel { get; private set; }
    // Position within the cycle; the window hands it to the next carousel so a rebuild continues where this one was.
    public TimeSpan Elapsed => _cycle is not null ? TimeSpan.FromSeconds(Position(Eased.Now)) : _elapsed;

    // The direction the strip moves in: left, or up for the collapsed column (ColumnCarousel).
    private DependencyProperty _axis = TranslateTransform.XProperty;

    // Starts the cycle that moves the strip (with a TranslateTransform) left by travel and back; up when vertical.
    protected void Glide(FrameworkElement strip, double travel, TimeSpan elapsed, bool animate, bool vertical = false)
    {
        _strip = strip; _discrete = !animate; _elapsed = elapsed;
        _axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Update();
        IsVisibleChanged += (_, _) => Update();
        Retarget(travel);
    }

    // Sets the travel; a cycle already running carries on from the same time. No travel leaves it at rest.
    protected void Retarget(double travel)
    {
        if (_cycle is not null)
        {
            // The new cycle carries on from the same time (where the strip is on screen); a running one counts on from now. A move
            // under way is taken up again with the new travel.
            double now = Eased.Now;
            _elapsed = TimeSpan.FromSeconds(Position(now));
            if (!double.IsNaN(_since)) _since = now;
            Release();
        }
        Travel = Math.Max(0, travel);
        if (Travel <= 0)
        {
            _cycle = null; _turn?.Stop(); _since = double.NaN;
            if (_strip?.RenderTransform is TranslateTransform shift) shift.SetValue(_axis, 0d);
            if (_strip is not null) _strip.Opacity = 1;
            return;
        }
        var cycle = new GlideCycle(Travel, _discrete);
        _cycle = cycle;
        _elapsed = TimeSpan.FromSeconds(cycle.Wrap(_elapsed.TotalSeconds));
        bool running = !double.IsNaN(_since);
        Update();
        // Update turns only when it starts or holds the cycle; one that runs on takes the new travel here.
        if (running && !double.IsNaN(_since)) Turn();
    }
    public void SetRunning(bool enabled, bool paused) { _enabled = enabled; _paused = paused; Update(); }

    // Where the cycle stands at a time, in seconds from its start.
    private double At(double now) => _cycle is { } cycle ? cycle.Wrap(double.IsNaN(_since) ? _elapsed.TotalSeconds : _elapsed.TotalSeconds + now - _since) : 0;
    // The same, taken from the move's clock while it runs: that is where the strip is on screen (CycleTurn.Where).
    private double Position(double now)
    {
        double at = At(now);
        if (_cycle is not { } cycle || _move is null || _moving is not { } move) return at;
        return cycle.Wrap(CycleTurn.Where(at, move, MoveClockOf(_move), _move.CurrentTime?.TotalSeconds ?? double.NaN));
    }

    // Runs while it is loaded, visible, enabled and not paused; held, it still shows where the cycle stands (a carousel built in
    // place of one that was past its glide), with no clock or timer left behind.
    private void Update()
    {
        if (_cycle is null) return;
        bool run = IsLoaded && IsVisible && _enabled && !_paused;
        if (run == !double.IsNaN(_since)) { if (!run) Turn(); return; }
        double now = Eased.Now;
        if (run) _since = now;
        else { _elapsed = TimeSpan.FromSeconds(Position(now)); _since = double.NaN; }
        Turn();
    }

    // Shows where the cycle stands and, while it runs, waits for its next turn: a rest shows its still values with no clock
    // running, and just before it ends the next move (the glide, or the fade back to the start) starts on a clock of its own
    // (CycleTurn.Lead), which lets go at the next turn. Without animations every stretch is a rest, and the strip only jumps.
    private void Turn()
    {
        if (_cycle is not { } cycle || _strip?.RenderTransform is not TranslateTransform shift) { _turn?.Stop(); return; }
        // The time counted here follows the move's clock, so the two never drift apart.
        double now = Eased.Now, at = Position(now);
        bool running = !double.IsNaN(_since);
        _elapsed = TimeSpan.FromSeconds(at); if (running) _since = now;
        _turn ??= new PromptTimer(Dispatcher, Turn);
        if (running && _move is not null && _moving is { } moving && CycleTurn.Holds(MoveClockOf(_move), at, moving))
        {
            // Woken while the clock still moves the strip: it finishes on its own, and the turn comes back for its end.
            _turn.Interval = TimeSpan.FromSeconds(moving.End - at + .005); _turn.Start();
            return;
        }
        Release();
        shift.SetValue(_axis, cycle.Shift(at)); _strip.Opacity = cycle.Opacity(at);
        if (!running) { _turn.Stop(); return; }
        var stretch = cycle.StretchAt(at);
        var turn = CycleTurn.Plan(stretch, cycle.StretchAt(stretch.End), at);
        if (turn.Move is { } move) Move(cycle, shift, move, -turn.Into);
        // A hair past the turn; a timer that still lands short of it only waits out what is left.
        _turn.Interval = TimeSpan.FromSeconds(turn.Wait + .005);
        _turn.Start();
    }

    // One move of the cycle, beginning in `delay` seconds (negative: that far into it), with the keyframes the cycle had there.
    // The glide eases from the start to the end; the reset fades out, jumps back to the start and fades in, so it never reads as
    // a backwards scroll. Each holds its last value until the next turn takes it off.
    private void Move(GlideCycle cycle, TranslateTransform shift, CycleStretch move, double delay)
    {
        static KeyTime At(double seconds) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));
        var length = TimeSpan.FromSeconds(move.End - move.Start);
        var group = new ParallelTimeline { BeginTime = TimeSpan.FromSeconds(delay), Duration = length, FillBehavior = FillBehavior.HoldEnd };
        bool glide = move.Start < cycle.GlideEnd;
        if (glide)
        {
            var slide = new DoubleAnimationUsingKeyFrames { Duration = length };
            slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, At(0)));
            slide.KeyFrames.Add(new SplineDoubleKeyFrame(-Travel, At(move.End - move.Start),
                new KeySpline(GlideCycle.CurveX1, GlideCycle.CurveY1, GlideCycle.CurveX2, GlideCycle.CurveY2)));
            group.Children.Add(slide);
        }
        else
        {
            var back = new DoubleAnimationUsingKeyFrames { Duration = length };
            back.KeyFrames.Add(new DiscreteDoubleKeyFrame(-Travel, At(0)));
            back.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, At(Fade)));
            var fade = new DoubleAnimationUsingKeyFrames { Duration = length };
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, At(0)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, At(Fade)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, At(2 * Fade)));
            group.Children.Add(back); group.Children.Add(fade);
        }
        _move = (ClockGroup)group.CreateClock(true); _moving = move;
        shift.ApplyAnimationClock(_axis, (AnimationClock)_move.Children[0]);
        if (!glide) _strip!.ApplyAnimationClock(OpacityProperty, (AnimationClock)_move.Children[1]);
    }

    // Takes the move's clock off the strip; the strip keeps the still values set after it.
    private void Release()
    {
        if (_move is null) return;
        _move.Controller?.Remove(); _move = null; _moving = null;
        if (_strip?.RenderTransform is TranslateTransform shift) shift.ApplyAnimationClock(_axis, null);
        _strip?.ApplyAnimationClock(OpacityProperty, null);
    }
    private static MoveClock MoveClockOf(System.Windows.Media.Animation.Clock clock) => clock.CurrentState switch
    {
        ClockState.Active => MoveClock.Active, ClockState.Filling => MoveClock.Filling,
        _ => clock.CurrentTime is null ? MoveClock.Waiting : MoveClock.None
    };

}
