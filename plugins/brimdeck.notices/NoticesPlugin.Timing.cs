using System.Windows.Threading;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.Protocol;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private NoticeQuiet? _quiet;
    private DispatcherTimer? _due;
    private DispatcherTimer? _soundLimit, _resumeLimit, _quietCheck;
    private string? _playingNotice;
    private (string Id, string Key, bool Unread)? _presented;
    private bool _holding;
    private int? _resumeReading;
    private readonly HashSet<string> _heldNotices = new(StringComparer.Ordinal);
    public bool Paused => _environment?.Settings().NoticesPausedUntil > DateTimeOffset.UtcNow;

    public void Pause(TimeSpan? duration)
    {
        if (_disposed || _environment is null) return;
        var until = duration is { } span && span > TimeSpan.Zero ? DateTimeOffset.UtcNow + span : (DateTimeOffset?)null;
        ChangeSettings(data => data[nameof(DeckSettings.NoticesPausedUntil)] = JsonSerializer.SerializeToNode(until));
        ApplyQuiet();
    }

    public bool DismissPresentation(string instanceKey)
    {
        if (_disposed || _presented is not { } current || current.Key != instanceKey) return false;
        WithdrawPresentation();
        if (Hub.Find(current.Id) is { } notice)
        {
            if (notice.SourcePresent && notice.Capabilities.HasFlag(NoticeCapabilities.ReportDismissal) && notice.Distro is { } distro &&
                NoticeProtocol.ToAgent(NoticeTypes.Dismissed, notice.InstanceKey) is { } message)
                Wsl.Send(distro, message);
            EndWait(notice.Id, NoticeWaits.Dismissed);
            Hub.MarkViewed(notice.Id);
        }
        return true;
    }

    private void ObserveQuiet()
    {
        if (!Enabled)
        {
            if (_quiet is not null) { _quiet.Changed -= ApplyQuiet; _quiet.Dispose(); _quiet = null; }
            ClearPresentation();
            return;
        }
        if (_quiet is null)
        {
            _quiet = new NoticeQuiet(_environment!.Dispatcher);
            _quiet.Changed += ApplyQuiet;
        }
        ApplyQuiet();
    }
    private void ApplyQuiet()
    {
        if (!Enabled || _environment is not { } environment) return;
        _quiet?.Recheck();
        _windows?.SetQuiet(_quiet?.Locked == true || Paused);
        bool quiet = QuietNow();
        _quietCheck?.Stop();
        if (quiet)
        {
            if (_quietCheck is null)
            {
                _quietCheck = new(DispatcherPriority.Background, environment.Dispatcher);
                _quietCheck.Tick += (_, _) => ApplyQuiet();
            }
            var until = environment.Settings().NoticesPausedUntil;
            var seconds = until is { } pause && Paused ? (pause - DateTimeOffset.UtcNow).TotalSeconds : 15;
            _quietCheck.Interval = TimeSpan.FromSeconds(Math.Clamp(seconds, .05, 15));
            _quietCheck.Start();
        }
        if (quiet == _holding) return;
        _holding = quiet;
        if (quiet)
        {
            ClearAttention();
            _resumeReading = null;
            _resumeLimit?.Stop();
            return;
        }
        if (_windows?.State is NoticeSourceState.EventLog or NoticeSourceState.Polling)
        {
            _resumeReading = _windows.Refresh();
            if (_resumeLimit is null)
            {
                _resumeLimit = new(DispatcherPriority.Background, _environment!.Dispatcher) { Interval = TimeSpan.FromSeconds(2) };
                _resumeLimit.Tick += (_, _) => FinishResume();
            }
            _resumeLimit.Start();
        }
        else FinishResume();
    }

    private void Synced(int request) => _environment?.Dispatcher.InvokeAsync(() =>
    {
        if (_resumeReading is { } pending && request >= pending) FinishResume();
    });

    private void FinishResume()
    {
        _resumeReading = null;
        _resumeLimit?.Stop();
        if (!Enabled || QuietNow() || _environment is not { } environment) return;
        var count = _heldNotices.Count;
        _heldNotices.Clear();
        if (count == 0 || !environment.Settings().NoticeIsland && !AttentionAvailable) return;
        var style = environment.Settings().NoticeStyles.Flash;
        var summary = new NoticeInput
        {
            Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("notices"), AppName = "BrimDeck",
            InstanceKey = "quiet-summary", Title = Loc.T($"静默期间收到 {count} 条通知", $"{count} notices arrived while muted"),
            Level = NoticeLevel.Glow, Timeout = TimeSpan.FromSeconds(style.Seconds)
        };
        if (_desktop is not null)
        {
            QueueAttention(summary, null, NoticeLevel.Glow, style, null);
            return;
        }
        _presented = ("", summary.InstanceKey, false);
        environment.Present(summary);
        _sounds?.Once(NoticeSounds.Of(style.Sound, NoticeLevel.Glow));
    }

    private void Present(NoticeInput input, Notice notice, NoticeLevel level, bool refresh = false)
    {
        if (_environment is not { } environment || !environment.Settings().NoticeIsland && !AttentionAvailable) return;
        var settings = environment.Settings();
        var (_, style, duration) = NoticeLookFor(notice, settings, DateTimeOffset.UtcNow);
        if (_desktop is not null)
        {
            QueueAttention(input, notice, level, style, duration, refresh);
            return;
        }
        PlayAttentionSound(notice.Id, level, style, duration);
        _presented = (notice.Id, input.InstanceKey, !notice.Viewed);
        environment.Present(input with { Level = level, Timeout = duration });
    }

    private void PlayAttentionSound(string noticeId, NoticeLevel level, NoticeStyle style, TimeSpan duration)
    {
        if (_environment is not { } environment) return;
        var sound = NoticeSounds.Of(style.Sound, level);
        if (level == NoticeLevel.Persistent)
        {
            _playingNotice = noticeId;
            _sounds?.Loop(sound);
            if (_soundLimit is null)
            {
                _soundLimit = new(DispatcherPriority.Background, environment.Dispatcher);
                _soundLimit.Tick += (_, _) => StopSound();
            }
            _soundLimit.Stop(); _soundLimit.Interval = duration; _soundLimit.Start();
        }
        else _sounds?.Once(sound);
    }

    private void ReleaseFinishedSound()
    {
        PruneSamples();
        _noticeSettingsChanged?.Invoke();
        if (_playingNotice is { } id && !Hub.Notices.Any(notice => notice.Id == id && !notice.Viewed && notice.SourcePresent))
            StopSound();
        if (_desktop is not null)
            ApplyAttention(_attention.Remove(item => item.Payload is Notice notice &&
                (Hub.Find(notice.Id) is not { SourcePresent: true } || (_presented is { Unread: true } current && current.Id == notice.Id && notice.Viewed)),
                DateTimeOffset.UtcNow));
        else if (_presented is { Id.Length: > 0 } current &&
            (Hub.Find(current.Id) is not { SourcePresent: true } notice || current.Unread && notice.Viewed))
            WithdrawPresentation();
    }

    private void StopSound()
    {
        _soundLimit?.Stop();
        _playingNotice = null;
        _sounds?.Loop(null);
    }

    private void ClearPresentation()
    {
        ClearAttention();
        _resumeLimit?.Stop();
        _quietCheck?.Stop();
        _heldNotices.Clear();
        _resumeReading = null;
        _holding = false;
    }
    private void WithdrawPresentation()
    {
        if (_desktop is not null && _shellAttention is { } current)
        {
            ApplyAttention(_attention.Withdraw(current.Key, DateTimeOffset.UtcNow));
            return;
        }
        EndPresentation();
    }

    private void ClearAttention()
    {
        if (_desktop is not null)
            ApplyAttention(_attention.Remove(_ => true, DateTimeOffset.UtcNow));
        EndPresentation();
    }

    private void EndPresentation()
    {
        StopSound();
        if (_presented is not { } current) return;
        _presented = null;
        _shellInput = null;
        _environment?.Withdraw?.Invoke(current.Key);
    }
    private bool QuietNow()
    {
        var settings = _environment!.Settings();
        return _quiet?.Locked == true || settings.NoticesPausedUntil > DateTimeOffset.UtcNow ||
            settings.NoticeRespectFocus && _quiet is { } quiet && (quiet.FocusActive || quiet.PresentationOrQuietTime());
    }
    private bool HoldForQuiet()
    {
        bool quiet = QuietNow();
        if (quiet != _holding) ApplyQuiet();
        return quiet || _resumeReading is not null;
    }
    private void ScheduleDue()
    {
        _due?.Stop();
        if (!Enabled || _environment is not { } environment || _hub?.NextDue() is not { } at) return;
        if (_due is null)
        {
            _due = new DispatcherTimer(DispatcherPriority.Background, environment.Dispatcher);
            _due.Tick += (_, _) =>
            {
                _due.Stop();
                if (!Enabled || _environment is not { } currentEnvironment) return;
                var settings = currentEnvironment.Settings();
                foreach (var notice in Hub.FireDue(DateTimeOffset.UtcNow))
                {
                    var (level, _, _) = NoticeLookFor(notice, settings, DateTimeOffset.UtcNow);
                    if (level == NoticeLevel.Silent) continue;
                    if (HoldForQuiet()) { _heldNotices.Add(notice.Id); continue; }
                    var words = NoticeCodes.Words(notice, settings.CodesHidden);
                    Present(new NoticeInput { Origin = notice.Origin, AppKey = notice.AppKey, AppName = notice.AppName,
                        InstanceKey = notice.InstanceKey, Title = words.Title, Body = words.Body }, notice, level);
                }
                ScheduleDue();
            };
        }
        _due.Interval = TimeSpan.FromMilliseconds(Math.Clamp((at - DateTimeOffset.UtcNow).TotalMilliseconds, 1, 60_000));
        _due.Start();
    }
}
