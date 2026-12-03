using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private event Action<string>? ShowNoticeOnPage;
    private NoticeInput? _shellInput;
    void IDesktopPromptReceiver.ReceivePrompt(string source, DesktopPrompt prompt) => Post(new NoticeInput
    {
        Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal(source), AppName = source, InstanceKey = prompt.Key,
        Title = prompt.Title, Body = prompt.Body, Transient = true, Category = NoticeCategory.Info
    });

    private void ShowShellPrompt(NoticeInput notice)
    {
        if (_desktop is not { } desktop) return;
        _shellInput = notice;
        var key = notice.InstanceKey;
        var actions = PresentationActions(key).ToList();
        actions.Add(new(Loc.T("查看通知", "Open notices"), () =>
        {
            if (Enabled && _presented?.Key == key) OpenItem(Hub.FindInstance(key));
            return Task.CompletedTask;
        }));
        desktop.Present(new(key, notice.Title, notice.Body)
        {
            Duration = _shellAttention is not null || notice.Awaited || notice.Call ? null :
                notice.Timeout is { } duration && duration > TimeSpan.Zero ? duration : TimeSpan.FromSeconds(5),
            Actions = actions, Dismiss = () => DismissPresentation(key), VisibleOn = settings => settings.NoticeIsland,
            Presentation = (surface, cancellation) => new IslandNotice(this, desktop, surface, cancellation)
        });
    }

    private void OpenItem(Notice? notice)
    {
        _desktop?.Reveal<INoticesDesktop>(notice?.Id);
        if (notice is null) return;
        Hub.MarkViewed(notice.Id);
        _environment?.Dispatcher.InvokeAsync(() => ShowNoticeOnPage?.Invoke(notice.Id), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    public bool CanExecute(string id) => Enabled && id is OpenKey or PauseTray;
    public string? Label(string id) => id == PauseTray
        ? Paused ? Loc.T("恢复通知提醒", "Resume notices") : Loc.T("暂停通知提醒 1 小时", "Pause notices for 1 hour")
        : null;

    public async ValueTask<PluginCommandResult> ExecuteAsync(string contributionId, JsonNode? arguments, CancellationToken cancellation)
    {
        if (_environment is not { } environment) return new(false);
        return await environment.Dispatcher.InvokeAsync(() =>
        {
            cancellation.ThrowIfCancellationRequested();
            if (!CanExecute(contributionId)) return new PluginCommandResult(false);
            if (contributionId == PauseTray) Pause(Paused ? null : TimeSpan.FromHours(1));
            else OpenItem(_presented is { } current ? Hub.Find(current.Id) : null);
            return new PluginCommandResult(true);
        });
    }
}
