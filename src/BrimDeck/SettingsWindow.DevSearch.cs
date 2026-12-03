using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private sealed record SearchTarget(NavigationEntry Page, DesktopSettingsSearchItem Item, bool PageOnly = false);

    private readonly TextBlock _searchHint = new()
    {
        IsHitTestVisible = false, Margin = new Thickness(11, 0, 5, 0),
        FontSize = 13, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Dictionary<(string Route, string? Control), SearchTarget> _searchIndex = [];
    private Button[] _searchButtons = [];
    private int _selectedResult;
    private bool _composingSearch;

    private Grid BuildSettingsSearchField()
    {
        _settingsSearch.Style = (Style)FindResource("SettingsField");
        AutomationProperties.SetAutomationId(_settingsSearch, "settings.search");
        _searchHint.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
        var field = new Grid { Margin = new Thickness(12, 0, 12, 12) };
        field.Children.Add(_settingsSearch);
        field.Children.Add(_searchHint);
        TextCompositionManager.AddPreviewTextInputStartHandler(_settingsSearch, (_, _) => _composingSearch = true);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(_settingsSearch, (_, _) => _composingSearch = true);
        TextCompositionManager.AddPreviewTextInputHandler(_settingsSearch, (_, _) => _composingSearch = false);
        _settingsSearch.LostKeyboardFocus += (_, _) => _composingSearch = false;
        _settingsSearch.TextChanged += (_, _) =>
        {
            _searchHint.Visibility = _settingsSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RenderSettingsNavigation();
        };
        PreviewKeyDown += SearchKeyDown;
        return field;
    }

    private void SearchKeyDown(object sender, KeyEventArgs args)
    {
        if (_composingSearch || args.Key == Key.ImeProcessed) return;
        if (args.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _settingsSearch.Focus();
            _settingsSearch.SelectAll();
        }
        else if (args.Key == Key.Escape && _settingsSearch.Text.Length > 0)
        {
            _settingsSearch.Clear();
            _settingsSearch.Focus();
        }
        else if (_settingsSearch.IsKeyboardFocused && _searchButtons.Length > 0)
        {
            switch (args.Key)
            {
                case Key.Down:
                case Key.Up:
                    _searchButtons[_selectedResult].Tag = null;
                    _selectedResult = Math.Clamp(_selectedResult + (args.Key == Key.Down ? 1 : -1), 0, _searchButtons.Length - 1);
                    _searchButtons[_selectedResult].Tag = "Selected";
                    _searchButtons[_selectedResult].BringIntoView();
                    break;
                case Key.Enter:
                    _searchButtons[_selectedResult].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    break;
                default:
                    return;
            }
        }
        else return;
        args.Handled = true;
    }

    // Called when language or registration changes. Keystrokes only filter these descriptions.
    private void RebuildSearchIndex(SettingsRoute[] descriptors)
    {
        _searchHint.Text = Loc.T("搜索设置", "Search settings");
        _settingsSearch.ToolTip = _searchHint.Text + " (Ctrl+F)";
        AutomationProperties.SetName(_settingsSearch, _searchHint.Text);
        _searchIndex.Clear();
        var pages = _navigationEntries.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        foreach (var page in _navigationEntries.Where(entry => entry.ShowInNavigation))
        {
            string keywords = page.LegacyPage is int legacy ? $"{page.Keywords} legacy:{legacy}" : page.Keywords;
            var descriptor = new DesktopSettingsSearchItem(page.Id, page.Title, page.TitleEn, Keywords: keywords);
            Add(page, descriptor);
        }
        foreach (var item in CoreSearchItems) Add(pages[item.RouteId], item);
        foreach (var kind in Enum.GetValues<HotkeyKind>().Where(kind => kind is not (HotkeyKind.Notices or HotkeyKind.Refresh)))
        {
            var (title, titleEn) = HotkeyLabels(kind);
            Add(pages["settings.hotkeys"], new("settings.hotkeys", title, titleEn, "hotkey." + kind));
        }
        if (_app.Plugins is not { } runtime) return;
        var pluginNames = runtime.Plugins.ToDictionary(plugin => plugin.Id, StringComparer.Ordinal);
        var registeredPages = descriptors.ToLookup(route => route.Registration.Contribution.Id);
        foreach (var registration in SettingsForms())
        {
            var id = registration.Contribution.Id;
            var placements = RegistrationViews.SettingsPlacements(_app, registration);
            var routes = new Dictionary<string, (NavigationEntry Page, string? Anchor)>(StringComparer.Ordinal);
            var plugin = pluginNames.GetValueOrDefault(registration.PluginId);
            string names = $"{registration.PluginId} {plugin?.Name} {plugin?.NameEn}";
            foreach (var registered in registeredPages[id])
            {
                var descriptor = registered.Page;
                string? destination = descriptor.ShowInNavigation ? descriptor.Id :
                    placements.FirstOrDefault(placement => placement.Group == descriptor.Group)?.Page;
                if (destination is null || !pages.TryGetValue(destination, out var page)) continue;
                string? anchor = descriptor.ShowInNavigation ? null : id;
                routes[descriptor.Id] = (page, anchor);
                foreach (string alias in descriptor.LegacyAliases) routes.TryAdd(alias, (page, anchor));
                if (!descriptor.ShowInNavigation)
                {
                    Add(page, new(page.Id, descriptor.Title, descriptor.TitleEn, anchor,
                        $"{names} {descriptor.Id} {string.Join(" ", descriptor.LegacyAliases)}"));
                }
            }
            foreach (var placement in placements.Select(placement => placement.Page).Distinct())
            {
                if (!pages.TryGetValue(placement, out var page)) continue;
                routes.TryAdd(placement, (page, null));
                if (!registeredPages.Contains(id))
                    Add(page, new(page.Id, registration.Contribution.Title,
                        registration.Contribution.TitleEn ?? registration.Contribution.Title, id, names));
            }
            if (runtime.GetProvider<IDesktopSettingsSearch>(id, registration.Activation) is not { } provider) continue;
            try
            {
                foreach (var item in provider.SettingsSearchItems(id))
                    if (routes.TryGetValue(item.RouteId, out var destination))
                        Add(destination.Page, item with { RouteId = destination.Page.Id, ControlId = item.ControlId ?? destination.Anchor });
            }
            catch (Exception error) when (error is not OutOfMemoryException) { runtime.ReportViewFailure(id, error); }
        }

        void Add(NavigationEntry page, DesktopSettingsSearchItem item)
        {
            var key = (page.Id, item.ControlId);
            if (_searchIndex.TryGetValue(key, out var existing))
                item = existing.Item with { Keywords = $"{existing.Item.Keywords} {item.Title} {item.TitleEn} {item.Keywords}" };
            _searchIndex[key] = new(page, item, item.ControlId is null);
        }
    }

    private bool ShowSearchResults()
    {
        _searchButtons = [];
        _selectedResult = 0;
        string query = _settingsSearch.Text.Trim();
        if (query.Length == 0) return false;
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var matches = _searchIndex.Values.Select(target => (Target: target, Rank: MatchRank(target, query, words)))
            .Where(match => match.Rank < int.MaxValue).OrderBy(match => match.Rank);
        var buttons = new List<Button>();
        foreach (var (target, _) in matches)
        {
            var item = target.Item;
            string label = Loc.T(item.Title, item.TitleEn);
            string page = target.Page.Label;
            string context = target.Page.SectionTitle is { Length: > 0 } section ? section + " · " + page : page;
            var lines = new StackPanel();
            lines.Children.Add(new TextBlock { Text = label, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis });
            if (target.PageOnly && label == context) context = Loc.T("宿主核心", "Host core");
            var detail = new TextBlock { Text = context, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
            lines.Children.Add(detail);
            var button = new Button
            {
                Content = lines, Height = 47, Margin = new Thickness(0, 0, 0, 3),
                Style = (Style)FindResource("SettingsNav"), ToolTip = label + " · " + context
            };
            AutomationProperties.SetName(button, label + " · " + context);
            AutomationProperties.SetAutomationId(button, "settings.search.result." + item.RouteId +
                (item.ControlId is null ? "" : "." + item.ControlId));
            button.Click += (_, _) => OpenSearchResult(item);
            _navigation.Children.Add(button);
            buttons.Add(button);
        }
        _searchButtons = buttons.ToArray();
        if (_searchButtons.Length > 0)
        {
            _searchButtons[0].Tag = "Selected";
            _searchButtons[0].BringIntoView();
        }
        else
        {
            var empty = new TextBlock { Text = Loc.T("未找到相关设置", "No matching settings"), FontSize = 12,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 10, 8, 0) };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
            AutomationProperties.SetAutomationId(empty, "settings.search.empty");
            _navigation.Children.Add(empty);
        }
        return true;
    }

    private void OpenSearchResult(DesktopSettingsSearchItem item)
    {
        // Dependent switches appear when their parent is on. Land on the parent
        // when it is off so navigation itself never changes a setting.
        string? controlId = item.RouteId == "settings.general" ? item.ControlId switch
        {
            nameof(S.ClickThroughKeyboard) or nameof(S.ClickThroughPanel) when !S.ClickThrough => nameof(S.ClickThrough),
            nameof(S.ForceTopmost) when !S.AlwaysOnTop => nameof(S.AlwaysOnTop),
            _ => item.ControlId
        } : item.ControlId;
        if (!OpenSettingsRoute(item.RouteId, controlId)) return;
        if (controlId is not { } id)
        {
            _navigationButtons.GetValueOrDefault(item.RouteId)?.Focus();
            return;
        }
        // WPF's keyboard focus outline is suppressed for mouse activation. Mark the
        // matched editor on either input path, including controls currently disabled.
        Dispatcher.InvokeAsync(() =>
        {
            if (_settingsPage != item.RouteId) return;
            if (FindSettingsControl(_settingsBody, id) is not { IsVisible: true } target)
            {
                // A conditional placement (for example the clock in indicator style) may
                // be absent. Keep the selected page and leave its settings as the user set them.
                if (!_settingsBody.IsKeyboardFocusWithin && IsActive)
                    _navigationButtons.GetValueOrDefault(item.RouteId)?.Focus();
                return;
            }
            if (AdornerLayer.GetAdornerLayer(target) is not { } layer) return;
            var mark = new SearchMatchOutline(target) { IsHitTestVisible = false };
            layer.Add(mark);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) => { timer.Stop(); layer.Remove(mark); };
            timer.Start();
        }, DispatcherPriority.Loaded);
    }

    private sealed class SearchMatchOutline(FrameworkElement target) : Adorner(target)
    {
        protected override void OnRender(DrawingContext context)
        {
            var pen = new Pen((Brush)target.FindResource("SettingsAccent"), 2);
            context.DrawRoundedRectangle(null, pen, new Rect(target.RenderSize), 4, 4);
        }
    }

    private static int MatchRank(SearchTarget target, string query, string[] words)
    {
        const StringComparison compare = StringComparison.OrdinalIgnoreCase;
        var item = target.Item;
        if (item.Title.Equals(query, compare) || item.TitleEn.Equals(query, compare)) return 0;
        if (item.Title.Contains(query, compare) || item.TitleEn.Contains(query, compare)) return 1;
        if (item.Keywords.Contains(query, compare) || (item.ControlId?.Contains(query, compare) ?? false)) return target.PageOnly ? 3 : 2;
        if (target.PageOnly && item.RouteId.Contains(query, compare)) return 4;
        if (words.Length > 1)
        {
            string context = $"{item.Title} {item.TitleEn} {item.Keywords} {item.ControlId} {target.Page.Title} {target.Page.TitleEn} {target.Page.SectionTitle}";
            if (words.All(word => context.Contains(word, compare))) return 5;
        }
        return int.MaxValue;
    }

    private static readonly DesktopSettingsSearchItem[] CoreSearchItems =
    [
        new("settings.general", "开机自启动", "Start with Windows", nameof(DeckSettings.LaunchAtStartup), "开机启动 登录启动 startup autostart launch on login"),
        new("settings.general", "显示托盘图标", "Show tray icon", nameof(DeckSettings.ShowTrayIcon)),
        new("settings.general", "资源占用", "Resource use", nameof(DeckSettings.MemoryMode), "省资源 平衡 流畅 memory performance saver"),
        new("settings.general", "主题", "Theme", nameof(DeckSettings.Theme), "浅色 深色 dark light"),
        new("settings.general", "语言", "Language", "language", "中英文 中文 简体中文 English Chinese"),
        new("settings.general", "缩放", "Scale", nameof(DeckSettings.PanelScale)),
        new("settings.general", "界面字体", "Interface font", "interface-font"),
        new("settings.general", "字体应用到设置窗口", "Apply font to settings window", nameof(DeckSettings.SettingsFollowsFont)),
        new("settings.general", "背景透明度", "Background transparency", nameof(DeckSettings.SurfaceTransparency), "不透明 opacity"),
        new("settings.general", "启用动画", "Animations", nameof(DeckSettings.Animations), "动效 motion"),
        new("settings.general", "动画时长", "Animation duration", nameof(DeckSettings.AnimationDuration)),
        new("settings.general", "展开延迟", "Expand delay", nameof(DeckSettings.OpenDelay)),
        new("settings.general", "收起延迟", "Collapse delay", nameof(DeckSettings.CloseDelay)),
        new("settings.general", "允许录制软件捕获窗口", "Allow window capture", nameof(DeckSettings.WindowCapture), "录屏 OBS recording"),
        new("settings.general", "兼容 NVIDIA 显示模式切换", "NVIDIA display mode switching", nameof(DeckSettings.AvoidDirect3D9), "optimus"),
        new("settings.general", "显示在其他窗口上方", "Keep above other windows", nameof(DeckSettings.AlwaysOnTop), "置顶 topmost"),
        new("settings.general", "有窗口最大化时", "When a window is maximized", nameof(DeckSettings.Maximized)),
        new("settings.general", "有应用处于无边框全屏时", "When an app is in borderless full screen", nameof(DeckSettings.Borderless)),
        new("settings.general", "有应用处于独占全屏时", "When an app is in exclusive full screen", nameof(DeckSettings.Exclusive)),
        new("settings.general", "有窗口与 BrimDeck 重叠时", "When a window overlaps BrimDeck", nameof(DeckSettings.Occupied)),
        new("settings.general", "同时检测后方窗口", "Also check windows behind", nameof(DeckSettings.BackgroundWindows)),
        new("settings.general", "应用程序规则", "App rules", "settings.general.appRules", "添加应用程序规则 Add an app rule"),
        new("settings.general", "强制置顶", "Force on top", nameof(DeckSettings.ForceTopmost)),
        new("settings.general", "单次置顶", "Raise once", "settings.raiseOnce", "立即置顶 Raise now"),
        new("settings.general", "鼠标穿透模式", "Mouse pass-through", nameof(DeckSettings.ClickThrough)),
        new("settings.general", "展开后的面板可以点击", "Expanded panel takes clicks", nameof(DeckSettings.ClickThroughPanel)),
        new("settings.general", "面板接收键盘", "Panel takes keyboard input", nameof(DeckSettings.ClickThroughKeyboard)),
        new("settings.general", "展开方式", "Expand on", nameof(DeckSettings.ClickToExpand), "悬停点击 hover click"),
        new("settings.appearance", "刘海", "Notch", "settings.style.notch"),
        new("settings.appearance", "胶囊", "Capsule", "settings.style.capsule"),
        new("settings.appearance", "指示条", "Indicator", "settings.style.line"),
        new("settings.expanded", "每次打开时显示", "Page shown on opening", "settings.openingPage"),
        new("settings.expanded", "鼠标滚轮", "Mouse wheel", nameof(DeckSettings.MouseWheel)),
        new("settings.expanded", "右键点击打开设置", "Right-click opens settings", nameof(DeckSettings.RightClickSettings)),
        new("settings.expanded", "展开位置", "Expand at", nameof(DeckSettings.ExpandAtPointer)),
        new("settings.profiles", "自动切换", "Switch automatically", "settings.profiles.autoSwitch", "添加自动切换规则 Add an automatic switch rule"),
        new("settings.profiles", "以当前配置新建", "New from current", "settings.profile.newCurrent"),
        new("settings.profiles", "以默认设置新建", "New with defaults", "settings.profile.newDefault"),
        new("settings.profiles", "导出配置", "Export settings", "settings.backup.export", "备份 backup"),
        new("settings.profiles", "导入配置", "Import settings", "settings.backup.import", "还原 restore"),
        new("settings.profiles", "数据文件夹", "Data folder", "settings.backup.folder"),
        new("settings.plugins", "筛选插件", "Filter plugins", "settings.plugins.filter"),
        new("settings.about", "自动检查更新", "Check for updates automatically", "settings.updates.auto"),
        new("settings.about", "接收测试版更新", "Receive beta updates", "settings.updates.beta")
    ];
}
