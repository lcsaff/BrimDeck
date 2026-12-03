using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private event Action? _noticeSettingsChanged;
    private readonly Dictionary<string, AgentMomentLook> _agentSamples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NoticeStyle> _applicationSamples = new(StringComparer.Ordinal);

    event Action? IDesktopNoticeSettingsData.Changed
    {
        add => _noticeSettingsChanged += value;
        remove => _noticeSettingsChanged -= value;
    }

    DateTimeOffset? IDesktopNoticeSettingsData.LastSeen(string appKey) =>
        _hub?.KnownApps.FirstOrDefault(app => app.Key == appKey)?.LastSeen;

    public void SendAgentSample(AgentStyle style, AgentMoment moment, string? harnessId, string? displayName, string? iconRef)
    {
        if (!Enabled || _environment is not { } environment) return;
        var sample = style.Of(moment).Copy();
        if (sample.Show == AgentShow.None) return;
        string harness = harnessId ?? "claude", name = displayName ?? "Claude Code", session = "sample-" + Guid.NewGuid().ToString("N");
        string replace = moment switch
        {
            AgentMoment.Start => AgentKeys.Start(harness, session), AgentMoment.Done => AgentKeysWire.Done(harness, session),
            _ => AgentKeys.For(harness, session)
        };
        var input = new NoticeInput
        {
            Origin = NoticeOrigin.Test, AppKey = NoticeKeys.Internal("test"), AppName = name, InstanceKey = "test:" + session,
            ReplaceKey = replace, IconRef = iconRef ?? "agent:" + harness, Context = Loc.T("示例项目", "sample-project"),
            Transient = true, Level = sample.Show switch { AgentShow.Text => NoticeLevel.Plain, AgentShow.Stay => NoticeLevel.Persistent, _ => NoticeLevel.Glow }
        };
        input = moment switch
        {
            AgentMoment.Start => input with { Title = Loc.T("开始处理指令", "Working on a prompt"), Category = NoticeCategory.Info,
                Body = Loc.T("修复登录页的表单校验，并补充对应的测试", "Fix the form checks on the sign-in page and add tests for them") },
            AgentMoment.Done => input with
            {
                Title = Loc.T("已完成", "Done"), Category = NoticeCategory.Success,
                Body = Loc.T("已修复登录页的表单校验，并补充了对应的测试。", "Fixed the form checks on the sign-in page and added tests for them.")
            },
            AgentMoment.Approval => input with
            {
                Title = Loc.T("请求运行命令", "Wants to run a command"), Category = NoticeCategory.Warning, Code = "npm test",
                Awaited = true, Capabilities = NoticeCapabilities.Actions,
                Actions = [new("allow", Loc.T("允许", "Allow"), Primary: true), new("deny", Loc.T("拒绝", "Deny"))]
            },
            _ => input with
            {
                Title = Loc.T("需要你选择", "Needs your choice"), Category = NoticeCategory.Info,
                Body = Loc.T("接下来先处理哪一项？", "What should come next?"), Awaited = true, Capabilities = NoticeCapabilities.Actions,
                Questions =
                [
                    new NoticeQuestion
                    {
                        Id = "0", Question = Loc.T("接下来先处理哪一项？", "What should come next?"), AllowOther = true,
                        Options =
                        [
                            new NoticeOption { Key = "0", Label = Loc.T("编写测试", "Write the tests") },
                            new NoticeOption { Key = "1", Label = Loc.T("修复警告", "Fix the warnings") },
                            new NoticeOption { Key = "2", Label = Loc.T("更新文档", "Update the docs") }
                        ]
                    }
                ]
            }
        };
        _agentSamples[input.InstanceKey] = sample;
        var outcome = Receive(input);
        if (outcome.Notice is not { } notice) { _agentSamples.Remove(input.InstanceKey); return; }
        if (!input.Awaited) return;
        var (_, _, duration) = NoticeLookFor(notice, environment.Settings(), DateTimeOffset.UtcNow);
        var timer = new DispatcherTimer(DispatcherPriority.Normal, environment.Dispatcher)
        {
            Interval = duration > TimeSpan.Zero ? duration : TimeSpan.FromMilliseconds(1)
        };
        _waiting[notice.Id] = new(new TaskCompletionSource<NoticeMessage>(TaskCreationOptions.RunContinuationsAsynchronously), timer);
        timer.Tick += (_, _) => EndWait(notice.Id, NoticeWaits.Expired);
        timer.Start();
        WaitChanged?.Invoke();
    }

    private void SendApplicationSample(string appName, string? icon, NoticeLevel level, NoticeStyle style)
    {
        if (!Enabled) return;
        var input = new NoticeInput
        {
            Origin = NoticeOrigin.Test, AppKey = NoticeKeys.Internal("test"), AppName = appName,
            InstanceKey = "test:" + Guid.NewGuid().ToString("N"), IconRef = icon, Level = level,
            Title = level == NoticeLevel.Persistent ? Loc.T("常驻", "Stay") : Loc.T("闪动", "Flash"),
            Body = Loc.T("这是一条示例提示。", "This is an example notice."), Category = NoticeCategory.Info, Transient = true
        };
        _applicationSamples[input.InstanceKey] = style.Copy();
        if (Receive(input).Notice is null) _applicationSamples.Remove(input.InstanceKey);
    }

    private (NoticeLevel Level, NoticeStyle Style, TimeSpan Duration) NoticeLookFor(Notice notice, DeckSettings settings, DateTimeOffset now)
    {
        var rule = settings.NoticeRule(notice.AppKey);
        var level = NoticeLevels.Resolve(notice, rule, now);
        var agent = _agentSamples.GetValueOrDefault(notice.InstanceKey) ?? _environment?.Agent?.Invoke()?.NoticeLook(notice, settings);
        if (agent is not null && level != NoticeLevel.Silent)
            level = agent.Show switch
            {
                AgentShow.None => NoticeLevel.Silent, AgentShow.Text => NoticeLevel.Plain,
                AgentShow.Stay when notice.SourcePresent => NoticeLevel.Persistent, _ => NoticeLevel.Glow
            };
        var style = _applicationSamples.GetValueOrDefault(notice.InstanceKey) ??
            (agent is { Own: true } && level != NoticeLevel.Plain ? agent.Look : NoticeLevelStyles.Of(level, rule, settings.NoticeStyles, notice.Call));
        var limit = TimeSpan.FromSeconds(agent is { Own: true } ? agent.StaySeconds : settings.NoticeStaySeconds);
        if (agent is null && notice.Timeout is { } asked && asked < limit) limit = asked;
        var duration = level == NoticeLevel.Persistent ? limit : TimeSpan.FromSeconds(style.Seconds);
        return (level, style, duration);
    }

    private void PruneSamples()
    {
        foreach (var key in _agentSamples.Keys.Where(key => Hub.FindInstance(key) is null).ToArray()) _agentSamples.Remove(key);
        foreach (var key in _applicationSamples.Keys.Where(key => Hub.FindInstance(key) is null).ToArray()) _applicationSamples.Remove(key);
    }
}
