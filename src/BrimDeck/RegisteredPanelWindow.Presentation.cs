using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using Path = System.Windows.Shapes.Path;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private sealed record ViewPolicy(bool Animations,int Duration,MemoryMode Memory,string Font,SettingsTheme Theme,bool English,bool WindowsMotion);
    private sealed record CachedView(Guid Activation, Guid Profile, CompactStyle Style, double Scale, int Theme, string Group,ViewPolicy Policy,
        JsonNode? State, JsonObject Options, FrameworkElement View, IDesktopCoverSource? CoverSource, double? TargetDpi);
    private readonly Dictionary<string, CachedView> _retainedViews = [];
    private double _compactDesiredWidth, _compactColumnWidth, _compactRequiredWidth;
    private Size _pageSize = new(760, 240), _maxPageSize = new(760, 240);
    private PanelHeader _sharedHeader = PanelHeader.ForPanel(240);
    private double _pageHeaderHeight = 36;
    private bool _applyingShell;
    private readonly Border _promptHost = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(12) };
    private double ResizeHeaderHeight => _shell.ExpandedHost.Margin.Top + _sharedHeader.Height * PanelScales.Factor(Settings);
    private double CompactRequiredContentWidth => _compactRequiredWidth;

    private DesktopPagePresentation PagePresentation(RegisteredContribution entry)
    {
        if (_app.Plugins?.GetProvider<IDesktopPagePresentation>(entry.Contribution.Id, entry.Activation)
            ?.DescribePage(entry.Contribution.Id, Settings) is { } presentation) return presentation;
        var layout = RegistrationViews.Layout(Settings, entry.Contribution.Id);
        double Number(string key, double fallback) => layout?[key] is System.Text.Json.Nodes.JsonValue value
            && double.TryParse(value.ToString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double given) && double.IsFinite(given) ? given : fallback;
        var external=_app.Plugins?.GetProvider<ExternalPluginSession>(entry.Contribution.Id,entry.Activation);
        var declaration=external?.Manifest.Contributions.FirstOrDefault(c=>c.Id==entry.Contribution.Id);
        bool split=declaration?.Layout=="split-editor",web=declaration?.View?.Type=="web";
        if(split||web)
        {
            var screen=WindowsHost.MonitorScreen(Monitor)??WindowsHost.PrimaryScreen();
            double maxWidth=Math.Max(160,Math.Min(1200,screen.Work.Width/screen.Scale-24));
            double maxHeight=Math.Max(160,Math.Min(900,screen.Work.Height/screen.Scale-24));
            double width=Math.Clamp(Number("width",declaration?.View?.PreferredWidth??(split?700:760)),Math.Min(320,maxWidth),maxWidth);
            double height=Math.Clamp(Number("height",declaration?.View?.PreferredHeight??(split?(width<500?300:276):400)),160,maxHeight);
            return new(width,height,Math.Min(320,maxWidth),maxWidth,160,maxHeight,PanelHeader.ToolbarFor(height),20);
        }
        return new(Number("width", 760), Number("height", 240), DeckPages.MinWidth, DeckPages.MaxWidth,
            DeckPages.MinHeight, DeckPages.MaxHeight, PanelHeader.ToolbarFor(Number("height", 240)), 20);
    }

    private void RenderShellContent(bool preserveViews)
    {
        if (_app.Exiting || _suppressed) return;
        _resolvedSettings = ResolvePanelSettings();
        var settings = Settings;
        if (_settingsPreview) _settingsPreviewStyle = settings.Style;
        _look.Use(settings);
        PanelLook.Set(this, _look);
        Soft.SetPanelSettings(this, settings);
        Topmost = settings.AlwaysOnTop || Behavior == WindowBehavior.Line;
        WindowsHost.SetCapturable(this, settings.WindowCapture || _keyboard.Holding);
        if (PeekStyle is null && _interaction.PeekActive)
            _interaction.Sample(Environment.TickCount64, default, InteractionOptions);

        var runtime = _app.Plugins!;
        var active = runtime.Contributions.ToDictionary(item => item.Contribution.Id, StringComparer.Ordinal);
        foreach (var id in _retainedViews.Keys.ToArray())
            if (!active.TryGetValue(id, out var entry) || entry.Activation != _retainedViews[id].Activation)
            {
                Detach(_retainedViews[id].View);
                if(_retainedViews[id].View is ExternalPluginWebView retired)retired.Dispose();
                _retainedViews.Remove(id);
            }
        var nextVisible = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var nextState = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var nextViews = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal);
        double panelScale = PanelScales.Factor(settings);
        var geometry = Geometry(settings, RenderStyle);
        var coverSource = runtime.GetProvider<IDesktopCoverSource>();

        // Both original content layers stay mounted through a shape transition. Their
        // independent opacity tracks, not a transform on the text, decide what is drawn.
        if (!Expanded && RenderStyle != CompactStyle.Line)
        {
            RenderCompactContributions((entry, scale, group) => View(entry, scale, group), Visible);
        }
        else if (!Expanded)
        {
            _shell.IndicatorHost.Children.Clear();
            foreach (var entry in runtime.Contributions.Where(item => item.Contribution.Kind == ContributionKind.Indicator))
            {
                if (runtime.GetProvider<IDesktopIndicatorVisibility>(entry.Contribution.Id, entry.Activation)
                    ?.IsIndicatorVisible(entry.Contribution.Id, settings) == false) continue;
                var view = View(entry, panelScale, geometry.Frame.Across ? "vertical" : "horizontal");
                Detach(view); _shell.IndicatorHost.Children.Add(view); Visible(entry, view);
            }
        }

        var pages = Entries(ContributionKind.Page, out var order);
        var descriptions = pages.ToDictionary(entry => entry.Contribution.Id, PagePresentation);
        if (pages.Count > 0)
        {
            var first = descriptions[pages[0].Contribution.Id];
            _sharedHeader = PanelHeader.For(first.HeaderHeight, first.HeaderSide);
        }
        else _sharedHeader = PanelHeader.ForPanel(240);
        if (Expanded)
        {
            var selected = pages.FirstOrDefault(entry => entry.Contribution.Id == _page);
            if (selected is null)
            {
                int prior = _page is null ? -1 : order.IndexOf(_page);
                var candidates = pages.ToDictionary(entry => entry.Contribution.Id);
                var next = order.Skip(prior + 1).Concat(order.Take(prior + 1)).FirstOrDefault(candidates.ContainsKey);
                if (next is not null) selected = candidates[next];
            }
            string? previous = _page;
            _page = selected?.Contribution.Id;
            if (previous != _page) KeepLeavingPage();
            if (selected is null)
            {
                _shell.PageHost.Children.Clear();
                _pageSize = new Size(760 * panelScale, 240 * panelScale);
                _pageHeaderHeight = _sharedHeader.Row * panelScale;
                _shell.PageHost.Children.Add(new TextBlock { Text = Loc.T("当前没有可用的展开页", "No expanded pages available"),
                    Foreground = UI.Brush(_look.Secondary), HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center });
            }
            else
            {
                var description = descriptions[selected.Contribution.Id];
                _pageSize = new Size(description.Width * panelScale, description.Height * panelScale);
                _pageHeaderHeight = (description.HeaderFollowsSharedSwitch
                    ? _sharedHeader.SwitchTop + _sharedHeader.SwitchHeight + description.HeaderSwitchGap : description.HeaderRow) * panelScale;
                var view = View(selected, panelScale);
                view.Width = double.NaN; view.Height = double.NaN;
                view.HorizontalAlignment = HorizontalAlignment.Stretch;
                view.VerticalAlignment = VerticalAlignment.Stretch;
                if (_shell.PageHost.Children.Count != 1 || !ReferenceEquals(_shell.PageHost.Children[0], view))
                {
                    Detach(view);
                    _shell.PageHost.Children.Clear();
                    _shell.PageHost.Children.Add(view);
                }
                (view as IDesktopPageLayout)?.ArrangePage(_pageSize.Width / panelScale, _pageSize.Height / panelScale, _pageHeaderHeight / panelScale);
                Visible(selected, view);
            }
        }
        else if (_page is not null && descriptions.TryGetValue(_page, out var closedDescription))
        {
            _pageSize = new Size(closedDescription.Width * panelScale, closedDescription.Height * panelScale);
            _pageHeaderHeight = closedDescription.HeaderRow * panelScale;
        }
        _maxPageSize = new Size(descriptions.Values.Select(value => value.Width * panelScale).DefaultIfEmpty(_pageSize.Width).Max(),
            descriptions.Values.Select(value => value.Height * panelScale).DefaultIfEmpty(_pageSize.Height).Max());
        UpdateSurfaceBackdrop(nextViews);
        BuildPageToolbar(pages, descriptions, panelScale);
        RefreshUpdateBadge();
        foreach (var (id, activation) in nextVisible) runtime.SetViewVisible(id, _windowId, Profile.ToString(), true, activation);
        foreach (var (id, activation) in _visible)
            if (!nextVisible.ContainsKey(id)) runtime.SetViewVisible(id, _windowId, Profile.ToString(), false, activation);
        _visible.Clear(); foreach (var pair in nextVisible) _visible.Add(pair.Key, pair.Value);
        _visibleState = nextState; _viewElements = nextViews;
        RequestShellLayout();
        RefreshClickThrough();
        UpdateEscapePolicy();

        FrameworkElement View(RegisteredContribution entry, double scale, string group = "")
        {
            bool compact = group is "compact.row" or "compact.column";
            IDesktopCoverSource? cover = compact ? coverSource : null;
            double? dpi = compact ? geometry.Dpi : null;
            var policy=new ViewPolicy(settings.Animations,settings.AnimationDuration,settings.MemoryMode,settings.UiFont,settings.Theme,Loc.IsEnglish,SystemParameters.ClientAreaAnimation);
            var options = PluginSettings.Read(settings, entry.PluginId, null);
            foreach (var pair in PluginSettings.Read(settings, entry.PluginId, Profile)) options[pair.Key] = pair.Value?.DeepClone();
            // SDK pages read settings through their session and inherit presentation
            // resources. Recreating them for host appearance/options changes would
            // assign a new page instance and discard in-flight business state.
            if (_retainedViews.TryGetValue(entry.Contribution.Id, out var external) && external.Activation == entry.Activation
                && external.Profile == Profile && external.View is IExternalPluginView externalPage)
            { externalPage.UpdatePresentation(_look); return external.View; }
            if (_retainedViews.TryGetValue(entry.Contribution.Id, out var old) && old.Activation == entry.Activation
                && old.Profile == Profile && old.Style == RenderStyle && old.Scale == scale && old.Theme == _look.Generation
                && old.Group == group && old.Policy==policy && ReferenceEquals(old.CoverSource, cover) && old.TargetDpi == dpi
                && JsonNode.DeepEquals(old.State, entry.Contribution.State) && JsonNode.DeepEquals(old.Options, options)) return old.View;
            object? state=null;
            bool transfer=old is not null&&old.Activation==entry.Activation&&old.Profile==Profile;
            if(old?.View is IDesktopViewState previousState)
            {
                try{state=previousState.CaptureViewState();}
                catch(Exception error) when(error is not OutOfMemoryException){runtime.ReportViewFailure(entry.Contribution.Id,error);}
            }
            if (old is not null) { Detach(old.View); if(old.View is ExternalPluginWebView retired)retired.Dispose(); }
            var view = RegistrationViews.Create(_app, entry, Profile, _look, scale, group: group, renderSettings: settings,owner:this,
                coverSource: cover, targetDpi: dpi);
            if(transfer&&view is IDesktopViewState nextState)
            {
                try{nextState.RestoreViewState(state);}
                catch(Exception error) when(error is not OutOfMemoryException){runtime.ReportViewFailure(entry.Contribution.Id,error);}
            }
            if(old is not null&&ReferenceEquals(_dropTarget,old.View))_dropTarget=view as IDesktopPageDrop;
            _retainedViews[entry.Contribution.Id] = new(entry.Activation, Profile, RenderStyle, scale, _look.Generation, group,policy,
                entry.Contribution.State?.DeepClone(), options, view, cover, dpi);
            return view;
        }
        void Visible(RegisteredContribution entry, FrameworkElement view)
        {
            nextVisible[entry.Contribution.Id] = entry.Activation;
            nextState[entry.Contribution.Id] = entry.Contribution.State;
            nextViews[entry.Contribution.Id] = view;
        }
    }

    private void RequestShellLayout(bool instant = false)
    {
        if (!IsLoaded || _suppressed || _applyingShell) return;
        _applyingShell = true;
        try
        {
            var geometry = Geometry(Settings, RenderStyle);
            var native = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
            var work = new DipRect((native.Work.Left - native.Bounds.Left) / geometry.Dpi,
                (native.Work.Top - native.Bounds.Top) / geometry.Dpi, native.Work.Width / geometry.Dpi, native.Work.Height / geometry.Dpi);
            double panelScale = PanelScales.Factor(Settings);
            if (_page is not null && Entries(ContributionKind.Page).FirstOrDefault(entry => entry.Contribution.Id == _page) is { } page)
            {
                var description = PagePresentation(page);
                _pageSize = new(description.Width * panelScale, description.Height * panelScale);
                _pageHeaderHeight = (description.HeaderFollowsSharedSwitch
                    ? _sharedHeader.SwitchTop + _sharedHeader.SwitchHeight + description.HeaderSwitchGap : description.HeaderRow) * panelScale;
                if (_viewElements.TryGetValue(_page, out var view) && view is IDesktopPageLayout layout)
                    layout.ArrangePage(_pageSize.Width / panelScale, _pageSize.Height / panelScale, _pageHeaderHeight / panelScale);
            }
            if (Expanded && Math.Abs(_toolbarPageWidth - _pageSize.Width) > .01)
            {
                var pages = Entries(ContributionKind.Page);
                BuildPageToolbar(pages, pages.ToDictionary(entry => entry.Contribution.Id, PagePresentation), panelScale);
                RefreshUpdateBadge();
            }
            _shell.Apply(Settings, geometry.Frame, geometry.Shape, geometry.Bounds,
                geometry.Frame.FromScreen(work), geometry.Dpi, _pageSize, _maxPageSize, Expanded, _expansionPointer,
                _look, instant, sharedHeader: _sharedHeader, pageHeaderHeight: _pageHeaderHeight);
            UpdateResizeGrips();
            ReportShellMoveShape();
            PromptLayoutChanged();
            if (_promptHost.Child is null) { _promptHost.Child = _prompt; _shell.HoverZone.Children.Add(_promptHost); }
            _promptHost.Background = UI.Brush(_look.Current.Surface.ToString());
            _promptHost.BorderBrush = _look.RimBrush(); _promptHost.BorderThickness = new Thickness(1);
            _promptHost.CornerRadius = new CornerRadius(_look.Corner(12));
            _promptHost.Margin = _surface.Margin;
            _promptHost.Width = Math.Min(420 * panelScale, geometry.Frame.Monitor.Width);
            _promptHost.Visibility = _prompt.Visibility;
        }
        finally { _applyingShell = false; }
    }

    private void UpdateSurfaceBackdrop(Dictionary<string, FrameworkElement> views)
    {
        FrameworkElement? owner = null;
        if (Expanded && _page is not null) views.TryGetValue(_page,out owner);
        else if (RenderStyle != CompactStyle.Line) owner=views.Values.FirstOrDefault(view=>view is IDesktopSurfaceBackdrop);
        var host=_shell.SurfaceBackdropHost;
        if (owner is not IDesktopSurfaceBackdrop source) { host.Children.Clear(); return; }
        var visual=source.SurfaceBackdrop;
        Border wash;
        if (host.Children.Count == 1 && host.Children[0] is Border existing && ReferenceEquals(existing.Child, visual)) wash = existing;
        else
        {
            Detach(visual); host.Children.Clear();
            wash = new Border { Child = visual }; host.Children.Add(wash);
        }
        wash.Opacity = Math.Clamp(1 - Settings.SurfaceTransparency / 100d, 0, 1);
        BindingOperations.SetBinding(host,OpacityProperty,new Binding(nameof(Opacity)) {Source=Expanded?_shell.ExpandedHost:_shell.CompactHost});
    }

    private void KeepLeavingPage()
    {
        if (!Settings.Animations || _shell.PageHost.ActualWidth <= 0 || _shell.PageHost.ActualHeight <= 0) return;
        var host = _shell.PageHost;
        var dpi = VisualTreeHelper.GetDpi(host);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(host.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(host.ActualHeight * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(host); bitmap.Freeze();
        var image = new Image { Source = bitmap, Stretch = Stretch.Fill, IsHitTestVisible = false };
        _shell.LeavingHost.Children.Clear(); _shell.LeavingHost.Children.Add(image);
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(150));
        fade.Completed += (_, _) => _shell.LeavingHost.Children.Remove(image);
        image.BeginAnimation(OpacityProperty, fade);
    }

    private static void Detach(FrameworkElement view)
    {
        if (view.Parent is Panel parent) parent.Children.Remove(view);
        else if (view.Parent is Border border && ReferenceEquals(border.Child, view)) border.Child = null;
    }

    private void ClearShellViews()
    {
        _toolbarCleanup?.Invoke(); _toolbarCleanup = null; _toolbarWidthUpdate=null;
        _toolbarSignature = null;
        _shell.SurfaceBackdropHost.Children.Clear();
        foreach (var (id, cached) in _retainedViews.ToArray())
        {
            Detach(cached.View);
            // Fullscreen suppression only hides an SDK page. Its instance remains
            // owned by this window until the activation/profile changes or it closes.
            if (cached.View is not IExternalPluginView) _retainedViews.Remove(id);
        }
        _shell.CompactHost.Children.Clear(); _shell.PageHost.Children.Clear(); _shell.IndicatorHost.Children.Clear();
        _shell.LeavingHost.Children.Clear();
        _shell.ToolbarHost.Children.Clear();
    }

    private static (ScreenEdge Edge, bool OverTaskbar) ResolveShellDock(DeckSettings settings, CompactStyle style, Rect bounds, Rect work, double dpi)
    {
        if (style != CompactStyle.Capsule) return settings.Dock(style);
        var monitor = new DipRect(0, 0, bounds.Width / dpi, bounds.Height / dpi);
        var area = new DipRect((work.Left - bounds.Left) / dpi, (work.Top - bounds.Top) / dpi, work.Width / dpi, work.Height / dpi);
        var surface = CollapsedGeometry.Resolve(settings, style, monitor, area, dpi, panelScale: PanelScales.Factor(settings)).Surface;
        if (surface.Y - area.Y <= CollapsedHover.BridgeMaxGap) return settings.Dock(style);
        if (surface.Bottom > area.Bottom + .5) return (ScreenEdge.Bottom, true);
        return area.Bottom - surface.Bottom <= CollapsedHover.BridgeMaxGap ? (ScreenEdge.Bottom, false) : settings.Dock(style);
    }
}
