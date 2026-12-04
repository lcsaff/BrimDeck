using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class SettingsWindow : Window, IKeepsAppFonts
{
    private readonly App _app;
    private readonly ComboBox _profiles = new() { MinWidth = 180, DisplayMemberPath = nameof(DeckProfile.Name) };
    private readonly RegistrationViews.VisibilityScope _settingsVisibility = new();
    private readonly TextBlock _saveStatus = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    internal SettingsWindow(App app)
    {
        _app = app;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        BuildSettingsWindow();
    }

    internal void OpenUpdates()
    {
        OpenSettingsRoute("settings.about", null);
        _aboutUpdateView?.Root.BringIntoView();
    }

    private readonly StackPanel _navigation = new() { Margin = new Thickness(8, 4, 4, 12) };
    private readonly ContentControl _navigationFooter = new() { Margin = new Thickness(8, 6, 8, 8), Focusable = false,
        HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private NavigationEntry[] _navigationEntries = [];
    private readonly Dictionary<string, Button> _navigationButtons = new(StringComparer.Ordinal);
    private readonly StackPanel _settingsBody = new() { Margin = new Thickness(4) };
    private readonly TextBox _settingsSearch = new();
    private ScrollViewer _settingsScroll = null!;
    private string _settingsPage = "settings.general";
    private string? _settingsLanguage;
    private string? _settingsFont;
    private Guid _settingsProfile;
    private bool? _settingsDark;
    private RegisteredContribution? _displayedSettingsForm;
    private readonly Dictionary<string, (Guid Activation, JsonNode? State)> _placedFormStates = [];
    private Border _settingsFrame = null!;

    private void BuildSettingsWindow()
    {
        Style = (Style)FindResource(typeof(Window));
        Title = Loc.T("BrimDeck 设置", "BrimDeck Settings");
        var (_, work, scale) = Native.WindowsHost.CursorScreen();
        double fitWidth = Math.Max(240, work.Width / scale - 24), fitHeight = Math.Max(240, work.Height / scale - 24);
        MinWidth = Math.Min(840, fitWidth);
        MinHeight = Math.Min(640, fitHeight);
        Width = Math.Clamp(_app.Settings.SettingsWindowWidth ?? 960, MinWidth, fitWidth);
        Height = Math.Clamp(_app.Settings.SettingsWindowHeight ?? 780, MinHeight, fitHeight);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (_app.Settings.SettingsWindowMaximized) WindowState = WindowState.Maximized;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Native.SettingsChrome.Apply(this);
        using (_app.Settings.SettingsFollowsFont ? null : Fonts.Plain()) Fonts.Publish(Resources);
        var outer = new Grid();
        outer.SetResourceReference(BackgroundProperty, "SettingsSurface");
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        outer.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new Grid();
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition());
        sidebar.SetResourceReference(BackgroundProperty, "SettingsSidebar");
        var brand = Brand();
        sidebar.Children.Add(brand);
        var searchField = BuildSettingsSearchField();
        Grid.SetRow(searchField, 1);
        sidebar.Children.Add(searchField);
        var navigationScroll = new ScrollViewer { Content = _navigation, Focusable = false, Margin = new Thickness(4, -4, 0, 0),
            Style = (Style)FindResource("SettingsPageScrollViewer"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(navigationScroll, 2);
        sidebar.Children.Add(navigationScroll);
        AutomationProperties.SetAutomationId(navigationScroll, "settings.navigationScroll");
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_navigationFooter, 3);
        sidebar.Children.Add(_navigationFooter);
        outer.Children.Add(sidebar);
        var divider = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Right };
        divider.SetResourceReference(BackgroundProperty, "SettingsDivider");
        outer.Children.Add(divider);

        var main = new DockPanel { Margin = new Thickness(32, 56, 32, 22), MaxWidth = 858 };
        AutomationProperties.SetAutomationId(main, "settings.main");
        Grid.SetColumn(main, 1);
        var captionHost = new DockPanel { Height = 40, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(18, 0, 6, 0), LastChildFill = false };
        Grid.SetColumn(captionHost, 1);
        var caption = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(caption, Dock.Right);
        captionHost.Children.Add(caption);
        AddCaption("M 1,6 L 11,6", Loc.T("最小化", "Minimize"), () => SystemCommands.MinimizeWindow(this));
        var maximize = AddCaption("M 1,1 L 11,1 L 11,11 L 1,11 Z", Loc.T("最大化或还原", "Maximize or restore"), () =>
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        });
        AddCaption("M 1,1 L 11,11 M 11,1 L 1,11", Loc.T("关闭设置", "Close settings"), Close, "SettingsCloseButton");
        StateChanged += (_, _) =>
        {
            _settingsFrame.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 0 : 1);
            ((Path)maximize.Content).Data = Geometry.Parse(WindowState == WindowState.Maximized
                ? "M 4,1 L 11,1 L 11,8 M 1,4 L 8,4 L 8,11 L 1,11 Z" : "M 1,1 L 11,1 L 11,11 L 1,11 Z");
        };
        _saveStatus.Margin = new Thickness(4, 4, 4, 14);
        _saveStatus.FontSize = 12;
        DockPanel.SetDock(_saveStatus, Dock.Top);
        main.Children.Add(_saveStatus);
        _settingsScroll = new ScrollViewer { Content = _settingsBody, Focusable = false,
            Style = (Style)FindResource("SettingsPageScrollViewer"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 4, 0), Margin = new Thickness(0, 0, -16, 0) };
        AutomationProperties.SetAutomationId(_settingsScroll, "settings.contentScroll");
        main.Children.Add(_settingsScroll);
        outer.Children.Add(main);
        outer.Children.Add(captionHost);
        _settingsFrame = new Border { Child = outer, BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 0 : 1), Focusable = true, FocusVisualStyle = null };
        _settingsFrame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        KeyboardNavigation.SetIsTabStop(_settingsFrame, false);
        RadioGroups.Use(); RadioGroups.SetEnabled(_settingsFrame, true);
        EmptyClickFocus.Attach(this, () => _settingsFrame);
        Content = _settingsFrame;
        SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(this, _settingsDark == true);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemThemeChanged;
        _app.Updates.Changed += UpdatesChanged;
        Closed += (_, _) => _app.Updates.Changed -= UpdatesChanged;
        Loaded += (_, _) => { if (!_app.Offline) _ = CheckUpdatesOnOpenAsync(); };
        Deactivated += (_, _) => { EndAppDrag(false); QueuePreviewDismissal(); };
        Closed += (_, _) => { EndAppDrag(false, false); EndPreview(); };
        PreviewMouseDown += (_, args) => DismissPreviewOutsideControl(args.OriginalSource);
        DismissPreviewOnCaptionPress();
        Closing += (_, _) =>
        {
            if (_app.Exiting) return;
            var size = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
            if (size.IsEmpty || size.Width <= 0 || size.Height <= 0) return;
            _app.Settings.SettingsWindowWidth = size.Width;
            _app.Settings.SettingsWindowHeight = size.Height;
            _app.Settings.SettingsWindowMaximized = WindowState == WindowState.Maximized;
            _app.QueueSave();
        };
        Refresh(true);
        return;

        Button AddCaption(string icon, string title, Action action, string style = "SettingsButton")
        {
            var path = new Path { Data = Geometry.Parse(icon), Width = 12, Height = 12, StrokeThickness = 1.4, Stretch = Stretch.None,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            var button = new Button { Content = path, ToolTip = title, Width = 42, Height = 32, Padding = new Thickness(0),
                Margin = new Thickness(1, 4, 0, 0), Style = (Style)FindResource(style) };
            AutomationProperties.SetName(button, title);
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            button.Click += (_, _) => action();
            caption.Children.Add(button);
            return button;
        }
    }

    private static StackPanel Brand()
    {
        var brand = new StackPanel { Margin = new Thickness(24, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { FontFamily = Fonts.PlainOf(UiFontRole.Text), FontSize = 24, Margin = new Thickness(0, 0, 11, 0) };
        name.SetResourceReference(FontFamilyProperty, Fonts.ResourceKey(UiFontRole.Text));
        name.Inlines.Add(new Run("Brim") { FontWeight = FontWeights.SemiBold });
        var deck = new Run("Deck") { FontWeight = FontWeights.Light };
        deck.SetResourceReference(TextElement.ForegroundProperty, "SettingsBrandDeck");
        name.Inlines.Add(deck);
        AutomationProperties.SetName(name, "BrimDeck");
        var mark = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        mark.Children.Add(name);
        mark.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = UI.Brush("#E5A385"), Margin = new Thickness(0, 3, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false });
        brand.Children.Add(mark);
        brand.Children.Add(new Border { Width = 30, Height = 1, Margin = new Thickness(1, 7, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Background = new LinearGradientBrush(Color.FromRgb(124, 124, 139), Colors.Transparent, 0) });
        return brand;
    }

    private void SystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(() => { if (IsLoaded) Refresh(false); });
    }

    private static readonly int[] LegacyPluginPageOrder = [3, 4, 5, 6, 15, 9, 10, 17, 13, 14, 18, 12, 19, 20, 21, 22, 23, 24];

    private RegisteredContribution[] SettingsForms() => _app.Plugins?.Contributions
        .Where(item => item.Contribution.Kind == ContributionKind.Settings)
        .OrderBy(item => Array.FindIndex(LegacyPluginPageOrder, page =>
            _app.OfficialCatalog.GetValueOrDefault(item.PluginId)?.Plugin?.SettingsAliases?.GetValueOrDefault($"legacy:{page}") == item.Contribution.Id) is var index
                && index >= 0 ? index : int.MaxValue)
        .ThenBy(item => item.Contribution.Id, StringComparer.Ordinal).ToArray() ?? [];

    internal void Refresh(bool structureChanged)
    {
        var settings = _app.Settings;
        bool dark = SettingsPalette.IsDark(settings.Theme);
        string windowFont = settings.SettingsFollowsFont ? settings.UiFont : "";
        bool styleChanged = _settingsDark != dark || _settingsLanguage != settings.Language || _settingsFont != windowFont;
        bool profileChanged = _settingsProfile != settings.CurrentProfile;
        var pages = SettingsPages();
        var currentForm = pages.FirstOrDefault(item => item.Page.Id == _settingsPage)?.Registration;
        bool sameForm = currentForm is not null && _displayedSettingsForm is { } old && currentForm.Activation == old.Activation
            && JsonNode.DeepEquals(old.Contribution.State, currentForm.Contribution.State);
        bool formChanged = !sameForm && (currentForm is not null || _displayedSettingsForm is not null);
        bool placedFormChanged = _placedFormStates.Any(pair =>
            _app.Plugins?.Contributions.FirstOrDefault(item => item.Contribution.Id == pair.Key) is not { } current
            || current.Activation != pair.Value.Activation || !JsonNode.DeepEquals(current.Contribution.State, pair.Value.State));
        if (!structureChanged && !styleChanged && !profileChanged && !formChanged && !placedFormChanged)
        {
            RefreshPluginManagement();
            return;
        }
        _settingsLanguage = settings.Language;
        _settingsFont = windowFont;
        _settingsProfile = settings.CurrentProfile;
        if (styleChanged)
        {
            _settingsDark = dark;
            var palette = new SettingsPalette(dark);
            palette.Apply(Resources);
            Resources["SettingsSidebar"] = UI.Brush(palette.Sidebar);
            Resources["SettingsDivider"] = UI.Brush(palette.Divider);
            Resources["SettingsRowDivider"] = UI.Brush(palette.RowDivider);
            Resources["SettingsBrandDeck"] = UI.Brush(dark ? "#C5C5CB" : "#565661");
            Resources["SettingsTextTertiary"] = UI.Brush(palette.Tertiary);
            Background = UI.Brush(palette.Surface);
            Foreground = UI.Brush(palette.Primary);
            using (settings.SettingsFollowsFont ? null : Fonts.Plain())
            {
                Fonts.Publish(Resources);
                FontFamily = Fonts.Of(UiFontRole.Panel);
            }
            Title = Loc.T("BrimDeck 设置", "BrimDeck Settings");
            Native.SettingsChrome.SetTheme(this, dark);
            PaletteChanged?.Invoke();
        }
        if (ResolveCoreSettingsRoute(_settingsPage) is null && currentForm is null) _settingsPage = "settings.general";
        if (structureChanged || styleChanged) BuildSettingsNavigation(pages);
        if (sameForm && !profileChanged && !placedFormChanged && _settingsBody.Children.OfType<IExternalPluginView>().SingleOrDefault() is { } externalPage)
        {
            externalPage.UpdatePresentation(null, new SettingsPalette(dark));
            return;
        }
        if (!sameForm || profileChanged || styleChanged || placedFormChanged) ShowSettingsPage(_settingsPage, scrollToTop: false);
    }

    private sealed record NavigationEntry(string Id, string Title, string TitleEn, int Icon, string Keywords,
        string? SectionId = null, string? SectionTitle = null, SettingsRoute? Route = null, int? LegacyPage = null)
    {
        public string Label => Loc.T(Title, TitleEn);
        public bool ShowInNavigation => Route?.Page.ShowInNavigation ?? true;
        public string ContentTitle => Route is { Page: var page }
            ? Loc.T(page.ContentTitle ?? Title, page.ContentTitleEn ?? TitleEn) : Label;
    }

    private static readonly NavigationEntry[] CoreNavigation =
    [
        new("settings.general", "常规", "General", 0, "启动 开机 自启动 托盘 资源 省资源 平衡 流畅 语言 字体 缩放 透明度 悬停 延迟 动画 置顶 穿透 捕获 全屏 最大化 无边框 独占 重叠 后方 窗口规则 startup fullscreen maximized borderless exclusive occupied background rules language theme font scale transparency hover delay animation capture topmost", LegacyPage: 0),
        new("settings.appearance", "收起外观", "Collapsed view", 1, "外观 刘海 胶囊 指示条 时间 大小 位置 锚点 appearance notch capsule indicator clock size position anchor", LegacyPage: 1),
        new("settings.expanded", "展开外观", "Expanded view", 2, "页面 布局 滚轮 右键 pages layout wheel right click", LegacyPage: 2),
        new("settings.theme", "面板主题", "Panel theme", 8, "颜色 配色 白天 夜晚 渐变 动效 自定义 colors accents daytime night gradients motion custom", LegacyPage: 8),
        new("settings.hotkeys", "快捷键", "Shortcuts", 11, "键盘 热键 组合键 keyboard hotkeys", LegacyPage: 11),
        new("settings.profiles", "显示器与配置", "Displays and profiles", 16, "屏幕 方案 配置 规则 重命名 复制 备份 导入 导出 screen rules profiles monitors backup import export", LegacyPage: 16),
        new("settings.plugins", "插件管理", "Plugin management", 20, "安装插件 启用 禁用 卸载 管理插件 install plugin enable disable uninstall ZIP"),
        new("settings.about", "关于 BrimDeck", "About BrimDeck", 7, "更新 版本 许可证 update version license", LegacyPage: 7)
    ];

    internal static string? ResolveCoreSettingsRoute(string id) => CoreNavigation.FirstOrDefault(entry =>
        entry.Id == id || entry.LegacyPage is int page && id == $"legacy:{page}")?.Id;

    private void BuildSettingsNavigation(SettingsRoute[] pages)
    {
        var entries = new List<NavigationEntry>(CoreNavigation);
        var packages = _app.Plugins?.Plugins.ToDictionary(plugin => plugin.Id, StringComparer.Ordinal);
        foreach (var route in pages)
        {
            var item = route.Registration;
            var page = route.Page;
            var manifest = _app.OfficialCatalog.GetValueOrDefault(item.PluginId)?.Plugin;
            var package = packages?.GetValueOrDefault(item.PluginId);
            string packageTitle = manifest?.Name ?? package?.Name ?? item.PluginId;
            string packageTitleEn = manifest?.NameEn ?? package?.NameEn ?? packageTitle;
            var section = _app.Plugins?.GetProvider<IDesktopSettingsNavigationSection>(item.Contribution.Id, item.Activation)
                ?.SettingsNavigationSection(item.Contribution.Id);
            var sectionTitle = Loc.T(section?.Title ?? packageTitle, section?.TitleEn ?? packageTitleEn);
            int icon = page.LegacyAliases.Where(alias => alias.StartsWith("legacy:", StringComparison.Ordinal))
                .Select(alias => int.TryParse(alias.AsSpan(7), out int number) ? number : -1).FirstOrDefault(-1);
            string keywords = $"{item.PluginId} {packageTitle} {packageTitleEn} {section?.Title} {section?.TitleEn} {string.Join(" ", page.LegacyAliases)}";
            entries.Add(new(page.Id, page.Title, page.TitleEn, icon, keywords, section?.Id ?? item.PluginId, sectionTitle, route));
        }
        _navigationEntries = entries.ToArray();
        _navigationFooter.Content = NavigationButton(CoreNavigation.Single(entry => entry.Id == "settings.about"));
        RebuildSearchIndex(pages);
        RenderSettingsNavigation();
    }

    private void RenderSettingsNavigation()
    {
        _navigation.Children.Clear();
        _navigationButtons.Clear();
        _navigationButtons.Add("settings.about", (Button)_navigationFooter.Content);
        if (ShowSearchResults()) return;
        void Heading(string text, double top, bool group = false)
        {
            var heading = new TextBlock { Text = text, FontSize = group ? 11.5 : 10.5,
                FontWeight = group ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(12, top, 0, 8) };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextTertiary");
            _navigation.Children.Add(heading);
        }

        Heading(Loc.T("宿主核心", "Host core"), 0, true);
        string? section = null;
        foreach (var entry in _navigationEntries.Where(entry => entry.ShowInNavigation && entry.Id != "settings.about"))
        {
            if (entry.SectionId is not null && section != entry.SectionId)
            {
                if (section is null) Heading(Loc.T("插件设置", "Plugin settings"), 20, true);
                Heading(entry.SectionTitle!, section is null ? 0 : 12);
                section = entry.SectionId;
            }
            var button = NavigationButton(entry);
            _navigation.Children.Add(button);
            _navigationButtons.Add(entry.Id, button);
        }
    }

    private Button NavigationButton(NavigationEntry entry)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = DevNavigationIcon(entry.Icon, TextSecondary);
        icon.Margin = new Thickness(0, 0, 10, 0);
        row.Children.Add(icon);
        var label = new TextBlock { Text = entry.Label, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        var button = new Button { Content = row, Style = (Style)FindResource("SettingsNav"), ToolTip = entry.Label,
            Margin = new Thickness(0, 0, 0, 4), Tag = _settingsPage == entry.Id ? "Selected" : null };
        if (entry.Id == "settings.about")
        {
            _updateBadge = UpdateBadge();
            _updateBadge.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(_updateBadge, 2);
            row.Children.Add(_updateBadge);
            button.Padding = new Thickness(8, 0, 6, 0);
            icon.Margin = new Thickness(0, 0, 6, 0);
        }
        AutomationProperties.SetName(button, entry.Label);
        AutomationProperties.SetAutomationId(button, entry.Id);
        StyleNavigation(button, _settingsPage == entry.Id);
        button.Click += (_, _) => OpenSettingsRoute(entry.Id, null);
        return button;
    }

    private void ShowSettingsPage(string id, bool scrollToTop = true)
    {
        _settingsPage = id;
        _displayedSettingsForm = null;
        _placedFormStates.Clear();
        double offset = _settingsScroll.VerticalOffset;
        foreach (var button in _navigationButtons.Values)
        {
            button.Tag = AutomationProperties.GetAutomationId(button) == id ? "Selected" : null;
            StyleNavigation(button, Equals(button.Tag, "Selected"));
        }
        if(scrollToTop)Dispatcher.InvokeAsync(()=>
        {
            if (_settingsPage == id) _navigationButtons.GetValueOrDefault(id)?.BringIntoView();
        },System.Windows.Threading.DispatcherPriority.Loaded);
        var focused = Keyboard.FocusedElement as DependencyObject;
        bool returnFocus = focused is not null && _settingsBody.IsAncestorOf(focused);
        string focusId = returnFocus ? AutomationProperties.GetAutomationId(focused!) : "";
        DisposeCustomViews(_settingsBody);
        _settingsBody.Children.Clear();
        if (scrollToTop) _settingsScroll.ScrollToTop();
        var settings = _app.Settings;
        var registrations = _app.Plugins?.Contributions.ToArray() ?? [];
        var controls = new FormControls(this);
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, id == "settings.about" ? 10 : 20), LastChildFill = true };
        var entry = _navigationEntries.FirstOrDefault(entry => entry.Id == id);
        var title = entry?.ContentTitle ?? id;
        _settingsBody.Children.Add(heading);
        heading.Children.Add(id == "settings.about" ? Wordmark(28) : new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.SemiBold });
        switch (id)
        {
            case "settings.general":
                _settingsBody.Children.Add(CollectDev(General));
                break;
            case "settings.appearance":
                _settingsBody.Children.Add(CollectDev(() => CollapsedDev(registrations)));
                break;
            case "settings.expanded":
                _settingsBody.Children.Add(CollectDev(() => ExpandedDev(registrations)));
                break;
            case "settings.theme":
                _settingsBody.Children.Add(CollectDev(() => ThemesDev(registrations)));
                break;
            case "settings.hotkeys":
                _settingsBody.Children.Add(CollectDev(HotkeysSettings));
                break;
            case "settings.profiles":
                _settingsBody.Children.Add(CollectDev(ProfilesSettings));
                break;
            case "settings.plugins":
                _settingsBody.Children.Add(PluginManagementContent());
                break;
            case "settings.about":
                _settingsBody.Children.Add(CollectDev(About));
                break;
            default:
                if (entry?.Route is { } page)
                {
                    var item = registrations.FirstOrDefault(item => item.Contribution.Id == page.Registration.Contribution.Id
                        && item.Activation == page.Registration.Activation);
                    if (item is null) break;
                    _displayedSettingsForm = item;
                    _settingsBody.Children.Add(CreateSettingsForm(item, page.Page.Group));
                    var pending = registrations.Where(entry => entry.Contribution.Kind == ContributionKind.Settings
                        && !_placedFormStates.ContainsKey(entry.Contribution.Id))
                        .SelectMany(entry => RegistrationViews.SettingsPlacements(_app, entry)
                            .Where(placement => placement.Page == id || placement.Page == item.Contribution.Id)
                            .Select(placement => (entry, placement)))
                        .OrderBy(pair => pair.placement.Order).ToArray();
                    foreach (var target in pending)
                    {
                        _placedFormStates[target.entry.Contribution.Id] = (target.entry.Activation, target.entry.Contribution.State?.DeepClone());
                        _settingsBody.Children.Add(CreateSettingsForm(target.entry, target.placement.Group));
                    }
                }
                break;
        }
        if (CanResetCorePage(id) || SettingsResetTargets(id).Any())
        {
            var reset = new Button { Content = Loc.T("恢复默认", "Restore defaults"), FontSize = 11,
                Style = (Style)FindResource("SettingsButton") };
            AutomationProperties.SetAutomationId(reset, "settings.reset");
            reset.Click += (_, _) => ResetSettingsPage(id, Confirm(Loc.T("恢复默认", "Restore defaults"),
                ResetSettingsMessage(id), Loc.T("恢复默认", "Restore defaults"), danger: false));
            DockPanel.SetDock(reset, Dock.Right);
            heading.Children.Insert(0, reset);
        }
        if (id.StartsWith("settings.", StringComparison.Ordinal))
            foreach (var panel in _settingsBody.Children.OfType<StackPanel>()) RestoreDevGroups(panel);
        if (!scrollToTop) Dispatcher.InvokeAsync(() =>
        {
            if (_settingsPage == id) _settingsScroll.ScrollToVerticalOffset(offset);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        if (returnFocus) Dispatcher.InvokeAsync(() =>
        {
            if (_settingsPage != id) return;
            var target = focusId.Length == 0 ? null : FindSettingsControl(_settingsBody, focusId);
            target ??= _navigationButtons.GetValueOrDefault(id);
            target?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void AddPlacedForms(Panel panel, IEnumerable<RegisteredContribution> registrations, string page, string groupId)
    {
        var forms = from item in registrations
                    where item.Contribution.Kind == ContributionKind.Settings
                    from placement in RegistrationViews.SettingsPlacements(_app, item)
                    where placement.Page == page && placement.Group == groupId
                    orderby placement.Order, item.Contribution.Id
                    select item;
        foreach (var item in forms)
        {
            _placedFormStates[item.Contribution.Id] = (item.Activation, item.Contribution.State?.DeepClone());
            panel.Children.Add(CreateSettingsForm(item, groupId));
        }
    }

    private void SelectSettingsProfile(object sender, SelectionChangedEventArgs args)
    {
        if (_profiles.SelectedItem is DeckProfile selection) _app.SelectManagedProfile(selection.Id);
    }

    private FrameworkElement CreateSettingsForm(RegisteredContribution item, string group)
    {
        var profile = _app.Settings.CurrentProfile;
        var view = RegistrationViews.Create(_app, item, profile, PanelTheme.Main, controls: new FormControls(this), group: group,
            coverSource: _app.Plugins?.GetProvider<IDesktopCoverSource>());
        if (AutomationProperties.GetAutomationId(view).Length == 0)
            AutomationProperties.SetAutomationId(view, item.Contribution.Id);
        _settingsVisibility.Track(_app.Plugins, item, profile, view, group);
        return view;
    }

    private static void DisposeCustomViews(DependencyObject parent)
    {
        if(parent is ExternalPluginWebView web){web.Dispose();return;}
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)DisposeCustomViews(VisualTreeHelper.GetChild(parent,i));
    }

    internal bool OpenSettingsRoute(string id, string? controlName)
    {
        if (ResolveCoreSettingsRoute(id) is { } core)
            id = core;
        else
        {
            if (!TryResolveRegisteredSettingsRoute(_app, id, out var route, out var control)) return false;
            id = route;
            controlName ??= control;
        }
        if (_settingsSearch.Text.Length > 0) _settingsSearch.Clear();
        ShowSettingsPage(id);
        Dispatcher.InvokeAsync(() =>
        {
            if (_settingsPage != id) return;
            if (controlName is null || NavigateSettingsControl(_settingsBody, controlName)) return;
            if ((LogicalTreeHelper.FindLogicalNode(_settingsBody, controlName) as FrameworkElement
                ?? FindSettingsControl(_settingsBody, controlName)) is { } control)
            {
                control.BringIntoView();
                if (!control.Focus()) control.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                if (Keyboard.FocusedElement is FrameworkElement focused && control.IsAncestorOf(focused))
                    focused.BringIntoView();
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        return true;
    }

    private static bool NavigateSettingsControl(DependencyObject root,string name)
    {
        if(root is IDesktopSettingsNavigation navigation&&navigation.NavigateSettingsControl(name))return true;
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if(NavigateSettingsControl(child,name))return true;
        return false;
    }

    private static FrameworkElement? FindSettingsControl(DependencyObject root, string id)
    {
        if (root is FrameworkElement element && AutomationProperties.GetAutomationId(element) == id) return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindSettingsControl(VisualTreeHelper.GetChild(root, i), id) is { } found) return found;
        return null;
    }

    internal void SaveStatus(string text, bool error = false)
    {
        _saveStatus.Text = text;
        _saveStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        _saveStatus.Foreground = error ? Brushes.IndianRed : Foreground;
    }

    private FrameworkElement UpdateControls()
    {
        var updates = _app.Updates;
        var group = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var check = new Button { Content = Loc.T("检查更新", "Check for updates"), HorizontalAlignment = HorizontalAlignment.Left };
        var status = new TextBlock { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        var install = new Button { HorizontalAlignment = HorizontalAlignment.Left };
        check.Click += async (_, _) => await updates.CheckAsync(true, _app.Lifetime.Token);
        install.Click += async (_, _) =>
        {
            if (updates.Stage == AppUpdateStage.Ready) _app.InstallUpdate();
            else if (updates.CanInstall) await updates.DownloadAsync(_app.Lifetime.Token);
            else UI.OpenUrl(Updates.GitHubUpdates.RepositoryUrl + "/releases/latest");
        };
        group.Children.Add(check); group.Children.Add(status); group.Children.Add(install);
        updates.Changed += Changed;
        Closed += (_, _) => updates.Changed -= Changed;
        Changed();
        return group;

        void Changed()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(Changed); return; }
            check.IsEnabled = !updates.IsBusy;
            install.Visibility = updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
            install.IsEnabled = !updates.IsBusy;
            install.Content = updates.Stage == AppUpdateStage.Ready ? Loc.T("重启并安装", "Restart and install") : Loc.T("下载更新", "Download update");
            status.Text = updates.Error ?? (updates.Stage switch
            {
                AppUpdateStage.Checking => Loc.T("正在检查更新…", "Checking for updates…"),
                AppUpdateStage.Downloading => $"{updates.Progress}%",
                _ => updates.Release?.Version ?? updates.CurrentVersion
            });
        }
    }

    private FrameworkElement ProfileControls()
    {
        var settings = _app.Settings;
        var profile = Profiles.Current(settings);
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var name = new TextBox { Text = profile.Name, MinWidth = 120, MaxLength = 60 };
        System.Windows.Automation.AutomationProperties.SetName(name, Loc.T("方案名称", "Profile name"));
        row.Children.Add(name);
        Add(Loc.T("重命名", "Rename"), () => Change(s =>
            Profiles.Current(s).Name = Profiles.FreeName(s, name.Text, s.CurrentProfile)));
        Add(Loc.T("新建", "New"), () => _app.CreateProfile(Guid.NewGuid(), blank: true), settings.Profiles.Count < Profiles.Maximum);
        Add(Loc.T("复制", "Duplicate"), () => _app.CreateProfile(Guid.NewGuid(), blank: false), settings.Profiles.Count < Profiles.Maximum);
        Add(Loc.T("删除", "Delete"), () =>
        {
            if (MessageBox.Show(this, Loc.T($"删除方案“{profile.Name}”？", $"Delete the profile “{profile.Name}”?"),
                    Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var next = Profiles.Switch(_app.Settings, _app.Settings.Profiles.First(item => item.Id != profile.Id).Id);
            next.Profiles.RemoveAll(item => item.Id == profile.Id);
            next.ReturnProfile = null;
            _app.UpdateSettings(next);
        }, settings.Profiles.Count > 1);
        return row;

        void Add(string caption, Action click, bool enabled = true)
        {
            var button = new Button { Content = caption, IsEnabled = enabled, Margin = new Thickness(4, 0, 0, 0) };
            button.Click += (_, _) => click();
            row.Children.Add(button);
        }
    }

    private static Path DevNavigationIcon(int page, string color) => DevStroke(page switch
    {
        0 => "M 1,4 H 15 M 1,12 H 15 M 5,1 V 7 M 11,9 V 15",
        1 => "M 1,3 H 15 V 13 H 1 Z M 5,3 V 6 H 11 V 3",
        2 => "M 1,6 V 1 H 6 M 10,1 H 15 V 6 M 15,10 V 15 H 10 M 6,15 H 1 V 10",
        3 => "M 1,1 H 6 V 6 H 1 Z M 10,1 H 15 V 6 H 10 Z M 1,10 H 6 V 15 H 1 Z M 10,10 H 15 V 15 H 10 Z",
        4 => "M 1,2 H 15 V 14 H 1 Z M 1,6 H 15 M 1,10 H 15 M 6,2 V 14",
        6 => "M 1,2 H 15 V 14 H 1 Z M 6.5,5.5 L 11,8 L 6.5,10.5 Z",
        9 => "M 1,9 H 4 L 6,4 L 9,13 L 11,7 L 12,9 H 15",
        12 => "M 3,4.5 H 11.5 A 1.5,1.5 0 0 1 13,6 V 10 A 1.5,1.5 0 0 1 11.5,11.5 H 3 A 1.5,1.5 0 0 1 1.5,10 V 6 A 1.5,1.5 0 0 1 3,4.5 Z M 14.8,7 V 9 M 4.5,7 V 9 M 7,7 V 9",
        10 => "M 4,4 H 12 V 12 H 4 Z M 6,1 V 4 M 10,1 V 4 M 6,12 V 15 M 10,12 V 15 M 1,6 H 4 M 1,10 H 4 M 12,6 H 15 M 12,10 H 15",
        15 => "M 1,8 H 15 M 4,5 L 1,8 L 4,11 M 12,5 L 15,8 L 12,11",
        11 => "M 1,3 H 15 V 13 H 1 Z M 4,6 V 6.1 M 7,6 V 6.1 M 10,6 V 6.1 M 13,6 V 6.1 M 4,10 H 12",
        // Three stacked layers.
        16 => "M 8,1.5 L 15,5 L 8,8.5 L 1,5 Z M 1,8 L 8,11.5 L 15,8 M 1,11 L 8,14.5 L 15,11",
        18 => "M 2,5 H 14 M 10,1 L 14,5 L 10,9 M 14,11 H 2 M 6,7 L 2,11 L 6,15",
        13 => "M 3,2.5 H 13 V 15 H 3 Z M 6,1 H 10 V 4 H 6 Z M 5.5,8 H 10.5 M 5.5,11 H 10.5",
        // Two columns, the right one narrower.
        17 => "M 1,2.5 H 15 V 13.5 H 1 Z M 10,2.5 V 13.5",
        14 => "M 1.5,9 L 3.5,3 H 12.5 L 14.5,9 V 13 A 1,1 0 0 1 13.5,14 H 2.5 A 1,1 0 0 1 1.5,13 Z M 1.5,9 H 5.5 L 6.5,10.5 H 9.5 L 10.5,9 H 14.5",
        8 => "M 8,1 C 4,1 1,4 1,8 C 1,12 4,15 8,15 C 9.4,15 9.6,13.6 8.8,12.8 C 8,12 8.6,10.5 10,10.5 H 12 C 13.7,10.5 15,9.2 15,7.5 C 15,4 12,1 8,1 Z M 4.6,8 V 8.1 M 6,4.8 V 4.9 M 9.6,4.4 V 4.5 M 12,6.8 V 6.9",
        // The panel's notices bell (MainWindow.xaml, NoticesBell) in this list's strokes: a bar, a dome on two sides and a clapper.
        19 => "M 2.3,12.3 H 13.7 M 3.5,12.3 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.3 M 6.4,13 A 1.6,1.6 0 0 0 9.6,13",
        // Three squares and a plus as wide as one of them: the listed applications and one to add.
        20 => "M 1.5,1.5 H 6.5 V 6.5 H 1.5 Z M 1.5,9.5 H 6.5 V 14.5 H 1.5 Z M 9.5,9.5 H 14.5 V 14.5 H 9.5 Z M 12,1.5 V 6.5 M 9.5,4 H 14.5",
        // A robot's head with an antenna, ears and eyes: the coding agents. Lucide's bot (ISC), drawn again in this list's box
        // with a larger head, so that it weighs as much as the icons beside it.
        21 => "M 8,4.5 V 1.8 H 5.3 M 3.8,4.5 H 12.2 A 1.8,1.8 0 0 1 14,6.3 V 12.2 A 1.8,1.8 0 0 1 12.2,14 H 3.8 A 1.8,1.8 0 0 1 2,12.2 V 6.3 A 1.8,1.8 0 0 1 3.8,4.5 Z M 0.9,9.5 H 2 M 14,9.5 H 15.1 M 6,8.3 V 10.3 M 10,8.3 V 10.3",
        // An envelope, 14 by 11 as the icons beside it: the connected mailboxes.
        22 => "M 1,2.5 H 15 V 13.5 H 1 Z M 1.5,3.5 L 8,9 L 14.5,3.5",
        // A calendar page with a tick: the panel's planner button (MainWindow.xaml, AgendaPageButton) at two thirds of its 24 DIP box.
        23 => "M 5.3,1.7 V 4 M 10.7,1.7 V 4 M 3.3,3 H 12.7 A 1.3,1.3 0 0 1 14,4.3 V 13 A 1.3,1.3 0 0 1 12.7,14.3 H 3.3 A 1.3,1.3 0 0 1 2,13 V 4.3 A 1.3,1.3 0 0 1 3.3,3 Z M 2,6.7 H 14 M 6,10.3 L 7.3,11.7 L 10,9",
        24 => "M 11.7,12.7 H 6 A 4.7,4.7 0 1 1 10.5,6.7 H 11.7 A 3,3 0 1 1 11.7,12.7 Z",
        5 => "M 6,12.5 V 3 L 14,1.5 V 11 M 6,12.5 A 2,2 0 1 1 2,12.5 A 2,2 0 1 1 6,12.5 M 14,11 A 2,2 0 1 1 10,11 A 2,2 0 1 1 14,11",
        _ => "M 8,1 A 7,7 0 1 1 7.99,1 M 8,7 V 12 M 8,4 V 4.2"
    },16,16,color);

    private static Path DevStroke(string data, double width, double height, string color) => new()
    {
        Data = Geometry.Parse(data), Width = width, Height = height, Stroke = UI.Brush(color), StrokeThickness = 1.4,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    private static void StyleNavigation(Button button, bool selected)
    {
        if (button.Content is not Panel row) return;
        foreach (var icon in row.Children.OfType<Path>()) icon.SetResourceReference(Shape.StrokeProperty, selected ? "SettingsTextPrimary" : "SettingsTextSecondary");
        foreach (var text in row.Children.OfType<TextBlock>())
        {
            text.FontWeight = selected ? FontWeights.Medium : FontWeights.Normal;
            text.SetResourceReference(TextBlock.ForegroundProperty, selected ? "SettingsTextPrimary" : "SettingsTextSecondary");
        }
    }

    private readonly Dictionary<string, (double X, DateTime Pressed)> _segmentPresses = [];
    private Border DevSegmentBorder(FrameworkElement content, bool onCard = false)
    {
        var options = ((Panel)content).Children.OfType<RadioButton>().ToList();
        string group = options.FirstOrDefault()?.GroupName ?? "";
        var move = new TranslateTransform();
        var highlight = new Border { CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false, RenderTransform = move, Visibility = Visibility.Hidden };
        highlight.SetResourceReference(Border.BackgroundProperty, "SettingsFillSelected");
        // The chosen option is outlined as well: its fill alone stands too close to the control's own (SW-07).
        highlight.BorderThickness = new Thickness(1); highlight.SetResourceReference(Border.BorderBrushProperty, "SettingsInputBorder");
        var host = new Grid(); host.Children.Add(highlight); host.Children.Add(content);
        void Slide(double from, double to)
        {
            if (!Soft.Enabled || Math.Abs(from - to) < 0.5) { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; return; }
            var slide = new System.Windows.Media.Animation.DoubleAnimation(from, to, TimeSpan.FromMilliseconds(200))
            { EasingFunction = Soft.Out };
            // Hand the final position back to the property so later layout passes can move the highlight again.
            slide.Completed += (_, _) => { if (move.X == to) { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; } };
            move.BeginAnimation(TranslateTransform.XProperty, slide);
        }
        void Place(bool changed)
        {
            var chosen = options.FirstOrDefault(o => o.IsChecked == true);
            if (chosen is null || chosen.ActualWidth <= 0 || !host.IsAncestorOf(chosen)) { highlight.Visibility = Visibility.Hidden; return; }
            var at = chosen.TranslatePoint(new Point(), host);
            highlight.Width = chosen.ActualWidth; highlight.Height = chosen.ActualHeight; highlight.Margin = new Thickness(0, at.Y, 0, 0);
            double from = move.X;
            bool animate = changed && highlight.Visibility == Visibility.Visible;
            // A freshly built control continues the slide the user started on the control it replaced.
            if (!changed && _segmentPresses.TryGetValue(group, out var press) && DateTime.Now - press.Pressed < TimeSpan.FromMilliseconds(800))
            { from = press.X; animate = true; _segmentPresses.Remove(group); }
            if (animate) Slide(from, at.X); else { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = at.X; }
            highlight.Visibility = Visibility.Visible;
        }
        foreach (var option in options)
        {
            option.PreviewMouseLeftButtonDown += (_, _) => { if (highlight.Visibility == Visibility.Visible) _segmentPresses[group] = (move.X, DateTime.Now); };
            option.Checked += (_, _) => Place(true);
        }
        // The first size pass places the highlight (and may start a continued slide); later passes only follow resizes.
        host.Loaded += (_, _) => { if (highlight.Visibility != Visibility.Visible) Place(false); };
        host.SizeChanged += (_, _) => { if (move.HasAnimatedProperties) return; Place(false); };
        return new Border { Child = host, Background = UI.Brush(onCard ? new SettingsPalette(_settingsDark == true).InsetTrack : new SettingsPalette(_settingsDark == true).Inset), CornerRadius = new CornerRadius(7), Padding = new Thickness(3), Margin = new Thickness(0, 4, 0, 4) };
    }

private static class DevCompactPreview
{
    private const double Width = 240, Height = 136;
    private static readonly DrawingBrush DarkDesktop = CreateDesktop(true);
    private static readonly DrawingBrush LightDesktop = CreateDesktop(false);
    private static PanelPalette? _fixed;
    private static PanelPalette Fixed => _fixed ??= PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
    // A theme card's height; the custom section's new-theme tile takes it too.
    public const double ThemeHeight = 84;

    public static FrameworkElement Create(CompactStyle style, bool dark = true, bool clock = false, bool usage = false)
    {
        var palette = Fixed;
        string Hex(string key) => palette[key].ToString();
        // Every option uses the same scene and scale so only the panel's shape changes.
        var screen = new Grid
        {
            Width = Width, Height = Height, Background = dark ? DarkDesktop : LightDesktop, IsHitTestVisible = false,
            Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), 9, 9), UseLayoutRounding = false, SnapsToDevicePixels = false
        };
        // Everything here is vector and drawn at the size it is shown, enlarged several times over. Text laid out for the screen
        // at its own size (TextFormattingMode.Display) turns the tiny clock into blurred pixels once scaled; ideal layout keeps
        // it sharp at any size, whatever the window around it uses.
        TextOptions.SetTextFormattingMode(screen, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(screen, TextRenderingMode.Grayscale);
        if (style == CompactStyle.Line)
        {
            screen.Children.Add(new Border { Background = UI.Brush(Hex("indicator")), Width = 29, Height = 2.5,
                CornerRadius = new CornerRadius(1.25), Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top });
        }
        else
        {
            bool notch = style == CompactStyle.Notch;
            IslandBorder Shape() => new()
            {
                Background = UI.Brush(Hex("surface")), MaterialOpacity = 1,
                Width = notch ? 100 : 82, Height = 14, ShoulderRadius = notch ? 6.7 : 0,
                CornerRadius = notch ? new CornerRadius(0, 0, 5, 5) : new CornerRadius(7),
                Margin = new Thickness(0, notch ? 0 : 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top
            };
            // The surface, its layers, the rim and the shadow come from the palette, as on the real island.
            var shadow = Shadow(Shape(), palette);
            var surface = new Grid();
            surface.Children.Add(shadow);
            screen.Children.Add(surface);
            var island = Shape();
            PanelTheme.Dress(island, palette);
            var detail = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (usage) foreach (var (app, percent) in new[] { (ProviderId.Claude, 47d), (ProviderId.Codex, 23), (ProviderId.Antigravity, 16), (ProviderId.Cursor, 37) })
            {
                var ring = UI.Ring(percent, palette.Apps[app.ToString().ToLowerInvariant()].ToString(), 4.6, .9, Hex("ringTrack")); ring.Margin = new Thickness(0, 0, 3.4, 0); detail.Children.Add(ring);
            }
            detail.Margin = new Thickness(3.4, 0, 0, 0);
            if (clock)
            {
                // With the clock on, the time sits at the right end and the rings take the rest, as on the real island.
                var row = new DockPanel { Margin = new Thickness(notch ? 11 : 7, 0, notch ? 11 : 7, 0), VerticalAlignment = VerticalAlignment.Center };
                var time = new TextBlock { Text = "14:32", FontFamily = UI.PanelFont, FontSize = 5.5, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(Hex("clock")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
                DockPanel.SetDock(time, Dock.Right); row.Children.Add(time); row.Children.Add(detail);
                island.Child = row;
            }
            else island.Child = detail;
            surface.Children.Add(island);
        }
        return new Viewbox { Child = screen, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    // A theme card: the collapsed capsule at the real island's default size (32 high, rings 12 across, the clock at 12.5), so the
    // rim, the shadow or glow and the text keep the widths they have on screen; enlarging the capsule would widen the rim and the
    // glow with it. Behind it, at the lower right, a corner of the open panel shows the theme's surface, text and accent colors.
    // The scene sits on the settings window's own inset color, the same for every theme, and shrinks only when the card is
    // narrower than it.
    public static FrameworkElement Theme(PanelPalette palette)
    {
        const double width = 180, height = 32, ring = 12, gap = 8, inset = 16;
        string Hex(string key) => palette[key].ToString();
        IslandBorder Shape() => new()
        {
            Background = UI.Brush(Hex("surface")), MaterialOpacity = 1, Width = width, Height = height, CornerRadius = new CornerRadius(height / 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var shadow = Shadow(Shape(), palette);
        var island = Shape();
        PanelTheme.Dress(island, palette);
        var rings = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (app, percent) in new[] { (ProviderId.Claude, 47d), (ProviderId.Codex, 23), (ProviderId.Antigravity, 16), (ProviderId.Cursor, 37) })
        {
            var arc = UI.Ring(percent, palette.Apps[app.ToString().ToLowerInvariant()].ToString(), ring, 2, Hex("ringTrack"));
            if (rings.Children.Count > 0) arc.Margin = new Thickness(gap, 0, 0, 0);
            rings.Children.Add(arc);
        }
        var time = new TextBlock { Text = "14:32", FontFamily = UI.PanelFont, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(Hex("clock")),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(gap, 0, 0, 0) };
        var row = new DockPanel { Margin = new Thickness(inset, 0, inset, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(time, Dock.Right); row.Children.Add(time); row.Children.Add(rings);
        island.Child = row;
        // A corner of the open panel behind the capsule, at the card's lower right (SW-13): its surface, a title and a line of secondary
        // text, and the accent, so themes whose capsules look alike still tell apart.
        Border Bar(double barWidth, double barHeight, string key, Thickness margin) => new()
        {
            Width = barWidth, Height = barHeight, CornerRadius = new CornerRadius(barHeight / 2), Background = UI.Brush(Hex(key)), Margin = margin,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        var corner = new Grid();
        corner.Children.Add(Bar(46, 6, "textPrimary", new Thickness(16, 16, 0, 0)));
        corner.Children.Add(Bar(70, 4, "textSecondary", new Thickness(16, 28, 0, 0)));
        corner.Children.Add(Bar(22, 8, "accent", new Thickness(96, 15, 0, 0)));
        var panel = new IslandBorder
        {
            MaterialOpacity = 1, Width = 136, Height = 64, CornerRadius = new CornerRadius(12), Background = UI.Brush(Hex("surface")),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -14, -26), Child = corner
        };
        PanelTheme.Dress(panel, palette);
        // Room around the capsule for a wide glow to fade out before the card's edge.
        var scene = new Grid { Width = width + 48, Height = ThemeHeight, IsHitTestVisible = false, ClipToBounds = true };
        scene.Children.Add(panel); scene.Children.Add(shadow); scene.Children.Add(island);
        var card = new Border { Height = ThemeHeight, CornerRadius = new CornerRadius(9), ClipToBounds = true,
            Child = new Viewbox { Child = scene, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly } };
        card.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        return card;
    }
    private static Grid Shadow(IslandBorder shape, PanelPalette palette)
    {
        shape.Inset = 1;
        var glow = new System.Windows.Media.Effects.DropShadowEffect { Direction = 270 };
        PanelTheme.Dress(glow, palette); glow.Freeze();
        var shadow = new Grid { Effect = glow, CacheMode = new BitmapCache { RenderAtScale = 2 },
            HorizontalAlignment = shape.HorizontalAlignment, VerticalAlignment = shape.VerticalAlignment };
        shadow.Children.Add(shape);
        return shadow;
    }

    private static DrawingBrush CreateDesktop(bool dark)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(Gradient(dark ? "#8495A5" : "#D7E4ED", dark ? "#344658" : "#AEC5D7", new Point(0, 0), new Point(1, 1)), null, new Rect(0, 0, Width, Height));
            context.DrawGeometry(Gradient(dark ? "#A8B5BF" : "#EFF5F8", dark ? "#52687C" : "#C2D6E4", new Point(0, 0), new Point(.8, 1)), null,
                Geometry.Parse("M -20,124 C 28,66 68,113 112,63 C 155,13 184,38 258,-18 L 260,142 L -20,142 Z"));
            context.DrawGeometry(Gradient(dark ? "#718798" : "#BDD2E1", dark ? "#354B60" : "#9FBBD0", new Point(0, 0), new Point(1, 1)), null,
                Geometry.Parse("M -20,148 C 42,89 74,118 115,102 C 162,84 186,68 220,72 C 240,74 253,60 265,48 L 265,148 Z"));

            // A quiet, cropped window gives the miniature a desktop context.
            context.DrawRoundedRectangle(UI.Brush("#1A000000"), null, new Rect(85, 71, 149, 92), 9, 9);
            context.DrawRoundedRectangle(Gradient(dark ? "#E52E3741" : "#F2FBFCFE", dark ? "#ED1B232C" : "#F5EDF2F6", new Point(0, 0), new Point(0, 1)),
                new Pen(UI.Brush(dark ? "#36FFFFFF" : "#80A9B7C4"), 1), new Rect(88, 67, 149, 92), 8, 8);
            context.DrawLine(new Pen(UI.Brush("#16FFFFFF"), 1), new Point(88, 84), new Point(237, 84));
            context.DrawLine(new Pen(UI.Brush("#689AA7B5"), 1), new Point(201, 75), new Point(207, 75));
            context.DrawRectangle(null, new Pen(UI.Brush("#689AA7B5"), 1), new Rect(216, 73, 4, 4));
            context.DrawRoundedRectangle(UI.Brush("#33495C6D"), null, new Rect(94, 90, 32, 9), 2, 2);
            context.DrawRoundedRectangle(UI.Brush("#44C4CED6"), null, new Rect(100, 94, 19, 1.5), .75, .75);
            foreach (double y in new[] { 107d, 118, 129 })
                context.DrawRoundedRectangle(UI.Brush("#339CA9B5"), null, new Rect(100, y, 18, 1.5), .75, .75);
            context.DrawRoundedRectangle(UI.Brush(dark ? "#88C5D0D9" : "#8890A4B4"), null, new Rect(140, 95, 39, 3), 1.5, 1.5);
            context.DrawRoundedRectangle(UI.Brush(dark ? "#30BECBD6" : "#6698ACBC"), null, new Rect(140, 106, 70, 2), 1, 1);
            context.DrawRoundedRectangle(UI.Brush(dark ? "#30BECBD6" : "#6698ACBC"), null, new Rect(140, 113, 51, 2), 1, 1);
            context.DrawRoundedRectangle(UI.Brush("#706D94B4"), null, new Rect(140, 124, 30, 9), 3, 3);
            context.DrawLine(new Pen(UI.Brush("#40FFFFFF"), 1), new Point(0, .5), new Point(Width, .5));
        }
        var brush = new DrawingBrush(drawing) { Viewbox = new Rect(0, 0, Width, Height), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
        brush.Freeze(); return brush;
    }

    private static LinearGradientBrush Gradient(string first, string last, Point start, Point end) => new()
    {
        StartPoint = start, EndPoint = end,
        GradientStops = [new GradientStop((Color)ColorConverter.ConvertFromString(first), 0), new GradientStop((Color)ColorConverter.ConvertFromString(last), 1)]
    };
}

    private TextBlock DevLabel(string title)
    {
        var label = new TextBlock { Text = DevTitle(title), FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextPrimary");
        return label;
    }



    private static string DevTitle(string title) => title switch
    {
        "随 Windows 启动" => "开机自启动", "面板缩放" => "缩放", "Panel scale" => "Scale",
        "设置主题" => "主题", "Settings theme" => "Theme", "启用动画" => "启用动画", "Enable animations" => "Animations",
        "展开延迟（毫秒）" => "展开延迟", "Open delay (ms)" => "Expand delay",
        "收起延迟（毫秒）" => "收起延迟", "Close delay (ms)" => "Collapse delay",
        "动画时长（毫秒）" => "动画时长", "Animation duration (ms)" => "Animation duration",
        "背景透明度（%）" => "背景透明度", "Background transparency (%)" => "Background transparency",
        "允许捕获面板窗口" => "允许录制软件捕获窗口", "Force topmost" => "Force on top", _ => title
    };





    private static string? DevHelp(string title) => title switch
    {
        "显示托盘图标" or "Show tray icon" => Loc.T("关闭后，再次打开 BrimDeck 即可显示隐藏的面板并打开设置。", "When off, open BrimDeck again to show hidden panels and open the settings."),
        "资源占用" or "Resource use" => Loc.T("省资源：收起后很快回收暂时不用的内存，并在空闲期间持续回收，占用最少；再次使用时需要重新读取，部分操作可能稍有卡顿。\n平衡：几分钟没有使用后回收不用的内存，兼顾占用与流畅。\n流畅：收起后不回收内存，常用的数据保留更久，展开和切换页面更流畅，占用较多。\n在设置中关闭的页面，其占用的资源会在一段时间后释放。",
            "Saver: frees memory not in use soon after the panel closes and keeps freeing it while idle, using the least. It is read again when needed, so some actions may stutter slightly.\nBalanced: frees unused memory after a few minutes without use, balancing resource use and smoothness.\nSmooth: frees no memory after the panel closes and keeps frequently used data longer, so opening the panel and switching pages feel smoother, using more resources.\nThe resources of a page switched off in the settings are released a while later."),
        "展开延迟（毫秒）" or "Open delay (ms)" => Loc.T("鼠标悬停在 BrimDeck 的收起面板或指示条上多久后，开始展开。0 毫秒表示立即开始展开。", "How long the pointer rests on BrimDeck's collapsed panel or indicator before it starts to expand. 0 ms expands immediately."),
        "收起延迟（毫秒）" or "Close delay (ms)" => Loc.T("鼠标离开 BrimDeck 的展开面板范围多久后，开始收起。0 毫秒表示立即开始收起。", "How long after the pointer leaves BrimDeck's expanded panel it starts to collapse. 0 ms collapses immediately."),
        "动画时长（毫秒）" or "Animation duration (ms)" => Loc.T("展开、收起以及收起时外形变化的时长。", "How long expanding, collapsing and changes of the collapsed shape take."),
        "启用动画" or "Enable animations" => Loc.T("控制面板展开收起、页面切换、悬停与按压反馈等全部动画。关闭，或 Windows 关闭了动画效果、使用高对比度时，界面不再有动画。", "Switches all animation on or off: the panel expanding and collapsing, page changes, hover and press feedback. With it off, or when Windows has animation effects off or uses high contrast, nothing animates."),
        "强制置顶" or "Force topmost" => Loc.T("开启后，面板被其他置顶窗口遮住时仍显示在最上方，可以正常操作。其他应用的菜单除外。", "When on, the panel stays above other always-on-top windows and works as usual. Menus from other apps are excepted."),
        "界面字体" or "Interface font" => Loc.T("选择界面文字使用的字体，立即生效。图标、等宽的脚本编辑器和时钟的自带字体样式不受影响；字体缺失时会回到默认字体。", "Choose the font for interface text; it takes effect at once. Icons, monospaced script editors and the clock's own font styles are unchanged. A missing font falls back to the default."),
        _ => null
    };

    private FrameworkElement DevEditor(string title, FrameworkElement content)
    {
        if (content is not WrapPanel panel || panel.Children.OfType<TextBox>().FirstOrDefault() is not { } input
            || input.Style != FindResource("SettingsNumber") || panel.Children.OfType<Button>().FirstOrDefault() is not { } apply) return content;
        panel.Children.Clear();
        input.Width = 44;
        var minus = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = "−" };
        var plus = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = "+" };
        AutomationProperties.SetName(minus, Loc.T("减少" + title, "Decrease " + title));
        AutomationProperties.SetName(plus, Loc.T("增加" + title, "Increase " + title));
        var units = new TextBlock { FontSize = 10, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        units.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextTertiary");
        var palette = new SettingsPalette(_settingsDark == true);
        var chip = NumberBox.Create(input, units, minus, plus, UI.Brush(palette.Divider), UI.Brush(palette.Input), UI.Brush(palette.InputBorder));
        input.IsKeyboardFocusWithinChanged += (_, _) => chip.SetResourceReference(Border.BorderBrushProperty,
            input.IsKeyboardFocusWithin ? "SettingsAccent" : "SettingsInputBorder");
        double tick = title.Contains("毫秒") || title.Contains("(ms)") ? 50 : 1;
        void Step(double amount)
        {
            if (!double.TryParse(input.Text, out double value)) return;
            input.Text = (value + amount).ToString("0.##");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        minus.Click += (_, _) => Step(-tick); plus.Click += (_, _) => Step(tick);
        bool delay = title == Loc.T("展开延迟（毫秒）", "Open delay (ms)") || title == Loc.T("收起延迟（毫秒）", "Close delay (ms)");
        bool duration = title == Loc.T("动画时长（毫秒）", "Animation duration (ms)");
        bool transparency = title == Loc.T("背景透明度（%）", "Background transparency (%)");
        if (!delay && !duration && !transparency) return chip;
        units.Text = transparency ? "%" : Loc.T("毫秒", "ms");
        var slider = new Slider { Style = (Style)FindResource("SettingsSlider"), Minimum = duration ? 100 : 0,
            Maximum = transparency ? DeckSettings.MaxSurfaceTransparency : duration ? 1000 : 2000,
            Value = double.TryParse(input.Text, out double initial) ? initial : 0, Width = 180, Margin = new Thickness(0, 0, 12, 0),
            TickFrequency = transparency ? 5 : duration ? 20 : 50, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true };
        AutomationProperties.SetName(slider, title);
        slider.ValueChanged += (_, _) => { input.Text = slider.Value.ToString("0"); };
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
        slider.PreviewMouseLeftButtonUp += (_, _) => apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        slider.PreviewKeyUp += (_, _) => apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var editor = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        editor.IsEnabled = (!duration || _app.Settings.Animations) && (!delay || title != Loc.T("展开延迟（毫秒）", "Open delay (ms)") || !_app.Settings.ClickToExpand);
        editor.Children.Add(slider); editor.Children.Add(chip);
        return editor;
    }

    // The dev window groups rows with a top divider and 28 DIP between groups. Contributions keep their own visual trees.
    private void RestoreDevGroups(StackPanel host)
    {
        if (_placedFormStates.ContainsKey(AutomationProperties.GetAutomationId(host))) return;
        var children = host.Children.OfType<FrameworkElement>().ToArray();
        foreach (var panel in children.OfType<StackPanel>()) RestoreDevGroups(panel);
        if (!children.OfType<TextBlock>().Any(text => text.FontSize == 16 && text.FontWeight == FontWeights.SemiBold)) return;
        host.Children.Clear();
        StackPanel? group = null;
        foreach (var child in children)
        {
            if (child.Visibility == Visibility.Collapsed || child is StackPanel && AutomationProperties.GetAutomationId(child).StartsWith("settings.appearance.")
                || child is UniformGrid)
            {
                host.Children.Add(child);
                group = null;
                continue;
            }
            if (child is TextBlock { FontSize: 16 } section && section.FontWeight == FontWeights.SemiBold)
            {
                var reference = CollectDev(() => SectionTitle(section.Text));
                var heading = reference.Children[0]; reference.Children.Remove(heading);
                host.Children.Add(heading);
                group = null;
                continue;
            }
            if (group is null)
            {
                group = new StackPanel();
                var frame = new Border { Child = group, Background = Brushes.Transparent, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 0, 0, 28), Tag = "settings.group" };
                frame.SetResourceReference(Border.BorderBrushProperty, "SettingsDivider");
                host.Children.Add(frame);
            }
            if (group.Children.Count > 0)
            {
                var divider = new Border { Height = 1 };
                divider.SetResourceReference(BackgroundProperty, "SettingsRowDivider");
                group.Children.Add(divider);
            }
            group.Children.Add(child);
        }
        if (host.Children.OfType<Border>().LastOrDefault() is { } last) last.Margin = new Thickness(0);
    }

    private sealed class FormControls(SettingsWindow window) : IDesktopSettingsControls
    {
        public bool IsDark => window._palette.Dark;
        public FontFamily Font(UiFontRole role) => window.SettingsFont(role);
        public FrameworkElement Number(string title,double value,double min,double max,double step,string unit,Action<double> change,string? help=null)
        {
            var number=window.NumericControls(title,value,min,max,step,unit,change).Number;
            if(help is not null)SettingsWindow.AttachSettingHelp(number,title,()=>help);return number;
        }
        public FrameworkElement StepsRow(string title,double value,double[] steps,string unit,Action<double> change)
            => window.StepsRow(title,value,steps,unit,change);
        public FrameworkElement Section(string title,FrameworkElement? action,string? help)
            => window.CollectDev(()=>window.SectionTitle(title,action,help is null?null:()=>help));
        public FrameworkElement Row(string title,FrameworkElement content,FrameworkElement note,string? help=null)
            => window.Row(title,content,note,help is null?null:()=>help);
        public void Status(string message,bool error=false) => window.SaveStatus(message,error);
        public void FieldFocus(Border frame,UIElement input,Func<Brush> rest) => window.FieldFocus(frame,input,rest);
        public FrameworkElement SmallHelp(string title,string help)=>window.SmallHelp(title,()=>help);
        public FrameworkElement HelpMark(string title,string help,double size=14) => window.HelpIcon(title,()=>help,size);
        public FrameworkElement HelpIcon(string title,string help,double size=14) => window.HelpIcon(title,()=>help,size);
        public void AttachPopup(Popup popup) => PopupMotion.Attach(popup);
        public void AfterPopupClose(Action action) => PopupMotion.AfterClose(action);
        public void FitPopup(FrameworkElement anchor,Popup popup,FrameworkElement surface,double limit=double.PositiveInfinity)
            => FitSettingsPopup(anchor,popup,surface,limit);
        public void TogglePopup(ButtonBase button,Popup popup)
        {
            popup.Opened+=(_,_)=>button.IsHitTestVisible=false;
            PopupMotion.Attach(popup);popup.Closed+=(_,_)=>button.IsHitTestVisible=true;
            button.Click+=(_,_)=>popup.IsOpen=!popup.IsOpen;
        }
        public bool Confirm(string title,string message,string action,bool danger=true) => window.Confirm(title,message,action,danger);
        public void SwapOptions(Grid host,FrameworkElement incoming,int direction) => SettingsWindow.SwapOptions(host,incoming,direction);
        public Border SegmentBorder(FrameworkElement content) => window.SegmentBorder(content);
        public FrameworkElement Placement(string routeId, string group)
        {
            var content=new StackPanel();
            window.AddPlacedForms(content,window._app.Plugins?.Contributions.ToArray() ?? [],routeId,group);
            return content;
        }
        public void PreviewOptions(string contributionId, JsonObject? patch) => window._app.PreviewRegisteredOptions(contributionId, patch);
        public Brush Brush(string resourceKey) => (Brush)window.FindResource(resourceKey);
        public FrameworkElement SliderRow(string title, double value, double min, double max, double step, string unit, Action<double> change)
            => window.SliderRow(title, value, min, max, step, unit, change);
        public Style Style(string key) => (Style)window.FindResource(key);
        public void ShowDialog(Window dialog)
        {
            dialog.Owner = window;
            dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
            window._palette.Apply(dialog.Resources);
            dialog.FontFamily = window.SettingsFont(UiFontRole.Panel);
            dialog.SetResourceReference(Window.BackgroundProperty, "SettingsSurface");
            dialog.SetResourceReference(Window.ForegroundProperty, "SettingsTextPrimary");
            void UpdateTheme() { window._palette.Apply(dialog.Resources); Native.SettingsChrome.SetTheme(dialog, window._palette.Dark); }
            window.PaletteChanged += UpdateTheme;
            dialog.Closed += (_, _) => window.PaletteChanged -= UpdateTheme;
            Native.SettingsChrome.Apply(dialog); dialog.ResizeMode = ResizeMode.NoResize;
            dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, window._palette.Dark);
            var screen = Native.WindowsHost.WindowScreen(window);
            dialog.MaxHeight = screen.Work.Height / screen.Scale - 24;
            TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
            dialog.ShowModal();
        }
        public FrameworkElement? ThemePreview(PanelPalette palette) => DevCompactPreview.Theme(palette);
        public FrameworkElement Label(string text) => window.DevLabel(text);
        public FrameworkElement Section(string title)
        {
            var holder = window.CollectDev(() => window.SectionTitle(title));
            var section = (FrameworkElement)holder.Children[0]; holder.Children.Remove(section);
            return section;
        }
        public FrameworkElement Section(string title,string? help)
            => window.CollectDev(() => window.SectionTitle(title, help: help is null ? null : () => help));
        public FrameworkElement Heading(string title,string help,double fontSize=11)
        {
            var info=window.SmallHelp(title,()=>help); info.Width=24; info.Margin=new Thickness(-3.5,-6,-6,-6);
            info.FocusVisualStyle=(Style)window.FindResource("SettingsSmallHelpFocus");
            return new HelpHeading(window.TextLine(title,fontSize,window.TextSecondary),info)
                { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
        }
        public FrameworkElement Group(params FrameworkElement[] rows)
        {
            var holder = new StackPanel(); window.GroupInto(holder, rows);
            var group = (FrameworkElement)holder.Children[0]; holder.Children.Remove(group);
            return group;
        }
        public void AttachReorder(Border handle, string name, Func<Panel?> rows, double rowHeight, Action<Panel> reordered, Action? starting = null)
            => window.AttachDrag(handle, name, rows, rowHeight, reordered, starting);
        public FrameworkElement Segments<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group, double width = 292, string? help = null) where T : notnull
            => window.MusicChoice(title, value, choices, change, width: width, group: group, help: help);
        public FrameworkElement Row(string title, FrameworkElement content, string help) => window.Row(title, content, help: () => help);
        public FrameworkElement Toggle(string title, bool value, Action<bool> change, string help) => window.Toggle(title, value, change, help: help);
        public Brush Divider => UI.Brush(window._palette.Divider);
        public FrameworkElement Row(string title, FrameworkElement content)
        {
            content = window.DevEditor(title, content);
            StyleButtons(content);
            string? help = DevHelp(title);
            var row = window.Row(DevTitle(title), content, help: help is null ? null : () => help);
            AutomationProperties.SetName(row, title);
            return row;
        }
        private void StyleButtons(FrameworkElement root)
        {
            if (root is Button button && button.ReadLocalValue(FrameworkElement.StyleProperty) == DependencyProperty.UnsetValue)
                button.Style = Style("SettingsButton");
            if (root is Panel panel) foreach (var child in panel.Children.OfType<FrameworkElement>()) StyleButtons(child);
            else if (root is Decorator decorator && decorator.Child is FrameworkElement child) StyleButtons(child);
        }
        public FrameworkElement Toggle(string title, bool value, Action<bool> change)
        {
            var row = window.Toggle(DevTitle(title), value, change, help: DevHelp(title));
            AutomationProperties.SetName(row, title);
            return row;
        }
        public FrameworkElement Choice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull
        {
            if (group is nameof(DeckSettings.MemoryMode) or nameof(DeckSettings.Theme))
            {
                var segments = new UniformGrid { Columns = choices.Length, Width = group == nameof(DeckSettings.MemoryMode) ? 240 : 292 };
                foreach (var choice in choices)
                {
                    var option = new RadioButton { Content = choice.Label, GroupName = group, Style = Style("SettingsSegment"),
                        IsChecked = EqualityComparer<T>.Default.Equals(value, choice.Value) };
                    AutomationProperties.SetName(option, choice.Label);
                    option.Checked += (_, _) => change(choice.Value);
                    segments.Children.Add(option);
                }
                var segment = window.DevSegmentBorder(segments);
                AutomationProperties.SetAutomationId(segment, group);
                return Row(title, segment);
            }
            var box = new ComboBox { ItemsSource = choices.Select(c => c.Label).ToArray(), Style = Style("SettingsCombo"), MinWidth = 150,
                SelectedIndex = Array.FindIndex(choices, c => EqualityComparer<T>.Default.Equals(c.Value, value)) };
            AutomationProperties.SetName(box, title);
            AutomationProperties.SetAutomationId(box, group);
            StylePopup(box);
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) change(choices[box.SelectedIndex].Value); };
            return Row(title, box);
        }
        public FrameworkElement CardChoice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull
            => window.MusicChoice(title, value, choices, change, group: group, onCard: true);
        public void StylePopup(ComboBox combo) => PopupMotion.Attach(combo);
        public FrameworkElement ColorGlyph(Color color, bool edit)
        {
            string ink = .2126 * color.R + .7152 * color.G + .0722 * color.B > 150 ? "#B3202027" : "#E6FFFFFF";
            var path = new Path { Data = Geometry.Parse(edit ? "M 4,20 L 5,15.5 L 15.5,5 L 19,8.5 L 8.5,19 Z M 13.5,7 L 17,10.5"
                : "M 9,18 V 5.5 L 20,3.3 V 16 M 9,18 A 3,3 0 1 1 3,18 A 3,3 0 1 1 9,18 M 20,16 A 3,3 0 1 1 14,16 A 3,3 0 1 1 20,16"),
                Stroke = UI.Brush(ink), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var canvas = new Canvas { Width = 24, Height = 24 }; canvas.Children.Add(path);
            return new Viewbox { Width = edit ? 12 : 13, Height = edit ? 12 : 13, Child = canvas, IsHitTestVisible = false };
        }
        public void AttachColorPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply)
        {
            var popup = new Popup { PlacementTarget = target, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
            popup.Opened += (_, _) => target.IsHitTestVisible = false;
            popup.Closed += (_, _) => target.IsHitTestVisible = true;
            target.Unloaded += (_, _) => popup.IsOpen = false;
            PopupMotion.Attach(popup);
            target.Click += (_, _) =>
            {
                var color = current();
                popup.Child = window.ColorPicker(color, string.Equals(color, fallback, StringComparison.OrdinalIgnoreCase), value =>
                {
                    popup.IsOpen = false;
                    PopupMotion.AfterClose(() => apply(value.Length > 0 ? value : fallback));
                });
                popup.IsOpen = true;
            };
        }
    }

}
