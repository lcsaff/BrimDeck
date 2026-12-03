using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private IDesktopPromptVisual? _promptVisual;
    private PromptSurface? _promptSurface;
    private bool _promptCovered, _compactFaded, _promptHeld;
    private long? _promptDeadline;
    private TimeSpan? _promptRemaining;
    private CancellationTokenRegistration _promptCancellation;
    private int _promptEpoch;
    private event Action? PromptGeometryChanged, PromptPanelClosed;

    private bool ShowVisualPrompt(object owner, DesktopPrompt prompt, CancellationToken lifetime)
    {
        if (prompt.Presentation is null) { DisposePromptVisual(true); return false; }
        if (_promptVisual is not null && !Equals(owner, _promptOwner)) DisposePromptVisual(true);
        bool held = _promptVisual is not null && _promptHeld;
        _promptOwner = owner; _promptKey = prompt.Key;
        int epoch = ++_promptEpoch;
        _prompt.Visibility = _promptHost.Visibility = Visibility.Collapsed;
        _prompt.Children.Clear(); _dismiss.Stop();
        _promptHeld = held; _promptRemaining = prompt.Duration;
        _promptDeadline = prompt.Duration is { } duration && duration > TimeSpan.Zero ? Environment.TickCount64 + (long)duration.TotalMilliseconds : null;
        try
        {
            if (_promptVisual is null)
                _promptVisual = prompt.Presentation(_promptSurface = new PromptSurface(this), lifetime);
            _promptCancellation.Dispose();
            if (lifetime.CanBeCanceled)
                _promptCancellation = lifetime.Register(() => Dispatcher.InvokeAsync(() =>
                { if (_promptEpoch == epoch && Equals(_promptOwner, owner)) HidePrompt(null); }));
            _promptVisual.Show();
            if (!_promptHeld && _promptDeadline is not null) SchedulePromptDeadline();
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _app.LogDesktopFailure(error);
            DisposePromptVisual(true);
            return false;
        }
    }

    private void SchedulePromptDeadline()
    {
        if (_promptDeadline is not { } deadline || _promptHeld) return;
        _dismiss.Interval = TimeSpan.FromMilliseconds(Math.Max(1, deadline - Environment.TickCount64));
        _dismiss.Start();
    }

    private void HoldPromptLease(bool held)
    {
        if (held == _promptHeld) return;
        _promptHeld = held;
        if (held)
        {
            _dismiss.Stop();
            _promptRemaining = _promptDeadline is { } deadline ? TimeSpan.FromMilliseconds(Math.Max(0, deadline - Environment.TickCount64)) : null;
        }
        else if (_promptRemaining is { } remaining)
        {
            _promptDeadline = Environment.TickCount64 + (long)remaining.TotalMilliseconds;
            SchedulePromptDeadline();
        }
    }

    private void ExtendPromptLease(TimeSpan minimum)
    {
        if (_promptDeadline is null || minimum <= TimeSpan.Zero) return;
        if (_promptHeld) _promptRemaining = _promptRemaining is { } old && old > minimum ? old : minimum;
        else { _promptDeadline = Math.Max(_promptDeadline.Value, Environment.TickCount64 + (long)minimum.TotalMilliseconds); SchedulePromptDeadline(); }
    }

    private void DisposePromptVisual(bool immediate)
    {
        _promptEpoch++;
        _promptCancellation.Dispose();
        var visual = _promptVisual; _promptVisual = null;
        _promptHeld = false; _promptDeadline = null; _promptRemaining = null;
        if (visual is null)
        {
            if (immediate) { CoverForPrompt(false); _promptSurface = null; }
            return;
        }
        try { visual.Withdraw(immediate); visual.Dispose(); }
        catch (Exception error) when (error is not OutOfMemoryException) { _app.LogDesktopFailure(error); }
        if (immediate) CoverForPrompt(false);
        if (immediate) _promptSurface = null;
    }

    private void CoverForPrompt(bool covered, bool reveal = false)
    {
        _promptCovered = covered;
        _shell.HoverZone.Visibility = covered ? Visibility.Hidden : Visibility.Visible;
        UpdateResizeGrips();
        if (covered) { HideHoverFrame(); return; }
        if (!_compactFaded) return;
        _compactFaded = false;
        double from = _shell.CompactHost.Opacity;
        _shell.CompactHost.BeginAnimation(OpacityProperty, null); _shell.CompactHost.Opacity = 1;
        if (reveal && Soft.For(Settings) && !Expanded)
            _shell.CompactHost.BeginAnimation(OpacityProperty, new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(220))
                { EasingFunction = Soft.Out, FillBehavior = FillBehavior.Stop });
    }

    private void FadeForPrompt(Action done)
    {
        if (Expanded || !Soft.For(Settings) || _shell.CompactHost.Visibility != Visibility.Visible || RenderStyle == CompactStyle.Line)
        { done(); return; }
        _compactFaded = true;
        var fade = new DoubleAnimation(_shell.CompactHost.Opacity, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = Soft.InOut };
        fade.Completed += (_, _) => done();
        _shell.CompactHost.BeginAnimation(OpacityProperty, fade);
    }

    private void PromptLayoutChanged()
    {
        if (_promptVisual is not null) PromptGeometryChanged?.Invoke();
    }

    private sealed class PromptSurface(RegisteredPanelWindow panel) : IDesktopPromptSurface
    {
        private bool Current => ReferenceEquals(panel._promptSurface, this);
        public Window Owner => panel;
        public FrameworkElement SurfaceVisual => panel._shell.Surface;
        public DeckSettings Settings => panel.Settings;
        public DesktopPromptGeometry Geometry
        {
            get
            {
                var geometry = panel.Geometry(panel.Settings, panel.RenderStyle);
                return new(geometry.Frame, geometry.Shape, geometry.Bounds, geometry.Dpi, PanelScales.Factor(panel.Settings),
                    panel.Expanded, panel._suppressed || !panel.IsVisible || !Current, panel._settingsPreview) { ProfileId = panel.Profile.ToString() };
            }
        }
        public Rect? CompactBounds(string contributionId)
        {
            if (panel.Expanded || panel.RenderStyle == CompactStyle.Line || !panel._viewElements.TryGetValue(contributionId, out var view)
                || view.ActualWidth <= 0 || view.ActualHeight <= 0 || PresentationSource.FromVisual(view) is null) return null;
            var geometry = Geometry;
            Rect found=Rect.Empty;
            foreach(var hit in panel.CompactNoticeHitElements(view))
            {
                if(!hit.IsVisible || hit.ActualWidth<=0 || hit.ActualHeight<=0 || PresentationSource.FromVisual(hit) is null)continue;
                var a=hit.PointToScreen(new Point());
                var b=hit.PointToScreen(new Point(hit.ActualWidth,hit.ActualHeight));
                var screen=new DipRect((Math.Min(a.X,b.X)-geometry.MonitorPixels.Left)/geometry.Dpi,
                    (Math.Min(a.Y,b.Y)-geometry.MonitorPixels.Top)/geometry.Dpi,
                    Math.Abs(b.X-a.X)/geometry.Dpi,Math.Abs(b.Y-a.Y)/geometry.Dpi);
                var frame=geometry.Frame.FromScreen(screen);
                var box=new Rect(frame.X,frame.Y,frame.Width,frame.Height);
                var shape=geometry.Shape.Surface;
                if(!geometry.Frame.Across)box=new Rect(box.X,shape.Y,box.Width,shape.Height);
                found.Union(box);
            }
            var surface=geometry.Shape.Surface;
            found.Intersect(new Rect(surface.X,surface.Y,surface.Width,surface.Height));
            return found.IsEmpty || found.Width<1 || found.Height<1 ? null : found;
        }

        public void FadeCompact(Action done) { if (Current) panel.FadeForPrompt(() => { if (Current) done(); }); }
        public void SetCovered(bool covered, bool reveal = false) { if (Current) panel.CoverForPrompt(covered, reveal); }
        public void SetLeaseHeld(bool held) { if (Current) panel.HoldPromptLease(held); }
        public void ExtendLease(TimeSpan minimumRemaining) { if (Current) panel.ExtendPromptLease(minimumRemaining); }
        public void OpenPage(string contributionId, string? itemId, bool keyboard)
        {
            if (!Current) return;
            panel.CoverForPrompt(false);
            if (!panel.Entries(BrimDeck.PluginContracts.ContributionKind.Page).Any(entry => entry.Contribution.Id == contributionId)) return;
            if (keyboard) { panel.OpenFromHotkey(contributionId); panel.TakeHotkeyKeyboard(); }
            else panel.SelectPage(contributionId);
            if (itemId is not null)
                panel.Dispatcher.InvokeAsync(() => Find(panel._shell.PageHost)?.BringIntoView(), DispatcherPriority.Loaded);
            FrameworkElement? Find(DependencyObject root)
            {
                if (root is FrameworkElement element && System.Windows.Automation.AutomationProperties.GetAutomationId(element) == itemId) return element;
                int count = root is Visual ? VisualTreeHelper.GetChildrenCount(root) : 0;
                for (int i=0;i<count;i++) if (Find(VisualTreeHelper.GetChild(root,i)) is { } found) return found;
                return null;
            }
        }
        public event Action? GeometryChanged { add => panel.PromptGeometryChanged += value; remove => panel.PromptGeometryChanged -= value; }
        public event Action? Closed { add => panel.PromptPanelClosed += value; remove => panel.PromptPanelClosed -= value; }
    }
}
