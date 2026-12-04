using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

// The desktop panel renders the contributions registered by the active packages.
internal sealed partial class RegisteredPanelWindow : Window
{
    private readonly App _app;
    private DisplayInfo _display;
    private readonly string _windowId = Guid.NewGuid().ToString("N");
    private readonly IslandBorder _surface;
    private readonly RegisteredPanelShell _shell;
    private readonly PanelInteraction _interaction = new();
    private readonly PanelLook _look;
    private readonly PanelKeyboard _keyboard;
    private readonly WindowsHost _windowsHost;
    private readonly System.Windows.Interop.WindowInteropHelper _interop;
    private readonly Dictionary<string, Guid> _visible = new(StringComparer.Ordinal);
    private Dictionary<string, JsonNode?> _visibleState = [];
    private Dictionary<string, FrameworkElement> _viewElements = [];
    private ScreenContext _screenContext;
    private WindowBehavior? _appliedBehavior;
    private int _wheelVolumeRest;
    private Guid? _profile;
    private string? _page;
    private readonly StackPanel _prompt = new() { Visibility = Visibility.Collapsed, MaxWidth = 420 };
    private string? _promptKey;
    private object? _promptOwner;
    private int _promptPriority;
    private readonly Button _update = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(2) };
    private readonly System.Windows.Threading.DispatcherTimer _dismiss = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly System.Windows.Threading.DispatcherTimer _pointerTimer = new();
    private bool _peekClick;
    private Point? _expansionPointer;
    internal bool Expanded { get; private set; }
    internal IReadOnlyList<string> VisiblePageIds => Entries(ContributionKind.Page).Select(entry => entry.Contribution.Id).ToArray();
    internal string? SelectedPageId => Expanded ? _page : null;
    internal IntPtr Monitor => _display.Handle;
    internal Guid ProfileId => Profile;

    public RegisteredPanelWindow(App app, DisplayInfo display, Guid? profile)
    {
        _app = app; _display = display; _profile = profile;
        _shell = new RegisteredPanelShell(this);
        _surface = _shell.Surface;
        _displayedProfile = Profile;
        _keyboard = new PanelKeyboard(this, () => Settings.WindowCapture);
        _interop = new System.Windows.Interop.WindowInteropHelper(this);
        _windowsHost = new WindowsHost(() => Monitor, () => _interop.Handle, ScreenArea,
            () => Settings.ForceTopmost, () => Settings.BackgroundWindows, () => Topmost,
            OccupiedArea,
            () => Settings.WindowCapture && Expanded && _surface.IsMouseOver)
        {
            CanMirror = () => false
        };
        _windowsHost.ContextChanged += context =>
        {
            _screenContext = context;
            ApplyScreenBehavior();
        };
        _windowsHost.AppChanged += _ => ApplyScreenBehavior();
        TextClarity.SetClearType(_surface, true);
        _look = new PanelLook(Resources);
        Title = "BrimDeck"; ShowInTaskbar = false; ShowActivated = false;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Manual;
        Content = _shell.Stage;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/ToolbarResources.xaml", UriKind.Relative) });
        SourceInitialized += (_, _) => WindowsHost.ConfigureOverlay(this, Settings.WindowCapture);
        Loaded += (_, _) => { _screenContext = _windowsHost.DetectNow(); ApplyScreenBehavior(); RequestShellLayout(true); _pointerTimer.Start(); PollPointer(); };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(Refresh);
        Deactivated += (_, _) => _keyboard.Release(false);
        Closed += (_, _) =>
        {
            foreach(var view in _retainedViews.Values.Select(c=>c.View).OfType<ExternalPluginWebView>())view.Dispose();
            PromptPanelClosed?.Invoke();
            DisposePromptVisual(true);
            _windowsHost.Dispose();
            _keyboard.Release(true);
            _pointerTimer.Stop();
            DisposeShellMove();
            DisposeResize();
            DisposeInteraction();
            _dismiss.Stop();
            _app.Plugins?.RemoveWindow(_windowId);
        };
        _dismiss.Tick += (_, _) => HidePrompt(null);
        InitializeInteraction();
        InitializeResize();
        InitializeShellMove();
        InitializeTaskbarMirror();
        InitializeNativeWheel();
        InitializeToolbarMenus();
        InitializeDropRouting();
        InitializeDropHelper();
        MenuDismissal.Attach(this);
        _update.Click += (_, _) => _app.OpenUpdateSettings();
        var menu = new ContextMenu();
        var settings = new MenuItem { Header = Loc.T("设置", "Settings") };
        settings.Click += (_, _) => app.OpenSettings();
        menu.Items.Add(settings);
        var manage = new MenuItem { Header = Loc.T("管理插件", "Manage plugins") };
        manage.Click += (_, _) => app.ShowPluginManager();
        menu.Items.Add(manage);
        var exit = new MenuItem { Header = Loc.T("退出", "Exit") }; exit.Click += (_, _) => app.ExitApplication();
        menu.Items.Add(exit); ContextMenu = menu;
        ContextMenuOpening += (_, args) =>
        {
            if (!Expanded || !Settings.RightClickSettings || !ReferenceEquals(args.Source, this)) return;
            args.Handled = true;
            _app.OpenSettings();
        };
        MouseRightButtonUp += (_, args) =>
        {
            if (MovingShell) { CancelShellMove(); args.Handled = true; return; }
            if (!Expanded || !Settings.RightClickSettings) return;
            _app.OpenSettings(); args.Handled = true;
        };
        menu.Closed += (_, _) => { if (!_surface.IsMouseOver) ScheduleHover(open: false); };
        MouseWheel += PanelWheel;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { DismissByEscape(); e.Handled = true; } };
    }

    private DeckSettings? _resolvedSettings;
    internal DeckSettings Settings => _resizeDraft ?? (_resolvedSettings ??= ResolvePanelSettings());
    private Guid Profile => _profile ?? _app.Settings.CurrentProfile;
    private WindowBehavior Behavior => Settings.Behavior(_screenContext, _windowsHost.App.Name, _windowsHost.App.Path, _windowsHost.BackgroundKind);
    private CompactStyle RestStyle => _settingsPreviewStyle ?? (Behavior == WindowBehavior.Line ? CompactStyle.Line : Settings.Style);
    private CompactStyle? PeekStyle => _settingsPreview || RestStyle != CompactStyle.Line ? null : Settings.LineOpens switch
    {
        IndicatorOpens.Capsule => CompactStyle.Capsule,
        IndicatorOpens.Notch => CompactStyle.Notch,
        _ => null
    };
    internal CompactStyle RenderStyle => _interaction.PeekActive && PeekStyle is { } style ? style : RestStyle;

    internal void OpenCollapsed()
    {
        if (Expanded) return;
        _interaction.PressCompact();
        var pointer = PointerSample(WindowsHost.Cursor()) with { InsideCompact = true, OnPeekBridge = _interaction.PeekActive };
        // This is an explicit host command, not the physical mouse-up handler.
        ApplyInteraction(_interaction.ReleaseCompact(Environment.TickCount64, pointer, InteractionOptions with { ClickToExpand = true }));
    }

    private Rect? ScreenArea()
    {
        if (!IsVisible || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0 || PresentationSource.FromVisual(_surface) is null) return null;
        return new Rect(_surface.PointToScreen(new Point()), _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight)));
    }

    private void ApplyScreenBehavior()
    {
        var behavior = Behavior;
        if (_appliedBehavior == behavior) return;
        _appliedBehavior = behavior;
        if (Expanded && behavior is WindowBehavior.Line or WindowBehavior.Hide && ContextMenu?.IsOpen != true)
            SetExpanded(false);
        SetSuppressed(_externallySuppressed);
        if (IsVisible) RefreshContributions();
    }

    private Rect? OccupiedArea()
    {
        var settings = Settings;
        if (settings.Occupied == WindowBehavior.Normal) return null;
        var (frame, shape, bounds, dpi) = Geometry(settings, settings.Style);
        var screen = frame.ToScreen(shape.Surface);
        return new Rect(bounds.Left + screen.X * dpi, bounds.Top + screen.Y * dpi, screen.Width * dpi, screen.Height * dpi);
    }

    private void PanelWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Expanded || ContextMenu?.IsOpen == true || Settings.MouseWheel == MouseWheelAction.None) return;
        if (Settings.MouseWheel == MouseWheelAction.Volume)
        {
            if (Math.Sign(e.Delta) != Math.Sign(_wheelVolumeRest)) _wheelVolumeRest = 0;
            _wheelVolumeRest += e.Delta;
            int steps = _wheelVolumeRest / Mouse.MouseWheelDeltaForOneLine;
            _wheelVolumeRest %= Mouse.MouseWheelDeltaForOneLine;
            if (steps != 0) VolumeKeys.Press(steps > 0, Math.Abs(steps));
            e.Handled = true;
            return;
        }
        var pages = Entries(ContributionKind.Page);
        var active = pages.FindIndex(item => item.Contribution.Id == SelectedPageId);
        int next = active + (e.Delta > 0 ? -1 : 1);
        if (active < 0 || next < 0 || next >= pages.Count) return;
        SelectPage(pages[next].Contribution.Id);
        e.Handled = true;
    }

    private Guid? _displayedProfile;
    internal void Configure(DisplayInfo display, Guid? id)
    {
        _display = display;
        _profile = id;
        _resolvedSettings = null;
        if (_displayedProfile != Profile) _page = OpeningPage();
        _displayedProfile = Profile;
        Refresh();
    }

    private bool _suppressed, _externallySuppressed;
    internal void SetSuppressed(bool suppressed)
    {
        _externallySuppressed = suppressed;
        _suppressed = !_settingsPreview && (suppressed || Behavior == WindowBehavior.Hide);
        if (_suppressed)
        {
            ActivePageInteraction?.Closed();
            CancelShellMove();
            _pointerTimer.Stop();
            if (IsVisible) Hide();
            Expanded = false;
            _interaction.Reset();
            UpdateEscapePolicy();
            _expansionPointer = null;
            _app.Plugins?.RemoveWindow(_windowId);
            _visible.Clear(); _visibleState.Clear();
            _viewElements.Clear();
            ClearShellViews();
            HidePrompt(null);
            _app.UpdateCollectionLatency();
        }
        else if (!IsVisible) { Show(); Refresh(); _pointerTimer.Start(); }
    }

    private string? OpeningPage()
    {
        var settings = Settings;
        var choice = (string?)settings.ContributionLayout[nameof(settings.DefaultPage)];
        if (choice == "hover") return _page ?? (string?)settings.ContributionLayout[nameof(settings.LastPage)];
        if (choice is not (null or "last")) return choice;
        return (string?)settings.ContributionLayout[nameof(settings.LastPage)];
    }

    internal void SetExpanded(bool value) => ApplyInteraction(value
        ? _interaction.Open(PanelOpenSource.Programmatic) : _interaction.Close());

    private void ScheduleHover(bool open) { if (IsLoaded && IsVisible) PollPointer(); }

    internal void ShowPrompt(object owner, DesktopPrompt prompt, CancellationToken lifetime)
    {
        if (lifetime.IsCancellationRequested) return;
        if(_promptKey is not null && !Equals(_promptOwner,owner) && _promptPriority>prompt.Priority)return;
        _promptPriority=prompt.Priority;
        if (ShowVisualPrompt(owner, prompt, lifetime)) return;
        _promptOwner = owner;
        _promptKey = prompt.Key;
        bool Current() => !lifetime.IsCancellationRequested && Equals(_promptOwner, owner) && _promptKey == prompt.Key;
        _prompt.Children.Clear();
        _prompt.Children.Add(new TextBlock { Text = prompt.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(prompt.Body))
            _prompt.Children.Add(new TextBlock { Text = prompt.Body, TextWrapping = TextWrapping.Wrap });
        var buttons = new WrapPanel();
        foreach (var action in prompt.Actions)
        {
            var button = new Button { Content = action.Label, Margin = new Thickness(2) };
            button.Click += async (_, _) =>
            {
                if (!Current()) return;
                button.IsEnabled = false;
                try { await action.Invoke(); }
                catch (Exception error) when (error is not OutOfMemoryException) { _app.LogDesktopFailure(error); }
                finally { button.IsEnabled = Current(); }
            };
            buttons.Children.Add(button);
        }
        buttons.Children.Add(Button(Loc.T("关闭", "Dismiss"), () =>
        {
            if (!Current()) return;
            prompt.Dismiss?.Invoke();
            WithdrawPrompt(owner, prompt.Key);
        }));
        _prompt.Children.Add(buttons);
        _prompt.Visibility = Visibility.Visible;
        if (!Expanded && RenderStyle == CompactStyle.Line) Refresh();
        else RequestShellLayout();
        _dismiss.Stop();
        if (prompt.Duration is { } duration && duration > TimeSpan.Zero)
        {
            _dismiss.Interval = duration;
            _dismiss.Start();
        }
    }

    internal void WithdrawPrompt(object owner, string? key)
    {
        if (Equals(owner, _promptOwner)) HidePrompt(key);
    }

    internal void HidePrompt(string? instanceKey)
    {
        if (instanceKey is not null && _promptKey != instanceKey) return;
        bool hadPrompt = _promptKey is not null;
        DisposePromptVisual(false);
        _dismiss.Stop();
        _promptKey = null;
        _promptOwner = null; _promptPriority=0;
        _prompt.Visibility = Visibility.Collapsed;
        _prompt.Children.Clear();
        if (hadPrompt && !Expanded && RenderStyle == CompactStyle.Line) Refresh();
        else if (hadPrompt) RequestShellLayout();
    }

    internal void OpenPageAt(int index)
    {
        var pages = Entries(ContributionKind.Page);
        if (index < 0 || index >= pages.Count) return;
        string id = pages[index].Contribution.Id;
        _app.PageOpenTiming?.Invoke("selection");
        if (Expanded && _page == id) { SetExpanded(false); return; }
        OpenFromHotkey(id);
        TakeHotkeyKeyboard();
    }

    internal void TakeHotkeyKeyboard()
    {
        if (Expanded && (!Settings.ClickThrough || Settings.ClickThroughKeyboard) && _keyboard.Take()) MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    internal void OpenProviderPage<T>(string? itemId = null) where T : class
    {
        if (Entries(ContributionKind.Page).FirstOrDefault(item =>
            _app.Plugins?.GetProvider<T>(item.Contribution.Id, item.Activation) is not null) is not { } item) return;
        SelectPage(item.Contribution.Id);
        if (itemId is not null)
            Dispatcher.InvokeAsync(() => Find(_surface)?.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);

        FrameworkElement? Find(DependencyObject node)
        {
            if (node is FrameworkElement element && System.Windows.Automation.AutomationProperties.GetAutomationId(element) == itemId)
                return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Find(VisualTreeHelper.GetChild(node, i)) is { } match) return match;
            return null;
        }
    }

    private void SelectPage(string id)
    {
        if (Expanded)
        {
            if (_page != id) { ActivePageInteraction?.Flush(); KeepLeavingPage(); }
            _page = id;
            _pageSwitchUntil = Environment.TickCount64 + 1000;
            _app.RememberShellPage(Profile, id);
            RefreshContributions();
        }
        else
        {
            _requestedPage = id;
            ApplyInteraction(_interaction.Open(PanelOpenSource.Pointer));
        }
    }

    internal void OpenExternalPage(string id, string? focus, bool toggle = false)
    {
        // A child popup may have closed since the last fullscreen poll.
        _screenContext = _windowsHost.DetectNow();
        ApplyScreenBehavior();
        if (toggle && Expanded && _page == id) { SetExpanded(false); return; }
        OpenFromHotkey(id); TakeHotkeyKeyboard();
        if (focus is null) return;
        Dispatcher.InvokeAsync(() => Find(_surface)?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
        FrameworkElement? Find(DependencyObject node)
        {
            if (node is FrameworkElement element && System.Windows.Automation.AutomationProperties.GetAutomationId(element) == focus) return element;
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
                if (Find(VisualTreeHelper.GetChild(node, index)) is { } match) return match;
            return null;
        }
    }

    private List<RegisteredContribution> Entries(ContributionKind kind) => Entries(kind, out _);

    private List<RegisteredContribution> Entries(ContributionKind kind, out List<string> order)
    {
        var settings = Settings;
        var layoutKey = kind == ContributionKind.Page ? nameof(settings.PageOrder) :
            RenderStyle == CompactStyle.Capsule ? nameof(settings.CapsuleOrder) : nameof(settings.NotchOrder);
        var items = _app.Plugins!.Contributions.Where(item => item.Contribution.Kind == kind && Shown(item))
            .ToDictionary(item => item.Contribution.Id, StringComparer.Ordinal);
        order = RegistrationViews.Ordered([], items.Keys, settings.ContributionLayout[layoutKey]);
        return order.Where(items.ContainsKey).Select(id => items[id]).ToList();

        bool Shown(RegisteredContribution item) => RegistrationViews.Shown(_app, settings, Profile, item, RenderStyle);
    }

    internal DateTime? NextThemeChange => _look.NextDaylightChange(Settings);
    internal void RefreshClickThrough()
    {
        var settings = Settings;
        WindowsHost.SetMouseTransparent(this, !MovingShell && _passingAround || Behavior == WindowBehavior.PassThrough || _app.HoldPassThrough ||
            settings.ClickThrough && (!Expanded || !settings.ClickThroughPanel));
    }

    internal void RefreshUpdateBadge()
    {
        bool available = _app.Updates.NoticeVersion is not null || _app.Updates.UpdatedFrom is not null;
        _update.Content = Loc.T("更新", "Update");
        _update.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (_gearBadge is not null) _gearBadge.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
    }
    internal void RefreshTheme(bool reload, bool systemChanged)
    {
        if (_look.Use(Settings, reload, systemChanged)) Refresh();
    }

    internal void Refresh() => Render(preserveViews: false);
    internal void RefreshContributions() => Render(preserveViews: true);

    private void Render(bool preserveViews) => RenderShellContent(preserveViews);

    internal void RefreshPublishedViews()
    {
        if (_app.Plugins!.Contributions.Any(item => _visibleState.TryGetValue(item.Contribution.Id, out var state)
            && !JsonNode.DeepEquals(state, item.Contribution.State))) RefreshContributions();
    }

    internal void MoveFromKeyboard(int arrow)
    {
        if (Expanded || !IsVisible) return;
        var next = Settings.Copy();
        var (along, down) = KeyboardMove.Delta(arrow, next.Style, next.Dock(next.Style).Edge);
        switch (next.Style)
        {
            case CompactStyle.Capsule: next.CapsuleOffsetX += along; next.CapsuleTop += down; break;
            case CompactStyle.Line: next.LineOffsetX += along; break;
            default: next.NotchOffsetX += along; break;
        }
        _app.UpdateSettingsFor(_profile, next);
    }

    internal void ResizeFromKeyboard(KeyboardResize.Direction direction) => ResizeWithKeyboard(direction);

    private (EdgeFrame Frame, CollapsedShape Shape, Rect Bounds, double Dpi) Geometry(DeckSettings settings, CompactStyle style)
    {
        var (bounds, work, scale) = WindowsHost.MonitorScreen(_display.Handle) ?? WindowsHost.PrimaryScreen();
        bool fromLine = _interaction.PeekActive && PeekStyle == style;
        var dock = style == _moveStyle && _moveDockOverride is { } moved ? moved
            : ResolveShellDock(settings, fromLine ? CompactStyle.Line : style, bounds, work, scale);
        var area = new DipRect((work.Left - bounds.Left) / scale, (work.Top - bounds.Top) / scale, work.Width / scale, work.Height / scale);
        var frame = EdgeFrame.For(dock.Edge, bounds.Width / scale, bounds.Height / scale, area, dock.OverTaskbar);
        var shape = CollapsedGeometry.Resolve(settings, style, frame.Monitor, frame.FromScreen(area), scale,
            contentWanted: style != CompactStyle.Line && settings.CompactAutoWidth(style) ? _compactDesiredWidth : null,
            contentRequired: CompactRequiredContentWidth, panelScale: PanelScales.Factor(settings),
            column: frame.Across && style == CompactStyle.Notch ? _compactColumnWidth : null, lineOverTaskbar: dock.OverTaskbar);
        if (fromLine)
        {
            var line = CollapsedGeometry.Resolve(settings, CompactStyle.Line, frame.Monitor, frame.FromScreen(area), scale,
                panelScale: PanelScales.Factor(settings), lineOverTaskbar: dock.OverTaskbar).Surface;
            var surface = shape.Surface;
            if (style == CompactStyle.Capsule)
            {
                var size = frame.ToScreen(surface);
                var peek = IndicatorCapsule.Place(frame.ToScreen(line), dock.Edge, size.Width, size.Height, settings.CapsuleTop, area);
                surface = frame.FromScreen(peek);
            }
            else surface = surface with { X = IndicatorCapsule.Along(line.X + line.Width / 2, surface.Width, frame.Monitor.Width) };
            shape = shape with { Surface = surface };
        }
        return (frame, shape, bounds, scale);
    }

    private bool PointerOnPeek()
    {
        var (frame, line, bounds, scale) = Geometry(Settings, CompactStyle.Line);
        if (ScreenArea() is not { } current) return false;
        var shown = new DipRect((current.Left - bounds.Left) / scale, (current.Top - bounds.Top) / scale,
            current.Width / scale, current.Height / scale);
        var reach = IndicatorCapsule.Holds(IndicatorCapsule.LineReach(frame, line.Surface), shown);
        return Within(reach, bounds, scale);
    }

    private bool PointerOnLine()
    {
        var (frame, line, bounds, scale) = Geometry(Settings, CompactStyle.Line);
        return Within(IndicatorCapsule.LineReach(frame, line.Surface), bounds, scale);
    }

    private static bool Within(DipRect reach, Rect bounds, double scale)
    {
        var cursor = WindowsHost.Cursor();
        double x = (cursor.X - bounds.Left) / scale, y = (cursor.Y - bounds.Top) / scale;
        return x >= reach.X && x <= reach.Right && y >= reach.Y && y <= reach.Bottom;
    }

    private static Button Button(string title, Action invoke)
    {
        var button = new Button { Content = title, Margin = new Thickness(2), Padding = new Thickness(6, 2, 6, 2) };
        button.Click += (_, _) => invoke(); return button;
    }
}
