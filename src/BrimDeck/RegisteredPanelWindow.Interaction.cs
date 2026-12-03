using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private readonly WindowDrags _windowDrags = new();
    private PointerPressObserver? _outsidePress;
    private EscapeDismissal? _escape;
    private bool _outsidePending, _transientlyShown, _passingAround;
    private string? _requestedPage;
    private long _pageSwitchUntil;
    private PanelInteractionOptions InteractionOptions => new(Settings.ClickToExpand, PeekStyle is not null,
        Settings.OpenDelay, Environment.TickCount64 < _resizeLingerUntil ? 0 : Settings.CloseDelay);

    private void InitializeInteraction()
    {
        _pointerTimer.Interval = TimeSpan.FromMilliseconds(40);
        _pointerTimer.Tick += (_, _) => PollPointer();
        _shell.HoverZone.MouseLeftButtonDown += (_, _) =>
        {
            if (!Expanded && !ResizeHolding && !MovingShell) _interaction.PressCompact();
        };
        _shell.HoverZone.MouseLeftButtonUp += (_, args) =>
        {
            if (Expanded) return;
            RequestHoveredPage();
            var actions = _interaction.ReleaseCompact(Environment.TickCount64, PointerSample(WindowsHost.Cursor()), InteractionOptions);
            ApplyInteraction(actions);
            if (actions != PanelInteractionAction.None) args.Handled = true;
            else _requestedPage = null;
        };
        // Peek is read-only, including controls supplied by a plugin. Consume the
        // press first, but commit expansion only on its matching release, as dev does.
        _shell.HoverZone.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (!_interaction.PeekActive || Expanded) return;
            _peekClick = true;
            _interaction.PressCompact();
            Mouse.Capture(_surface, CaptureMode.SubTree);
            args.Handled = true;
        };
        _shell.HoverZone.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (!_peekClick) return;
            RequestHoveredPage();
            ApplyInteraction(_interaction.ReleaseCompact(Environment.TickCount64, PointerSample(WindowsHost.Cursor()), InteractionOptions));
            _peekClick = false;
            if (_surface.IsMouseCaptureWithin) Mouse.Capture(null);
            args.Handled = true;
        };
        _surface.LostMouseCapture += (_, _) => { _peekClick = false; _interaction.CancelCompactPress(); };
        PreviewMouseLeftButtonDown += (_, args) =>
        {
            ActivePageInteraction?.PressedAt(args.OriginalSource);
            if(ActivePageInteraction?.ManagesKeyboard==true)return;
            for (var element = args.OriginalSource as DependencyObject; element is not null;)
            {
                if (element is TextBoxBase or PasswordBox)
                {if(!IsActive || !((Control)element).IsKeyboardFocusWithin)BeginPageTyping((Control)element);break;}
                element = element is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            }
        };
        PreviewMouseLeftButtonUp += (_, _) => ActivePageInteraction?.Released();
        SourceInitialized += (_, _) =>
        {
            _escape = new EscapeDismissal(this, DismissByEscape);
            UpdateEscapePolicy();
        };
        Deactivated += (_, _) =>
        {
            if (!_outsidePending) return;
            _outsidePending = false;
            ApplyInteraction(_interaction.OutsidePress(PointerSample(WindowsHost.Cursor())), immediateClose: true);
        };
    }

    private void DisposeInteraction()
    {
        _outsidePress?.Dispose(); _outsidePress = null;
        _escape?.Dispose(); _escape = null;
        _windowDrags.Dispose();
    }

    internal void NotifyPageInteractionChanged()
        =>Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,PollPointer);

    private void PollPointer()
    {
        if (_app.Exiting || _suppressed || !IsVisible || !IsLoaded || PresentationSource.FromVisual(_shell.Stage) is null)
        {TrackDropHelper(default,false);return;}
        var cursor = WindowsHost.Cursor();
        TrackDropHelper(cursor,!_settingsPreview&&!ResizeHolding&&!MovingShell);
        if (_promptCovered && !Expanded) { HideHoverFrame(); return; }
        if (_settingsPreview)
        {
            HideHoverFrame();
            if (!_settingsPreviewExpanded && PointerSample(cursor).InsideCompact) _app.EndSettingsPanelPreview();
            return;
        }
        if (MovingShell)
        {
            HideHoverFrame();
            _passingAround = false; RefreshClickThrough();
            TrackShellMove(cursor);
            return;
        }
        var sample = PointerSample(cursor);
        UpdateCompactPointer(sample.InsideCompact || sample.InsideOpen);
        UpdatePointerInterval(cursor, sample.IgnorePointer);
        if (TrackHoverFrame(cursor, !sample.IgnorePointer && !Expanded && RenderStyle != CompactStyle.Line
            && !_interaction.PeekActive && !sample.ResizeHold && !sample.WindowDrag))
            _pointerTimer.Interval = TimeSpan.FromMilliseconds(16);
        bool pass = !Expanded && !sample.InsideCompact && !sample.OnPeekBridge && !ResizeHolding
            && TrackResize(cursor) == ResizeEdges.None && Mouse.Captured is null;
        if (_passingAround != pass) { _passingAround = pass; RefreshClickThrough(); }
        var actions = _interaction.Sample(Environment.TickCount64, sample, InteractionOptions);
        if (actions.HasFlag(PanelInteractionAction.OpenPanel)) RequestHoveredPage();
        ApplyInteraction(actions);
        bool watch = Expanded && !sample.InsideOpen && !sample.InsideCompact;
        if (watch) _outsidePress ??= new PointerPressObserver(Dispatcher, OutsidePressed);
        else { _outsidePress?.Dispose(); _outsidePress = null; }
        if (sample.InsideCompact || sample.InsideOpen) DisplayPower.InputSeen();
    }

    private void UpdatePointerInterval(Point cursor, bool ignored)
    {
        double far = MemoryPlan.For(_app.Settings.MemoryMode).PointerFarMilliseconds;
        double wait = far;
        if (!ignored)
        {
            var geometry = Geometry(Settings, RestStyle);
            var native = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
            var work = new DipRect((native.Work.Left - native.Bounds.Left) / geometry.Dpi,
                (native.Work.Top - native.Bounds.Top) / geometry.Dpi, native.Work.Width / geometry.Dpi, native.Work.Height / geometry.Dpi);
            var zone = CollapsedHover.Zone(RestStyle, geometry.Shape.Surface,
                RestStyle == CompactStyle.Capsule && geometry.Frame.Edge != ScreenEdge.Top ? 0 : geometry.Frame.FromScreen(work).Y);
            var screen = geometry.Frame.ToScreen(zone);
            double left = native.Bounds.Left + screen.X * geometry.Dpi, top = native.Bounds.Top + screen.Y * geometry.Dpi;
            double right = left + screen.Width * geometry.Dpi, bottom = top + screen.Height * geometry.Dpi;
            double dx = Math.Max(0, Math.Max(left - cursor.X, cursor.X - right));
            double dy = Math.Max(0, Math.Max(top - cursor.Y, cursor.Y - bottom));
            wait = Expanded || _interaction.PeekActive || ResizeHolding ? 40
                : Math.Clamp(Math.Floor(Math.Sqrt(dx * dx + dy * dy) / 10 / 20) * 20, 40, far);
        }
        var interval = TimeSpan.FromMilliseconds(wait);
        if (_pointerTimer.Interval != interval) _pointerTimer.Interval = interval;
    }

    private PanelPointerSample PointerSample(Point cursor)
    {
        if (!IsLoaded || PresentationSource.FromVisual(_shell.Stage) is null) return new(IgnorePointer: true);
        var geometry = Geometry(Settings, RestStyle);
        var native = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
        var work = new DipRect((native.Work.Left - native.Bounds.Left) / geometry.Dpi,
            (native.Work.Top - native.Bounds.Top) / geometry.Dpi, native.Work.Width / geometry.Dpi, native.Work.Height / geometry.Dpi);
        var inFrame = geometry.Frame.FromScreen(new DipRect((cursor.X - geometry.Bounds.Left) / geometry.Dpi,
            (cursor.Y - geometry.Bounds.Top) / geometry.Dpi, 0, 0));
        var zone = CollapsedHover.Zone(RestStyle, geometry.Shape.Surface,
            RestStyle == CompactStyle.Capsule && geometry.Frame.Edge != ScreenEdge.Top ? 0 : geometry.Frame.FromScreen(work).Y);
        bool insideCompact = Contains(zone, new Point(inFrame.X, inFrame.Y));
        var onStage = _shell.Stage.PointFromScreen(cursor);
        var box = ResizeIslandBox();
        bool insideOpen = Expanded && Contains(ResizeGrips.PanelArea(box), onStage);
        bool bridge = _interaction.PeekActive && PointerOnPeek();
        bool ignored = Behavior == WindowBehavior.PassThrough || _app.HoldPassThrough
            || Settings.ClickThrough && (!Expanded || !Settings.ClickThroughPanel);
        bool covered = !Topmost && (insideCompact || insideOpen || bridge) && WindowsHost.CoveredAt(this, cursor);
        bool popup = Environment.TickCount64 < _pageSwitchUntil || HasOpenPopup(_surface)
            || ActivePageInteraction?.Holds(IsActive) == true
            || Application.Current.Windows.OfType<Window>().Any(window => window.Owner == this && window.IsVisible && window != this);
        return new(InsideCompact: insideCompact, InsideOpen: insideOpen, OnPeekBridge: bridge,
            ResizeHold: ResizeHolding || TrackResize(cursor) != ResizeEdges.None,
            PopupHold: popup, WindowDrag: _windowDrags.Active, Covered: covered, IgnorePointer: ignored,
            ExitGrace: Expanded && PointerNearResize(cursor));
    }

    private void ApplyInteraction(PanelInteractionAction actions, bool immediateClose = false)
    {
        if (actions == PanelInteractionAction.None) return;
        bool opening=actions.HasFlag(PanelInteractionAction.OpenPanel);
        bool fromCompact=opening && !_interaction.HotkeyPinned && _requestedPage is not null
            && PresentationSource.FromVisual(_shell.Stage) is not null
            && HoveredCompactPart(_shell.Stage.PointFromScreen(WindowsHost.Cursor()))?.Page==_requestedPage;
        if (opening)
        {
            CancelShellMove();
            _app.CollapseOtherRegisteredPanels(this);
            _page = _requestedPage ?? OpeningPage(); _requestedPage = null;
            _expansionPointer = Settings.ExpandAtPointer ? WindowsHost.Cursor() : null;
            Expanded = true;
            if (_page is not null && !_transientPageSelection) _app.RememberShellPage(Profile, _page);
        }
        if (actions.HasFlag(PanelInteractionAction.ClosePanel))
        {
            if(!_keyboard.Holding&&IsKeyboardFocusWithin)EndPageTyping();
            ActivePageInteraction?.Closed();
            Expanded = false; _pageSwitchUntil = 0;
            _typingPrevious=IntPtr.Zero;
            _keyboard.Release(true); _expansionPointer = null;
            _outsidePress?.Dispose(); _outsidePress = null;
            _app.RequestTrim();
        }
        _app.UpdateCollectionLatency();
        RefreshContributions();
        if(opening)ActivePageInteraction?.Opened(fromCompact);
        if (!Expanded && _transientlyShown && _app.UserHidden)
        {
            _transientlyShown = false; SetSuppressed(true);
        }
    }

    internal void OpenFromHotkey(string? page = null)
    {
        if (Behavior == WindowBehavior.Hide || _suppressed && !_app.UserHidden) return;
        if (!IsVisible && _app.UserHidden) { _transientlyShown = true; SetSuppressed(false); }
        if (page is not null && Expanded) { SelectPage(page); return; }
        _requestedPage = page;
        ApplyInteraction(_interaction.Open(PanelOpenSource.Hotkey));
    }

    private void RequestHoveredPage()
    {
        if (Settings.DefaultPage != DefaultDeckPage.Hover || PresentationSource.FromVisual(_shell.Stage) is null) return;
        _requestedPage = HoveredCompactPart(_shell.Stage.PointFromScreen(WindowsHost.Cursor()))?.Page;
    }

    private void OutsidePressed(Point point)
    {
        if (!Expanded || _app.Exiting) return;
        var sample = PointerSample(point);
        if (sample.InsideOpen || sample.InsideCompact || sample.OnPeekBridge || WindowsHost.OwnWindowAt(point)) return;
        if (IsActive) { _outsidePending = true; return; }
        ApplyInteraction(_interaction.OutsidePress(sample), immediateClose: true);
    }

    private void PrimeShellReentry() => _interaction.Sample(Environment.TickCount64,
        PointerSample(WindowsHost.Cursor()) with { WindowDrag = true }, InteractionOptions);
    private void UpdateEscapePolicy() => _escape?.SetEnabled(Expanded && (!Settings.ClickThrough || Settings.ClickThroughKeyboard));
    private IDesktopPageInteraction? ActivePageInteraction => Expanded && _page is not null
        && _viewElements.TryGetValue(_page, out var view) ? view as IDesktopPageInteraction : null;
    private void DismissByEscape()
    {
        if (ActivePageInteraction?.Escape() != true) SetExpanded(false);
    }
    private static bool Contains(DipRect rectangle, Point point) => point.X >= rectangle.X && point.X <= rectangle.Right
        && point.Y >= rectangle.Y && point.Y <= rectangle.Bottom;

    private static bool HasOpenPopup(DependencyObject node)
    {
        if (node is ComboBox { IsDropDownOpen: true } || node is Popup { IsOpen: true }
            || node is FrameworkElement { ContextMenu.IsOpen: true }) return true;
        int count = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
        for (int i = 0; i < count; i++) if (HasOpenPopup(VisualTreeHelper.GetChild(node, i))) return true;
        return false;
    }
}
