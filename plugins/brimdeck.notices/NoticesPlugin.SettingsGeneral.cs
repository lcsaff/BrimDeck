using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin : IDesktopSettingsReset, IDesktopSettingsSearch
{
    IReadOnlyList<DesktopSettingsSearchItem> IDesktopSettingsSearch.SettingsSearchItems(string contributionId) =>
        contributionId == SettingsId ?
        [
            new("settings.appearance", "提示新通知", "Show new notices", nameof(DeckSettings.NoticeIsland)),
            new("brimdeck.mail.settings", "识别验证码", "Recognize verification codes", nameof(DeckSettings.NoticeCodeCopy)),
            new("brimdeck.mail.settings", "遮住验证码", "Hide verification codes", nameof(DeckSettings.NoticeCodes)),
            new(SettingsId + ".general", "合并为一组", "Stack as one group", nameof(DeckSettings.NoticeAgentsMerged)),
            new(SettingsId + ".general", "有通知时悬停不展开", "No hover expand during a notice", nameof(DeckSettings.NoticeHoverStays)),
            new(SettingsId + ".apps", "添加应用", "Add app", "notices.add-app", "应用通知 app notifications")
        ] : [];

    public bool CanResetSettings(string contributionId, string group) => contributionId == SettingsId && group is "general" or "apps";

    public void ResetSettings(string contributionId, string group, string? profileId, PanelPalette currentPalette)
    {
        if (!CanResetSettings(contributionId, group) || _disposed) return;
        if (group == "apps")
        {
            ChangeSettings(data =>
            {
                data[nameof(DeckSettings.NoticeApps)] = JsonSerializer.SerializeToNode(DeckSettings.DefaultNoticeApps());
                data[nameof(DeckSettings.NoticeAppsListed)] = true;
            });
            return;
        }
        if (_desktop is { } desktop)
        {
            var shared = desktop.Settings.Copy();
            shared.NoticeStripAgents = true;
            shared.NoticeAgentsMerged = false;
            desktop.ApplyProfile(null, shared);
        }
        var defaults = new DeckSettings();
        ChangeSettings(data =>
        {
            data[nameof(DeckSettings.NoticeStyles)] = JsonSerializer.SerializeToNode(new NoticeLevelStyles());
            data[nameof(DeckSettings.NoticeStaySeconds)] = defaults.NoticeStaySeconds;
            data[nameof(DeckSettings.NoticeSoundVolume)] = defaults.NoticeSoundVolume;
            data[nameof(DeckSettings.NoticeStripIcons)] = defaults.NoticeStripIcons;
            data[nameof(DeckSettings.NoticeHoverStays)] = defaults.NoticeHoverStays;
            data[nameof(DeckSettings.NoticeRespectFocus)] = defaults.NoticeRespectFocus;
            data[nameof(DeckSettings.NoticesPausedUntil)] = null;
            data[nameof(DeckSettings.NoticeHistory)] = defaults.NoticeHistory;
            data[nameof(DeckSettings.NoticeHistoryHours)] = defaults.NoticeHistoryHours;
        });
    }

    private FrameworkElement SettingsView(DesktopViewRequest request)
    {
        var body = new StackPanel();
        if (request.Controls is not { } controls || _context is not { } context || _environment is not { } environment) return body;
        var settings = _desktop?.Profile(request.ProfileId) ?? environment.Settings();
        var global = environment.Settings();
        if (request.Group == "mail.off") return NoticesOffSection(controls, global);
        if (request.Group.StartsWith("mail.account.", StringComparison.Ordinal))
        {
            string key = request.Group["mail.account.".Length..];
            if (global.MailAccounts.FirstOrDefault(account => MailAppKey(account.Id) == key) is not { } account) return body;
            var enabled = new CheckBox { Style = controls.Style("SettingsToggle"), Padding = new Thickness(0),
                IsChecked = global.NoticeRule(key)?.Level != NoticeLevel.Silent, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(enabled, Loc.T("岛上提示 ", "Island ") + account.Address);
            enabled.Checked += (_, _) => ChangeMailRule(NoticeLevel.Auto);
            enabled.Unchecked += (_, _) => ChangeMailRule(NoticeLevel.Silent);
            return enabled;

            void ChangeMailRule(NoticeLevel level) => EditRules(rules =>
            {
                var rule = rules.Find(item => item.Key == key);
                if (rule is null) { rule = new NoticeAppRule { Key = key, Name = account.Address }; rules.Add(rule); }
                rule.Level = level;
            });
        }
        if (request.Group == "mail")
        {
            body.Children.Add(controls.Section(Loc.T("验证码", "Verification codes")));
            var hidden = controls.Toggle(Loc.T("遮住验证码", "Hide verification codes"), global.NoticeCodes,
                value => ChangeSettings(data => data[nameof(DeckSettings.NoticeCodes)] = value),
                Loc.T("用圆点遮住识别到的验证码，只能用按钮复制。", "Hides a recognized code with dots; it can only be copied with the button."));
            hidden.IsEnabled = global.NoticeCodeCopy;
            var recognize = controls.Toggle(Loc.T("识别验证码", "Recognize verification codes"), global.NoticeCodeCopy, value =>
            {
                ChangeSettings(data => data[nameof(DeckSettings.NoticeCodeCopy)] = value);
                hidden.IsEnabled = value;
            }, Loc.T("识别邮件和应用通知里的验证码，在岛上和通知页提供“复制验证码”按钮。",
                "Recognizes a verification code in mail and app notices and offers a \"Copy code\" button on the island and the notices page."));
            AutomationProperties.SetAutomationId(recognize, nameof(DeckSettings.NoticeCodeCopy));
            AutomationProperties.SetAutomationId(hidden, nameof(DeckSettings.NoticeCodes));
            body.Children.Add(controls.Group(recognize, hidden));
            return body;
        }
        if (request.Group is "" or "notices")
        {
            var toggle = controls.Toggle(Loc.T("提示新通知", "Show new notices"), settings.NoticeIsland,
                value => ChangeSettings(data => data[nameof(DeckSettings.NoticeIsland)] = value, request.ProfileId),
                Loc.T("收到通知时，在刘海、胶囊或指示条上按“通知 › 通用”中的样式显示。每块屏幕按自己使用的配置决定是否显示。与“展开外观”中的通知页互不影响。",
                    "Shows an arriving notice on the notch, capsule or indicator, with the styles under Notices › General. Each screen follows its profile. Independent of the notices page under Expanded view."));
            AutomationProperties.SetAutomationId(toggle, nameof(DeckSettings.NoticeIsland));
            if (request.Group == "notices") return toggle;
            body.Children.Add(controls.Section(Loc.T("通知", "Notices")));
            body.Children.Add(controls.Group(toggle));
        }
        if (request.Group == "apps") return NoticeSources(controls, settings);
        if (request.Group is not ("" or "general")) return body;

        if (!settings.NoticeIsland)
            body.Children.Add(controls.Group(controls.Row(Loc.T("当前配置未开启“提示新通知”", "\"Show new notices\" is off in this profile"),
                SettingsAction(controls, Loc.T("收起外观", "Collapsed view"), () => _desktop?.OpenSettings("settings.appearance", "notices")),
                SettingsNote(controls, Loc.T("使用这份配置的屏幕不显示提示，可在“收起外观”中开启", "Screens using this profile show no notices; turn it on under Collapsed view")))));
        body.Children.Add(controls.Section(Loc.T("收起外观", "Collapsed view")));
        var merged = controls.Toggle(Loc.T("合并为一组", "Stack as one group"), global.NoticeAgentsMerged,
            value => SetAgentOptions(s => s.NoticeAgentsMerged = value),
            Loc.T("Agent 会话与应用图标放在同一组。关闭后分为两组，Agent 在前。", "Stacks the agents' sessions with app icons. Off, the two groups are shown separately, agents first."));
        AutomationProperties.SetAutomationId(merged, nameof(DeckSettings.NoticeAgentsMerged));
        merged.IsEnabled = global.NoticeStripAgents;
        var hover = controls.Toggle(Loc.T("有通知时悬停不展开", "No hover expand during a notice"), global.NoticeHoverStays,
            value => ChangeSettings(data => data[nameof(DeckSettings.NoticeHoverStays)] = value),
            Loc.T("仅在悬停展开时生效。有通知时悬停不展开面板，可以直接点击“打开”按钮。", "While a notice shows, hovering keeps the panel closed so its Open button can be clicked."));
        AutomationProperties.SetAutomationId(hover, nameof(DeckSettings.NoticeHoverStays));
        hover.IsEnabled = !settings.ClickToExpand;
        body.Children.Add(controls.Group(
            controls.Toggle(Loc.T("显示应用图标", "Show app icons"), global.NoticeStripIcons,
                value => ChangeSettings(data => data[nameof(DeckSettings.NoticeStripIcons)] = value),
                Loc.T("在未读数量前显示应用图标，最多 3 个。关闭后显示铃铛。", "Shows up to 3 app icons before the unread count. Off, a bell shows.")),
            controls.Toggle(Loc.T("显示 Agent 会话", "Show agent sessions"), global.NoticeStripAgents,
                value => { SetAgentOptions(s => s.NoticeStripAgents = value); merged.IsEnabled = value; },
                Loc.T("显示 Agent 正在运行、等待处理和刚完成的会话。", "Shows the agents' sessions that are working, waiting for you or just finished.")),
            merged, hover));

        foreach (var level in new[] { NoticeLevel.Glow, NoticeLevel.Persistent })
        {
            bool persistent = level == NoticeLevel.Persistent;
            string heading = persistent
                ? Loc.T("常驻 · 来电、提醒等需要处理的通知，处理前持续提示", "Stay · calls, reminders and other notices that need handling, shown until handled")
                : Loc.T("闪动 · 新消息等普通通知，提示一次后恢复原样", "Flash · everyday notices such as new messages, shown once");
            var sample = SettingsAction(controls, Loc.T("发送示例", "Send a sample"), () => SendSettingsSample(level));
            AutomationProperties.SetName(sample, Loc.T("发送示例", "Send a sample") + " " +
                (persistent ? Loc.T("常驻", "Stay") : Loc.T("闪动", "Flash")));
            body.Children.Add(SettingsSection(controls, heading, sample));
            body.Children.Add(controls.Group(SettingsLevelRows(controls, level, global.NoticeStyles.For(level), level.ToString(), change =>
                ChangeSettings(data =>
                {
                    var styles = data[nameof(DeckSettings.NoticeStyles)]?.Deserialize<NoticeLevelStyles>() ?? environment.Settings().NoticeStyles.Copy();
                    change(styles.For(level));
                    data[nameof(DeckSettings.NoticeStyles)] = JsonSerializer.SerializeToNode(styles);
                }))));
        }

        string folder = Path.Combine(environment.DataDirectory, NoticeSoundFiles.Folder);
        var preview = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        preview.Tick += (_, _) =>
        {
            preview.Stop();
            string sound = NoticeSounds.Of(environment.Settings().NoticeStyles.Flash.Sound, NoticeLevel.Glow);
            _sounds?.Once(sound.Length > 0 ? sound : NoticeSounds.DefaultShort);
        };
        body.Unloaded += (_, _) => preview.Stop();
        var openFolder = SettingsAction(controls, Loc.T("打开文件夹", "Open folder"), () =>
        {
            try { Directory.CreateDirectory(folder); _desktop?.Open(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { environment.Log(ex); }
        });
        body.Children.Add(SettingsSection(controls, Loc.T("提示音", "Sounds"), openFolder));
        body.Children.Add(controls.Group(controls.SliderRow(Loc.T("音量", "Volume"), global.NoticeSoundVolume, 0, 100, 5, "%", value =>
        {
            ChangeSettings(data => data[nameof(DeckSettings.NoticeSoundVolume)] = (int)Math.Round(value));
            preview.Stop();
            preview.Start();
        })));

        body.Children.Add(controls.Section(Loc.T("免打扰", "Quiet times")));
        var pause = new Button { Style = controls.Style("SettingsButton") };
        var pauseStatus = SettingsNote(controls, "");
        var quietStatus = SettingsNote(controls, "");
        void UpdateQuiet()
        {
            pause.Content = Paused ? Loc.T("恢复", "Resume") : Loc.T("暂停 1 小时", "Pause for 1 hour");
            pauseStatus.Text = Paused && environment.Settings().NoticesPausedUntil is { } until
                ? Loc.T($"已暂停至 {until.ToLocalTime():HH:mm}，期间的通知只进入通知页", $"Paused until {until.ToLocalTime():HH:mm}; notices meanwhile only go to the notices page") : "";
            quietStatus.Text = !Paused && QuietNow() ? Loc.T("Windows 正处于专注、演示或锁定状态，提示暂不显示", "Windows is in focus, presentation or locked state; notices are held back") : "";
            pauseStatus.Visibility = pauseStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            quietStatus.Visibility = quietStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var quietRefresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        pause.Click += (_, _) => { Pause(Paused ? null : TimeSpan.FromHours(1)); UpdateQuiet(); };
        quietRefresh.Tick += (_, _) => UpdateQuiet();
        body.Loaded += (_, _) => { UpdateQuiet(); quietRefresh.Start(); };
        body.Unloaded += (_, _) => quietRefresh.Stop();
        UpdateQuiet();
        body.Children.Add(controls.Group(controls.Toggle(Loc.T("专注与演示时不打扰", "Quiet during focus and presentations"), global.NoticeRespectFocus,
            value => { ChangeSettings(data => data[nameof(DeckSettings.NoticeRespectFocus)] = value); UpdateQuiet(); },
            Loc.T("Windows 专注会话或演示模式期间不在岛上提示，结束后显示一次数量汇总。",
                "No notices show during a Windows focus session or presentation mode; afterwards one summary says how many arrived.")),
            quietStatus, controls.Row(Loc.T("暂停提醒", "Pause notices"), pause), pauseStatus));

        var archive = Archive;
        var clear = SettingsAction(controls, "", () => Hub.Clear());
        AutomationProperties.SetName(clear, Loc.T("清空通知历史", "Clear notice history"));
        void CountHistory() => clear.Content = Loc.T($"清空（{Hub.Notices.Count} 条）", $"Clear ({Hub.Notices.Count})");
        CountHistory();
        clear.Loaded += (_, _) => { Hub.Changed += CountHistory; CountHistory(); };
        clear.Unloaded += (_, _) => Hub.Changed -= CountHistory;
        body.Children.Add(SettingsSection(controls, Loc.T("通知历史", "Notice history"), clear,
            Loc.T("最多保留 500 条。", "At most 500 are kept.")));
        int[] hours = [1, 24, 72, 168, 720];
        var retention = new ComboBox
        {
            Width = 120,
            Style = controls.Style("SettingsCombo"),
            ItemsSource = new[] { Loc.T("退出时清空", "Until exit") }.Concat(hours.Select(h => h < 24
                ? Loc.T($"{h} 小时", $"{h} h") : Loc.T($"{h / 24} 天", Loc.Count(h / 24, "day", "days")))).ToArray(),
            SelectedIndex = !global.NoticeHistory ? 0 : Array.IndexOf(hours, global.NoticeHistoryHours) is var index && index >= 0 ? index + 1 : 2
        };
        controls.StylePopup(retention);
        AutomationProperties.SetName(retention, Loc.T("保留时间", "Keep for"));
        retention.SelectionChanged += (_, _) =>
        {
            int selected = retention.SelectedIndex;
            if (selected < 0) return;
            ChangeSettings(data =>
            {
                data[nameof(DeckSettings.NoticeHistory)] = selected > 0;
                if (selected > 0) data[nameof(DeckSettings.NoticeHistoryHours)] = hours[selected - 1];
            });
        };
        var historyRows = new List<FrameworkElement> { controls.Row(Loc.T("保留时间", "Keep for"), retention) };
        if (archive.HistoryState is NoticeHistoryState.Unreadable or NoticeHistoryState.Unavailable or NoticeHistoryState.Refused or NoticeHistoryState.Denied)
        {
            historyRows.Add(HistorySettings(controls));
            var fix = archive.CanRestrictFolder
                ? SettingsAction(controls, Loc.T("仅限本人访问", "Make it mine only"), async () => await archive.CloseHistoryFolderAsync())
                : SettingsAction(controls, Loc.T("清空并重建", "Clear and start again"), archive.ResetHistory);
            historyRows.Add(controls.Row(Loc.T("历史存储", "History storage"), fix));
        }
        body.Children.Add(controls.Group([.. historyRows]));
        if (request.Group.Length == 0) body.Children.Add(NoticeSources(controls, settings));
        return body;

        void SetAgentOptions(Action<DeckSettings> edit)
        {
            if (_desktop is not { } desktop) return;
            var updated = desktop.Settings.Copy();
            edit(updated);
            desktop.ApplyProfile(null, updated);
        }
    }

    private FrameworkElement[] SettingsLevelRows(IDesktopSettingsControls controls, NoticeLevel level, NoticeStyle style, string group,
        Action<Action<NoticeStyle>> edit, bool includeStayLimit = true)
    {
        var effect = controls.Segments(Loc.T("效果", "Effect"), (style.Liquid, style.Light || !style.Liquid),
            [((false, true), Loc.T("辉光", "Glow")), ((true, false), Loc.T("液态", "Liquid")), ((true, true), Loc.T("辉光 + 液态", "Glow + liquid"))],
            value => edit(s => { s.Liquid = value.Item1; s.Light = value.Item2; }), "NoticeEffect" + group, Loc.IsEnglish ? 312 : 280);
        string colorLabel = Loc.T("颜色", "Color");
        var colors = new StackPanel { Orientation = Orientation.Horizontal };
        string[] labels = [Loc.T("蓝色", "Blue"), Loc.T("绿色", "Green"), Loc.T("琥珀色", "Amber"), Loc.T("红色", "Red"), Loc.T("紫色", "Purple")];
        var choices = new[] { ("", Loc.T("白色", "White")) }.Concat(NoticeStyle.Swatches.Zip(labels)).Append(
            (NoticeStyle.AppColor, Loc.T("跟随应用图标的颜色", "The app icon's color")));
        foreach (var (value, label) in choices)
        {
            Brush brush;
            if (value == NoticeStyle.AppColor)
            {
                var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                int[] indices = [0, 4, 3, 2];
                double[] offsets = [.08, .36, .64, .92];
                for (int i = 0; i < indices.Length; i++)
                    gradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(NoticeStyle.Swatches[indices[i]]), offsets[i]));
                brush = gradient;
            }
            else brush = new SolidColorBrush(value.Length == 0 ? IslandNotice.DefaultLight : (Color)ColorConverter.ConvertFromString(value));
            var swatch = new RadioButton { Style = controls.Style("SettingsClockSwatch"), GroupName = "NoticeLight" + group,
                IsChecked = style.Color == value, ToolTip = label, Margin = new Thickness(colors.Children.Count == 0 ? 0 : 6, 0, 0, 0), Background = brush };
            AutomationProperties.SetName(swatch, colorLabel + " " + label);
            swatch.Checked += (_, _) => edit(s => s.Color = value);
            colors.Children.Add(swatch);
        }
        FrameworkElement duration = level == NoticeLevel.Persistent
            ? controls.SliderRow(Loc.T("最长停留", "Stays at most"), _environment!.Settings().NoticeStaySeconds,
                DeckSettings.MinNoticeStay, DeckSettings.MaxNoticeStay, 10, Loc.T(" 秒", " s"),
                value => ChangeSettings(data => data[nameof(DeckSettings.NoticeStaySeconds)] = (int)Math.Round(value)))
            : controls.StepsRow(Loc.T("停留时间", "Shown for"), style.Seconds, NoticeStyle.SecondsSteps,
                Loc.T(" 秒", " s"), value => edit(s => s.Seconds = value));
        var colorRow = controls.Row(colorLabel, colors);
        var sound = SettingsSoundRow(controls, level, style, edit);
        return level == NoticeLevel.Persistent && !includeStayLimit ? [effect, colorRow, sound] : [effect, colorRow, duration, sound];
    }

    private FrameworkElement SettingsSoundRow(IDesktopSettingsControls controls, NoticeLevel level, NoticeStyle style, Action<Action<NoticeStyle>> edit)
        => controls.Row(Loc.T("提示音", "Sound"), SettingsSoundCombo(controls, level, style, edit, Loc.T("提示音", "Sound"), 200));

    FrameworkElement? IDesktopNoticeSettingsData.SoundChoice(DesktopViewRequest request, NoticeLevel level, NoticeStyle style,
        Action<Action<NoticeStyle>> edit, string label, double width)
        => request.Controls is { } controls && _environment is not null ? SettingsSoundCombo(controls, level, style, edit, label, width) : null;

    private ComboBox SettingsSoundCombo(IDesktopSettingsControls controls, NoticeLevel level, NoticeStyle style,
        Action<Action<NoticeStyle>> edit, string label, double width)
    {
        var kind = NoticeSounds.KindOf(level) ?? NoticeSoundKind.Short;
        var environment = _environment!;
        string directory = NoticeSoundFiles.GroupFolder(Path.Combine(environment.DataDirectory, NoticeSoundFiles.Folder), kind);
        string chosen = NoticeSounds.Of(style.Sound, level);
        var combo = new ComboBox { Width = width, Style = controls.Style("SettingsCombo") };
        controls.StylePopup(combo);
        AutomationProperties.SetName(combo, label);
        var choices = new List<(string Id, string Label)>();
        bool updating = false;
        void Select()
        {
            updating = true;
            combo.SelectedIndex = Math.Max(0, choices.FindIndex(choice => choice.Id.Equals(chosen, StringComparison.OrdinalIgnoreCase)));
            updating = false;
        }
        void Fill()
        {
            var files = NoticeSounds.Files(directory);
            choices.Clear();
            choices.Add((NoticeSounds.None, Loc.T("无", "None")));
            choices.AddRange(NoticeSounds.BuiltIn.Where(sound => sound.Kind == kind).Select(sound => (sound.Id, sound.Name)));
            choices.AddRange(files.Select(file => (NoticeSoundFiles.ForFile(kind, file), file)));
            if (NoticeSoundFiles.Imported(chosen) is { } gone && !files.Contains(gone.Name, StringComparer.OrdinalIgnoreCase))
                choices.Add((chosen, gone.Name + Loc.T("（文件不存在）", " (missing)")));
            updating = true;
            combo.ItemsSource = choices.Select(item => item.Label).Append(Loc.T("导入文件…", "Import a file…")).ToArray();
            Select();
        }
        Fill();
        combo.DropDownOpened += (_, _) => Fill();
        combo.SelectionChanged += async (_, _) =>
        {
            if (updating || combo.SelectedIndex < 0 || _context is not { Lifetime.IsCancellationRequested: false } context) return;
            int index = combo.SelectedIndex;
            if (index < choices.Count)
            {
                chosen = choices[index].Id;
                _sounds?.Once(chosen);
                edit(s => s.Sound = chosen);
                return;
            }
            Select();
            string extensions = string.Join(';', NoticeSoundFiles.FileExtensions.Select(extension => "*" + extension));
            var picker = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("导入提示音", "Import a sound"),
                Filter = Loc.T("音频文件", "Audio files") + $" ({extensions})|{extensions}", CheckFileExists = true };
            if (picker.ShowDialog(Window.GetWindow(combo)) != true || Sounds is not { } sounds) return;
            var task = ImportSettingsSound(picker.FileName, directory, kind, sounds, context.Lifetime);
            context.Track(task);
            if (await task is not { } imported || context.Lifetime.IsCancellationRequested) return;
            chosen = imported;
            _sounds?.Once(chosen);
            edit(s => s.Sound = chosen);
            Fill();
        };
        return combo;
    }

    private async Task<string?> ImportSettingsSound(string path, string folder, NoticeSoundKind kind, INoticeSounds sounds, CancellationToken cancellation)
    {
        try
        {
            long length = new FileInfo(path).Length;
            if (length > NoticeSoundFiles.MaxFileBytes || !NoticeSoundFiles.FileExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) ||
                !await sounds.PlayableAsync(path) || cancellation.IsCancellationRequested) return null;
            Directory.CreateDirectory(folder);
            string name = NoticeSounds.ImportName(path, []);
            string target = Path.Combine(folder, name);
            if (!Path.GetFullPath(path).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase) &&
                !(File.Exists(target) && new FileInfo(target).Length == length))
            {
                name = NoticeSounds.ImportName(path, NoticeSounds.Files(folder));
                File.Copy(path, Path.Combine(folder, name));
            }
            return NoticeSoundFiles.ForFile(kind, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _environment?.Log(ex); return null; }
    }

    private void SendSettingsSample(NoticeLevel level) => Post(new NoticeInput
    {
        Origin = NoticeOrigin.Test, AppKey = NoticeKeys.Internal("test"), AppName = "BrimDeck",
        InstanceKey = "test:" + Guid.NewGuid().ToString("N"), Title = Loc.T("通知测试", "Notice test"),
        Body = Loc.T("通知会在岛上显示。鼠标移上去即可打开通知页。", "Notices show on the island. Rest the pointer on it to open the notices page."),
        Category = NoticeCategory.Info, Level = level, Transient = true
    });

    private static FrameworkElement SettingsSection(IDesktopSettingsControls controls, string title, FrameworkElement button, string? help = null)
        => controls.Section(title, button, help);

    private static Button SettingsAction(IDesktopSettingsControls controls, string label, Action action)
    {
        var button = new Button { Style = controls.Style("SettingsButton"), Content = label };
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock SettingsNote(IDesktopSettingsControls controls, string text)
        => new() { Text = text, FontSize = 11.5, Foreground = controls.Brush("SettingsTextSecondary"), TextWrapping = TextWrapping.Wrap };
}
