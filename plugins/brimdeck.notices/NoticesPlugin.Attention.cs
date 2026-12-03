using System.Windows.Threading;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    // The desktop registry broadcasts the notice to every eligible profile. Shape and coverage remain per surface.
    private const string ShellLane = "desktop";
    private readonly AttentionCoordinator _attention = new();
    private readonly HashSet<IDesktopPromptSurface> _attentionHolds = [];
    private DispatcherTimer? _attentionTimer;
    private AttentionItem? _shellAttention;

    private bool AttentionAvailable => _desktop is { } desktop && desktop.VisibleSettings.Any(settings => settings.NoticeIsland);

    private void QueueAttention(NoticeInput input, Notice? notice, NoticeLevel level, NoticeStyle style, TimeSpan? limit, bool refresh = false)
    {
        var now = DateTimeOffset.UtcNow;
        var item = new AttentionItem
        {
            Lane = ShellLane,
            Kind = notice is null ? AttentionKind.Summary : AttentionKind.Notice,
            Key = notice?.InstanceKey ?? input.InstanceKey,
            Group = notice is null ? "" : AttentionCoordinator.GroupOf(notice.AppKey, notice.Title),
            Priority = notice?.Priority ?? NoticePriority.Normal,
            Payload = notice is null ? input : notice,
            Refresh = refresh,
            Urgent = notice is not null && (NoticeClock.Alerting(notice.Timing, now) || notice.Call && notice.Priority != NoticePriority.Low),
            Level = level,
            Style = style,
            Limit = limit,
            Duration = TimeSpan.FromSeconds(style.Seconds)
        };
        ApplyAttention(_attention.Submit(item, now));
    }

    private void ApplyAttention(IReadOnlyList<AttentionChange> changes)
    {
        var last = changes.LastOrDefault();
        if ((last.Started ?? last.Updated) is { } next)
        {
            bool starting = last.Started is not null;
            if (starting)
            {
                StopSound();
                _attentionHolds.Clear();
            }
            _shellAttention = next;
            if (next.Payload is Notice notice)
            {
                var words = NoticeCodes.Words(notice, _environment!.Settings().CodesHidden);
                _presented = (notice.Id, notice.InstanceKey, !notice.Viewed);
                if (starting && !next.Subdued && next.Style is { } style)
                    PlayAttentionSound(notice.Id, next.Level, style, next.Persistent ? next.Limit ?? AttentionCoordinator.PersistentLimit : next.Duration);
                _environment.Present(new NoticeInput
                {
                    InstanceKey = notice.InstanceKey, Origin = notice.Origin, AppKey = notice.AppKey, AppName = notice.AppName,
                    Title = words.Title, Body = words.Body, Level = next.Level, Awaited = notice.Awaited, Call = notice.Call
                });
            }
            else if (next.Payload is NoticeInput summary)
            {
                _presented = ("", summary.InstanceKey, false);
                if (starting && !next.Subdued && next.Style is { } style)
                    _sounds?.Once(NoticeSounds.Of(style.Sound, next.Level));
                _environment?.Present(summary);
            }
        }
        else if (last.Ended is not null)
        {
            _shellAttention = null;
            _attentionHolds.Clear();
            EndPresentation();
        }
        ScheduleAttention();
    }

    private void ScheduleAttention()
    {
        _attentionTimer?.Stop();
        if (_environment is not { } environment || _disposed) return;
        var now = DateTimeOffset.UtcNow;
        if (_attention.NextDeadline(now) is not { } next) return;
        if (_attentionTimer is null)
        {
            _attentionTimer = new DispatcherTimer(DispatcherPriority.Background, environment.Dispatcher);
            _attentionTimer.Tick += (_, _) => ApplyAttention(_attention.Tick(DateTimeOffset.UtcNow));
        }
        _attentionTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp((next - now).TotalMilliseconds, 1, 60_000));
        _attentionTimer.Start();
    }

    private void HoldAttention(IDesktopPromptSurface surface, string? key, bool held)
    {
        if (held)
        {
            if (_shellAttention?.Key != key || !_attentionHolds.Add(surface)) return;
        }
        else if (!_attentionHolds.Remove(surface)) return;
        ApplyAttention(_attention.Hold(ShellLane, _attentionHolds.Count > 0, DateTimeOffset.UtcNow));
    }

    private void PlayAttention(string key, TimeSpan time)
    {
        if (_shellAttention?.Key != key) return;
        var now = DateTimeOffset.UtcNow;
        _attention.Playing(ShellLane, now + time, now);
        ScheduleAttention();
    }
}
