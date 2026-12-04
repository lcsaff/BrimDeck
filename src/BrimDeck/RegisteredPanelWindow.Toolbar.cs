using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginHost;
using Path = System.Windows.Shapes.Path;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private readonly RegistrationViews.VisibilityScope _toolbarVisibility = new();
    private string? _toolbarSignature;
    private double _toolbarPageWidth;
    private int _toolbarGeneration;
    private bool _toolbarRebuildQueued;
    private Action? _toolbarCleanup, _toolbarWidthUpdate;
    private double _toolbarClockWidth, _toolbarLeadingWidth, _toolbarEach;
    private int _toolbarDirect;
    private Border? _pageCapsule, _gearBadge;
    private TranslateTransform? _capsuleShift;
    private ScaleTransform? _capsuleStretch;

    internal bool KeyboardHeld=>_keyboard.Holding;
    internal bool PointerInsidePanel=>ScreenArea()?.Contains(BrimDeck.Native.WindowsHost.Cursor())==true;
    internal void FocusOwnedNavigation()
    {
        if(!Expanded || !_keyboard.Holding)return;
        var buttons=FindButtons(_shell.ToolbarHost);
        var target=buttons.FirstOrDefault(button=>AutomationProperties.GetAutomationId(button)=="panel.page."+_page)
            ?? buttons.FirstOrDefault(button=>AutomationProperties.GetAutomationId(button)=="panel.page.more");
        target?.Focus();
        static IEnumerable<Button> FindButtons(DependencyObject root)
        {
            for(int index=0;index<VisualTreeHelper.GetChildrenCount(root);index++)
            {
                var child=VisualTreeHelper.GetChild(root,index);
                if(child is Button button)yield return button;
                foreach(var found in FindButtons(child))yield return found;
            }
        }
    }
    private IDesktopPageNavigation? PageNavigation(string id)
        =>_retainedViews.TryGetValue(id,out var cached) && cached.Profile==Profile ? cached.View as IDesktopPageNavigation:null;
    private string NavigationName(RegisteredContribution entry)=>PageNavigation(entry.Contribution.Id)?.NavigationName??RegistrationViews.Title(entry);
    private FrameworkElement NavigationGlyph(RegisteredContribution entry,DesktopPagePresentation description,Button button,double scale)
    {
        if (PageNavigation(entry.Contribution.Id) is not { } navigation)
        {
            var external = _app.Plugins?.GetProvider<ExternalPluginSession>(entry.Contribution.Id, entry.Activation);
            if (external?.Manifest.Contributions.FirstOrDefault(item => item.Id == entry.Contribution.Id)?.NavigationIcon == "languages")
            {
                description = description with
                {
                    IconPath = "M2,4.25 H8.5 M5.25,2.5 V4.25 M7.5,4.25 C7,7 5,9.25 2.25,10.5 M3.5,6 C4.25,7.5 5.25,8.5 6.5,9.35 M8.25,13.5 L11.1,7.35 14,13.5 M9.38,11.1 H12.85",
                    IconSize = 16,
                    IconViewport = 16,
                    IconStrokeThickness = 1.25
                };
            }
            return PageGlyph(description, button, scale);
        }
        var icon=navigation.NavigationIcon;
        if(scale!=1)icon.LayoutTransform=new ScaleTransform(scale,scale);
        return icon;
    }
    private void PressPageNavigation(string id)
    {
        if(Expanded && _page==id && PageNavigation(id)?.PressNavigation()==true)return;
        SelectPage(id);
    }

    internal void RefreshOwnedToolbar()
    {
        if(!Expanded || _app.Exiting)return;
        _toolbarSignature=null;
        var pages=Entries(BrimDeck.PluginContracts.ContributionKind.Page);
        BuildPageToolbar(pages,pages.ToDictionary(entry=>entry.Contribution.Id,PagePresentation),PanelScales.Factor(Settings));
        RefreshUpdateBadge();
    }

    private void BuildPageToolbar(List<RegisteredContribution> pages, Dictionary<string, DesktopPagePresentation> descriptions, double scale)
    {
        var centered = _app.Plugins!.Contributions.FirstOrDefault(entry =>
            _app.Plugins.GetProvider<IDesktopToolbarContent>(entry.Contribution.Id, entry.Activation)
                ?.HasToolbarContent(entry.Contribution.Id, "center") == true);
        var signature = string.Join("|", pages.Select(page => page.Contribution.Id + page.Activation))
            + $"/{_page}/{_sharedHeader}/{scale}/{_look.Generation}/{centered?.Activation}"
            + $"/{(_page is not null && _retainedViews.TryGetValue(_page, out var retained) ? retained.View.GetHashCode() : 0)}";
        if (_toolbarSignature == signature)
        {
            double available=ToolbarSwitchRoom(_toolbarClockWidth,_toolbarLeadingWidth,scale);
            double fitted=PageSwitchFit.ButtonWidth(pages.Count,available/scale,28,24,2*PanelHeader.SwitchPadding);
            int count=PageSwitchFit.Direct(pages.Count,available/scale,fitted,40,2*PanelHeader.SwitchPadding);
            if(fitted==_toolbarEach && count==_toolbarDirect) { _toolbarWidthUpdate?.Invoke(); return; }
        }
        _toolbarCleanup?.Invoke();
        _toolbarCleanup = null;
        _toolbarSignature = signature;
        int generation = ++_toolbarGeneration;
        _toolbarPageWidth = _pageSize.Width;
        double? previousX = _capsuleShift?.X;
        double previousWidth = (_pageCapsule?.Width ?? 0) * (_capsuleStretch?.ScaleX ?? 1);
        _shell.ToolbarHost.Children.Clear();
        var bar = new Grid { Height = _sharedHeader.Height * scale };
        double clockWidth = 0;
        FrameworkElement? centeredView = null;
        if (centered is not null)
        {
            var clock = RegistrationViews.Create(_app, centered, Profile, _look, scale, group: "toolbar.center");
            clock.HorizontalAlignment = HorizontalAlignment.Center;
            clock.VerticalAlignment = VerticalAlignment.Center;
            clock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            clockWidth = clock.DesiredSize.Width;
            bar.Children.Add(clock);
            centeredView = clock;
            _toolbarVisibility.Track(_app.Plugins, centered, Profile, clock, "toolbar.center");
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, (_sharedHeader.RightMargin + PanelHeader.SettingsWidth) * scale, 0),
            MaxWidth = Math.Max(0, (_pageSize.Width - Math.Max(34 * scale, clockWidth)) / 2
                - (8 + _sharedHeader.Side + PanelHeader.SettingsWidth) * scale) };
        var actionViews=new List<(FrameworkElement View,double Limit)>();
        foreach (var entry in _app.Plugins.Contributions.Where(entry =>
            (entry.Contribution.Kind != BrimDeck.PluginContracts.ContributionKind.Page || entry.Contribution.Id == _page) &&
            _app.Plugins.GetProvider<IDesktopToolbarContent>(entry.Contribution.Id, entry.Activation)
                ?.HasToolbarContent(entry.Contribution.Id, "right") == true))
        {
            var related = entry.Contribution.Id == _page && _retainedViews.TryGetValue(entry.Contribution.Id, out var current) ? current.View : null;
            var view = RegistrationViews.Create(_app, entry, Profile, _look, scale, group: "toolbar.right", relatedView: related);
            Detach(view);
            actionViews.Add((view,view.MaxWidth));
            view.MaxWidth = Math.Min(view.MaxWidth, actions.MaxWidth);
            actions.Children.Add(view);
            _toolbarVisibility.Track(_app.Plugins, entry, Profile, view, "toolbar.right");
        }
        bar.Children.Add(actions);
        FrameworkElement? leadingView = null;
        double leadingWidth = 0;
        if (_page is not null && pages.FirstOrDefault(entry => entry.Contribution.Id == _page) is { } leadingEntry
            && _app.Plugins.GetProvider<IDesktopToolbarContent>(leadingEntry.Contribution.Id, leadingEntry.Activation)
                ?.HasToolbarContent(leadingEntry.Contribution.Id, "leading") == true)
        {
            var related = _retainedViews.TryGetValue(_page, out var leadingPage) ? leadingPage.View : null;
            leadingView = RegistrationViews.Create(_app, leadingEntry, Profile, _look, scale, group: "toolbar.leading", relatedView: related);
            Detach(leadingView);
            leadingView.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            leadingWidth = leadingView.Visibility == Visibility.Visible ? leadingView.DesiredSize.Width : 0;
            _toolbarVisibility.Track(_app.Plugins, leadingEntry, Profile, leadingView, "toolbar.leading");
        }
        double room = ToolbarSwitchRoom(clockWidth,leadingWidth,scale);
        _toolbarClockWidth=clockWidth;_toolbarLeadingWidth=leadingWidth;
        _toolbarWidthUpdate=()=>
        {
            _toolbarPageWidth=_pageSize.Width;
            actions.MaxWidth=Math.Max(0,(_pageSize.Width-Math.Max(34*scale,clockWidth))/2-(8+_sharedHeader.Side+PanelHeader.SettingsWidth)*scale);
            foreach(var (view,limit) in actionViews)view.MaxWidth=Math.Min(limit,actions.MaxWidth);
        };
        double each = PageSwitchFit.ButtonWidth(pages.Count, room / scale, 28, 24, 2 * PanelHeader.SwitchPadding);
        int direct = PageSwitchFit.Direct(pages.Count, room / scale, each, 40, 2 * PanelHeader.SwitchPadding);
        _toolbarEach=each;_toolbarDirect=direct;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var chromeContent = new Grid();
        _capsuleStretch = new ScaleTransform(); _capsuleShift = new TranslateTransform();
        var transforms = new TransformGroup(); transforms.Children.Add(_capsuleStretch); transforms.Children.Add(_capsuleShift);
        _pageCapsule = new Border { Width = each * scale, Height = _sharedHeader.ButtonHeight * scale,
            CornerRadius = new CornerRadius(_look.Corner(PanelHeader.ButtonRadius) * scale), Background = UI.Brush(_look.Current["fillSelected"].ToString()),
            IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = transforms };
        chromeContent.Children.Add(_pageCapsule); chromeContent.Children.Add(row);
        Button? selected = null;
        for (int index = 0; index < direct; index++)
        {
            var page = pages[index];
            var button = PageButton(page, descriptions[page.Contribution.Id], each * scale, scale);
            button.Margin = new Thickness(index == 0 ? 0 : scale, 0, 0, 0);
            row.Children.Add(button);
            if (page.Contribution.Id == _page) selected = button;
        }
        if (direct < pages.Count)
        {
            var overflow = pages.Skip(direct).ToList();
            var chosen = overflow.FirstOrDefault(page => page.Contribution.Id == _page);
            var more = new Button { Style = (Style)FindResource("PanelIconButton"), Width = 40 * scale,
                Height = _sharedHeader.ButtonHeight * scale, Margin = new Thickness(direct == 0 ? 0 : scale, 0, 0, 0),
                Foreground = UI.Brush(chosen is null ? _look.Secondary : _look.Primary) };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(chosen is null ? new TextBlock { Text = "···", FontFamily = Fonts.Panel, FontSize = 16 * scale,
                Width = 16 * scale, TextAlignment = TextAlignment.Center } : NavigationGlyph(chosen,descriptions[chosen.Contribution.Id], more, scale));
            content.Children.Add(new Path { Data = System.Windows.Media.Geometry.Parse("M .5,.5 L 3.5,3.5 L 6.5,.5"), Stroke = UI.Brush(_look.Secondary),
                StrokeThickness = 1.2 * scale, Width = 7 * scale, Height = 4 * scale, Stretch = Stretch.Fill,
                Margin = new Thickness(3 * scale, scale, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            more.Content = content;
            AutomationProperties.SetName(more, chosen is null ? Loc.T("更多页面", "More pages") : Loc.T("更多页面：", "More pages: ") + NavigationName(chosen));
            AutomationProperties.SetAutomationId(more, "panel.page.more");
            more.Click += (_, _) =>
            {
                if (more.ContextMenu is { IsOpen: true } old) { old.IsOpen = false; return; }
                var menu = new ContextMenu { PlacementTarget = more, Placement = PlacementMode.Bottom,
                    Style = (Style)FindResource("MediaSourceMenu") };
                foreach (var page in overflow)
                {
                    var item = new MenuItem { Header = NavigationName(page), IsCheckable = true,
                        IsChecked = page.Contribution.Id == _page, Icon = NavigationGlyph(page,descriptions[page.Contribution.Id], more, scale) };
                    item.Click += (_, _) => PressPageNavigation(page.Contribution.Id);
                    menu.Items.Add(item);
                }
                more.ContextMenu = menu; menu.IsOpen = true;
            };
            row.Children.Add(more);
            if (chosen is not null) selected = more;
        }
        _pageCapsule.Visibility = selected is null ? Visibility.Hidden : Visibility.Visible;
        if (selected is not null)
        {
            double x = row.Children.Cast<FrameworkElement>().TakeWhile(button => button != selected).Sum(button => button.Width + button.Margin.Left)
                + selected.Margin.Left;
            double width = selected.Width;
            _pageCapsule.Width = width;
            _capsuleShift.X = x;
            if (Expanded && !_settingsPreview && Settings.Animations && previousX is { } from && Math.Abs(from - x) > .5)
            {
                _capsuleShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, x, TimeSpan.FromMilliseconds(Soft.Choose))
                    { EasingFunction = Soft.Follow, FillBehavior = FillBehavior.Stop });
                if (StretchGlide.From(previousWidth, width) is { } stretch)
                    _capsuleStretch.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(stretch, 1, TimeSpan.FromMilliseconds(Soft.Choose))
                        { EasingFunction = Soft.Follow, FillBehavior = FillBehavior.Stop });
            }
        }
        var navigationChrome = new Border { Child = chromeContent, Background = UI.Brush(_look.Current["switchFill"].ToString()),
            CornerRadius = new CornerRadius(_look.Corner(PanelHeader.SwitchRadius) * scale), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(_sharedHeader.Side * scale, 0, 0, 0),
            Padding = new Thickness(PanelHeader.SwitchPadding * scale), Height = _sharedHeader.SwitchHeight * scale };
        bar.Children.Add(navigationChrome);
        if (leadingView is not null)
        {
            double switchWidth = PageSwitchFit.Width(direct, direct < pages.Count, each, 40, 2 * PanelHeader.SwitchPadding) * scale;
            bar.Children.Add(new Border { Child = leadingView, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(_sharedHeader.Side * scale + switchWidth + (pages.Count <= 1 ? 4 : 11) * scale,0,0,0) });
            void LeadingChanged()
            {
                if (generation != _toolbarGeneration || _toolbarRebuildQueued) return;
                leadingView.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                double width = leadingView.Visibility == Visibility.Visible ? leadingView.DesiredSize.Width : 0;
                if (Math.Abs(width - leadingWidth) < .5) return;
                _toolbarRebuildQueued = true;
                Dispatcher.BeginInvoke(() =>
                {
                    _toolbarRebuildQueued = false;
                    if (generation != _toolbarGeneration || !Expanded || _app.Exiting) return;
                    _toolbarSignature = null;
                    var current = Entries(BrimDeck.PluginContracts.ContributionKind.Page);
                    BuildPageToolbar(current,current.ToDictionary(entry=>entry.Contribution.Id,PagePresentation),scale);
                },System.Windows.Threading.DispatcherPriority.Loaded);
            }
            DependencyPropertyChangedEventHandler visibleChanged = (_,_) => LeadingChanged();
            SizeChangedEventHandler sizeChanged = (_,_) => LeadingChanged();
            leadingView.IsVisibleChanged += visibleChanged;
            leadingView.SizeChanged += sizeChanged;
            _toolbarCleanup += () => { leadingView.IsVisibleChanged -= visibleChanged; leadingView.SizeChanged -= sizeChanged; };
        }
        bool hideClock=_page is not null && _retainedViews.TryGetValue(_page,out var statePage)
            && statePage.View is IDesktopToolbarState {HideClock:true};
        if(centeredView is not null && hideClock)centeredView.Visibility=Visibility.Collapsed;
        if(_page is not null && pages.FirstOrDefault(entry=>entry.Contribution.Id==_page) is {} overlayEntry
            && _app.Plugins.GetProvider<IDesktopToolbarContent>(overlayEntry.Contribution.Id,overlayEntry.Activation)
                ?.HasToolbarContent(overlayEntry.Contribution.Id,"overlay")==true)
        {
            var related=_retainedViews.TryGetValue(_page,out var overlayPage)?overlayPage.View:null;
            var overlay=RegistrationViews.Create(_app,overlayEntry,Profile,_look,scale,group:"toolbar.overlay",relatedView:related);
            Detach(overlay);bar.Children.Add(overlay);
            _toolbarVisibility.Track(_app.Plugins,overlayEntry,Profile,overlay,"toolbar.overlay");
        }
        if (_page is not null && pages.FirstOrDefault(entry => entry.Contribution.Id == _page) is { } replacementEntry
            && _app.Plugins.GetProvider<IDesktopToolbarContent>(replacementEntry.Contribution.Id, replacementEntry.Activation)
                ?.HasToolbarContent(replacementEntry.Contribution.Id, "replacement") == true)
        {
            var related = _retainedViews.TryGetValue(_page, out var retainedPage) ? retainedPage.View : null;
            var replacement = RegistrationViews.Create(_app, replacementEntry, Profile, _look, scale,
                group: "toolbar.replacement", relatedView: related);
            Detach(replacement);
            bar.Children.Add(replacement);
            _toolbarVisibility.Track(_app.Plugins, replacementEntry, Profile, replacement, "toolbar.replacement");
            void FollowReplacement()
            {
                bool replaces = replacement.Visibility == Visibility.Visible;
                navigationChrome.Visibility = replaces ? Visibility.Collapsed : Visibility.Visible;
                if (centeredView is not null) centeredView.Visibility = replaces || hideClock ? Visibility.Collapsed : Visibility.Visible;
            }
            DependencyPropertyChangedEventHandler replacementChanged = (_,_) => FollowReplacement();
            replacement.IsVisibleChanged += replacementChanged;
            _toolbarCleanup += () => replacement.IsVisibleChanged -= replacementChanged;
            FollowReplacement();
        }
        var gearContent = new Grid();
        gearContent.Children.Add(new TextBlock { Text = "\uE713", FontFamily = Fonts.IconMdl2, FontSize = PanelHeader.GearSize * scale });
        _gearBadge = new Border { Width = 4 * scale, Height = 4 * scale, CornerRadius = new CornerRadius(2 * scale),
            Background = UI.Brush(_look.Accent), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -scale, -scale, 0), Visibility = Visibility.Collapsed };
        gearContent.Children.Add(_gearBadge);
        var gear = new Button { Style = (Style)FindResource("PanelSettingsButton"), Width = PanelHeader.SettingsWidth * scale,
            Height = _sharedHeader.SettingsHeight * scale, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, _sharedHeader.RightMargin * scale, 0),
            Content = gearContent, ToolTip = Loc.T("设置", "Settings") };
        AutomationProperties.SetName(gear, Loc.T("设置", "Settings"));
        AutomationProperties.SetAutomationId(gear, "panel.settings");
        gear.Click += (_, _) => _app.OpenSettings();
        bar.Children.Add(gear);
        if(_page is not null && descriptions.TryGetValue(_page,out var selectedDescription) && selectedDescription.SuppressNavigationToolTips)
        {
            foreach(var button in row.Children.OfType<Button>())ToolTipService.SetIsEnabled(button,false);
            if(centeredView is not null)ToolTipService.SetIsEnabled(centeredView,false);
        }
        _shell.ToolbarHost.Children.Add(bar);
    }

    private double ToolbarSwitchRoom(double clockWidth,double leadingWidth,double scale)
        =>(_pageSize.Width-(clockWidth>0?clockWidth:34*scale))/2-(8+_sharedHeader.Side)*scale
            -(leadingWidth>0?leadingWidth+11*scale:0);

    private Button PageButton(RegisteredContribution page, DesktopPagePresentation description, double width, double scale)
    {
        var button = new Button { Style = (Style)FindResource("PanelIconButton"), Width = width,
            Height = _sharedHeader.ButtonHeight * scale, ToolTip = NavigationName(page),
            Foreground = UI.Brush(page.Contribution.Id == _page ? _look.Primary : _look.Secondary) };
        AutomationProperties.SetName(button, NavigationName(page));
        AutomationProperties.SetAutomationId(button, "panel.page." + page.Contribution.Id);
        button.Resources["PanelR5"]=new CornerRadius(_look.Corner(PanelHeader.ButtonRadius)*scale);
        button.Content = NavigationGlyph(page,description, button, scale);
        button.Click += (_, _) => PressPageNavigation(page.Contribution.Id);
        return button;
    }

    private FrameworkElement PageGlyph(DesktopPagePresentation description, Button button, double scale)
    {
        if (description.IconPath is not { Length: > 0 } path)
            return new TextBlock { Text = description.IconText ?? "·", FontSize = 12 * scale,
                FontFamily = description.IconFontFamily is { } font ? new FontFamily(font) : Fonts.Panel };
        var glyph = new Path { Data = System.Windows.Media.Geometry.Parse(path), StrokeThickness = description.IconStrokeThickness,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = description.IconRoundCaps ? PenLineCap.Round : PenLineCap.Flat,
            StrokeEndLineCap = description.IconRoundCaps ? PenLineCap.Round : PenLineCap.Flat };
        glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding(nameof(Foreground)) { Source = button });
        var canvas = new Canvas { Width = description.IconViewport, Height = description.IconViewport };
        canvas.Children.Add(glyph);
        return new Viewbox { Width = description.IconSize * scale, Height = description.IconSize * scale, Child = canvas };
    }
}
