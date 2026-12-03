using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The layered HWND keeps room for the largest page. Only the island and its shape tracks move.
// The panel host supplies views already built at their displayed size.
internal sealed class RegisteredPanelShell
{
    private readonly Window _window;
    private readonly Grid _islandContent = new() { Name = "IslandContent" };
    internal Grid IslandContent => _islandContent;
    private readonly Border _hoverExtension = new()
    {
        Name = "HoverExtension", Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
        Height = 0, VerticalAlignment = VerticalAlignment.Top
    };
    private readonly Grid _shadowHost = new()
    {
        Name = "ShadowHost", HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top, Opacity = 0, IsHitTestVisible = false
    };
    private readonly Grid _shadow = new()
    {
        Name = "IslandShadow", HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false
    };
    private readonly Rectangle _shadowBounds = new() { Fill = Brushes.Transparent, Margin = new Thickness(-20) };
    private readonly IslandBorder _shadowCaster = new() { Inset = 1 };
    private readonly DropShadowEffect _shadowEffect = new() { Direction = 270 };
    private readonly BitmapCache _shadowCache = new() { EnableClearType = false, SnapsToDevicePixels = true };
    private readonly SolidColorBrush _surfaceBrush = new(Colors.Black);
    private readonly DispatcherTimer _shadowSettle;
    private readonly DispatcherTimer _clipSettle;
    private readonly MoveTurn _turn = new();
    private readonly record struct Track(double Start, double End);
    private record struct Target(bool Expanded, CompactStyle Style, double Left, double Gap, double Width, double Height, CornerRadius Radius, double Shoulder);
    private Target? _target;
    private EdgeFrame? _drawnFrame;
    private Rect? _drawnWindow;
    private double _windowOffset;
    private double _themeDpi;
    private int _themeGeneration = -1;
    private EventHandler? _edgeFrame;
    private Action? _pendingEdge;

    internal Grid Stage { get; } = new() { Name = "Stage", UseLayoutRounding = true };
    internal Grid HoverZone { get; } = new()
    {
        Name = "HoverZone", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
    };
    internal IslandBorder Surface { get; } = new()
    {
        Name = "Island", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Width = 238, Height = 32, CornerRadius = new CornerRadius(0, 0, 12, 12),
        ShoulderRadius = 16, MaterialOpacity = 1, TopRimOpacity = 0, ClipToBounds = true
    };
    internal Grid CompactHost { get; } = new()
    {
        Name = "Compact", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    internal Grid ExpandedHost { get; } = new()
    {
        Name = "ExpandedContent", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
        Opacity = 0, Visibility = Visibility.Hidden, IsHitTestVisible = false
    };
    internal Grid SurfaceBackdropHost { get; } = new() { Name="SurfaceBackdrop", IsHitTestVisible=false, ClipToBounds=true };
    internal Grid PageHost { get; } = new() { Name = "PageHost" };
    internal Grid ToolbarHost { get; } = new() { Name = "ToolbarHost" };
    internal Grid LeavingHost { get; } = new() { Name = "LeavingContent", IsHitTestVisible = false };
    internal Grid IndicatorHost { get; } = new()
    {
        Name = "IndicatorContent", ClipToBounds = true, IsHitTestVisible = false, Visibility = Visibility.Hidden
    };

    private readonly Grid _contentCanvas = new() { Name = "ContentCanvas", HorizontalAlignment = HorizontalAlignment.Center };
    private readonly RowDefinition _toolbarRow = new();

    internal RegisteredPanelShell(Window window)
    {
        _window = window;
        Surface.Background = _surfaceBrush;
        Surface.Child = _islandContent;
        TextClarity.SetClearType(_islandContent, true);
        Stage.Children.Add(HoverZone);
        HoverZone.Children.Add(_shadowHost);
        HoverZone.Children.Add(_hoverExtension);
        HoverZone.Children.Add(Surface);

        _islandContent.Children.Add(SurfaceBackdropHost);
        _islandContent.Children.Add(IndicatorHost);
        _islandContent.Children.Add(CompactHost);
        _islandContent.Children.Add(ExpandedHost);
        _contentCanvas.RowDefinitions.Add(_toolbarRow);
        _contentCanvas.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(PageHost, 1);
        Grid.SetRowSpan(LeavingHost, 2);
        _contentCanvas.Children.Add(PageHost);
        _contentCanvas.Children.Add(LeavingHost);
        ExpandedHost.Children.Add(_contentCanvas);
        ToolbarHost.VerticalAlignment = VerticalAlignment.Top;
        ExpandedHost.Children.Add(ToolbarHost);

        // As in the original XAML, the cache is outside the effect and inside the opacity fade.
        _shadowHost.Children.Add(_shadowBounds);
        _shadowHost.Children.Add(_shadow);
        _shadow.Children.Add(_shadowCaster);
        _shadow.Effect = _shadowEffect;
        Bind(_shadow, FrameworkElement.WidthProperty, nameof(Surface.ActualWidth));
        Bind(_shadow, FrameworkElement.HeightProperty, nameof(Surface.ActualHeight));
        Bind(_shadow, FrameworkElement.MarginProperty, nameof(Surface.Margin));
        Bind(_shadowCaster, Border.CornerRadiusProperty, nameof(Surface.CornerRadius));
        Bind(_shadowCaster, IslandBorder.ShoulderRadiusProperty, nameof(Surface.ShoulderRadius));
        _shadowCaster.Background = _surfaceBrush;

        _shadowSettle = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(250) };
        _shadowSettle.Tick += (_, _) =>
        {
            _shadowSettle.Stop();
            if (_shadowHost.Opacity > 0) _shadowHost.CacheMode = _shadowCache;
        };
        _clipSettle = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher);
        _clipSettle.Tick += (_, _) =>
        {
            _clipSettle.Stop();
            if (_target is { Expanded: false }) Surface.SettledClip = true;
        };

        _shadow.SizeChanged += (_, _) => ShadowChanging();
        _shadowHost.SizeChanged += (_, _) => ShadowChanging();
        _surfaceBrush.Changed += (_, _) => ShadowChanging();
        var corners = DependencyPropertyDescriptor.FromProperty(Border.CornerRadiusProperty, typeof(IslandBorder));
        var shoulders = DependencyPropertyDescriptor.FromProperty(IslandBorder.ShoulderRadiusProperty, typeof(IslandBorder));
        var opacity = DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(Grid));
        void ShapeChanged(object? sender, EventArgs args) => ShadowChanging();
        void OpacityChanged(object? sender, EventArgs args)
        {
            if (_shadowHost.Opacity <= 0) _shadowHost.CacheMode = null;
            else if (_shadowHost.CacheMode is null && !_shadowSettle.IsEnabled) _shadowHost.CacheMode = _shadowCache;
        }
        corners.AddValueChanged(Surface, ShapeChanged);
        shoulders.AddValueChanged(Surface, ShapeChanged);
        opacity.AddValueChanged(_shadowHost, OpacityChanged);
        window.Closed += (_, _) =>
        {
            corners.RemoveValueChanged(Surface, ShapeChanged);
            shoulders.RemoveValueChanged(Surface, ShapeChanged);
            opacity.RemoveValueChanged(_shadowHost, OpacityChanged);
            _shadowSettle.Stop();
            _clipSettle.Stop();
            if (_edgeFrame is not null) CompositionTarget.Rendering -= _edgeFrame;
            _pendingEdge = null;
        };

        void Bind(FrameworkElement element, DependencyProperty property, string path) =>
            BindingOperations.SetBinding(element, property, new Binding(path) { Source = Surface });
    }

    internal void Apply(DeckSettings settings, EdgeFrame frame, CollapsedShape shape, Rect monitorPixels,
        DipRect workInFrame, double dpi, Size pageSize, Size maxPageSize, bool expanded, Point? pointerPixels,
        PanelLook look, bool instant = false, bool keyboard = false, PanelHeader? sharedHeader = null,
        double? pageHeaderHeight = null)
    {
        dpi = double.IsFinite(dpi) && dpi > 0 ? dpi : 1;
        if (_pendingEdge is not null)
        {
            _pendingEdge = ApplyAfterClearing;
            return;
        }
        bool movedEdge = _drawnFrame is { } previous && (previous.Edge != frame.Edge || previous.Line != frame.Line);
        if (movedEdge && _window.IsVisible && PresentationSource.FromVisual(_window) is not null && HoverZone.Opacity > 0)
        {
            // Windows presents the last image when a layered HWND moves. Clear it before changing the edge.
            SetImmediate(HoverZone, UIElement.OpacityProperty, 0d);
            _pendingEdge = ApplyAfterClearing;
            int frames = 0;
            _edgeFrame = (_, _) =>
            {
                if (++frames < 3) return;
                CompositionTarget.Rendering -= _edgeFrame;
                _edgeFrame = null;
                var pending = _pendingEdge;
                _pendingEdge = null;
                pending?.Invoke();
            };
            CompositionTarget.Rendering += _edgeFrame;
            return;
        }
        ApplyCore(settings, frame, shape, monitorPixels, workInFrame, dpi, pageSize, maxPageSize, expanded, pointerPixels,
            look, instant, keyboard, sharedHeader, pageHeaderHeight);
        return;

        void ApplyAfterClearing()
        {
            ApplyCore(settings, frame, shape, monitorPixels, workInFrame, dpi, pageSize, maxPageSize, expanded, pointerPixels,
                look, true, keyboard, sharedHeader, pageHeaderHeight);
            SetImmediate(HoverZone, UIElement.OpacityProperty, 1d);
            if (_window.IsVisible && Soft.For(settings) && settings.AnimationDuration > 0)
                HoverZone.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Math.Max(120, settings.AnimationDuration * .6)))
                    { EasingFunction = Soft.Out, FillBehavior = FillBehavior.Stop });
        }
    }

    private void ApplyCore(DeckSettings settings, EdgeFrame frame, CollapsedShape shape, Rect monitorPixels,
        DipRect work, double dpi, Size pageSize, Size maxPageSize, bool expanded, Point? pointerPixels,
        PanelLook look, bool instant, bool keyboard, PanelHeader? sharedHeader, double? pageHeaderHeight)
    {
        ApplyFrame(frame);
        bool appearanceChanged = ApplyTheme(settings, dpi, look);
        double scale = PanelScales.Factor(settings);
        Size hostPage = new(Math.Max(maxPageSize.Width, DeckPages.MaxWidth * scale), Math.Max(maxPageSize.Height, DeckPages.MaxHeight * scale));
        double maxWidth = Math.Max(1, Math.Min(frame.ScreenWidth, frame.ToScreen(work).Width) - 24);
        const double shadowRoom = 24;
        var hostPanel = PanelFor(hostPage.Height);
        double hostAlong = frame.Across ? hostPage.Height + hostPanel.HeaderExtra : Math.Min(hostPage.Width, maxWidth);
        double hostDepth = frame.Across ? Math.Min(hostPage.Width, maxWidth) : hostPage.Height + (hostPanel.Top > 0 ? 0 : hostPanel.HeaderExtra);
        double widestSurface = Enum.GetValues<CompactStyle>().Max(style => CollapsedGeometry.WidthRange(style, frame.Monitor, work, scale).Max);
        double frameWidth = Math.Max(1, Math.Min(frame.Monitor.Width,
            Math.Max(Math.Max(hostAlong, widestSurface), shape.Surface.Width) + 2 * ResizeGrips.Room));
        double panelSpace = hostPanel.Top > 0 ? hostPanel.Top + hostPanel.HeaderExtra + hostDepth + 12 : Math.Min(hostDepth + 16, work.Bottom - 16);
        double frameHeight = Math.Max(1, Math.Min(frame.Monitor.Height,
            Math.Max(Math.Max(140, panelSpace), shape.Surface.Bottom + shadowRoom)));
        double centre = shape.Surface.X + shape.Surface.Width / 2;
        _windowOffset = Math.Clamp(centre - frameWidth / 2, 0, Math.Max(0, frame.Monitor.Width - frameWidth));
        Place(frame.ToScreen(new DipRect(_windowOffset, 0, frameWidth, frameHeight)), monitorPixels, dpi);

        double pageWidth = Math.Clamp(pageSize.Width, 1, Math.Max(1, Math.Min(maxWidth, frame.Across ? frameHeight : frameWidth)));
        var panel = PanelFor(pageSize.Height);
        double heightLimit = frame.Across ? frameWidth - 2 * ResizeGrips.Room - panel.HeaderExtra
            : Math.Min(frameHeight - (panel.Top > 0 ? 0 : 12), panel.Top > 0 ? work.Bottom : double.PositiveInfinity) - panel.Top - panel.HeaderExtra;
        double pageHeight = Math.Clamp(pageSize.Height, 1, Math.Max(1, heightLimit));
        double pageAlong = frame.Across ? pageHeight + panel.HeaderExtra : pageWidth;
        double widestPage = frame.Across ? pageAlong : Math.Max(pageAlong, Math.Min(maxPageSize.Width, maxWidth));
        if (expanded && settings.ExpandAtPointer && pointerPixels is { } pointer && shape.Surface.Width > widestPage)
        {
            var marker = frame.FromScreen(new DipRect((pointer.X - monitorPixels.Left) / dpi, (pointer.Y - monitorPixels.Top) / dpi, 0, 0));
            if (double.IsFinite(marker.X))
                centre = Math.Clamp(marker.X, shape.Surface.X + pageAlong / 2, shape.Surface.Right - pageAlong / 2);
        }
        double panelLeft = Math.Clamp(centre - pageAlong / 2, 0, Math.Max(0, frame.Monitor.Width - pageAlong));
        double panelRadius = look.Corner(PanelHeader.PanelRadius * scale);
        var radius = expanded ? panel.Top > 0 ? new CornerRadius(panelRadius) : new CornerRadius(0, 0, panelRadius, panelRadius)
            : new CornerRadius(shape.TopRadius, shape.TopRadius, shape.BottomRadius, shape.BottomRadius);
        var target = new Target(expanded, shape.Style,
            (expanded ? panelLeft : shape.Surface.X) - _windowOffset, expanded ? panel.Top : shape.Surface.Y,
            expanded ? pageAlong : shape.Surface.Width,
            expanded ? frame.Across ? pageWidth : pageHeight + panel.HeaderExtra : shape.Surface.Height,
            radius, expanded ? 0 : shape.Shoulder);

        bool line = shape.Style == CompactStyle.Line;
        if (!expanded && !line)
        {
            double compactScale = CompactGeometry.SafeScale(shape.Scale);
            double contentWidth = Math.Max(0, shape.ContentWidth);
            if (shape.Style == CompactStyle.Notch)
                contentWidth = Math.Min(contentWidth, Math.Max(0, shape.Surface.Width - 2 * (shape.Shoulder + shape.BottomRadius)));
            contentWidth = DevicePixels.Down(contentWidth, dpi);
            if (frame.Across && shape.Style == CompactStyle.Notch)
            {
                double columnWidth = Math.Max(0, shape.Surface.Height - 2 * CollapsedLimits.ColumnPad * compactScale);
                CompactHost.Width = DevicePixels.Down(columnWidth, dpi);
                CompactHost.Height = contentWidth;
            }
            else
            {
                CompactHost.Width = contentWidth;
                CompactHost.Height = Math.Max(1, CompactGeometry.Whole(26 * compactScale));
            }
        }
        if (expanded)
        {
            _contentCanvas.Width = pageWidth;
            _contentCanvas.Height = pageHeight;
            ExpandedHost.Height = pageHeight;
            if (frame.Across) ExpandedHost.Width = pageWidth;
            ExpandedHost.Margin = new Thickness(0, panel.HeaderExtra, 0, 0);
            var fallbackHeader = PanelHeader.ForPanel(pageHeight / scale);
            double rowHeight = pageHeaderHeight is { } row && double.IsFinite(row)
                ? Math.Clamp(row, 0, pageHeight) : Math.Min(pageHeight, fallbackHeader.Row * scale);
            _toolbarRow.Height = new GridLength(rowHeight);
            ToolbarHost.Height = (sharedHeader ?? fallbackHeader).Height * scale;
        }
        IndicatorHost.HorizontalAlignment = frame.Across ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        IndicatorHost.VerticalAlignment = frame.Across ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (line && !expanded)
        {
            IndicatorHost.Width = frame.Across ? shape.Surface.Height : shape.Surface.Width;
            IndicatorHost.Height = frame.Across ? shape.Surface.Width : shape.Surface.Height;
        }
        if (_target == target && !instant && Soft.For(settings))
        {
            if (appearanceChanged) SetImmediate(_surfaceBrush, SolidColorBrush.ColorProperty, look.ColorOf(!expanded && line ? "indicator" : "surface"));
            return;
        }
        Play(settings, shape, work, frame, target, pageAlong, frameWidth, frameHeight, dpi, look, instant, keyboard);
        return;

        PanelPlacement PanelFor(double height)
        {
            var placement = shape.Style == CompactStyle.Capsule && frame.Edge != ScreenEdge.Top
                ? new PanelPlacement(0, 0) : CollapsedGeometry.Panel(shape, work, height, work.Bottom);
            return frame.Edge == ScreenEdge.Top ? placement
                : placement with { HeaderExtra = placement.HeaderExtra + CollapsedLimits.FloatingHeaderExtra };
        }
    }

    private void Play(DeckSettings settings, CollapsedShape shape, DipRect work, EdgeFrame frame, Target next,
        double pageAlong, double frameWidth, double frameHeight, double dpi, PanelLook look, bool instant, bool keyboard)
    {
        var previous = _target;
        _target = next;
        bool expanded = next.Expanded, wasExpanded = previous is { Expanded: true };
        bool line = shape.Style == CompactStyle.Line, indicator = !expanded && line;
        bool turning = wasExpanded != expanded, reshaping = expanded && wasExpanded;
        bool morphing = !expanded && previous is { Expanded: false } && previous.Value.Style != shape.Style;
        bool fromIndicator = !expanded && previous is { Expanded: false, Style: CompactStyle.Line } && !line;
        int duration = !instant && previous is not null && Soft.For(settings) && settings.AnimationDuration > 0
            ? reshaping ? PanelMotion.Reshape : PanelMotion.Length(settings.AnimationDuration, turning && !expanded, keyboard && turning) : 0;
        long now = Environment.TickCount64;
        bool redirect = turning && duration > 0 && _turn.Turns(now, expanded);
        if (redirect) duration = (int)Math.Round(duration * _turn.Share(now, expanded, Surface.Width, Surface.Height, next.Width, next.Height));
        int carried = !turning && !expanded ? _turn.Carried(now, false, duration) : 0;
        if (carried > 0) duration = carried;
        if (morphing) duration = (int)(duration * 1.3);
        if (turning || carried > 0) _turn.Started(now, duration, expanded, next.Width, next.Height);

        ExpandedHost.IsHitTestVisible = expanded;
        CompactHost.IsHitTestVisible = !expanded && !line;
        if (expanded) ExpandedHost.Visibility = Visibility.Visible;
        if (!line) CompactHost.Visibility = Visibility.Visible;
        if (indicator) IndicatorHost.Visibility = Visibility.Visible;

        var zone = CollapsedHover.Zone(shape.Style, shape.Surface, shape.Style == CompactStyle.Capsule && frame.Edge != ScreenEdge.Top ? 0 : work.Y);
        bool strip = expanded || indicator && settings.ClickToExpand && !settings.ClickThrough;
        _hoverExtension.Visibility = strip ? Visibility.Visible : Visibility.Hidden;
        _hoverExtension.IsHitTestVisible = strip;
        _hoverExtension.HorizontalAlignment = expanded ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        _hoverExtension.Width = expanded ? double.NaN : Math.Max(0, zone.Width);
        double extensionLeft = zone.X - _windowOffset;
        var extensionMargin = expanded ? new Thickness(0) : new Thickness(extensionLeft - next.Left, zone.Y, 0, 0);

        // Independent tracks keep text on the pixel grid while the surface changes size and shape.
        Track content = expanded ? new(.12, .8) : new(0, .30);
        Track surface = reshaping || morphing || expanded || !turning && carried == 0 ? new(0, 1)
            : new(PanelMotion.CloseSurfaceStart(redirect || carried > 0), line ? .92 : 1);
        bool intoShoulders = morphing && shape.Shoulder > 0, outOfShoulders = morphing && !intoShoulders && Surface.ShoulderRadius > 0;
        Track cornerTrack = outOfShoulders ? new(.3, .7) : morphing ? new(0, .4) : surface;
        Track shoulderTrack = intoShoulders ? new(.4, 1) : outOfShoulders ? new(0, .3) : surface;
        Track compact = expanded ? new(0, .15) : line ? new(0, morphing ? .25 : .35) : morphing ? new(.55, 1) : new(.62, 1);
        Track shadow = expanded ? new(0, .3) : morphing ? new(.2, .9) : new(.5, 1);
        Track rim = expanded ? new(.2, .5) : morphing ? new(.2, .7) : new(.5, .8);
        Track tint = expanded ? new(0, .12) : indicator ? morphing ? new(.65, 1) : new(.85, 1) : morphing ? new(0, .15) : new(.68, 1);
        if (morphing && !line && CompactHost.Opacity > .5 && duration > 0)
            SetImmediate(CompactHost, UIElement.OpacityProperty, 0d);
        double grow = Math.Abs(next.Width - Surface.Width) * .0035;
        double rise = Math.Abs(next.Height - Surface.Height) * .0035;
        bool bounce = expanded && !reshaping && !keyboard && duration > 0 && next.Left - grow / 2 >= 0
            && next.Left + next.Width + grow / 2 <= frameWidth && next.Gap + next.Height + rise <= frameHeight;
        IEasingFunction corners = morphing ? Soft.Follow : reshaping || !turning && carried == 0 ? Soft.InOut : expanded ? Soft.Out : Soft.Drawer;
        IEasingFunction settle = bounce ? Soft.Bounce : corners;

        Surface.SettledClip = !expanded && duration == 0;
        _clipSettle.Stop();
        if (!expanded && duration > 0)
        {
            _clipSettle.Interval = TimeSpan.FromMilliseconds(duration);
            _clipSettle.Start();
        }
        Animate(ExpandedHost, UIElement.OpacityProperty, expanded ? 1 : 0, duration, content, Soft.Out, () =>
        {
            if (_target is { Expanded: false }) ExpandedHost.Visibility = Visibility.Hidden;
        });
        Animate(CompactHost, UIElement.OpacityProperty, expanded || line ? 0 : 1, duration, compact, Soft.Out, () =>
        {
            if (_target is { Expanded: true } or { Style: CompactStyle.Line }) CompactHost.Visibility = Visibility.Hidden;
        });
        Animate(IndicatorHost, UIElement.OpacityProperty, indicator ? 1 : 0, duration, compact, Soft.Out, () =>
        {
            if (_target is not { Expanded: false, Style: CompactStyle.Line }) IndicatorHost.Visibility = Visibility.Hidden;
        });

        double fromWidth = Surface.Width;
        double centred = !expanded && !line && !frame.Across ? Math.Max(1, shape.ContentWidth) : pageAlong;
        if (duration == 0) SetImmediate(Surface, FrameworkElement.WidthProperty, next.Width);
        else Surface.BeginAnimation(FrameworkElement.WidthProperty, Timed(new SnappedWidthAnimation
        {
            To = next.Width, Page = centred, Scale = dpi, EasingFunction = settle
        }, duration, surface), HandoffBehavior.SnapshotAndReplace);
        Animate(Surface, FrameworkElement.HeightProperty, next.Height, duration, surface, settle);
        Animate(Surface, IslandBorder.ShoulderRadiusProperty, next.Shoulder, duration, shoulderTrack, corners);
        Animate(_hoverExtension, FrameworkElement.HeightProperty, expanded ? 0 : Math.Max(0, zone.Height), duration, surface, settle);
        if (duration == 0)
        {
            SetImmediate(HoverZone, FrameworkElement.MarginProperty, new Thickness(next.Left, 0, 0, 0));
            SetImmediate(_hoverExtension, FrameworkElement.MarginProperty, extensionMargin);
            SetImmediate(Surface, FrameworkElement.MarginProperty, new Thickness(0, next.Gap, 0, 0));
            SetImmediate(Surface, Border.CornerRadiusProperty, next.Radius);
        }
        else
        {
            if (expanded) SetImmediate(_hoverExtension, FrameworkElement.MarginProperty, extensionMargin);
            else
            {
                var from = new Thickness(extensionLeft - HoverZone.Margin.Left, zone.Y, 0, 0);
                SetImmediate(_hoverExtension, FrameworkElement.MarginProperty, from);
                _hoverExtension.BeginAnimation(FrameworkElement.MarginProperty,
                    Timed(new ThicknessAnimation { From = from, To = extensionMargin, EasingFunction = settle }, duration, surface),
                    HandoffBehavior.SnapshotAndReplace);
            }
            HoverZone.BeginAnimation(FrameworkElement.MarginProperty, Timed(new SnappedLeftAnimation
            {
                To = next.Left, FromWidth = fromWidth, ToWidth = next.Width, Page = centred, Scale = dpi, EasingFunction = settle
            }, duration, surface), HandoffBehavior.SnapshotAndReplace);
            Surface.BeginAnimation(FrameworkElement.MarginProperty,
                Timed(new ThicknessAnimation { To = new Thickness(0, next.Gap, 0, 0), EasingFunction = settle }, duration, surface),
                HandoffBehavior.SnapshotAndReplace);
            Surface.BeginAnimation(Border.CornerRadiusProperty,
                Timed(new RadiusAnimation { To = next.Radius, Ease = morphing ? Soft.Out : corners }, duration, cornerTrack),
                HandoffBehavior.SnapshotAndReplace);
        }
        Animate(_shadowHost, UIElement.OpacityProperty, !expanded && !line ? 1 : 0, duration, shadow, Soft.Out);
        Animate(Surface, IslandBorder.MaterialOpacityProperty, indicator ? 0 : 1, duration, rim, Soft.Out);
        double topRim = expanded ? (next.Gap > 0 ? 1 : 0) : (shape.Style == CompactStyle.Capsule ? 1 : 0);
        if (duration == 0 || topRim > 0 && fromIndicator)
            SetImmediate(Surface, IslandBorder.TopRimOpacityProperty, topRim);
        else Animate(Surface, IslandBorder.TopRimOpacityProperty, topRim, duration,
            topRim <= 0 ? new(0, .2) : outOfShoulders ? new(.35, .7) : new(.55, .9), Soft.Out);

        var tone = look.ColorOf(indicator ? "indicator" : "surface");
        if (duration == 0 || expanded && line && !wasExpanded || fromIndicator && !morphing)
            SetImmediate(_surfaceBrush, SolidColorBrush.ColorProperty, tone);
        else _surfaceBrush.BeginAnimation(SolidColorBrush.ColorProperty,
            Timed(new ColorAnimation { To = tone, EasingFunction = Soft.InOut }, duration, tint), HandoffBehavior.SnapshotAndReplace);
    }

    private void ApplyFrame(EdgeFrame frame)
    {
        if (_drawnFrame?.Edge != frame.Edge)
        {
            Stage.LayoutTransform = Turn(frame.Matrix);
            _islandContent.LayoutTransform = Turn(frame.Upright);
            if (frame.Across) BindingOperations.ClearBinding(ExpandedHost, FrameworkElement.WidthProperty);
            else BindingOperations.SetBinding(ExpandedHost, FrameworkElement.WidthProperty,
                new Binding(nameof(Surface.ActualWidth)) { Source = Surface });
            (ExpandedHost.HorizontalAlignment, ExpandedHost.VerticalAlignment) = frame.Edge switch
            {
                ScreenEdge.Bottom => (HorizontalAlignment.Center, VerticalAlignment.Bottom),
                ScreenEdge.Left => (HorizontalAlignment.Left, VerticalAlignment.Center),
                ScreenEdge.Right => (HorizontalAlignment.Right, VerticalAlignment.Center),
                _ => (HorizontalAlignment.Center, VerticalAlignment.Top)
            };
        }
        _drawnFrame = frame;

        static Transform Turn((double M11, double M12, double M21, double M22) m)
        {
            if (m == (1, 0, 0, 1)) return Transform.Identity;
            var transform = new MatrixTransform(new Matrix(m.M11, m.M12, m.M21, m.M22, 0, 0));
            transform.Freeze();
            return transform;
        }
    }

    private void Place(DipRect place, Rect monitor, double dpi)
    {
        var pixels = new Rect(monitor.Left + place.X * dpi, monitor.Top + place.Y * dpi, place.Width * dpi, place.Height * dpi);
        if (_drawnWindow == pixels) return;
        _drawnWindow = pixels;
        _window.Width = Math.Max(1, place.Width);
        _window.Height = Math.Max(1, place.Height);
        if (PresentationSource.FromVisual(_window) is not null && VisualTreeHelper.GetDpi(_window).DpiScaleX != dpi)
            WindowsHost.MoveTo(_window, (int)Math.Round(pixels.Left), (int)Math.Round(pixels.Top));
        double current = PresentationSource.FromVisual(_window) is null ? dpi : VisualTreeHelper.GetDpi(_window).DpiScaleX;
        _window.Left = monitor.Left / current + place.X;
        _window.Top = monitor.Top / current + place.Y;
    }

    private bool ApplyTheme(DeckSettings settings, double dpi, PanelLook look)
    {
        bool appearanceChanged = _themeGeneration != look.Generation || _themeDpi != dpi;
        if (appearanceChanged)
        {
            _themeGeneration = look.Generation;
            _themeDpi = dpi;
            _window.Foreground = UI.Brush(look.Primary);
            look.Dress(Surface, dpiScale: dpi);
            look.Dress(_shadowEffect);
            _shadowCaster.Pixel = look.Current.Effects.Pixel;
            _shadowCache.RenderAtScale = dpi / SystemScale;
            double reach = Math.Ceiling((_shadowEffect.BlurRadius + _shadowEffect.ShadowDepth + 2) * dpi) / dpi;
            _shadowBounds.Margin = new Thickness(-reach);
        }

        double opacity = look.HighContrast ? 1 : 1 - settings.SurfaceTransparency / 100d;
        Surface.SurfaceOpacity = opacity;
        look.Text(Surface);
        if (opacity < 1 && look.Current.Effects.Pixel <= 0) TextOptions.SetTextRenderingMode(Surface, TextRenderingMode.Grayscale);
        _shadow.Visibility = opacity < 1 ? Visibility.Hidden : Visibility.Visible;
        return appearanceChanged;
    }

    private void ShadowChanging()
    {
        _shadowHost.CacheMode = null;
        _shadowSettle.Stop();
        _shadowSettle.Start();
    }

    private static readonly double SystemScale = GetDpiForSystem() is var dpi and > 0 ? dpi / 96d : 1;
    [DllImport("user32")] private static extern uint GetDpiForSystem();

    private static T Timed<T>(T animation, int duration, Track track) where T : AnimationTimeline
    {
        animation.BeginTime = TimeSpan.FromMilliseconds(duration * track.Start);
        animation.Duration = TimeSpan.FromMilliseconds(duration * (track.End - track.Start));
        return animation;
    }

    private static void Animate(IAnimatable target, DependencyProperty property, double value, int duration,
        Track track, IEasingFunction easing, Action? completed = null)
    {
        if (duration == 0)
        {
            SetImmediate(target, property, value);
            completed?.Invoke();
            return;
        }
        var animation = Timed(new DoubleAnimation { To = value, EasingFunction = easing }, duration, track);
        if (completed is not null) animation.Completed += (_, _) => completed();
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void SetImmediate(IAnimatable target, DependencyProperty property, object value)
    {
        target.BeginAnimation(property, null);
        ((DependencyObject)target).SetValue(property, value);
    }

    private sealed class RadiusAnimation : AnimationTimeline
    {
        public CornerRadius To { get; init; }
        public IEasingFunction? Ease { get; init; }
        public override Type TargetPropertyType => typeof(CornerRadius);
        protected override Freezable CreateInstanceCore() => new RadiusAnimation { To = To, Ease = Ease };

        public override object GetCurrentValue(object origin, object destination, AnimationClock clock)
        {
            var from = (CornerRadius)origin;
            double progress = clock.CurrentProgress ?? 0;
            progress = Ease?.Ease(progress) ?? progress;
            double Mix(double a, double b) => a + (b - a) * progress;
            return new CornerRadius(Mix(from.TopLeft, To.TopLeft), Mix(from.TopRight, To.TopRight),
                Mix(from.BottomRight, To.BottomRight), Mix(from.BottomLeft, To.BottomLeft));
        }
    }
}
