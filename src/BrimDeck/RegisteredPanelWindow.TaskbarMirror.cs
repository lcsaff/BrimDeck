using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private TaskbarMirror? _taskbarMirror;
    private void InitializeTaskbarMirror()
    {
        _taskbarMirror = new TaskbarMirror(ScreenArea, MirrorReach,
            () => IsVisible && (Settings.AlwaysOnTop || Behavior == WindowBehavior.Line) && !_suppressed
                && !MovingShell && _shell.HoverZone.Opacity > 0,
            _windowsHost.CheckOrder, () => _interop.Handle, _windowsHost.TopmostCover, MirrorHit, MirrorPointer);
        _windowsHost.CanMirror = () => _taskbarMirror.Available;
        _windowsHost.OrderChecked += _taskbarMirror.Check;
        _windowsHost.ForegroundSwitched += _taskbarMirror.Follow;
        LayoutUpdated += (_, _) => _taskbarMirror.Track();
        Closed += (_, _) => _taskbarMirror.Dispose();
    }

    private Rect? MirrorReach()
    {
        if (ScreenArea() is not { } strip) return null;
        double room = 24 * Geometry(Settings, RenderStyle).Dpi;
        var pointer = WindowsHost.Cursor();
        bool wide = ResizeHolding || TrackResize(pointer) != ResizeEdges.None
            || MovingShell && Rect.Inflate(strip, 2 * room, 2 * room).Contains(pointer);
        return wide ? Rect.Inflate(strip, room, room) : strip;
    }

    private UIElement? MirrorRoot(IntPtr window)
    {
        if (window == _interop.Handle) return PresentationSource.FromVisual(_shell.Stage) is null ? null : _shell.Stage;
        return HwndSource.FromHwnd(window)?.RootVisual as UIElement;
    }
    // Whether that window draws at a place on screen, in physical pixels; where it does not, the mouse passes the mirror.
    private bool MirrorHit(IntPtr window, Point screen) => MirrorRoot(window) is { } root && root.InputHitTest(root.PointFromScreen(screen)) is not null;

    // The vertical wheel is only noted: a swipe that also scrolls is a scroll (HorizontalSwipe). The horizontal wheel (a touchpad's
    // two-finger sideways swipe) runs the music page's or the file shelf's swipe; true when one took it.
    // A press, a release or a wheel turn over the taskbar mirror, at a place on screen in physical pixels. It is raised as WPF's
    // own mouse events on the element at that place (or on the element that holds the mouse, as during a drag), so the island
    // opens on a click as it does itself and the open panel's part over the taskbar takes clicks and the wheel. A raised press
    // does not give a button the capture it takes on a real one (the mirror keeps it, so that the release comes back), so a
    // button the press did not leave pressed is clicked through its automation peer on the release.
    private ButtonBase? _mirrorPressed;
    private bool MirrorPointer(IntPtr window, uint message, Point screen, int delta)
    {
        if (MirrorRoot(window) is not { } root) return false;
        var target = Mouse.Captured as UIElement is { } held && PresentationSource.FromVisual(held) == PresentationSource.FromVisual(root) ? held
            : root.InputHitTest(root.PointFromScreen(screen)) as UIElement;
        if (target is null) return false;
        int time = Environment.TickCount;
        // The wheel over a lens never reaches the panel's window (its hook), so it is passed on from here as it would be there.
        bool own = window == _interop.Handle;
        if (message is 0x020E) return own && DispatchNativeWheel(delta, horizontal: true, screen); // WM_MOUSEHWHEEL
        if (message is 0x020A) // WM_MOUSEWHEEL
        {
            if (own) DispatchNativeWheel(delta, horizontal: false, screen);
            var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, time, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
            target.RaiseEvent(preview);
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, time, delta) { RoutedEvent = Mouse.MouseWheelEvent, Handled = preview.Handled });
            return true;
        }
        bool press = message is 0x0201 or 0x0204 or 0x0207;
        if (!press && message is not (0x0202 or 0x0205 or 0x0208)) return false;
        var button = message is 0x0201 or 0x0202 ? MouseButton.Left : message is 0x0204 or 0x0205 ? MouseButton.Right : MouseButton.Middle;
        ButtonBase? owner = null;
        for (DependencyObject? at = target; at is not null && !ReferenceEquals(at, root); at = VisualTreeHelper.GetParent(at))
            if (at is ButtonBase found) { owner = found; break; }
        if (press && button == MouseButton.Left) _mirrorPressed = owner;
        bool pressed = owner?.IsPressed == true;
        var first = new MouseButtonEventArgs(Mouse.PrimaryDevice, time, button) { RoutedEvent = press ? Mouse.PreviewMouseDownEvent : Mouse.PreviewMouseUpEvent };
        target.RaiseEvent(first);
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, time, button) { RoutedEvent = press ? Mouse.MouseDownEvent : Mouse.MouseUpEvent, Handled = first.Handled });
        // A press or release held back (one that only closed a menu, MenuDismissal) clicks no button.
        if (press && button == MouseButton.Left && first.Handled) _mirrorPressed = null;
        if (!press && button == MouseButton.Left)
        {
            if (!first.Handled && owner is not null && ReferenceEquals(owner, _mirrorPressed) && !pressed && owner.IsEnabled && UIElementAutomationPeer.CreatePeerForElement(owner) is { } peer)
            {
                if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
                else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
            }
            _mirrorPressed = null;
        }
        return true;
    }

}
