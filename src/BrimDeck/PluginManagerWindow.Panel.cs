using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private readonly HashSet<string> _openLayouts = new(StringComparer.Ordinal);
    private static bool CanResetCorePage(string page) => page is "settings.general" or "settings.appearance" or "settings.expanded" or "settings.hotkeys";

    internal bool ResetCorePage(string page, bool confirmed)
    {
        if (!confirmed || !CanResetCorePage(page)) return false;
        var defaults = new DeckSettings();
        if (page == "settings.general") _app.SetLaunchAtStartup(defaults.LaunchAtStartup);
        Change(settings =>
        {
            switch (page)
            {
                case "settings.general":
                    settings.ShowTrayIcon = defaults.ShowTrayIcon;
                    settings.MemoryMode = defaults.MemoryMode;
                    settings.AlwaysOnTop = defaults.AlwaysOnTop;
                    settings.ForceTopmost = defaults.ForceTopmost;
                    settings.WindowCapture = defaults.WindowCapture;
                    settings.AvoidDirect3D9 = defaults.AvoidDirect3D9;
                    settings.Maximized = defaults.Maximized;
                    settings.Borderless = defaults.Borderless;
                    settings.Exclusive = defaults.Exclusive;
                    settings.Occupied = defaults.Occupied;
                    settings.BackgroundWindows = defaults.BackgroundWindows;
                    settings.FullscreenRules = [];
                    settings.ClickThrough = defaults.ClickThrough;
                    settings.ClickThroughPanel = defaults.ClickThroughPanel;
                    settings.ClickThroughKeyboard = defaults.ClickThroughKeyboard;
                    settings.ClickThroughByRule = false;
                    settings.ClickToExpand = defaults.ClickToExpand;
                    settings.OpenDelay = defaults.OpenDelay;
                    settings.CloseDelay = defaults.CloseDelay;
                    settings.Animations = defaults.Animations;
                    settings.AnimationDuration = defaults.AnimationDuration;
                    settings.PanelScale = defaults.PanelScale;
                    settings.Language = Loc.SystemLanguage();
                    settings.Theme = defaults.Theme;
                    settings.SurfaceTransparency = defaults.SurfaceTransparency;
                    settings.UiFont = defaults.UiFont;
                    settings.SettingsFollowsFont = defaults.SettingsFollowsFont;
                    break;
                case "settings.appearance":
                    settings.Style = defaults.Style;
                    settings.LineOpens = defaults.LineOpens;
                    settings.GripDoubleClick = defaults.GripDoubleClick;
                    settings.NotchEdge = defaults.NotchEdge;
                    settings.NotchWidth = defaults.NotchWidth;
                    settings.NotchHeight = defaults.NotchHeight;
                    settings.NotchOffsetX = defaults.NotchOffsetX;
                    settings.NotchAnchor = defaults.NotchAnchor;
                    settings.NotchAutoWidth = defaults.NotchAutoWidth;
                    settings.CapsuleWidth = defaults.CapsuleWidth;
                    settings.CapsuleHeight = defaults.CapsuleHeight;
                    settings.CapsuleOffsetX = defaults.CapsuleOffsetX;
                    settings.CapsuleTop = defaults.CapsuleTop;
                    settings.CapsuleAutoWidth = defaults.CapsuleAutoWidth;
                    settings.LineEdge = defaults.LineEdge;
                    settings.LineLength = defaults.LineLength;
                    settings.LineThickness = defaults.LineThickness;
                    settings.LineTop = defaults.LineTop;
                    settings.LineOffsetX = defaults.LineOffsetX;
                    settings.LineAnchor = defaults.LineAnchor;
                    settings.NotchOrder = [.. defaults.NotchOrder];
                    settings.CapsuleOrder = [.. defaults.CapsuleOrder];
                    RegistrationViews.StoreOrder(settings, nameof(settings.NotchOrder), defaults.NotchOrder.Select(part => ContributionIds.Parts[part]).ToArray());
                    RegistrationViews.StoreOrder(settings, nameof(settings.CapsuleOrder), defaults.CapsuleOrder.Select(part => ContributionIds.Parts[part]).ToArray());
                    break;
                case "settings.expanded":
                    settings.ExpandAtPointer = defaults.ExpandAtPointer;
                    settings.RightClickSettings = defaults.RightClickSettings;
                    settings.MouseWheel = defaults.MouseWheel;
                    settings.ContributionLayout[nameof(settings.DefaultPage)] = "last";
                    ContributionIds.SyncLegacyChoice(settings, nameof(settings.DefaultPage), "last");
                    settings.PageOrder = [.. defaults.PageOrder];
                    RegistrationViews.StoreOrder(settings, nameof(settings.PageOrder), defaults.PageOrder.Select(item => ContributionIds.Pages[item]).ToArray());
                    break;
                case "settings.hotkeys":
                    foreach (var kind in Enum.GetValues<HotkeyKind>().Where(kind => kind is not (HotkeyKind.Refresh or HotkeyKind.Notices)))
                        settings.SetHotkey(kind, defaults.Hotkey(kind));
                    break;
            }
        });
        return true;
    }

    private FrameworkElement GeneralControls(DeckSettings settings, FormControls controls)
    {
        var panel = new StackPanel();
        panel.Children.Add(Section(Loc.T("启动与资源占用", "Startup and resources")));
        panel.Children.Add(controls.Toggle(Loc.T("随 Windows 启动", "Start with Windows"), settings.LaunchAtStartup, _app.SetLaunchAtStartup));
        panel.Children.Add(controls.Toggle(Loc.T("显示托盘图标", "Show tray icon"), settings.ShowTrayIcon, value => Change(s => s.ShowTrayIcon = value)));
        panel.Children.Add(controls.Choice(Loc.T("资源占用", "Resource use"), settings.MemoryMode,
            [(MemoryMode.Saver, Loc.T("省资源", "Saver")), (MemoryMode.Balanced, Loc.T("平衡", "Balanced")), (MemoryMode.Smooth, Loc.T("流畅", "Smooth"))],
            value => Change(s => s.MemoryMode = value), nameof(settings.MemoryMode)));
        var exit = new Button { Content = Loc.T("退出", "Exit"), HorizontalAlignment = HorizontalAlignment.Left };
        exit.Click += (_, _) => _app.ExitApplication();
        panel.Children.Add(controls.Row(Loc.T("退出 BrimDeck", "Exit BrimDeck"), exit));
        panel.Children.Add(Section(Loc.T("交互与窗口", "Interaction and windows")));
        panel.Children.Add(controls.Toggle(Loc.T("窗口置顶", "Always on top"), settings.AlwaysOnTop, value => Change(s => s.AlwaysOnTop = value)));
        panel.Children.Add(controls.Toggle(Loc.T("强制置顶", "Force topmost"), settings.ForceTopmost, value => Change(s => s.ForceTopmost = value)));
        panel.Children.Add(controls.Toggle(Loc.T("允许捕获面板窗口", "Allow window capture"), settings.WindowCapture, value => Change(s => s.WindowCapture = value)));
        panel.Children.Add(controls.Toggle(Loc.T("点击穿透", "Mouse pass-through"), settings.ClickThrough, value => Change(s =>
        {
            s.ClickThrough = value;
            s.ClickThroughByRule = false;
        })));
        panel.Children.Add(controls.Toggle(Loc.T("点击展开", "Click to expand"), settings.ClickToExpand, value => Change(s => s.ClickToExpand = value)));
        panel.Children.Add(Number(controls, Loc.T("展开延迟（毫秒）", "Open delay (ms)"), settings.OpenDelay, value => Change(s => s.OpenDelay = (int)value), 0, 10_000));
        panel.Children.Add(Number(controls, Loc.T("收起延迟（毫秒）", "Close delay (ms)"), settings.CloseDelay, value => Change(s => s.CloseDelay = (int)value), 0, 10_000));
        panel.Children.Add(controls.Toggle(Loc.T("启用动画", "Enable animations"), settings.Animations, value => Change(s => s.Animations = value)));
        panel.Children.Add(Number(controls, Loc.T("动画时长（毫秒）", "Animation duration (ms)"), settings.AnimationDuration,
            value => Change(s => s.AnimationDuration = (int)value), 0, 2_000));
        panel.Children.Add(Section(Loc.T("外观与语言", "Appearance and language")));
        panel.Children.Add(controls.Choice(Loc.T("面板缩放", "Panel scale"), settings.PanelScale,
            PanelScales.Choices.Select(scale => (scale, $"{scale}%")).ToArray(), scale => Change(s => s.PanelScale = scale), nameof(settings.PanelScale)));
        panel.Children.Add(controls.Choice(Loc.T("语言", "Language"), settings.Language,
            [(Loc.Chinese, "简体中文"), (Loc.English, "English")], value => Change(s => s.Language = value), nameof(settings.Language)));
        panel.Children.Add(controls.Choice(Loc.T("设置主题", "Settings theme"), settings.Theme,
            [(SettingsTheme.System, Loc.T("跟随系统", "System")), (SettingsTheme.Light, Loc.T("浅色", "Light")),
                (SettingsTheme.Dark, Loc.T("深色", "Dark"))], value => Change(s => s.Theme = value), nameof(settings.Theme)));
        panel.Children.Add(Number(controls, Loc.T("背景透明度（%）", "Background transparency (%)"), settings.SurfaceTransparency,
            value => Change(s => s.SurfaceTransparency = (int)value), 0, DeckSettings.MaxSurfaceTransparency));
        var fontChoices = new[] { ("", Loc.T("默认", "Default")) };
        var font = new ComboBox { Width = 190, IsTextSearchEnabled = true, Style = controls.Style("SettingsCombo"),
            ItemsSource = fontChoices.Select(choice => choice.Item2).Concat(settings.UiFont.Length > 0 ? [settings.UiFont] : Array.Empty<string>()).ToArray(),
            SelectedIndex = settings.UiFont.Length > 0 ? 1 : 0 };
        AutomationName(font, Loc.T("界面字体", "Interface font"));
        controls.StylePopup(font);
        bool loading = false, listed = false;
        font.DropDownOpened += (_, _) =>
        {
            if (listed) return;
            listed = loading = true;
            var current = settings.UiFont;
            var names = new[] { fontChoices[0].Item2 }.Concat(current.Length == 0 ? [] : new[] { current })
                .Concat(Fonts.Installed()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            font.ItemsSource = names;
            font.SelectedIndex = current.Length == 0 ? 0 : Array.IndexOf(names, current);
            loading = false;
        };
        font.SelectionChanged += (_, _) =>
        {
            if (!loading && font.SelectedItem is string family) Change(s => s.UiFont = font.SelectedIndex == 0 ? "" : family);
        };
        panel.Children.Add(controls.Row(Loc.T("界面字体", "Interface font"), font));
        panel.Children.Add(controls.Toggle(Loc.T("字体应用到设置窗口", "Apply font to settings window"), settings.SettingsFollowsFont,
            value => Change(s => s.SettingsFollowsFont = value)));
        panel.Children.Add(controls.Toggle(Loc.T("避免加载 Direct3D 9（重启后生效）", "Avoid Direct3D 9 (applies after restart)"), settings.AvoidDirect3D9,
            value => Change(s => s.AvoidDirect3D9 = value)));
        panel.Children.Add(Section(Loc.T("窗口行为", "Window behavior")));
        panel.Children.Add(BehaviorControl(controls, Loc.T("有窗口最大化时", "When a window is maximized"), settings.Maximized,
            value => Change(s => s.Maximized = value), nameof(settings.Maximized)));
        panel.Children.Add(BehaviorControl(controls, Loc.T("有应用处于无边框全屏时", "When an app is in borderless full screen"), settings.Borderless,
            value => Change(s => s.Borderless = value), nameof(settings.Borderless)));
        panel.Children.Add(BehaviorControl(controls, Loc.T("有应用处于独占全屏时", "When an app is in exclusive full screen"), settings.Exclusive,
            value => Change(s => s.Exclusive = value), nameof(settings.Exclusive)));
        panel.Children.Add(BehaviorControl(controls, Loc.T("有窗口与 BrimDeck 重叠时", "When a window overlaps BrimDeck"), settings.Occupied,
            value => Change(s => s.Occupied = value), nameof(settings.Occupied)));
        panel.Children.Add(controls.Toggle(Loc.T("同时检测后方窗口", "Also check windows behind"), settings.BackgroundWindows,
            value => Change(s => s.BackgroundWindows = value)));
        panel.Children.Add(WindowApplicationRules(settings, controls));
        return panel;
    }

    private FrameworkElement CollapsedControls(DeckSettings settings, FormControls controls, RegisteredContribution[] registrations)
    {
        var panel = new StackPanel();
        panel.Children.Add(controls.Choice(Loc.T("收起样式", "Collapsed style"), settings.Style,
            [(CompactStyle.Notch, Loc.T("刘海", "Notch")), (CompactStyle.Capsule, Loc.T("胶囊", "Capsule")), (CompactStyle.Line, Loc.T("指示条", "Indicator"))],
            style => Change(s => s.Style = style), nameof(settings.Style)));
        var compact = registrations.Where(entry => entry.Contribution.Kind == ContributionKind.Compact).ToArray();
        AddShape(CompactStyle.Notch, "notch", Loc.T("刘海", "Notch"));
        AddShape(CompactStyle.Capsule, "capsule", Loc.T("胶囊", "Capsule"));
        panel.Children.Add(Section(Loc.T("指示条", "Indicator")));
        panel.Children.Add(EdgeControl(controls, settings.LineEdge, value => Change(s => s.LineEdge = value), nameof(settings.LineEdge)));
        panel.Children.Add(AnchorControl(controls, DeckSettings.Anchor(CompactStyle.Line, settings.LineEdge, settings.LineAnchor), value => Change(s => s.LineAnchor = value), nameof(settings.LineAnchor)));
        panel.Children.Add(Number(controls, Loc.T("长度", "Length"), settings.LineLength, value => Change(s => s.LineLength = value), 1, 5_000));
        panel.Children.Add(Number(controls, Loc.T("厚度", "Thickness"), settings.LineThickness, value => Change(s => s.LineThickness = value), 1, 100));
        panel.Children.Add(Number(controls, Loc.T("指示条偏移", "Indicator offset"), settings.LineOffsetX, value => Change(s => s.LineOffsetX = value), -4_000, 4_000));
        panel.Children.Add(Number(controls, Loc.T("指示条边距", "Indicator edge distance"), settings.LineTop, value => Change(s => s.LineTop = value), -4_000, 4_000));
        panel.Children.Add(controls.Choice(Loc.T("指示条探出形态", "Indicator opens as"), settings.LineOpens,
            [(IndicatorOpens.Panel, Loc.T("展开面板", "Expanded panel")), (IndicatorOpens.Notch, Loc.T("刘海", "Notch")),
                (IndicatorOpens.Capsule, Loc.T("胶囊", "Capsule"))],
            value => Change(s => s.LineOpens = value), nameof(settings.LineOpens)));
        AddPlacedForms(panel, registrations, "settings.appearance", "indicator");
        return panel;

        void AddShape(CompactStyle style, string key, string caption)
        {
            var group = new StackPanel { Margin = new Thickness(0, 12, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(group, "settings.appearance." + key);
            group.Children.Add(Section(caption));
            bool notch = style == CompactStyle.Notch;
            if (notch) group.Children.Add(EdgeControl(controls, settings.NotchEdge, value => Change(s => s.NotchEdge = value), nameof(settings.NotchEdge)));
            if (notch) group.Children.Add(AnchorControl(controls, DeckSettings.Anchor(style, settings.NotchEdge, settings.NotchAnchor), value => Change(s => s.NotchAnchor = value), nameof(settings.NotchAnchor)));
            group.Children.Add(controls.Toggle(Loc.T("自动宽度", "Automatic width"), notch ? settings.NotchAutoWidth : settings.CapsuleAutoWidth,
                value => Change(s => s.SetCompactAutoWidth(style, value))));
            group.Children.Add(Number(controls, Loc.T("宽度", "Width"), notch ? settings.NotchWidth : settings.CapsuleWidth,
                value => Change(s => { s.SetCompactAutoWidth(style, false); s.SetCompactWidth(style, value); }), 1, 5_000));
            group.Children.Add(Number(controls, Loc.T("高度", "Height"), notch ? settings.NotchHeight : settings.CapsuleHeight,
                value => Change(s => { if (notch) s.NotchHeight = value; else s.CapsuleHeight = value; }), 1, 500));
            group.Children.Add(Number(controls, Loc.T("水平偏移", "Horizontal offset"), notch ? settings.NotchOffsetX : settings.CapsuleOffsetX,
                value => Change(s => { if (notch) s.NotchOffsetX = value; else s.CapsuleOffsetX = value; }), -4_000, 4_000));
            if (!notch) group.Children.Add(Number(controls, Loc.T("顶部距离", "Distance from top"), settings.CapsuleTop,
                value => Change(s => s.CapsuleTop = value), -4_000, 4_000));
            if (compact.Length != 0) group.Children.Add(LayoutControls(settings, compact, style));
            AddPlacedForms(group, registrations, "settings.appearance", key);
            panel.Children.Add(group);
        }
    }

    private FrameworkElement ExpandedControls(DeckSettings settings, FormControls controls, RegisteredContribution[] registrations)
    {
        var panel = new StackPanel();
        panel.Children.Add(controls.Toggle(Loc.T("从指针处展开", "Expand at the pointer"), settings.ExpandAtPointer, value => Change(s => s.ExpandAtPointer = value)));
        panel.Children.Add(controls.Toggle(Loc.T("右键打开设置", "Right-click to open settings"), settings.RightClickSettings, value => Change(s => s.RightClickSettings = value)));
        panel.Children.Add(controls.Choice(Loc.T("鼠标滚轮", "Mouse wheel"), settings.MouseWheel,
            [(MouseWheelAction.None, Loc.T("无", "None")), (MouseWheelAction.Pages, Loc.T("切换页面", "Change pages")),
                (MouseWheelAction.Volume, Loc.T("音量", "Volume"))], value => Change(s => s.MouseWheel = value), nameof(settings.MouseWheel)));
        var pages = registrations.Where(entry => entry.Contribution.Kind == ContributionKind.Page).ToArray();
        if (pages.Length > 0)
        {
            var opening = new[] { ("last", Loc.T("上次打开的页", "Last open page")), ("hover", Loc.T("指向的组件", "Pointed widget")) }
                .Concat(pages.Select(page => (page.Contribution.Id, RegistrationViews.Title(page)))).ToArray();
            panel.Children.Add(controls.Choice(Loc.T("默认展开页", "Page to open"),
                (string?)settings.ContributionLayout[nameof(settings.DefaultPage)] ?? "last", opening, id => Change(s =>
                {
                    s.ContributionLayout[nameof(s.DefaultPage)] = id;
                    ContributionIds.SyncLegacyChoice(s, nameof(s.DefaultPage), id);
                }), nameof(settings.DefaultPage)));
            panel.Children.Add(LayoutControls(settings, pages, null));
        }
        AddPlacedForms(panel, registrations, "settings.expanded", "expanded");
        return panel;
    }

    private static FrameworkElement Section(string title) => new TextBlock { Text = title, FontSize = 16,
        FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) };

    private static FrameworkElement EdgeControl(FormControls controls, ScreenEdge edge, Action<ScreenEdge> change, string group) =>
        controls.Choice(Loc.T("停靠边缘", "Dock edge"), edge,
            [(ScreenEdge.Top, Loc.T("顶部", "Top")), (ScreenEdge.Bottom, Loc.T("底部", "Bottom")),
                (ScreenEdge.Left, Loc.T("左侧", "Left")), (ScreenEdge.Right, Loc.T("右侧", "Right"))], change, group);

    private static (WindowBehavior Value, string Label)[] Behaviors() =>
        [(WindowBehavior.Normal, Loc.T("保持原有样式", "Keep style")), (WindowBehavior.PassThrough, Loc.T("开启鼠标穿透", "Pass-through")),
            (WindowBehavior.Line, Loc.T("显示为指示条", "As indicator")), (WindowBehavior.Hide, Loc.T("隐藏", "Hide"))];

    private static FrameworkElement BehaviorControl(FormControls controls, string label, WindowBehavior value, Action<WindowBehavior> change, string group) =>
        controls.Choice(label, value, Behaviors(), change, group);

    private static FrameworkElement AnchorControl(FormControls controls, EdgeAnchor value, Action<EdgeAnchor> change, string group) =>
        controls.Choice(Loc.T("停靠位置", "Dock anchor"), value,
            [(EdgeAnchor.Screen, Loc.T("屏幕边缘", "Screen edge")), (EdgeAnchor.Taskbar, Loc.T("任务栏边缘", "Taskbar edge"))], change, group);

    private FrameworkElement WindowApplicationRules(DeckSettings settings, FormControls controls)
    {
        var panel = new StackPanel();
        var choices = new[] { (-1, Loc.T("沿用通用规则", "Use general rule")) }
            .Concat(Behaviors().Select(item => ((int)item.Value, item.Label))).ToArray();
        for (int index = 0; index < settings.FullscreenRules.Count; index++)
        {
            int position = index;
            var rule = settings.FullscreenRules[index];
            var body = new StackPanel();
            AddEditor(body, rule, position);
            body.Children.Add(controls.Choice(Loc.T("最大化", "Maximized"), rule.Maximized is { } maximized ? (int)maximized : -1, choices,
                value => Edit(position, item => item with { Maximized = value < 0 ? null : (WindowBehavior)value }), "window-rule-maximized-" + position));
            body.Children.Add(controls.Choice(Loc.T("无边框全屏", "Borderless full screen"), rule.Borderless is { } borderless ? (int)borderless : -1, choices,
                value => Edit(position, item => item with { Borderless = value < 0 ? null : (WindowBehavior)value }), "window-rule-borderless-" + position));
            body.Children.Add(controls.Choice(Loc.T("独占全屏", "Exclusive full screen"), rule.Exclusive is { } exclusive ? (int)exclusive : -1, choices,
                value => Edit(position, item => item with { Exclusive = value < 0 ? null : (WindowBehavior)value }), "window-rule-exclusive-" + position));
            var remove = new Button { Content = Loc.T("移除", "Remove"), HorizontalAlignment = HorizontalAlignment.Left };
            remove.Click += (_, _) => Change(next => { if (position < next.FullscreenRules.Count) next.FullscreenRules.RemoveAt(position); });
            body.Children.Add(remove);
            panel.Children.Add(new Expander { Header = rule.Name.Length > 0 ? rule.Name : rule.Path, Content = body });
        }
        AddEditor(panel, null, -1);
        return new Expander { Header = Loc.T("应用窗口规则", "Application window rules"), Content = panel };

        void Edit(int position, Func<FullscreenRule, FullscreenRule> edit) => Change(next =>
        {
            if (position < next.FullscreenRules.Count) next.FullscreenRules[position] = edit(next.FullscreenRules[position]);
        });

        void AddEditor(Panel target, FullscreenRule? rule, int position)
        {
            var name = new TextBox { Text = rule?.Name ?? "", MinWidth = 120 };
            var path = new TextBox { Text = rule?.Path ?? "", MinWidth = 120 };
            AutomationName(name, Loc.T("进程名称", "Process name"));
            AutomationName(path, Loc.T("可执行文件路径", "Executable path"));
            target.Children.Add(controls.Row(Loc.T("进程名称", "Process name"), name));
            target.Children.Add(controls.Row(Loc.T("可执行文件路径", "Executable path"), path));
            var apply = new Button { Content = rule is null ? Loc.T("添加应用规则", "Add application rule") : Loc.T("应用", "Apply"),
                HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetAutomationId(apply, "window-rule-apply-" + position);
            apply.Click += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(name.Text) && string.IsNullOrWhiteSpace(path.Text)) return;
                if (rule is null) Change(next => next.FullscreenRules.Add(new(name.Text.Trim(), path.Text.Trim())));
                else Edit(position, item => item with { Name = name.Text.Trim(), Path = path.Text.Trim() });
            };
            target.Children.Add(apply);
        }
    }

    private static FrameworkElement Number(FormControls controls, string title, double value, Action<double> change, double min, double max)
    {
        var input = new TextBox { Text = value.ToString("0.##"), Width = 82, Style = controls.Style("SettingsNumber") };
        AutomationName(input, title);
        var apply = new Button { Content = Loc.T("应用", "Apply"), Margin = new Thickness(6, 0, 0, 0) };
        var editor = new WrapPanel { Children = { input, apply } };
        apply.Click += (_, _) => Commit();
        input.KeyDown += (_, args) => { if (args.Key == System.Windows.Input.Key.Enter) { Commit(); args.Handled = true; } };
        return controls.Row(title, editor);

        void Commit()
        {
            if (!double.TryParse(input.Text, out var number) || !double.IsFinite(number)) { input.Focus(); input.SelectAll(); return; }
            change(Math.Clamp(number, min, max));
        }
    }

    private static void AutomationName(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    private FrameworkElement HotkeyControls(DeckSettings settings, FormControls controls)
    {
        var body = new StackPanel();
        foreach (var kind in Enum.GetValues<HotkeyKind>().Where(kind => kind is not (HotkeyKind.Refresh or HotkeyKind.Notices)))
        {
            var input = new TextBox { Text = settings.Hotkey(kind), MinWidth = 130, ToolTip = "Ctrl+Alt+F10" };
            var apply = new Button { Content = Loc.T("应用", "Apply") };
            apply.Click += (_, _) => Change(s => s.SetHotkey(kind, input.Text.Trim()));
            var editor = new WrapPanel();
            editor.Children.Add(input);
            editor.Children.Add(apply);
            if (!string.IsNullOrWhiteSpace(input.Text))
                editor.Children.Add(new TextBlock { Text = HotkeyState(_app.StatusOf(kind)), Margin = new Thickness(6, 3, 0, 0) });
            body.Children.Add(controls.Row(HotkeyLabel(kind), editor));
        }
        const string key = "globalHotkeys";
        var group = new Expander { Header = Loc.T("全局快捷键", "Global shortcuts"), Content = body, IsExpanded = _openLayouts.Contains(key) };
        group.Expanded += (_, _) => _openLayouts.Add(key);
        group.Collapsed += (_, _) => _openLayouts.Remove(key);
        return group;
    }

    private static string HotkeyLabel(HotkeyKind kind) => kind switch
    {
        HotkeyKind.OpenSettings => Loc.T("打开设置", "Open settings"),
        HotkeyKind.NextProfile => Loc.T("切换方案", "Next profile"),
        HotkeyKind.Expand => Loc.T("展开或收起", "Expand or collapse"),
        HotkeyKind.Hide => Loc.T("隐藏或显示", "Hide or show"),
        HotkeyKind.ClickThrough => Loc.T("切换点击穿透", "Toggle mouse pass-through"),
        HotkeyKind.HoldClickThrough => Loc.T("暂时点击穿透", "Hold for mouse pass-through"),
        HotkeyKind.Resize => Loc.T("调整尺寸", "Resize"),
        HotkeyKind.Move => Loc.T("移动收起面板", "Move collapsed panel"),
        HotkeyKind.CycleStyle => Loc.T("循环收起样式", "Cycle collapsed style"),
        HotkeyKind.LineStyle => Loc.T("切换指示条", "Toggle indicator"),
        >= HotkeyKind.Page1 and <= HotkeyKind.Page10 => Loc.T($"展开页位置 {kind - HotkeyKind.Page1 + 1}", $"Page position {kind - HotkeyKind.Page1 + 1}"),
        _ => kind.ToString()
    };

    private static string HotkeyState(HotkeyStatus status) => status switch
    {
        HotkeyStatus.Active => Loc.T("已注册", "Registered"),
        HotkeyStatus.InUse => Loc.T("组合键已被占用", "Shortcut in use"),
        HotkeyStatus.Invalid => Loc.T("组合键无效", "Invalid shortcut"),
        _ => status.ToString()
    };

    private FrameworkElement LayoutControls(DeckSettings settings, RegisteredContribution[] registrations, CompactStyle? style)
    {
        string key = style switch
        {
            CompactStyle.Capsule => nameof(settings.CapsuleOrder),
            CompactStyle.Notch => nameof(settings.NotchOrder),
            _ => nameof(settings.PageOrder)
        };
        string visibleKey = style switch { CompactStyle.Capsule => "capsule.visible", CompactStyle.Notch => "notch.visible", _ => "visible" };
        var byId = registrations.ToDictionary(item => item.Contribution.Id, StringComparer.Ordinal);
        var order = RegistrationViews.Ordered([], byId.Keys, settings.ContributionLayout[key]).Where(byId.ContainsKey).ToList();
        var body = new StackPanel();
        var controls = new FormControls(this);
        foreach (var id in order)
        {
            var item = byId[id];
            var title = RegistrationViews.Title(item);
            var row = new WrapPanel();
            if (style is not null && RegistrationViews.OwnsCompactVisibility(_app, item))
                row.Children.Add(controls.Label(title));
            else
            {
                var toggle = new CheckBox { Content = title,
                    IsChecked = RegistrationViews.Shown(_app, settings, settings.CurrentProfile, item, style ?? settings.Style) };
                toggle.Click += (_, _) => Change(s => RegistrationViews.Layout(s, id, create: true)![visibleKey] = toggle.IsChecked == true);
                row.Children.Add(toggle);
            }
            int index = order.IndexOf(id);
            AddMove(Loc.T("上移", "Move up"), index - 1);
            AddMove(Loc.T("下移", "Move down"), index + 1);
            if (style is null)
            {
                var preferences = PluginSettings.Read(settings, item.PluginId, settings.CurrentProfile);
                var fallback = ((double?)preferences["page.width"] ?? 640, (double?)preferences["page.height"] ?? 240);
                var geometry = RegistrationViews.Layout(settings, id);
                var width = new TextBox { Text = (geometry?["width"]?.GetValue<double>() ?? fallback.Item1).ToString(), Width = 55 };
                var height = new TextBox { Text = (geometry?["height"]?.GetValue<double>() ?? fallback.Item2).ToString(), Width = 55 };
                row.Children.Add(controls.Row(Loc.T("宽度", "Width"), width));
                row.Children.Add(controls.Row(Loc.T("高度", "Height"), height));
                var apply = new Button { Content = Loc.T("应用尺寸", "Apply size") };
                apply.Click += (_, _) =>
                {
                    if (!double.TryParse(width.Text, out double w) || !double.IsFinite(w) ||
                        !double.TryParse(height.Text, out double h) || !double.IsFinite(h)) return;
                    Change(s =>
                    {
                        var layout = RegistrationViews.Layout(s, id, create: true)!;
                        layout["width"] = Math.Clamp(w, DeckPages.MinWidth, DeckPages.MaxWidth);
                        layout["height"] = Math.Clamp(h, DeckPages.MinHeight, DeckPages.MaxHeight);
                    });
                };
                row.Children.Add(apply);
            }
            body.Children.Add(row);

            void AddMove(string label, int destination)
            {
                var move = new Button { Content = label, Margin = new Thickness(4, 0, 0, 0), IsEnabled = destination >= 0 && destination < order.Count };
                move.Click += (_, _) => Change(s =>
                {
                    var reordered = order.ToList();
                    (reordered[index], reordered[destination]) = (reordered[destination], reordered[index]);
                    RegistrationViews.StoreOrder(s, key, reordered);
                    var fullOrder = s.ContributionLayout[key]!.AsArray().Select(node => (string)node!).ToArray();
                    ContributionIds.SyncLegacyOrder(s, key, fullOrder);
                });
                row.Children.Add(move);
            }
        }
        var expander = new Expander { Header = style is null ? Loc.T("展开页布局", "Expanded panel layout") : Loc.T("收起栏布局", "Collapsed layout"),
            Content = body, Margin = new Thickness(0, 5, 0, 5), IsExpanded = _openLayouts.Contains(key) };
        expander.Expanded += (_, _) => _openLayouts.Add(key);
        expander.Collapsed += (_, _) => _openLayouts.Remove(key);
        return expander;
    }

    private void Change(Action<DeckSettings> edit)
    {
        var next = _app.Settings.Copy();
        edit(next);
        _app.UpdateSettings(next);
        Refresh(true);
    }
}
