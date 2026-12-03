using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// Host-only adaptation of dev6b1be MainWindow.Resize: the same grips, resistance and
// damped spring, with registered page IDs replacing built-in page presenters.
internal sealed partial class RegisteredPanelWindow
{
    private ResizeGripLayer _grips = null!;
    private ResizeEdges _resizeEdge, _hoverEdge, _keyEdges;
    private bool _resizeCompact, _resizeChanged, _resizeSettling, _springHooked, _resizeByKey, _disposingResize;
    private Point _resizeStart;
    private (double Width, double Height) _resizeFrom;
    private Spring _springWidth, _springHeight;
    private CompactStyle _resizeStyle;
    private string? _resizePage;
    private Guid? _resizeProfile;
    private TimeSpan _springTime;
    private DeckSettings? _resizeDraft;
    private long? _resizeLeftAt;
    private long _resizeLingerUntil;
    private ScreenEdge? _gripFrameEdge;
    private const double HintReach = 44, GripSlack = 36;
    private const int GripHold = 1500, ResizeLinger = 1200;
    private bool DraggingResize => _resizeEdge != ResizeEdges.None;
    private bool ResizeHolding => DraggingResize || _resizeSettling;
    private bool PanelResizable => Expanded && IsLoaded && IsVisible && !_settingsPreview;
    private bool CompactResizable => !Expanded && IsLoaded && IsVisible && !_interaction.PeekActive && !_settingsPreview && !_promptCovered;
    private double ResizeScale => PanelScales.Factor(Settings);
    private bool ResizePassThrough => Settings.ClickThrough || _app.HoldPassThrough ||
        Settings.Behavior(_screenContext, _windowsHost.App.Name, _windowsHost.App.Path, _windowsHost.BackgroundKind) == WindowBehavior.PassThrough;

    private void InitializeResize()
    {
        _grips = new ResizeGripLayer();
        _shell.Stage.Children.Add(_grips);
        _grips.MouseMove += ResizeGripMove;
        _grips.MouseLeftButtonDown += ResizeGripDown;
        _grips.MouseLeftButtonUp += ResizeGripUp;
        _grips.LostMouseCapture += ResizeLostCapture;
        _grips.MouseLeave += ResizeGripLeave;
        _shell.Surface.SizeChanged += ResizeSurfaceChanged;
    }

    private void DisposeResize()
    {
        _disposingResize = true;
        StopResizeSpring();
        _resizeEdge = ResizeEdges.None; _resizeSettling = false;
        if (_grips == null) return;
        _grips.MouseMove -= ResizeGripMove;
        _grips.MouseLeftButtonDown -= ResizeGripDown;
        _grips.MouseLeftButtonUp -= ResizeGripUp;
        _grips.LostMouseCapture -= ResizeLostCapture;
        _grips.MouseLeave -= ResizeGripLeave;
        _shell.Surface.SizeChanged -= ResizeSurfaceChanged;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _shell.Stage.Children.Remove(_grips);
        _resizeDraft = null;
    }

    private DipRect ResizeIslandBox()
    {
        var surface = _shell.Surface;
        if (PresentationSource.FromVisual(surface) == null || surface.ActualWidth <= 0) return default;
        var origin = surface.TranslatePoint(new Point(), _shell.Stage);
        return new(origin.X, origin.Y, surface.ActualWidth, surface.ActualHeight);
    }

    private void UpdateResizeGrips()
    {
        if (_grips == null || _disposingResize) return;
        if (MovingShell) { ShowShellMoveGrips(); return; }
        bool panelTakesPointer = !ResizePassThrough || Settings.ClickThroughPanel && !_app.HoldPassThrough;
        var form = PanelResizable && panelTakesPointer ? ResizeGripLayer.Form.Panel
            : CompactResizable && !ResizePassThrough && Settings.GripDoubleClick != GripDoubleClick.Off || ResizeHolding && _resizeCompact
                ? ResizeGripLayer.Form.Compact : ResizeGripLayer.Form.None;
        if (ResizeHolding && !_resizeCompact) form = ResizeGripLayer.Form.Panel;
        var frame = Geometry(Settings, RenderStyle).Frame;
        if (_gripFrameEdge != frame.Edge)
        {
            _gripFrameEdge = frame.Edge;
            var upright = frame.Upright;
            _grips.Upright = new MatrixTransform(upright.M11, upright.M12, upright.M21, upright.M22, 0, 0);
        }
        var surface = _shell.Surface;
        _grips.Show(form, ResizeIslandBox(), ResizeHeaderHeight, surface.CornerRadius.BottomLeft, RenderStyle == CompactStyle.Line);
        if (form == ResizeGripLayer.Form.None && !DraggingResize) SetResizeHoverEdge(ResizeEdges.None);
    }

    private ResizeEdges TrackResize(Point cursorPixels)
    {
        if (ResizeOvertaken()) return ResizeEdges.None;
        UpdateResizeGrips();
        if (_grips.Shape == ResizeGripLayer.Form.None || PresentationSource.FromVisual(_shell.Stage) == null) return ResizeEdges.None;
        var point = _shell.Stage.PointFromScreen(cursorPixels);
        var edge = _grips.EdgeAt(point);
        if (_grips.Shape == ResizeGripLayer.Form.Compact) { _grips.Arm(edge); return edge; }
        var r = _grips.Rect;
        double near = 0;
        if (point.Y >= r.Y + ResizeHeaderHeight && point.X >= r.X - ResizeGrips.PanelOuter && point.X <= r.Right + ResizeGrips.PanelOuter && point.Y <= r.Bottom + ResizeGrips.PanelOuter)
        {
            double distance = Math.Max(0, Math.Min(Math.Min(point.X - r.X, r.Right - point.X), r.Bottom - point.Y) - ResizeGrips.PanelInner);
            near = 1 - Math.Clamp(distance / HintReach, 0, 1);
        }
        _grips.Near(near);
        if (!_grips.IsMouseOver) SetResizeHoverEdge(edge);
        return edge;
    }

    private bool PointerNearResize(Point cursorPixels)
    {
        if (!PanelResizable || PresentationSource.FromVisual(_shell.Stage) == null) { _resizeLeftAt = null; return false; }
        var area = ResizeGrips.PanelArea(ResizeIslandBox());
        var point = _shell.Stage.PointFromScreen(cursorPixels);
        long now = Environment.TickCount64;
        if (point.X >= area.X && point.X <= area.Right && point.Y >= area.Y && point.Y <= area.Bottom)
        { _resizeLeftAt = null; _resizeLingerUntil = 0; return false; }
        _resizeLeftAt ??= now;
        if (now < _resizeLingerUntil) return true;
        return point.X >= area.X - GripSlack && point.X <= area.Right + GripSlack && point.Y >= area.Y + ResizeHeaderHeight && point.Y <= area.Bottom + GripSlack
            && now - _resizeLeftAt.Value < GripHold;
    }

    private void SetResizeHoverEdge(ResizeEdges edge)
    {
        if (_hoverEdge == edge) return;
        _hoverEdge = edge;
        double fx = edge.HasFlag(ResizeEdges.Left) ? -1 : edge.HasFlag(ResizeEdges.Right) ? 1 : 0;
        double fy = edge.HasFlag(ResizeEdges.Bottom) ? 1 : 0;
        var (x, y) = Geometry(Settings, RenderStyle).Frame.ToScreen(fx, fy);
        _grips.Cursor = edge == ResizeEdges.None ? null : x == 0 ? Cursors.SizeNS : y == 0 ? Cursors.SizeWE : x * y > 0 ? Cursors.SizeNWSE : Cursors.SizeNESW;
        if (!ResizeHolding) _grips.Light(edge, false, "");
    }

    private void ResizeGripMove(object sender, MouseEventArgs e)
    {
        if (!DraggingResize) { if (!_resizeSettling) SetResizeHoverEdge(_grips.EdgeAt(e.GetPosition(_grips))); return; }
        e.Handled = true;
        if (ResizeOvertaken()) return;
        var cursor = WindowsHost.Cursor();
        var geometry = Geometry(Settings, RenderStyle);
        var (dx, dy) = geometry.Frame.FromScreen((cursor.X - _resizeStart.X) / geometry.Dpi, (cursor.Y - _resizeStart.Y) / geometry.Dpi);
        if (!_resizeCompact) { dx /= ResizeScale; dy /= ResizeScale; }
        bool across = !_resizeCompact && geometry.Frame.Across;
        double along = (across ? _resizeFrom.Height : _resizeFrom.Width) + (_resizeEdge.HasFlag(ResizeEdges.Right) ? 2 * dx : _resizeEdge.HasFlag(ResizeEdges.Left) ? -2 * dx : 0);
        double away = (across ? _resizeFrom.Width : _resizeFrom.Height) + (_resizeEdge.HasFlag(ResizeEdges.Bottom) ? dy : 0);
        double width = across ? away : along;
        if (_resizeCompact)
        {
            var (min, max) = ResizeCompactWidthRange(_resizeStyle);
            _springWidth.Target = Spring.Resist(width, min, max);
        }
        else
        {
            double height = across ? along : away;
            var limits = ResizePageLimits();
            _springWidth.Target = Spring.Resist(width, limits.MinWidth, limits.MaxWidth);
            _springHeight.Target = Spring.Resist(height, limits.MinHeight, limits.MaxHeight);
        }
        StartResizeSpring();
    }

    private void ResizeGripDown(object sender, MouseButtonEventArgs e)
    {
        var edge = _grips.EdgeAt(e.GetPosition(_grips));
        if (edge == ResizeEdges.None) return;
        e.Handled = true;
        _interaction.CancelCompactPress();
        bool compact = _grips.Shape == ResizeGripLayer.Form.Compact;
        if (compact && SecondResizeGripPress(e) && !_resizeSettling) { ResizeGripDoubleClicked(); return; }
        BeginShellResize(compact);
        _resizeSettling = false; _resizeByKey = false;
        _resizeEdge = edge; _resizeStart = WindowsHost.Cursor();
        SetResizeHoverEdge(edge);
        _grips.Light(edge, true, ResizeSizeLabel(_resizeFrom.Width, _resizeFrom.Height));
        _grips.CaptureMouse();
    }
    private void ResizeGripUp(object sender, MouseButtonEventArgs e) { if (DraggingResize) { e.Handled = true; EndShellResize(); } }
    private void ResizeLostCapture(object sender, MouseEventArgs e) { if (DraggingResize) EndShellResize(); }
    private void ResizeGripLeave(object sender, MouseEventArgs e) { if (!DraggingResize) SetResizeHoverEdge(ResizeEdges.None); }
    private void ResizeSurfaceChanged(object sender, SizeChangedEventArgs e) => UpdateResizeGrips();

    private long _gripPressAt = long.MinValue;
    private Point _gripPressPoint;
    private bool SecondResizeGripPress(MouseButtonEventArgs e)
    {
        long now = Environment.TickCount64; var point = WindowsHost.Cursor();
        bool second = e.ClickCount >= 2 || now >= _gripPressAt && _gripPressAt != long.MinValue && now - _gripPressAt <= ResizeDoubleClickTime()
            && Math.Abs(point.X - _gripPressPoint.X) <= ResizeSystemMetrics(36) / 2d && Math.Abs(point.Y - _gripPressPoint.Y) <= ResizeSystemMetrics(37) / 2d;
        _gripPressAt = second ? long.MinValue : now; _gripPressPoint = point;
        return second;
    }
    [System.Runtime.InteropServices.DllImport("user32", EntryPoint = "GetDoubleClickTime")] private static extern uint ResizeDoubleClickTime();
    [System.Runtime.InteropServices.DllImport("user32", EntryPoint = "GetSystemMetrics")] private static extern int ResizeSystemMetrics(int index);

    private void ResizeGripDoubleClicked()
    {
        if (Settings.GripDoubleClick == GripDoubleClick.Move) { BeginShellMove(); return; }
        var next = Settings.Copy();
        if (RenderStyle == CompactStyle.Line) next.LineLength = CollapsedLimits.LineLengthDefault;
        else if (next.CompactAutoWidth(RenderStyle))
        {
            next.SetCompactWidth(RenderStyle, Geometry(Settings, RenderStyle).Shape.Surface.Width / ResizeScale);
            next.SetCompactAutoWidth(RenderStyle, false);
        }
        else next.SetCompactAutoWidth(RenderStyle, true);
        _app.UpdateSettingsFor(_profile, next);
    }

    private (double MinWidth, double MaxWidth, double MinHeight, double MaxHeight) ResizePageLimits()
    {
        var (_, work, dpi) = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
        return (DeckPages.MinWidth, DeckPages.MaxWidthOn(work.Width / dpi, ResizeScale), DeckPages.MinHeight, DeckPages.MaxHeight);
    }

    private (double Min, double Max) ResizeCompactWidthRange(CompactStyle style)
    {
        var geometry = Geometry(Settings, style);
        var frame = geometry.Frame;
        var (bounds, work, dpi) = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
        var area = new DipRect((work.Left - bounds.Left) / dpi, (work.Top - bounds.Top) / dpi, work.Width / dpi, work.Height / dpi);
        var (min, max) = CollapsedGeometry.WidthRange(style, frame.Monitor, frame.FromScreen(area), ResizeScale);
        double required = CollapsedGeometry.SurfaceWidth(style, geometry.Shape.Surface.Height, CompactRequiredContentWidth, ResizeScale);
        return (Math.Min(max, Math.Max(min, required)), max);
    }

    private bool BeginShellResize(bool compact)
    {
        bool settling = _resizeSettling && _resizeCompact == compact && (compact ? RenderStyle == _resizeStyle : _page == _resizePage);
        if (_resizeSettling && !settling) { StopResizeSpring(); FinishShellResize(); }
        if (settling) _resizeFrom = (_springWidth.Target, _springHeight.Target);
        else
        {
            _resizeFrom = compact ? (Geometry(Settings, RenderStyle).Shape.Surface.Width, 0)
                : (_pageSize.Width / ResizeScale, Math.Max(DeckPages.MinHeight, _pageSize.Height / ResizeScale));
            _springWidth = new Spring(_resizeFrom.Width); _springHeight = new Spring(_resizeFrom.Height);
            _resizeChanged = false;
        }
        _resizeCompact = compact; _resizeStyle = RenderStyle; _resizePage = _page; _resizeProfile = _profile ?? _app.Settings.CurrentProfile;
        _resizeDraft ??= Settings.Copy();
        _shell.Surface.SettledClip = false;
        return settling;
    }

    private string ResizeSizeLabel(double width, double height) => _resizeCompact ? $"{width:0}" : $"{width:0} × {height:0}";
    private void StartResizeSpring()
    {
        if (_springHooked) return;
        _springHooked = true; _springTime = TimeSpan.Zero;
        CompositionTarget.Rendering += ResizeSpringFrame;
    }
    private void StopResizeSpring()
    {
        if (!_springHooked) return;
        _springHooked = false; CompositionTarget.Rendering -= ResizeSpringFrame;
    }
    private void ResizeSpringFrame(object? sender, EventArgs e)
    {
        if (ResizeOvertaken()) return;
        var time = e is RenderingEventArgs args ? args.RenderingTime : TimeSpan.Zero;
        if (_springTime != TimeSpan.Zero && time == _springTime) return;
        double dt = _springTime == TimeSpan.Zero ? 1 / 120d : (time - _springTime).TotalSeconds;
        _springTime = time;
        bool moving = _springWidth.Step(dt);
        if (!_resizeCompact) moving |= _springHeight.Step(dt);
        ApplyShellResize(Math.Round(_springWidth.Value), Math.Round(_springHeight.Value));
        if (moving) return;
        StopResizeSpring();
        if (_resizeSettling) FinishShellResize();
    }

    private bool ResizeOvertaken()
    {
        if (!ResizeHolding || _resizeCompact != Expanded && (_resizeCompact ? RenderStyle == _resizeStyle : _page == _resizePage) && (_profile ?? _app.Settings.CurrentProfile) == _resizeProfile && IsVisible) return false;
        StopResizeSpring(); _resizeEdge = ResizeEdges.None; _resizeSettling = true;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        FinishShellResize(); return true;
    }

    private void ApplyShellResize(double width, double height)
    {
        if (_resizeDraft == null) return;
        if (_resizeCompact)
        {
            var (min, max) = ResizeCompactWidthRange(_resizeStyle);
            width = Math.Clamp(width, min, max);
            if (width == Geometry(Settings, _resizeStyle).Shape.Surface.Width && !_resizeDraft.CompactAutoWidth(_resizeStyle)) return;
            _resizeDraft.SetCompactWidth(_resizeStyle, width / ResizeScale);
            _resizeDraft.SetCompactAutoWidth(_resizeStyle, false);
        }
        else
        {
            if (_resizePage == null) return;
            var limits = ResizePageLimits();
            width = Math.Clamp(width, limits.MinWidth, limits.MaxWidth); height = Math.Clamp(height, limits.MinHeight, limits.MaxHeight);
            var layout = RegistrationViews.Layout(_resizeDraft, _resizePage, create: true)!;
            if ((double?)layout["width"] == width && (double?)layout["height"] == height) return;
            layout["width"] = width; layout["height"] = height;
        }
        _resizeChanged = true;
        RequestShellLayout(instant: true);
        _grips.Light(_resizeEdge != ResizeEdges.None ? _resizeEdge : _resizeByKey ? _keyEdges : _hoverEdge, true, ResizeSizeLabel(width, height));
    }

    internal void ResizeWithKeyboard(KeyboardResize.Direction direction)
    {
        bool compact = !Expanded;
        var frame = Geometry(Settings, RenderStyle).Frame;
        bool horizontal = KeyboardResize.Horizontal(direction) != (compact && frame.Across);
        if (DraggingResize || (compact ? !CompactResizable || !horizontal : !PanelResizable)) return;
        bool settling = _resizeSettling && _resizeCompact == compact && (compact ? RenderStyle == _resizeStyle : _page == _resizePage);
        var limits = ResizePageLimits();
        var (min, max) = !horizontal ? (limits.MinHeight, limits.MaxHeight) : compact ? ResizeCompactWidthRange(RenderStyle) : (limits.MinWidth, limits.MaxWidth);
        double current = settling ? horizontal ? _springWidth.Target : _springHeight.Target
            : Math.Clamp(compact ? Geometry(Settings, RenderStyle).Shape.Surface.Width : horizontal ? _pageSize.Width / ResizeScale : _pageSize.Height / ResizeScale, min, max);
        double next = KeyboardResize.Next(current, direction, min, max);
        if (next == current) return;
        if (!BeginShellResize(compact)) { _resizeByKey = true; _keyEdges = ResizeEdges.None; }
        _resizeSettling = true;
        _keyEdges |= horizontal ? ResizeEdges.Left | ResizeEdges.Right : ResizeEdges.Bottom;
        if (horizontal) _springWidth.Target = next; else _springHeight.Target = next;
        StartResizeSpring();
    }

    private void EndShellResize()
    {
        var edge = _resizeEdge;
        _resizeEdge = ResizeEdges.None; _resizeSettling = true;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _grips.Light(edge, true, "");
        if (!_springHooked) FinishShellResize();
    }
    private void FinishShellResize()
    {
        bool compact = _resizeCompact, byKey = _resizeByKey, changed = _resizeChanged;
        var completed = _resizeDraft; var profile = _resizeProfile;
        _resizeSettling = _resizeCompact = _resizeByKey = _resizeChanged = false;
        _keyEdges = ResizeEdges.None; _resizeDraft = null;
        if (_disposingResize) return;
        if (changed && completed != null) _app.UpdateSettingsFor(profile, completed);
        else RequestShellLayout(instant: true);
        RefreshContributions();
        _hoverEdge = ResizeEdges.None;
        UpdateResizeGrips();
        SetResizeHoverEdge(TrackResize(WindowsHost.Cursor()));
        _grips.Light(_hoverEdge, false, "");
        // An overtaking close or page switch wins; finishing never opens a panel.
        if (compact || !Expanded || byKey || _page != _resizePage || PresentationSource.FromVisual(_shell.Stage) == null) return;
        var point = _shell.Stage.PointFromScreen(WindowsHost.Cursor());
        var area = ResizeGrips.PanelArea(ResizeIslandBox());
        bool inside = point.X >= area.X && point.X <= area.Right && point.Y >= area.Y && point.Y <= area.Bottom;
        if (!inside) _resizeLingerUntil = Environment.TickCount64 + ResizeLinger;
    }
}
