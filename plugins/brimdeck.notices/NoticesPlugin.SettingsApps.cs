using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using Path = System.IO.Path;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private FrameworkElement NoticeSources(IDesktopSettingsControls controls, DeckSettings settings)
    {
        var body = new StackPanel();
        body.Children.Add(NoticesOffSection(controls, settings));
        body.Children.Add(WindowsNoticeAccess(controls));

        var common = new (string Key, string Name)[]
        {
            (WeChatRows.AppKey, Loc.T("微信", "WeChat")), (NoticeKeys.Windows("QQ"), "QQ"),
            (DingTalkPopups.AppKey, Loc.T("钉钉", "DingTalk")), (FeishuBanners.AppKey, Loc.T("飞书", "Feishu"))
        };
        var commonKeys = common.Select(item => item.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        body.Children.Add(controls.Section(Loc.T("常用应用", "Common apps"), Loc.T(
            "这些应用的消息可以在岛上提示。QQ 需要在它的设置中打开消息通知；微信、钉钉、飞书可以选择提示方式。展开一行可以看到方法。",
            "These apps' messages can show on the island. QQ needs message notifications turned on in its settings; open a row to see how.")));
        body.Children.Add(controls.Group([AppColumns(controls, true), .. common.Select(app => AppRow(controls, app.Key, app.Name, true, true, null))]));

        var add = SettingsAction(controls, Loc.T("添加应用", "Add app"), () => {});
        AutomationProperties.SetAutomationId(add, "notices.add-app");
        MenuFace(add, Loc.T("添加应用", "Add app"));
        body.Children.Add(SettingsSection(controls, Loc.T("其他应用", "Other apps"), add, Loc.T(
            "通知开启时，BrimDeck 接收所有应用发送的 Windows 通知，并按“通知 › 通用”中的设置在岛上提示。不发送 Windows 通知的应用不会在岛上提示。\n添加应用后，可以单独关闭它的岛上提示、接收或系统横幅；移除后恢复默认设置。",
            "While notices are on, BrimDeck receives the Windows notifications every app sends and shows them on the island as Notices › General sets. An app that sends no Windows notifications does not show on the island.\nOnce added, you can switch off an app's island notice, incoming notices or system banner. Removing it restores the default settings.")));
        var other = new Border();
        body.Children.Add(other);
        void Other()
        {
            var chosen = _environment!.Settings().NoticeApps.Where(rule => NoticeKeys.OnAppList(rule.Key) && !commonKeys.Contains(rule.Key)).ToArray();
            other.Child = chosen.Length == 0
                ? controls.Group(Empty(Loc.T("其他应用发送的 Windows 通知都会接收，并按“通知 › 通用”中的设置显示。要单独关闭或调整某个应用，请点击“添加应用”。",
                    "The Windows notifications other apps send are all received and show as Notices › General sets. To turn one off or set it apart, click Add app.")))
                : controls.Group([AppColumns(controls, true), .. chosen.Select(rule => AppRow(controls, rule.Key, AppName(rule), true, false, Other))]);
        }
        Other();
        add.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            bool Offered(string key) => !commonKeys.Contains(key) && _environment!.Settings().NoticeRule(key) is null;
            var past = new MenuItem { Header = Loc.T("从发过通知的应用添加", "From apps that have sent notices") };
            foreach (var item in Hub.KnownApps.Where(app => !app.Agent && NoticeKeys.OnAppList(app.Key) && Offered(app.Key)).OrderBy(app => app.Name))
                AddMenuItem(past, item.Name, () => AddRule(item.Key, item.Name, Other));
            past.IsEnabled = past.Items.Count > 0;
            menu.Items.Add(past);
            var running = new MenuItem { Header = Loc.T("从正在运行的程序添加", "From running programs") };
            if (_desktop?.Offline != true)
                foreach (var sender in NoticeSenderIds.Running().Where(sender => Offered(NoticeKeys.Windows(sender.AppId))))
                    AddMenuItem(running, sender.Name, () => AddRule(NoticeKeys.Windows(sender.AppId), sender.Name, Other));
            running.IsEnabled = running.Items.Count > 0;
            menu.Items.Add(running);
            var executable = new MenuItem { Header = Loc.T("选择程序文件…", "Choose a program file…") };
            executable.Click += async (_, _) =>
            {
                if (_context is not { Lifetime.IsCancellationRequested: false } context) return;
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("程序文件|*.exe", "Programs|*.exe"), CheckFileExists = true };
                if (dialog.ShowDialog(Window.GetWindow(body)) != true) return;
                var task = NoticeSenderIds.ForExecutableAsync(dialog.FileName);
                context.Track(task);
                var found = await task;
                if (context.Lifetime.IsCancellationRequested) return;
                if (found is not null) AddRule(NoticeKeys.Windows(found.AppId), found.Name, Other);
                else add.ToolTip = Loc.T("未找到此程序的通知发送者标识。请先从此程序发送通知。", "No notification sender ID was found. Let this program send a notification first.");
            };
            menu.Items.Add(executable);
            ShowMenu(add, menu);
        };

        body.Children.Add(controls.Section("WSL", Loc.T(
            "开启后，该发行版中的程序可以用命令行工具和 notify-send 在岛上提示。BrimDeck 不会为此启动发行版。",
            "Once on, programs in the distribution can show notices with the command line tool and notify-send. BrimDeck never starts a distribution for this.")));
        body.Children.Add(WslSettings(controls, settings));

        var programActions = new StackPanel { Orientation = Orientation.Horizontal };
        var copy = SettingsAction(controls, Loc.T("复制命令行路径", "Copy command line path"), () =>
        {
            using var helper = _context?.OpenExternalFile("helpers/BrimDeck.Notify.exe");
            string command = Path.Combine(AppContext.BaseDirectory, "brim.exe");
            if (!File.Exists(command)) command = helper?.Name ?? Path.Combine(AppContext.BaseDirectory, "BrimDeck.Notify.exe");
            try { Clipboard.SetText(command); } catch (System.Runtime.InteropServices.ExternalException) { }
        });
        var manage = SettingsAction(controls, Loc.T("管理来源", "Manage sources"), () => {});
        MenuFace(manage, Loc.T("管理来源", "Manage sources"));
        manage.Margin = new Thickness(8, 0, 0, 0);
        programActions.Children.Add(copy);
        programActions.Children.Add(manage);
        body.Children.Add(SettingsSection(controls, Loc.T("命令行与程序", "Command line and programs"), programActions, Loc.T(
            "管理通过 brim 或 WSL 发送提示的来源。程序首次发送通知后才会列出。",
            "Manages sources that send notices through brim or WSL. A program appears after its first notice.")));
        var programs = new Border();
        body.Children.Add(programs);
        void Programs()
        {
            var current = _environment!.Settings();
            var chosen = current.NoticeApps.Where(rule => ProgramSource(rule.Key)).ToArray();
            var rows = new List<FrameworkElement>();
            if (chosen.Length == 0)
            {
                rows.Add(Empty(Loc.T("BrimDeck 自带命令行工具 brim。自己写的脚本或程序可以用它把提示发到岛上，例如编译完成、备份结束时提醒你。通常无需使用，用法见使用说明 ↗。",
                    "BrimDeck comes with a command line tool, brim. Scripts and programs of your own can use it to show notices on the island, such as when a build or a backup finishes. See the documentation ↗.")));
                rows.Add(Empty(Loc.T("程序第一次用 brim 发来提示后，这里才能列出它的名称。这些提示默认都会接收；要单独关闭或调整某个程序，请在“管理来源”中选出它。",
                    "A program can be listed here only once its first notice through brim has given its name. Its notices are received by default; to turn one off or set it apart, choose it in Manage sources.")));
            }
            else
            {
                rows.Add(AppColumns(controls, false));
                rows.AddRange(chosen.Select(rule => AppRow(controls, rule.Key, AppName(rule), false, false, Programs)));
            }
            rows.Add(controls.Toggle(Loc.T("允许命令行读取和删除所有通知", "Let the command line list and remove all notices"), current.NoticeCommandAccess,
                value => ChangeSettings(data => data[nameof(DeckSettings.NoticeCommandAccess)] = value),
                Loc.T("关闭时，命令行只能读取和删除它自己发来的提示。开启后，本机的命令行程序可以访问所有通知。",
                    "When off, the command line lists and removes only the notices it sent. When on, local command line programs can access all notices.")));
            programs.Child = controls.Group([.. rows]);
        }
        Programs();
        manage.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            foreach (var item in Hub.KnownApps.Where(app => !app.Agent && ProgramSource(app.Key)).OrderBy(app => app.Name))
            {
                var existing = _environment!.Settings().NoticeRule(item.Key);
                var menuItem = new MenuItem { Header = item.Name, IsCheckable = true, IsChecked = existing is not null };
                menuItem.Click += (_, _) =>
                {
                    if (menuItem.IsChecked) AddRule(item.Key, item.Name, Programs);
                    else RemoveRule(item.Key, Programs);
                };
                menu.Items.Add(menuItem);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("尚无程序来源", "No program sources yet"), IsEnabled = false });
            ShowMenu(manage, menu);
        };
        return body;

        void MenuFace(Button menu, string title)
        {
            menu.Style = controls.Style("SettingsOutlineButton");
            menu.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center },
                    new System.Windows.Shapes.Path { Data = Geometry.Parse("M0.5,0.5 L4.5,4.5 L8.5,0.5"), Width = 9, Height = 5,
                        Stroke = controls.Brush("SettingsTextPrimary"), StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round,
                        Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }
                }
            };
            AutomationProperties.SetName(menu, title);
        }

        FrameworkElement Empty(string text) => new Border { Padding = new Thickness(0, 13, 0, 13), Child = SettingsNote(controls, text) };
        string AppName(NoticeAppRule rule) => rule.Name.Length > 0 ? rule.Name : Hub.KnownApps.FirstOrDefault(app => app.Key == rule.Key)?.Name ?? rule.Key;
        bool ProgramSource(string key) => (key.StartsWith("cli:", StringComparison.Ordinal) || key.StartsWith("wsl:", StringComparison.Ordinal)) &&
            !Hub.KnownApps.Any(app => app.Key == key && app.Agent);
    }

    private FrameworkElement NoticesOffSection(IDesktopSettingsControls controls, DeckSettings settings)
    {
        if (settings.NoticesEnabled) return new Border { Visibility = Visibility.Collapsed };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(SettingsAction(controls, Loc.T("收起外观", "Collapsed view"), () => _desktop?.OpenSettings("settings.appearance", "notices")));
        var expanded = SettingsAction(controls, Loc.T("展开外观", "Expanded view"), () => _desktop?.OpenSettings("settings.expanded", null));
        expanded.Margin = new Thickness(6, 0, 0, 0);
        actions.Children.Add(expanded);
        return controls.Group(controls.Row(Loc.T("通知未开启", "Notices are off"), actions,
            SettingsNote(controls, Loc.T("可在“收起外观”或“展开外观”中开启", "Turn it on under Collapsed view or Expanded view"))));
    }

    private FrameworkElement WindowsNoticeAccess(IDesktopSettingsControls controls)
    {
        var windows = WindowsSource;
        var status = SettingsNote(controls, "");
        var access = SettingsAction(controls, Loc.T("允许读取 Windows 通知", "Allow Windows notification access"), () => {});
        var row = controls.Group(controls.Row(Loc.T("Windows 通知", "Windows notifications"), access), status);
        void Update()
        {
            row.Visibility = windows.State is NoticeSourceState.NeedsAccess or NoticeSourceState.Denied or NoticeSourceState.Failed
                ? Visibility.Visible : Visibility.Collapsed;
            status.Text = windows.State switch
            {
                NoticeSourceState.NeedsAccess => Loc.T("等待授权", "Waiting for permission"),
                NoticeSourceState.Denied => Loc.T("Windows 隐私设置拒绝了访问", "Access denied in Windows privacy settings"),
                NoticeSourceState.Failed => Loc.T("接收失败", "Receiving failed"),
                _ => ""
            };
            status.ToolTip = windows.Detail;
        }
        void Changed()
        {
            if (!_disposed) row.Dispatcher.InvokeAsync(Update);
        }
        row.Loaded += (_, _) => { windows.StateChanged += Changed; Update(); };
        row.Unloaded += (_, _) => windows.StateChanged -= Changed;
        access.Click += async (_, _) =>
        {
            if (_context is not { Lifetime.IsCancellationRequested: false } context) return;
            var request = windows.RequestAccessAsync();
            context.Track(request);
            await request;
            if (context.Lifetime.IsCancellationRequested) return;
            windows.Refresh(baseline: true);
            Update();
        };
        Update();
        return row;
    }

    private static Grid AppGrid()
    {
        var row = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (double width in new[] { 80d, 72, 96, 24 })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        return row;
    }

    private static FrameworkElement AppColumns(IDesktopSettingsControls controls, bool windows)
    {
        var row = AppGrid();
        row.MinHeight = 28;
        Column(2, Loc.T("岛上提示", "Island"), Loc.T("关闭后，通知只进入通知页，不在岛上提示。",
            "When off, notices only go to the notices page and do not show on the island."));
        Column(3, Loc.T("接收", "Receive"), windows
            ? Loc.T("关闭后，BrimDeck 不再显示这个应用的通知。Windows 自己的通知不受影响。",
                "When off, BrimDeck no longer shows this app's notices. Windows' own notifications are not affected.")
            : Loc.T("关闭后，BrimDeck 不再显示这个来源的提示。", "When off, BrimDeck no longer shows this source's notices."));
        if (windows) Column(4, Loc.T("系统横幅", "System banner"), Loc.T(
            "与 Windows 设置中这个应用的“显示通知横幅”是同一个开关，在这里切换会直接修改 Windows 设置。关闭后，通知仍会进入 Windows 通知中心。",
            "The same switch as this app's Show notification banners in Windows Settings. When off, notices still go to Windows' notification center."));
        return row;

        void Column(int index, string title, string help)
        {
            var label = controls.Heading(title, help);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(label, index);
            row.Children.Add(label);
        }
    }

    private FrameworkElement AppRow(IDesktopSettingsControls controls, string key, string name, bool windows, bool common, Action? rebuild)
    {
        var environment = _environment!;
        DeckSettings Current() => environment.Settings();
        bool Receives() => Current().NoticeReceives(key);
        var setting = Current().NoticeRule(key);
        var known = Hub.KnownApps.FirstOrDefault(app => app.Key == key);
        var row = AppGrid();
        if (common) row.MinHeight = 59;
        var stack = new StackPanel { Children = { row } };
        string? reference = known?.IconRef ?? (key switch
        {
            WeChatRows.AppKey => "brand:wechat", DingTalkPopups.AppKey => "brand:dingtalk", FeishuBanners.AppKey => "brand:feishu",
            _ when key == NoticeKeys.Windows("QQ") => "brand:qq", _ => null
        });
        FrameworkElement icon = reference is not null && ReadPicture(reference) is { } image
            ? new Image { Source = image, Width = 20, Height = 20 }
            : _desktop?.IconPlate(name, NoticeIconPath(reference), 20, Colors.Gray) ?? new Border { Width = 20, Height = 20 };
        icon.Margin = new Thickness(0, 0, 12, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);

        var title = new TextBlock { Text = name, FontSize = 13, MaxWidth = 200, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name };
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        var details = new Border { Visibility = Visibility.Collapsed, Padding = new Thickness(32, 0, 0, 0) };
        void OpenDetails()
        {
            if (details.Visibility == Visibility.Visible) { details.Visibility = Visibility.Collapsed; return; }
            details.Child ??= SourceSettings(controls, Current(), key, name, Receives);
            details.Visibility = Visibility.Visible;
        }
        var open = SettingsAction(controls, "", OpenDetails);
        open.Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0.5,0.5 L4.5,4.5 L0.5,8.5"),
            Width = 6, Height = 10, Stretch = Stretch.Uniform, Stroke = controls.Brush("SettingsTextSecondary"), StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center };
        open.Style = controls.Style("SettingsGlyphButton");
        open.Margin = new Thickness(2, 0, 0, 0);
        AutomationProperties.SetName(open, Loc.T("展开：", "Open: ") + name);
        heading.Children.Add(title);
        heading.Children.Add(open);
        var note = SettingsNote(controls, "");
        var dot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0), Children = { dot, note } };
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 12, 7),
            Children = { heading, status } };
        Grid.SetColumn(labels, 1);
        row.Children.Add(labels);
        var island = Switch(2, Loc.T("岛上提示", "Island"), setting?.Level != NoticeLevel.Silent,
            value => Edit(rule => rule.Level = value ? NoticeLevel.Auto : NoticeLevel.Silent));
        var receive = Switch(3, Loc.T("接收", "Receive"), Receives(), value => { Edit(rule => rule.Enabled = value); Update(); });
        if (windows && key.StartsWith("windows:", StringComparison.Ordinal) && _desktop?.Offline != true)
        {
            string appId = key["windows:".Length..];
            var registry = new NoticeBannerRegistry();
            try
            {
                if (appId != IWindowsNoticeSource.OwnAppId && NoticeBanners.Shown(registry, appId) is { } shown)
                    Switch(4, Loc.T("系统横幅", "System banner"), shown, value =>
                    {
                        if (!NoticeBanners.SetShown(registry, appId, value))
                            note.Text = Loc.T("无法修改系统横幅设置", "Could not change the system banner setting");
                    });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { _desktop?.Log(ex); }
        }
        if (!common && rebuild is not null)
        {
            var remove = SettingsAction(controls, "×", () => RemoveRule(key, rebuild));
            remove.Style = controls.Style("SettingsGlyphButton");
            AutomationProperties.SetName(remove, Loc.T("移除：", "Remove: ") + name);
            Grid.SetColumn(remove, 5);
            row.Children.Add(remove);
        }
        stack.Children.Add(details);
        stack.Loaded += (_, _) => { Hub.Changed += Update; ChatChanged += Update; Update(); };
        stack.Unloaded += (_, _) => { Hub.Changed -= Update; ChatChanged -= Update; };
        Update();
        return stack;

        void Update()
        {
            bool enabled = Receives();
            island.IsEnabled = enabled;
            title.Foreground = controls.Brush(enabled ? "SettingsTextPrimary" : "SettingsTextSecondary");
            var (message, working, offerHelp) = SourceStatus();
            note.Inlines.Clear();
            note.Inlines.Add(new Run(message));
            if (offerHelp)
            {
                var help = new Hyperlink(new Run(Loc.T(" 查看开启方法", " See setup steps")))
                { Foreground = controls.Brush("SettingsAccentText"), TextDecorations = null };
                help.Click += (_, _) => OpenDetails();
                note.Inlines.Add(help);
            }
            status.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            dot.Visibility = common ? Visibility.Visible : Visibility.Collapsed;
            dot.Fill = working ? controls.Brush("SettingsPositive") : Brushes.Transparent;
            dot.Stroke = working ? null : controls.Brush("SettingsTextTertiary");
            if (details.Child is FrameworkElement child) child.IsEnabled = enabled;
        }
        (string Message, bool Working, bool Help) SourceStatus()
        {
            if (!Receives()) return (Loc.T("已关闭接收", "Receiving is off"), false, false);
            if (key == WeChatRows.AppKey)
                return (Current().NoticeRule(key)?.ReadContent == true ? WeChatReadingStatus() :
                    Loc.T("按任务栏闪烁提示", "Shown when the taskbar button flashes"), true, false);
            if (key == DingTalkPopups.AppKey && Current().NoticeRule(key)?.ReadContent == true)
                return (DingTalkReadingStatus(), _dingTalkMessages?.State == Native.DingTalkState.Reading, false);
            var last = Hub.KnownApps.FirstOrDefault(app => app.Key == key);
            if (key is DingTalkPopups.AppKey or FeishuBanners.AppKey && last is null)
                return (Loc.T("任务栏闪烁 · 还没有收到通知", "Taskbar flashes · no notifications yet"), false, true);
            if (common && key == NoticeKeys.Windows("QQ") && (_desktop?.Offline == true || AppIdentity.RegisteredName("QQ") is null))
                return (Loc.T("未安装", "Not installed"), false, true);
            return last is null ? (Loc.T("尚未收到通知", "No notifications yet"), false, common) :
                (Loc.T("最近收到：", "Last notice: ") + NoticeText.Relative(last.LastSeen, DateTimeOffset.UtcNow), true, false);
        }
        CheckBox Switch(int column, string label, bool value, Action<bool> changed)
        {
            var toggle = new CheckBox { Style = controls.Style("SettingsToggle"), IsChecked = value, Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle, name + " · " + label);
            toggle.Checked += (_, _) => changed(true);
            toggle.Unchecked += (_, _) => changed(false);
            Grid.SetColumn(toggle, column);
            row.Children.Add(toggle);
            return toggle;
        }
        void Edit(Action<NoticeAppRule> edit) => EditRules(rules =>
        {
            var rule = rules.Find(item => item.Key == key);
            if (rule is null)
            {
                rule = new NoticeAppRule { Key = key, Name = name, Enabled = !NoticeKeys.ListedOnly(key) };
                rules.Add(rule);
            }
            edit(rule);
        });
    }

    private void EditRules(Action<List<NoticeAppRule>> edit) => ChangeSettings(data =>
    {
        var rules = data[nameof(DeckSettings.NoticeApps)]?.Deserialize<List<NoticeAppRule>>() ??
            _environment!.Settings().NoticeApps.Select(rule => rule.Copy()).ToList();
        edit(rules);
        data[nameof(DeckSettings.NoticeApps)] = JsonSerializer.SerializeToNode(rules);
    });

    private void AddRule(string key, string name, Action rebuild)
    {
        EditRules(rules => { if (!rules.Any(rule => rule.Key == key)) rules.Add(new NoticeAppRule { Key = key, Name = name }); });
        rebuild();
    }

    private void RemoveRule(string key, Action rebuild)
    {
        EditRules(rules => rules.RemoveAll(rule => rule.Key == key));
        rebuild();
    }

    private static void AddMenuItem(MenuItem parent, string label, Action selected)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => selected();
        parent.Items.Add(item);
    }

    private void ShowMenu(Button anchor, ContextMenu menu)
    {
        if (_desktop is { } desktop) desktop.Controls(null).ShowMenu(anchor, menu);
        else { menu.PlacementTarget = anchor; menu.IsOpen = true; }
    }
}
