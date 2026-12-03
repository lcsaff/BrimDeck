using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;
using Windows.UI.Notifications.Management;

namespace BrimDeck.DesktopContracts;

public enum NoticeSourceState
{
    Off,
    // Windows has not been asked yet; the user grants access from the settings.
    NeedsAccess,
    // Access is denied (or was revoked) in Windows' privacy settings.
    Denied,
    // Receiving the notification named by each log entry, with periodic full-list reconciliation.
    EventLog,
    // Receiving by reading the notification list on a timer (the log cannot be used).
    Polling,
    Failed
}

public readonly record struct NoticeReplay(uint? Id, ToastLaunch? Kept);
public sealed record NoticesEnvironment(Func<DeckSettings> Settings, Dispatcher Dispatcher, string DataDirectory,
    Action<NoticeInput> Present, Action<Exception> Log,
    Func<uint, string?, IReadOnlyList<string?[]>?>? ReadWindowsToast, Func<string, byte[]?>? ReadLocalIcon)
{
    public Func<IAgentDesktop?>? Agent { get; init; }
    public Func<string, bool>? OpenAsShell { get; init; }
    // Uses the same instance key as Present. A null key withdraws any current presentation.
    public Action<string?>? Withdraw { get; init; }
}

public interface IWindowsNoticeSource : IDisposable
{
    const string OwnAppId = "BrimDeck.Desktop";
    NoticeSourceState State { get; }
    string Detail { get; }
    event Action<NoticeInput>? Received;
    event Action<NoticeInput>? Missed;
    event Action<string>? Removed;
    event Action? StateChanged;
    event Action<int>? Synced;
    void Start();
    void Stop();
    void SetQuiet(bool quiet);
    void Interacted();
    int Refresh(bool baseline = false);
    Task<bool> RemoveAsync(string instanceKey);
    Task<byte[]?> LogoAsync(string appId);
    Task<bool> LaunchAsync(string appId, NoticeReplay? replay = null);
    Task<UserNotificationListenerAccessStatus> RequestAccessAsync();
    Task<IReadOnlyList<NoticeInput>?> ReadCenterAsync(CancellationToken token = default);
}
public enum WslAgentState { Off, NotRunning, NotPackaged, Installing, Starting, Server, Monitor, MonitorDenied, NoBus, Failed, Idle, Unsupported }

public interface IWslNoticeSource : IDisposable
{
    IReadOnlyDictionary<string, (WslAgentState State, string Detail, bool Conflict)> States { get; }
    event Action<string, NoticeMessage>? Received;
    event Action? StateChanged;
    void Apply(IReadOnlyCollection<string> distributions);
    void Send(string distribution, NoticeMessage message);
}

public interface INoticeQuiet
{
    bool Locked { get; }
    bool FocusSupported { get; }
    bool FocusActive { get; }
    bool PresentationOrQuietTime();
    void Recheck();
    event Action? Changed;
}

public interface INoticesDesktop
{
    INoticeSounds? Sounds { get; }
    void Bind(NoticesEnvironment environment);
    IWindowsNoticeSource WindowsSource { get; }
    IWslNoticeSource Wsl { get; }
    bool CanAnswer(Notice notice, bool voice = false);
    Task<bool> AnswerAsync(Notice notice, BrimDeck.Native.CallAnswer answer);
    INoticeInbox Hub { get; }
    bool Enabled { get; }
    bool Paused { get; }
    void Pause(TimeSpan? duration);
    IReadOnlyList<DesktopPromptAction> PresentationActions(string instanceKey);
    bool DismissPresentation(string instanceKey);
    void Delete(Notice notice);
    void CloseAsk(string key);
    INoticeArchive Archive { get; }
    NoticeOutcome Post(NoticeInput input);
}

// Optional package-to-package settings data and previews; the desktop host does not
// interpret notification rules, agent styles or mailbox sources.
public interface IDesktopNoticeSettingsData
{
    event Action? Changed;
    DateTimeOffset? LastSeen(string appKey);
    void SendAgentSample(AgentStyle style, AgentMoment moment, string? harnessId, string? displayName, string? iconRef);
    System.Windows.FrameworkElement? SoundChoice(DesktopViewRequest request, NoticeLevel level, NoticeStyle style,
        Action<Action<NoticeStyle>> edit, string label, double width) => null;
}

public interface IDesktopCompactAttention
{
    bool IncludesAgents(DeckSettings settings, CompactStyle style);
}

public enum DesktopNoticeMarkSlot { Island, Compact, Page }

/// <summary>Optionally supplies the visual for a notification issued by this package.</summary>
public interface IDesktopNoticeMarkSource
{
    System.Windows.FrameworkElement? CreateNoticeMark(Notice notice, DeckSettings settings, IPanelControls controls,
        double size, DesktopNoticeMarkSlot slot);
}

public sealed record DesktopNoticeMoment(DateTime Start, DateTime? End, bool AllDay, bool InTitle,
    int Index, int Length, string Text, string Label, string Brief, string Detail)
{
    public bool FromReminder { get; init; }
}

public sealed record DesktopNoticePageAddonRequest(DesktopViewRequest View, IPanelControls Controls,
    Func<Notice, IReadOnlyList<DesktopNoticeMoment>> FindMoments, Action Changed,
    Action<System.Windows.Controls.TextBox> FocusEditor, Action EndEditing)
{
    public Func<Notice, bool> HasCode { get; init; } = notice => !string.IsNullOrEmpty(notice.Code);
    public Action<string> Dismiss { get; init; } = _ => { };
}

public interface IDesktopNoticePageAddons
{
    IDesktopNoticePageAddon? CreateNoticePageAddon(DesktopNoticePageAddonRequest request);
}

public sealed record DesktopNoticePageRowMark(string Text, string Color, string? Then = null);

public interface IDesktopNoticePageAddon
{
    bool OwnsNotice(Notice notice) => false;
    void FocusChanged(Notice? focus) { }
    bool EditorOpen => false;
    System.Windows.FrameworkElement? Strip(Notice notice) => null;
    System.Windows.FrameworkElement? Editor(Notice notice, double panelHeight) => null;
    IReadOnlyList<System.Windows.FrameworkElement> Actions(Notice notice) => [];
    DesktopNoticePageRowMark? RowMark(Notice notice) => null;
    bool Holds(bool active) => false;
    bool Escape() => false;
    void PressedAt(object? source) { }
    void Closed() { }
}

public interface INoticeSounds
{
    bool Looping { get; }
    void Loop(string? sound);
    void Once(string sound);
    Task<bool> PlayableAsync(string path);
}

public interface INoticeArchive
{
    NoticeHistoryState HistoryState { get; }
    string? FolderError { get; }
    bool CanRestrictFolder { get; }
    string IconFolder { get; }
    Func<IReadOnlyList<AgentSession>>? AgentHistory { get; set; }
    Func<string?, string?>? AgentIcon { get; set; }
    List<AgentSession>? LoadedAgents { get; }
    event Action? Changed;
    event Action<List<AgentSession>>? AgentsLoaded;
    void Apply();
    void RetryHistory();
    void ResetHistory();
    Task CloseHistoryFolderAsync();
    void AgentsChanged();
    void Flush();
}

public static class DesktopNoticeDelivery
{
    public static void Post(this IDesktopPlatform desktop, NoticeInput input)
    {
        if (desktop.Exiting) return;
        if (desktop.Provider<INoticesDesktop>() is { } notices) notices.Post(input);
        else desktop.Present(new(input.InstanceKey, input.Title, input.Body)
        {
            Duration = input.Awaited || input.Call ? null : input.Timeout is { } time && time > TimeSpan.Zero ? time : TimeSpan.FromSeconds(5)
        });
    }
}
