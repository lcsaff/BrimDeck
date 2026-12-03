using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private void ChangeSettings(Action<JsonObject> change, string? scope = null)
    {
        if (_disposed || _context is not { Lifetime.IsCancellationRequested: false } context) return;
        var data = context.ReadSettings(scope) as JsonObject ?? [];
        change(data);
        context.WriteSettings(scope, data);
    }

    private FrameworkElement HistorySettings(IDesktopSettingsControls controls)
    {
        var archive = Archive;
        var body = new StackPanel();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var retry = new Button { Content = Loc.T("重试读取历史", "Retry loading history") };
        retry.Click += (_, _) => { if (!_disposed) archive.RetryHistory(); };
        void Update()
        {
            status.Text = archive.HistoryState switch
            {
                NoticeHistoryState.Unreadable => Loc.T("无法读取保存的历史", "Saved history is unreadable"),
                NoticeHistoryState.Unavailable => Loc.T("历史文件夹暂时不可用", "The history folder is unavailable"),
                NoticeHistoryState.Refused => Loc.T("无法使用此历史文件夹", "The history folder cannot be used"),
                NoticeHistoryState.Denied => Loc.T("无法访问历史文件夹", "Access to the history folder was denied"),
                _ => archive.FolderError ?? ""
            };
            retry.Visibility = archive.HistoryState is NoticeHistoryState.Unavailable or NoticeHistoryState.Denied
                ? Visibility.Visible : Visibility.Collapsed;
            body.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        Update();
        body.Loaded += (_, _) => { archive.Changed += Update; Update(); };
        body.Unloaded += (_, _) => archive.Changed -= Update;
        body.Children.Add(status);
        body.Children.Add(retry);
        return controls.Row(Loc.T("历史状态", "History status"), body);
    }

    private FrameworkElement SourceSettings(IDesktopSettingsControls controls, DeckSettings settings, string key, string name, Func<bool> receives)
    {
        var current = settings.NoticeRule(key) ?? new NoticeAppRule { Key = key, Name = name, Enabled = settings.NoticeReceives(key) };
        var content = new StackPanel();
        void Edit(Action<NoticeAppRule> update) => ChangeSettings(data =>
        {
            var rules = data["NoticeApps"]?.Deserialize<List<NoticeAppRule>>() ?? _environment!.Settings().NoticeApps.Select(rule => rule.Copy()).ToList();
            var rule = rules.Find(rule => rule.Key == key);
            if (rule is null)
            {
                rule = new NoticeAppRule { Key = key, Name = name, Enabled = !NoticeKeys.ListedOnly(key) };
                rules.Add(rule);
            }
            update(rule);
            data["NoticeApps"] = JsonSerializer.SerializeToNode(rules);
        });
        void Toggle(Panel panel, string title, bool value, Action<NoticeAppRule, bool> update)
            => panel.Children.Add(controls.Toggle(title, value, enabled => Edit(rule => update(rule, enabled))));
        if (key is WeChatRows.AppKey or FeishuBanners.AppKey or DingTalkPopups.AppKey)
        {
            var chat = new StackPanel { IsEnabled = current.ReadContent };
            var detail = key switch
            {
                WeChatRows.AppKey => Loc.T("读取微信可访问的聊天列表和来电窗口", "Read the accessible WeChat chat list and call window"),
                FeishuBanners.AppKey => Loc.T("读取飞书提示横幅和来电窗口", "Read Feishu banners and call windows"),
                _ => Loc.T("读取钉钉本机消息和来电窗口", "Read local DingTalk messages and call windows")
            };
            if (key == WeChatRows.AppKey)
                content.Children.Add(new TextBlock
                {
                    Text = Loc.T("开启后会临时启用微信辅助功能，以读取聊天列表、定位会话和发送回复；关闭或退出后恢复。", "When enabled, WeChat accessibility is temporarily activated to read the chat list, locate chats and send replies; it is restored when disabled or closed."),
                    TextWrapping = TextWrapping.Wrap
                });
            Toggle(content, detail, current.ReadContent, (rule, enabled) => { rule.ReadContent = enabled; chat.IsEnabled = enabled; });
            Toggle(chat, Loc.T("提示来电", "Show incoming calls"), current.Calls, (rule, enabled) => rule.Calls = enabled);
            if (key is WeChatRows.AppKey or DingTalkPopups.AppKey)
            {
                var sourceStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
                void UpdateSourceStatus()
                {
                    sourceStatus.Text = key == WeChatRows.AppKey ? WeChatReadingStatus() : DingTalkReadingStatus();
                }
                sourceStatus.Loaded += (_, _) => { ChatChanged += UpdateSourceStatus; UpdateSourceStatus(); };
                sourceStatus.Unloaded += (_, _) => ChatChanged -= UpdateSourceStatus;
                UpdateSourceStatus();
                chat.Children.Add(sourceStatus);
            }
            content.Children.Add(chat);
        }
        var looks = new Border();
        content.Children.Add(controls.Segments(Loc.T("提示样式", "Notice style"), current.Styles is not null,
            [(false, Loc.T("通用样式", "General style")), (true, Loc.T("自定义", "Custom"))], enabled =>
            {
                Edit(rule =>
                {
                    if (enabled) { rule.Styles ??= rule.SavedStyles ?? _environment!.Settings().NoticeStyles.Copy(); rule.SavedStyles = null; }
                    else { rule.SavedStyles = rule.Styles; rule.Styles = null; }
                });
                OwnLooks();
            }, "NoticeSourceStyle" + key, 220));
        content.Children.Add(looks);
        OwnLooks();
        content.IsEnabled = receives();
        return content;

        void OwnLooks()
        {
            if (_environment!.Settings().NoticeRule(key)?.Styles is not { } styles) { looks.Child = null; return; }
            var section = new StackPanel();
            foreach (var level in new[] { NoticeLevel.Glow, NoticeLevel.Persistent })
            {
                string label = level == NoticeLevel.Persistent ? Loc.T("常驻", "Stay") : Loc.T("闪动", "Flash");
                var sample = SettingsAction(controls, Loc.T("发送示例", "Send a sample"), () =>
                {
                    if (_environment.Settings().NoticeRule(key)?.Styles?.For(level) is { } look)
                        SendApplicationSample(name, Hub.KnownApps.FirstOrDefault(app => app.Key == key)?.IconRef, level, look);
                });
                section.Children.Add(SettingsSection(controls, label, sample));
                section.Children.Add(controls.Group(SettingsLevelRows(controls, level, styles.For(level), key + level,
                    update => Edit(rule => { if (rule.Styles is { } own) update(own.For(level)); }), includeStayLimit: false)));
            }
            looks.Child = section;
        }
    }

    private string WeChatReadingStatus() => (_wechat?.State ?? Native.WeChatState.Off) switch
    {
        Native.WeChatState.Off => Loc.T("未读取", "Inactive"),
        Native.WeChatState.Reading => Loc.T("正在读取聊天列表", "Reading the chat list"),
        Native.WeChatState.InTray => Loc.T("微信在托盘中，请打开窗口", "Open WeChat from its tray icon"),
        Native.WeChatState.NoList => Loc.T("请切回微信聊天页", "Switch WeChat to its chat page"),
        Native.WeChatState.Refused => (_wechat?.Gate) switch
        {
            Native.WeChatGateResult.NoModule => Loc.T("未找到微信主模块", "WeChat's main module was not found"),
            Native.WeChatGateResult.Unsupported => Loc.T("当前微信版本不支持辅助功能启用", "Accessibility activation is unavailable for this WeChat version"),
            Native.WeChatGateResult.Denied => Loc.T("无法访问微信进程，请检查微信是否以管理员身份运行", "Cannot access WeChat; check whether it is running as administrator"),
            _ => Loc.T("微信未提供可读取的辅助功能控件", "WeChat did not expose readable accessibility controls")
        },
        _ => Loc.T("微信未运行或未登录", "WeChat is not running or signed in")
    };

    private string DingTalkReadingStatus() => (_dingTalkMessages?.State ?? Native.DingTalkState.Off) switch
    {
        Native.DingTalkState.Off => Loc.T("未读取", "Inactive"),
        Native.DingTalkState.Reading => Loc.T("正在读取本机消息", "Reading local messages"),
        Native.DingTalkState.NoKey => Loc.T("未找到当前钉钉账户密钥", "The current DingTalk account key was not found"),
        Native.DingTalkState.Unreadable => Loc.T("无法读取钉钉消息库", "The DingTalk message store could not be read"),
        _ => Loc.T("钉钉未运行或未登录", "DingTalk is not running or signed in")
    };

    private FrameworkElement WslSettings(IDesktopSettingsControls controls, DeckSettings settings)
    {
        var names = WslDistributions.Installed().Concat(settings.NoticeWslDistros).Where(NoticeIntake.IsDistroName)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (names.Length == 0)
            return controls.Group(new Border { Child = SettingsNote(controls, Loc.T("未检测到 WSL 发行版", "No WSL distribution was found")),
                MinHeight = 44, Padding = new Thickness(0, 13, 0, 13) });
        var wsl = Wsl;
        var rows = new List<FrameworkElement>();
        var statuses = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
        {
            var toggle = new CheckBox { Style = controls.Style("SettingsToggle"), VerticalAlignment = VerticalAlignment.Center,
                IsChecked = settings.NoticeWslDistros.Contains(name, StringComparer.OrdinalIgnoreCase) };
            AutomationProperties.SetName(toggle, name);
            toggle.Checked += (_, _) => Set(true);
            toggle.Unchecked += (_, _) => Set(false);
            var status = SettingsNote(controls, "");
            statuses.Add(name, status);
            rows.Add(controls.Row(name, toggle, status));

            void Set(bool enabled) => ChangeSettings(data =>
            {
                var selected = data["NoticeWslDistros"]?.Deserialize<List<string>>() ?? [.. _environment!.Settings().NoticeWslDistros];
                selected.RemoveAll(distro => StringComparer.OrdinalIgnoreCase.Equals(distro, name));
                if (enabled) selected.Add(name);
                data["NoticeWslDistros"] = JsonSerializer.SerializeToNode(selected);
            });
        }
        var body = controls.Group([.. rows]);
        void Update()
        {
            var states = wsl.States;
            foreach (var (name, status) in statuses)
            {
                status.Text = states.TryGetValue(name, out var state) ? Describe(state.State) : "";
                status.ToolTip = state.Detail;
                status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        void StateChanged() { if (!_disposed) _ = body.Dispatcher.InvokeAsync(() => { if (!_disposed && body.IsLoaded) Update(); }); }
        Update();
        body.Loaded += (_, _) => { wsl.StateChanged += StateChanged; Update(); };
        body.Unloaded += (_, _) => wsl.StateChanged -= StateChanged;
        return body;

        static string Describe(WslAgentState state) => state switch
        {
            WslAgentState.NotRunning => Loc.T("运行发行版后自动连接", "Connects when the distribution starts"),
            WslAgentState.Installing => Loc.T("正在安装接收程序…", "Installing the receiver…"),
            WslAgentState.Starting => Loc.T("正在连接…", "Connecting…"),
            WslAgentState.Server or WslAgentState.Monitor => Loc.T("正在接收", "Receiving"),
            WslAgentState.MonitorDenied => Loc.T("总线禁止监视，命令行工具仍可用", "The bus denies monitoring. The command line tool remains available."),
            WslAgentState.NoBus => Loc.T("暂无会话总线", "No session bus"),
            WslAgentState.Unsupported or WslAgentState.NotPackaged => Loc.T("没有适用的接收程序", "No receiver is available for this distribution"),
            WslAgentState.Failed => Loc.T("连接失败，稍后重试", "Connection failed. Retrying shortly."),
            WslAgentState.Idle => Loc.T("接收程序已自动退出", "The idle receiver has exited"),
            _ => ""
        };
    }
}
