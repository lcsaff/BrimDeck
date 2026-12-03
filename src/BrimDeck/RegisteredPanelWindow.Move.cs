using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The collapsed surface lifts into the original monitor-sized overlay. The registered panel follows the
// tentative dock while hidden and persists the placement only after the drop settles.
internal sealed partial class RegisteredPanelWindow
{
    private bool _moveArmed, _movePressed, _moveDisposing;
    private CompactStyle _moveStyle;
    private Guid _moveProfile;
    private IntPtr _moveMonitorHandle;
    private Point _movePress;
    private long _moveAway;
    private int _moveGeneration;
    private MoveOverlay? _moveOverlay, _fadingMoveOverlay;
    private MoveStart? _moveStart;
    private PointerPressObserver? _movePresses;
    private EscapeDismissal? _moveEscape;
    private (double Width, double Height, double Shoulder, CornerRadius Corners, Geometry Outline)? _moveOutline;
    private (ScreenEdge Edge, bool OverTaskbar)? _moveDockOverride;
    private (Rect Bounds, double Scale) _moveMonitor;
    private const double MoveThreshold = 4, MoveSlack = 24;
    private const int MoveIdle = 3000;

    private bool MovingShell => _moveArmed;

    private void InitializeShellMove()
    {
        _grips.MouseLeftButtonDown += ShellMovePress;
        _grips.MouseMove += ShellMoveDrag;
        _grips.MouseLeftButtonUp += ShellMoveRelease;
        _grips.LostMouseCapture += ShellMoveLostCapture;
        PreviewMouseRightButtonUp += ShellMoveRightRelease;
        PreviewKeyDown += ShellMovePreviewKeyDown;
        IsVisibleChanged += ShellMoveVisibilityChanged;
    }

    private void DisposeShellMove()
    {
        _moveDisposing = true;
        _grips.MouseLeftButtonDown -= ShellMovePress;
        _grips.MouseMove -= ShellMoveDrag;
        _grips.MouseLeftButtonUp -= ShellMoveRelease;
        _grips.LostMouseCapture -= ShellMoveLostCapture;
        PreviewMouseRightButtonUp -= ShellMoveRightRelease;
        PreviewKeyDown -= ShellMovePreviewKeyDown;
        IsVisibleChanged -= ShellMoveVisibilityChanged;
        CancelShellMove();
        CloseFadingMoveOverlay();
    }

    private bool CanMoveShell => IsLoaded && IsVisible && !Expanded && !_suppressed && !_externallySuppressed &&
        !_app.Exiting && !ResizePassThrough && !ResizeHolding && !_interaction.PeekActive;

    private bool ShellMoveOvertaken => !CanMoveShell || _moveProfile != Profile || _moveStyle != RenderStyle || _moveMonitorHandle != Monitor;

    private void BeginShellMove()
    {
        if (_moveArmed || !CanMoveShell || !Enum.IsDefined(RenderStyle)) return;
        CloseFadingMoveOverlay();
        _moveArmed = true;
        _moveAway = 0;
        _moveStyle = RenderStyle;
        _moveProfile = Profile;
        _moveMonitorHandle = Monitor;
        int generation = ++_moveGeneration;
        _interaction.CancelCompactPress();
        SetResizeHoverEdge(ResizeEdges.None);
        _grips.Cursor = Cursors.SizeAll;
        _movePresses = new PointerPressObserver(Dispatcher, point =>
        {
            if (generation == _moveGeneration && _moveArmed && !_movePressed && _moveOverlay is null && !NearShellMoveSurface(point, 6))
                EndShellMoveMode();
        });
        _moveEscape = new EscapeDismissal(this, CancelShellMove);
        _moveEscape.SetEnabled(true);
        UpdateResizeGrips();
    }

    private void EndShellMoveMode(bool primeReentry = true)
    {
        if (!_moveArmed) return;
        _moveArmed = _movePressed = false;
        _moveAway = 0;
        _movePresses?.Dispose();
        _movePresses = null;
        _moveEscape?.Dispose();
        _moveEscape = null;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _grips.Cursor = null;
        if (_moveDisposing) return;
        if (primeReentry) PrimeShellReentry();
        UpdateResizeGrips();
    }

    private void CancelShellMove()
    {
        var overlay = _moveOverlay;
        bool movedDock = _moveDockOverride is not null;
        _moveOverlay = null;
        _moveStart = null;
        _moveDockOverride = null;
        overlay?.Close();
        EndShellMoveMode();
        if (_moveDisposing) return;
        if (movedDock && IsVisible && !_suppressed && !_externallySuppressed && !_app.Exiting) RequestShellLayout(true);
        if (overlay is not null) ShowShellAfterMove();
    }

    private void ShellMoveVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) return;
        CancelShellMove();
        CloseFadingMoveOverlay();
    }

    private void ShellMovePreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_moveArmed || e.Key != Key.Escape) return;
        e.Handled = true;
        CancelShellMove();
    }

    private void ShellMoveRightRelease(object sender, MouseButtonEventArgs e)
    {
        if (!_moveArmed) return;
        e.Handled = true;
        CancelShellMove();
    }

    private void ShowShellMoveGrips()
    {
        if (_moveOverlay is not null)
        {
            _grips.Show(ResizeGripLayer.Form.None, default, 0, 0, false);
            return;
        }
        var box = ResizeIslandBox();
        if (box.Width <= 0 || box.Height <= 0) return;
        var surface = _shell.Surface;
        var key = (box.Width, box.Height, surface.ShoulderRadius, surface.CornerRadius);
        if (_moveOutline is not { } cached || (cached.Width, cached.Height, cached.Shoulder, cached.Corners) != key)
        {
            var outline = IslandBorder.BuildOutline(box.Width, box.Height, surface.ShoulderRadius, surface.CornerRadius, 0);
            _moveOutline = (box.Width, box.Height, surface.ShoulderRadius, surface.CornerRadius, outline);
        }
        _grips.ShowMove(box, _moveOutline.Value.Outline, _moveStyle == CompactStyle.Notch, _moveStyle == CompactStyle.Line);
    }

    private void TrackShellMove(Point cursor)
    {
        if (!_moveArmed) return;
        if (ShellMoveOvertaken) { CancelShellMove(); return; }
        UpdateResizeGrips();
        if (_movePressed || NearShellMoveSurface(cursor, MoveSlack))
        {
            _moveAway = 0;
            return;
        }
        if (_moveAway == 0) _moveAway = Environment.TickCount64;
        else if (Environment.TickCount64 - _moveAway >= MoveIdle) CancelShellMove();
    }

    private bool NearShellMoveSurface(Point point, double slack)
    {
        var surface = _shell.Surface;
        if (PresentationSource.FromVisual(surface) is null || surface.ActualWidth <= 0 || surface.ActualHeight <= 0) return false;
        var box = new Rect(surface.PointToScreen(new Point()), surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight)));
        double pixels = slack * VisualTreeHelper.GetDpi(surface).DpiScaleX;
        box.Inflate(pixels, pixels);
        return box.Contains(point);
    }

    private void ShellMovePress(object sender, MouseButtonEventArgs e)
    {
        if (!_moveArmed || _movePressed || _moveOverlay is not null || !_grips.OverMove(e.GetPosition(_grips))) return;
        if (ShellMoveOvertaken) { CancelShellMove(); return; }
        e.Handled = true;
        _movePress = WindowsHost.Cursor();
        _movePressed = _grips.CaptureMouse();
    }

    private void ShellMoveDrag(object sender, MouseEventArgs e)
    {
        if (!_movePressed) return;
        e.Handled = true;
        var cursor = WindowsHost.Cursor();
        if (_moveOverlay is null)
        {
            if (Math.Abs(cursor.X - _movePress.X) < MoveThreshold && Math.Abs(cursor.Y - _movePress.Y) < MoveThreshold) return;
            if (ShellMoveOvertaken) { CancelShellMove(); return; }
            StartShellMoveOverlay();
        }
        _moveOverlay?.Pointer(ShellMoveOnMonitor(cursor));
    }

    private void ShellMoveRelease(object sender, MouseButtonEventArgs e)
    {
        if (!_movePressed) return;
        e.Handled = true;
        EndShellMovePress();
    }

    private void ShellMoveLostCapture(object sender, MouseEventArgs e) => EndShellMovePress();

    private void EndShellMovePress()
    {
        if (!_movePressed) return;
        _movePressed = false;
        if (_grips.IsMouseCaptured) _grips.ReleaseMouseCapture();
        _moveOverlay?.Release();
    }

    private Point ShellMoveOnMonitor(Point screen)
    {
        var (bounds, scale) = _moveMonitor;
        return new((screen.X - bounds.Left) / scale, (screen.Y - bounds.Top) / scale);
    }

    private void StartShellMoveOverlay()
    {
        var geometry = Geometry(Settings, _moveStyle);
        var (bounds, work, scale) = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        _moveMonitor = (bounds, scale);
        var screenWork = new DipRect((work.Left - bounds.Left) / scale, (work.Top - bounds.Top) / scale, work.Width / scale, work.Height / scale);
        var frame = geometry.Frame;
        var collapsed = geometry.Shape;
        var surface = collapsed.Surface;
        bool line = _moveStyle == CompactStyle.Line;
        double otherDepth = line ? surface.Height : CollapsedGeometry.SurfaceHeight(CompactStyle.Notch,
            Settings.NotchHeight, frame.Monitor, frame.FromScreen(screenWork), PanelScales.Factor(Settings));
        var start = new MoveStart(_moveStyle, bounds.Width / scale, bounds.Height / scale, screenWork, frame.ToScreen(surface), frame.Edge,
            Settings.Dock(_moveStyle).OverTaskbar, line ? Settings.LineAnchor : Settings.NotchAnchor, surface.Width, surface.Height,
            otherDepth, collapsed.Shoulder, collapsed.BottomRadius, line ? surface.Y : 0, ShellMoveOnMonitor(_movePress));
        var overlay = new MoveOverlay(bounds, scale, start);
        PanelLook.Set(overlay, _look);
        _moveStart = start;
        _moveOverlay = overlay;
        overlay.Settled += placement => FinishShellMove(overlay, placement);
        overlay.DockChanged += (edge, overTaskbar) =>
        {
            if (!ReferenceEquals(_moveOverlay, overlay)) return;
            _moveDockOverride = (edge, overTaskbar);
            RequestShellLayout(true);
            ReportShellMoveShape();
        };
        overlay.ContentRendered += (_, _) =>
        {
            if (!ReferenceEquals(_moveOverlay, overlay)) return;
            var zone = _shell.HoverZone;
            zone.BeginAnimation(OpacityProperty, null);
            zone.Opacity = 0;
            UpdateResizeGrips();
        };
        overlay.Show();
    }

    private void ReportShellMoveShape()
    {
        if (_moveOverlay is not { } overlay || _moveDockOverride is not { } dock) return;
        var geometry = Geometry(Settings, _moveStyle);
        if (geometry.Frame.Edge == dock.Edge && geometry.Shape.Style == _moveStyle)
            overlay.Shape(dock.Edge, dock.OverTaskbar, geometry.Shape.Surface.Width, geometry.Shape.Surface.Height);
    }

    private void FinishShellMove(MoveOverlay overlay, MovePlacement place)
    {
        if (!ReferenceEquals(_moveOverlay, overlay) || _moveStart is not { } start) return;
        if (ShellMoveOvertaken) { CancelShellMove(); return; }
        _moveOverlay = null;
        _moveStart = null;
        _moveDockOverride = null;
        var moved = Settings.Copy();
        switch (start.Style)
        {
            case CompactStyle.Capsule:
                (moved.CapsuleOffsetX, moved.CapsuleTop) = CollapsedMove.CapsulePlace(place.X, place.Y, start.Surface.Width, start.Work);
                break;
            case CompactStyle.Line:
                moved.LineEdge = place.Edge;
                moved.LineOffsetX = place.Offset;
                if (place.Anchor is { } lineAnchor) moved.LineAnchor = lineAnchor;
                break;
            case CompactStyle.Notch:
                moved.NotchEdge = place.Edge;
                moved.NotchOffsetX = place.Offset;
                if (place.Anchor is { } notchAnchor) moved.NotchAnchor = notchAnchor;
                break;
        }
        EndShellMoveMode(primeReentry: false);
        _fadingMoveOverlay = overlay;
        overlay.Closed += (_, _) => { if (ReferenceEquals(_fadingMoveOverlay, overlay)) _fadingMoveOverlay = null; };
        _app.UpdateSettingsFor(_profile, moved);
        if (!ReferenceEquals(_fadingMoveOverlay, overlay)) return;
        RequestShellLayout(true);
        if (IsVisible && !_suppressed && !_externallySuppressed)
        {
            ShowShellAfterMove();
            PrimeShellReentry();
        }
        overlay.FadeOut(Soft.For(Settings));
    }

    private void ShowShellAfterMove()
    {
        var zone = _shell.HoverZone;
        zone.BeginAnimation(OpacityProperty, null);
        zone.Opacity = 1;
    }

    private void CloseFadingMoveOverlay()
    {
        var overlay = _fadingMoveOverlay;
        _fadingMoveOverlay = null;
        if (overlay is null) return;
        overlay.BeginAnimation(OpacityProperty, null);
        overlay.Close();
    }
}
