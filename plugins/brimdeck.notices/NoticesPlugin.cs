using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IPluginImportNotes, IDesktopBinding, IDesktopPromptReceiver, IDesktopCommandState, IPluginCommands, INoticesDesktop, IDesktopNoticeSettingsData, IDesktopCompactAttention, INoticeMessageHandler, IDesktopViewFactory, IDesktopSettingsPlacement, IDesktopSettingsPages, IDesktopSettingsNavigationSection, IDesktopToolbarContent, IDisposable, IAsyncDisposable
{
    private const string SettingsId = "brimdeck.notices.settings";

    DesktopSettingsNavigationSection? IDesktopSettingsNavigationSection.SettingsNavigationSection(string contributionId) =>
        contributionId == SettingsId ? new("brimdeck.notices", "通知", "Notices") : null;

    bool IDesktopToolbarContent.HasToolbarContent(string contributionId, string slot) => contributionId == "brimdeck.notices.page" && slot == "right";

    IReadOnlyList<DesktopSettingsPlacement> IDesktopSettingsPlacement.SettingsPlacements(string contributionId) =>
        contributionId == SettingsId
            ? [new("settings.appearance", "notices"), new("brimdeck.mail.settings", "mail"), new("brimdeck.mail.settings", "mail.off"),
                .. (_desktop?.Settings.MailAccounts ?? []).Select(account => new DesktopSettingsPlacement("brimdeck.mail.settings", "mail.account." + MailAppKey(account.Id)))]
            : [];

    private static string MailAppKey(Guid id) => NoticeKeys.Internal("mail:" + id.ToString("N"));

    IReadOnlyList<DesktopSettingsPage> IDesktopSettingsPages.SettingsPages(string contributionId) =>
        contributionId == SettingsId ?
        [
            new(SettingsId + ".general", "通用", "General", "general", ["legacy:19"]),
            new(SettingsId + ".apps", "应用", "Apps", "apps", ["legacy:20"])
        ] : [];
    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.NoticeWslDistros = (settings.NoticeWslDistros ?? []).Where(name => name is not null).Select(name => name.Trim()).Where(WslDistribution.ValidName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        settings.NoticeStaySeconds = Math.Clamp(settings.NoticeStaySeconds, DeckSettings.MinNoticeStay, DeckSettings.MaxNoticeStay);
        settings.NoticeStyles ??= new();
        settings.NoticeStyles.Normalize();
        settings.NoticeSoundVolume = Math.Clamp(settings.NoticeSoundVolume, 0, 100);
        settings.NoticeHistoryHours = Math.Clamp(settings.NoticeHistoryHours, 1, 24 * 30);
        settings.NoticesWidth = double.IsFinite(settings.NoticesWidth) ? Math.Clamp(settings.NoticesWidth, 440, 1200) : 460;
        settings.NoticesHeight = double.IsFinite(settings.NoticesHeight) ? Math.Clamp(settings.NoticesHeight, 140, 400) : 280;
        settings.NoticeApps = (settings.NoticeApps ?? []).Where(rule => rule is not null && !string.IsNullOrWhiteSpace(rule.Key)).DistinctBy(rule => rule.Key).Take(500).ToList();
        if (!settings.NoticeAppsListed)
        {
            foreach (var listed in DeckSettings.DefaultNoticeApps()) if (settings.NoticeRule(listed.Key) is null) settings.NoticeApps.Add(listed);
            settings.NoticeAppsListed = true;
        }
        foreach (var rule in settings.NoticeApps)
        {
            rule.Name = (rule.Name ?? "").Trim();
            rule.AccentColor = AppPresets.NormalizeColor(rule.AccentColor);
            // The levels are fixed: a level chosen before only says whether the notices show on the island.
            rule.Level = rule.Level == NoticeLevel.Silent ? NoticeLevel.Silent : NoticeLevel.Auto;
            rule.Styles?.Normalize();
            // Looks put aside are only kept while the general ones are followed.
            if (rule.Styles is not null) rule.SavedStyles = null;
            rule.SavedStyles?.Normalize();
        }
        if (!settings.NoticeClockUnlisted)
        {
            settings.NoticeApps.RemoveAll(rule => rule.Key == "windows:Microsoft.WindowsAlarms_8wekyb3d8bbwe!App" && rule.Enabled && rule.Level == NoticeLevel.Auto && rule.Styles is null && rule.AccentColor == "");
            settings.NoticeClockUnlisted = true;
        }
        settings.SetHotkey(HotkeyKind.Notices, settings.NoticeHotkey);
    }

    public bool IsVisible(string contributionId, DeckSettings settings, CompactStyle style) =>
        settings.ShowsNotices(style) || ((IDesktopCompactAttention)this).IncludesAgents(settings, style);

    bool IDesktopCompactAttention.IncludesAgents(DeckSettings settings, CompactStyle style) =>
        settings.ShowsAgents(style) && _desktop?.Provider<IAgentDesktop>() is not null;

    private IPluginContext? _context;
    private NoticesEnvironment? _environment;
    private WindowsNoticeSource? _windows;
    private WslNoticeBridge? _wsl;
    private TaskbarFlashWatch? _flash;
    private string? _chatFlashError;
    public IWslNoticeSource Wsl => _wsl ?? throw new InvalidOperationException("The WSL source has not been bound.");
    private NoticeHub? _hub;
    private NoticeArchive? _archive;
    public INoticeArchive Archive => _archive ?? throw new InvalidOperationException("The history has not been bound.");
    private NoticeSoundPlayer? _sounds;
    private Task _soundCleanup = Task.CompletedTask;
    public INoticeSounds? Sounds => _sounds;
    private bool _disposed;
    private readonly IntakeGate _intake = new(200, TimeSpan.FromSeconds(10));
    public IWindowsNoticeSource WindowsSource => _windows ?? throw new InvalidOperationException("The Windows notification source has not been bound.");
    INoticeInbox INoticesDesktop.Hub => Hub;
    public NoticeHub Hub => _hub ?? throw new InvalidOperationException("The notification center has not been bound.");
    public bool Enabled => !_disposed && _context?.Lifetime.IsCancellationRequested != true && _environment?.Settings().NoticesEnabled == true;

    private IDesktopPlatform? _desktop;
    private const string OpenKey = "brimdeck.notices.open-key", PauseTray = "brimdeck.notices.pause-tray";

    public IEnumerable<ImportNote> AfterImport(BackupPackage package, DeckSettings settings)
    {
        if (_environment is not { } environment) yield break;
        var readContent = ConfigBackup.ReadContentKeptHere.Select(key => package.Settings.NoticeRule(key)).OfType<NoticeAppRule>()
            .Where(rule => rule.ReadContent && settings.NoticeRule(rule.Key)?.ReadContent != true).Select(rule => rule.Name).ToList();
        var sounds = ConfigBackup.SoundsMissing(Path.Combine(environment.DataDirectory, NoticeSoundFiles.Folder), settings);
        if (readContent.Count > 0) yield return new(Loc.T("这些应用需要在“应用”中开启“读取消息内容”：", "Turn on Read message content in Apps for:"), readContent);
        if (sounds.Count > 0) yield return new(Loc.T("这些提示音文件没有导入，提示时改用默认提示音：", "These sound files were not imported; the default sounds play instead:"), sounds);
    }

    public void Attach(IDesktopPlatform desktop)
    {
        _desktop = desktop;
        Bind(new(() => desktop.Settings, desktop.Dispatcher, desktop.DataDirectory, ShowShellPrompt, desktop.Log, null, null)
        {
            Agent = desktop.Provider<IAgentDesktop>, OpenAsShell = desktop.Open, Withdraw = desktop.Withdraw
        });
        _context!.Own(desktop.RegisterPipe(Routes, HandleAsync));
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Settings && _environment is { } environment) Bind(environment);
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new(OpenKey, ContributionKind.Hotkey, "打开通知", "Open notices") { GestureSetting = nameof(DeckSettings.NoticeHotkey) });
        context.Register(new(PauseTray, ContributionKind.TrayCommand, "暂停通知提醒", "Pause notices"));
        context.Register(new("brimdeck.notices.page", ContributionKind.Page, "通知", "Notices"));
        context.Register(new("brimdeck.notices.compact", ContributionKind.Compact, "未读通知", "Unread notices"));
        context.Register(new(SettingsId, ContributionKind.Settings, "通知设置", "Notice settings"));
        context.Register(new("brimdeck.notices.windows", ContributionKind.Background, "接收 Windows 通知", "Receive Windows notifications"));
        context.Register(new("brimdeck.notices.pipe", ContributionKind.Background, "接收命令行通知", "Receive command-line notices"));
    }

    public void Bind(NoticesEnvironment environment)
    {
        if (_disposed) return;
        _environment = environment;
        _sounds ??= new(() => Path.Combine(environment.DataDirectory, NoticeSoundFiles.Folder),
            () => _environment?.Settings().NoticeSoundVolume ?? 0, environment.Log);
        _windows ??= new WindowsNoticeSource(environment);
        _wsl ??= new WslNoticeBridge(environment.Log, _context!.OpenExternalFile);
        bool flash = Enabled && ChatFlashApps.All.Any(app => app.Enabled && environment.Settings().NoticeRule("flash:" + app.Id) is { Enabled: true });
        if (flash && _flash is null)
        {
            try { _flash = new TaskbarFlashWatch(Flashed); _chatFlashError = null; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or EntryPointNotFoundException)
            { _chatFlashError = ex.Message; environment.Log(ex); }
        }
        if (!flash) { _flash?.Dispose(); _flash = null; _chatFlashError = null; }
        ApplyChats();
        ObserveQuiet();
        if (_hub is null)
        {
            _hub = new NoticeHub(key => _environment.Settings().NoticeRule(key), key => _environment.Settings().NoticeReceives(key));
            _archive = new NoticeArchive(environment, _hub);
            _hub.Changed += ScheduleDue;
            _hub.Changed += ReleaseFinishedSound;
            _wsl.Received += WslReceived;
            _windows.Received += Received; _windows.Missed += Missed; _windows.Removed += Removed;
            _windows.Synced += Synced;
        }
        _wsl.Apply(Enabled ? environment.Settings().NoticeWslDistros : []);
        Hub.Retention = TimeSpan.FromHours(environment.Settings().NoticeHistoryHours);
        Archive.Apply(); ScheduleDue();
        if (Enabled) _windows.Start(); else _windows.Stop();
    }

    public NoticeOutcome Post(NoticeInput input) => Receive(input);
    public void Delete(Notice notice)
    {
        EndWait(notice.Id, NoticeWaits.Dismissed);
        Hub.Delete(notice.Id);
    }

    private void Flashed(NoticeInput input)
    {
        if (!Enabled) return;
        if (_calls.TryGetValue(input.AppKey, out var calls) && calls.Ringing) return;
        if (input.AppKey == WeChatRows.AppKey && _wechat?.Flashed(input) == true) return;
        if (input.AppKey == DingTalkPopups.AppKey && _dingTalkMessages?.Covering == true) return;
        if (input.AppKey == FeishuBanners.AppKey && _feishu?.Flashed(input) == true) return;
        Receive(input);
    }
    private void Received(NoticeInput input) => _environment?.Dispatcher.InvokeAsync(() =>
    { if (Enabled) Receive(NoticeTimeSources.Classify(input, TimeZoneInfo.Local)); });
    private void Missed(NoticeInput input) => Received(input with { Missed = true });
    private void Removed(string key) => _environment?.Dispatcher.InvokeAsync(() =>
    { if (Enabled) Hub.SourceRemoved(key); });
    private NoticeOutcome Receive(NoticeInput input)
    {
        if (!Enabled || _hub is null) return new(NoticeReceipt.Filtered, null, false, "notices-off");
        var now = DateTimeOffset.UtcNow;
        var outcome = Hub.Receive(input, now);
        var settings = _environment!.Settings();
        if (outcome.Notice is { } notice && (outcome.Present || input.Missed && outcome.Receipt == NoticeReceipt.Accepted))
        {
            var (level, _, _) = NoticeLookFor(notice, settings, now);
            if (level != NoticeLevel.Silent)
            {
                if (HoldForQuiet()) _heldNotices.Add(notice.Id);
                else if (!input.Missed)
                {
                    var words = NoticeCodes.Words(notice, settings.CodesHidden);
                    Present(input with { Title = words.Title, Body = words.Body }, notice, level, outcome.Receipt == NoticeReceipt.Updated);
                }
            }
        }
        else if (outcome is { Receipt: NoticeReceipt.Updated, Notice: { } changed } && _shellAttention?.Payload is Notice active &&
            active.Id == changed.Id && changed.SourcePresent && !HoldForQuiet())
        {
            var (level, _, _) = NoticeLookFor(changed, settings, now);
            if (level == NoticeLevel.Silent) WithdrawPresentation();
            else Present(input, changed, level, refresh: true);
        }
        return outcome;
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _flash?.Dispose(); _flash = null; StopChats();
        if (_wsl is not null) { _wsl.Received -= WslReceived; _wsl.Dispose(); }
        _due?.Stop(); _due = null;
        ClearPresentation();
        if (_hub is not null) { _hub.Changed -= ScheduleDue; _hub.Changed -= ReleaseFinishedSound; }
        if (_quiet is not null) { _quiet.Changed -= ApplyQuiet; _quiet.Dispose(); _quiet = null; }
        if (_windows is not null)
        {
            _windows.Received -= Received; _windows.Missed -= Missed; _windows.Removed -= Removed;
            _windows.Synced -= Synced;
            _windows.Dispose();
        }
        foreach (var id in _waiting.Keys.ToArray()) EndWait(id, NoticeWaits.Dismissed);
        _archive?.Dispose();
        _soundCleanup = _sounds?.StopAsync() ?? Task.CompletedTask;
        _sounds = null;
        _context = null; _environment = null; _desktop = null;
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();
        await _soundCleanup;
        await _chatCleanup;
    }
}
