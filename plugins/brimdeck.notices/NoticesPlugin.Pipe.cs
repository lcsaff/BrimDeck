using System.Windows.Threading;
using BrimDeck.Core.Notices;
using BrimDeck.Core.Agents;
using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    public PipeRoutes Routes { get; } = new([NoticeTypes.Notify, NoticeTypes.Status, NoticeTypes.List, NoticeTypes.Remove])
    {
        Validate = NoticeProtocol.Validate,
        Dependency = message => message.Type == NoticeTypes.Notify && message.Wait == true && AgentKeys.Ask(message.ReplaceId) != null
            ? new(NoticeTypes.Agent, "agent-off") : null
    };

    private sealed record Waiter(TaskCompletionSource<NoticeMessage> Result, DispatcherTimer Timer);
    private readonly Dictionary<string, Waiter> _waiting = [];

    public Task<NoticePipeReply> HandleAsync(NoticeMessage message, CancellationToken cancellation) => HandleAsync(message, null, cancellation);

    private readonly Dictionary<(string Distro, string Event), Action> _wslWaits = [];
    private readonly Dictionary<string, IntakeGate> _distroIntake = new(StringComparer.OrdinalIgnoreCase);

    private void WslReceived(string distro, NoticeMessage message)
    {
        var environment = _environment;
        if (environment is null) return;
        _ = environment.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var reply = await HandleAsync(message, distro, CancellationToken.None);
                if (_disposed || message.Origin != "cli" || message.EventId is not { } id ||
                    message.Type is not (NoticeTypes.Notify or NoticeTypes.Remove or NoticeTypes.List or NoticeTypes.Status)) return;
                Wsl.Send(distro, reply.Reply);
                if (reply.Result is null || reply.Abandoned is null) return;
                var key = (distro, id);
                _wslWaits[key] = reply.Abandoned;
                var result = await reply.Result;
                if (_wslWaits.GetValueOrDefault(key) == reply.Abandoned) _wslWaits.Remove(key);
                if (_disposed) return;
                result.EventId = id;
                Wsl.Send(distro, result);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { environment.Log(ex); }
        });
    }

    private async Task<NoticePipeReply> HandleAsync(NoticeMessage message, string? distro, CancellationToken cancellation)
    {
        if (NoticeProtocol.Validate(message) is { } problem) return Reply(NoticeResults.Rejected, problem);
        var environment = _environment;
        if (environment is null || !Enabled) return Reply(NoticeResults.Rejected, "notices-off");
        return await (await environment.Dispatcher.InvokeAsync(OnDispatcher, DispatcherPriority.Normal, cancellation));

        NoticePipeReply Reply(string result, string? reason = null) => new(NoticeProtocol.Reply(result, reason, message.EventId));
        async Task<NoticePipeReply> OnDispatcher()
        {
            if (!Enabled || _hub is null || cancellation.IsCancellationRequested) return Reply(NoticeResults.Rejected, "notices-off");
            var settings = environment.Settings();
            var gate = _intake;
            if (distro is not null)
            {
                if (!settings.NoticeWslDistros.Contains(distro, StringComparer.OrdinalIgnoreCase)) return Reply(NoticeResults.Rejected, "distro-off");
                if (message.Type == NoticeTypes.Close)
                {
                    if (message.Origin == "cli" && message.EventId is { } gone)
                    {
                        if (_wslWaits.Remove((distro, gone), out var abandon)) abandon();
                    }
                    else if (message.NativeId is { } native) Hub.SourceRemoved($"wsl:{distro}:{message.Session ?? ""}:{native}");
                    return Reply(NoticeResults.Accepted);
                }
                if (!_distroIntake.TryGetValue(distro, out gate)) _distroIntake[distro] = gate = new(200, TimeSpan.FromSeconds(10));
            }
            if (message.Type == NoticeTypes.Status) return Reply(NoticeResults.Accepted,
                $"Windows: {WindowsSource.State}; WSL: {string.Join(", ", Wsl.States.Select(pair => pair.Key + " " + pair.Value.State))}");
            if (!gate.Admit(Environment.TickCount64)) return Reply(NoticeResults.Rejected, "rate-limited");
            if (message.Type == NoticeTypes.List)
            {
                var all = settings.NoticeCommandAccess;
                var entries = NoticeEntries.Of(Hub.Notices, all, message.AppName, settings.CodesHidden, _ => false, n => _waiting.ContainsKey(n.Id));
                return new(NoticeProtocol.ListPage(entries, message.Cursor, all ? NoticeScopes.All : NoticeScopes.Cli, message.EventId));
            }
            var input = distro is null ? NoticeIntake.FromPipe(message) : NoticeIntake.FromAgent(message, distro,
                Wsl.States.TryGetValue(distro, out var state) && state.State == WslAgentState.Server);
            if (message.Type == NoticeTypes.Remove)
            {
                if (Hub.Target(input) is not { } target || !NoticeEntries.Reachable(target, settings.NoticeCommandAccess))
                    return Reply(NoticeResults.Filtered, "not-found");
                Delete(target);
                var reply = Reply(NoticeResults.Accepted);
                if (target.Origin == NoticeOrigin.Windows && target.InstanceKey.StartsWith("windows:", StringComparison.Ordinal)
                    && !await WindowsSource.RemoveAsync(target.InstanceKey)) reply.Reply.Detail = "windows-kept";
                return reply;
            }
            if (message.Type != NoticeTypes.Notify) return Reply(NoticeResults.Rejected, "unknown-type");
            var agentWait = distro is null ? environment.Agent?.Invoke()?.PlanWait(message, settings.NoticeRule(input.AppKey), settings.NoticeStyles, settings.NoticeStaySeconds) : null;
            if (distro is null && (agentWait?.Kind == AgentWaitKind.Tell ||
                agentWait is null && message.Wait == true && message.Holds == true && AgentKeys.Ask(message.ReplaceId) is not null))
            {
                BrimDeck.Core.Notices.HookNoticeFallback.Tell(message);
                input = NoticeIntake.FromPipe(message);
            }
            var outcome = Receive(input);
            var receipt = Reply(outcome.Receipt switch { NoticeReceipt.Accepted => NoticeResults.Accepted,
                NoticeReceipt.Updated => NoticeResults.Updated, NoticeReceipt.Duplicate => NoticeResults.Duplicate, _ => NoticeResults.Filtered }, outcome.Reason);
            if (input.StopTiming && outcome.Notice is { SourcePresent: false } ended) EndWait(ended.Id, NoticeWaits.Dismissed);
            if (!input.Awaited || outcome is not { Notice: { } notice, Receipt: NoticeReceipt.Accepted or NoticeReceipt.Updated }) return receipt;
            EndWait(notice.Id, NoticeWaits.Replaced, markAnswered: false);
            var result = new TaskCompletionSource<NoticeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            var interval = agentWait?.For ?? notice.Timeout ?? AttentionCoordinator.PersistentLimit;
            var timer = new DispatcherTimer(DispatcherPriority.Normal, environment.Dispatcher) { Interval = interval > TimeSpan.Zero ? interval : TimeSpan.FromMilliseconds(1) };
            var wait = _waiting[notice.Id] = new(result, timer);
            timer.Tick += (_, _) => EndWait(notice.Id, NoticeWaits.Expired);
            timer.Start(); receipt.Reply.Waiting = true;
            WaitChanged?.Invoke();
            return new(receipt.Reply, result.Task, () => environment.Dispatcher.InvokeAsync(() =>
            { if (_waiting.GetValueOrDefault(notice.Id) == wait) EndWait(notice.Id, NoticeWaits.Dismissed); }));
        }
    }
    private event Action? WaitChanged;
    public void CloseAsk(string key)
    {
        if (_disposed || _hub is null) return;
        foreach (var notice in Hub.Notices.Where(n => n.ReplaceKey == key && n.SourcePresent && n.Timing is null).ToList())
        {
            EndWait(notice.Id, NoticeWaits.Dismissed);
            Hub.SourceRemoved(notice.InstanceKey);
        }
    }

    private void EndWait(string id, string result, string? action = null, List<NoticeAnswer>? answers = null, bool markAnswered = true)
    {
        if (!_waiting.Remove(id, out var wait)) return;
        wait.Timer.Stop();
        wait.Result.TrySetResult(new NoticeMessage { Type = NoticeTypes.Result, Result = result, ActionKey = action, Answers = answers });
        if (markAnswered) Hub.Answered(id);
        if (result == NoticeWaits.Action && action != AgentHook.Terminal && Hub.Find(id) is { } notice) _environment?.Agent?.Invoke()?.Answered(notice.ReplaceKey);
        WaitChanged?.Invoke();
    }
}
