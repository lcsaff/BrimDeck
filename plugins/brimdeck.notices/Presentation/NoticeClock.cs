using System.Globalization;
using System.Text.RegularExpressions;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Notices;

// The rules of time-kind notices: when one is live (its words change by the second), when BrimDeck must act next, and what
// the notice says about its time.
public static class NoticeClock
{
    public static readonly TimeSpan Snooze = TimeSpan.FromMinutes(5);
    // An event without an end counts as starting for this long.
    private static readonly TimeSpan StartWindow = TimeSpan.FromMinutes(1);

    public static bool IsLive(NoticeTiming? timing, DateTimeOffset now) => timing is { Stopped: false } t && t.Kind switch
    {
        NoticeTimeKind.Stopwatch => t.StartsAt is not null && t.EndsAt is null,
        NoticeTimeKind.Countdown => t.EndsAt is { } end && now < end,
        NoticeTimeKind.Event => t.StartsAt is { } start && now < (t.EndsAt ?? start + StartWindow),
        _ => false
    };

    // The next moment BrimDeck reminds for a notice it keeps time for, or null.
    public static DateTimeOffset? NextDue(NoticeTiming? timing)
    {
        if (timing is not { Native: true, Stopped: false } t) return null;
        return t.Kind switch
        {
            NoticeTimeKind.Countdown when t.Stage == 0 => t.EndsAt,
            NoticeTimeKind.Event when t.Stage == 0 && t.RemindAt is { } remind && t.StartsAt is { } start && remind < start => remind,
            NoticeTimeKind.Event when t.Stage < 2 => t.StartsAt,
            _ => null
        };
    }

    // Moves the notice past what is due. Returns the moment of the latest step it passed (an event whose reminder and start
    // both passed while BrimDeck slept counts from its start), or null when nothing was due.
    public static DateTimeOffset? Advance(NoticeTiming timing, DateTimeOffset now)
    {
        if (NextDue(timing) is not { } due || due > now) return null;
        if (timing.Kind == NoticeTimeKind.Countdown) { timing.Stage = 1; return due; }
        if (timing.StartsAt is { } start && now >= start) { timing.Stage = 2; return start; }
        timing.Stage = 1;
        return due;
    }

    // An alarm ringing, a countdown that ended, an event's reminder: these are high priority and are not held back by the rate
    // limit. Starting a timer and new mail are ordinary notices.
    public static bool Alerting(NoticeTiming? timing) => timing is { Stopped: false } t && t.Kind switch
    {
        NoticeTimeKind.Alarm => true,
        NoticeTimeKind.Countdown => t.Stage >= 1,
        NoticeTimeKind.Event => !t.Native || t.Stage >= 1,
        _ => false
    };

    // Alerting as of now: an event BrimDeck is told of only well after it started (entered afterwards) is recorded as an
    // ordinary notice, not rung as high priority (core-L1). A reminder BrimDeck gives late keeps NoticeTiming.MissedLimit, as FireDue does.
    public static bool Alerting(NoticeTiming? timing, DateTimeOffset now) => Alerting(timing)
        && !(timing is { Kind: NoticeTimeKind.Event, Native: true, Stage: 2, StartsAt: { } start } && now - start > NoticeTiming.MissedLimit);

    // How far a countdown has run, 0 to 1, for its ring.
    public static double? Fraction(NoticeTiming? timing, DateTimeOffset now)
    {
        if (timing is not { Kind: NoticeTimeKind.Countdown, StartsAt: { } start, EndsAt: { } end } || end <= start) return null;
        return Math.Clamp((now - start) / (end - start), 0, 1);
    }

    // The words about the notice's time: "还剩 24:59", "已计时 12:03", "14 分钟后开始". Null for kinds without any.
    public static string? Live(NoticeTiming? timing, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (timing is null) return null;
        switch (timing.Kind)
        {
            case NoticeTimeKind.Countdown when timing.EndsAt is { } end:
                if (timing.Stopped) return Loc.T("已取消", "Cancelled");
                if (now < end) return Loc.T("还剩 ", "") + Clock(end - now) + Loc.T("", " left");
                return now - end < TimeSpan.FromMinutes(1) ? Loc.T("时间到", "Time's up") : Loc.T($"已于 {At(end, now, zone)} 结束", $"Ended at {At(end, now, zone)}");
            case NoticeTimeKind.Stopwatch when timing.StartsAt is { } start:
                if (timing.EndsAt is { } stopped) return Loc.T("用时 ", "Took ") + Clock(stopped - start);
                if (timing.Stopped) return Loc.T("已停止", "Stopped");
                return Loc.T("已计时 ", "Running ") + Clock(now - start);
            case NoticeTimeKind.Event when timing.StartsAt is { } begins:
                if (timing.Stopped) return Loc.T("已取消", "Cancelled");
                var until = begins - now;
                if (until >= TimeSpan.FromHours(1)) return Loc.T($"{At(begins, now, zone)} 开始", $"Starts {At(begins, now, zone)}");
                if (until >= TimeSpan.FromMinutes(1))
                {
                    int minutes = (int)Math.Ceiling(until.TotalMinutes);
                    return Loc.T($"{minutes} 分钟后开始", $"Starts in {minutes} min");
                }
                if (until > TimeSpan.Zero) return Loc.T("即将开始", "Starting now");
                if (timing.EndsAt is { } ends && now < ends) return Loc.T($"进行中 · {At(ends, now, zone)} 结束", $"In progress · ends {At(ends, now, zone)}");
                if (now - begins < StartWindow) return Loc.T("已开始", "Started");
                return Loc.T($"已于 {At(begins, now, zone)} 开始", $"Started at {At(begins, now, zone)}");
            default: return null;
        }
    }

    // "04:05", "24:59", "1:02:03"; days as "2 天 3 小时".
    public static string Clock(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        // Whole seconds, rounded up while counting down would show 0:00 a second early; truncation is used for both ways.
        long seconds = (long)span.TotalSeconds;
        if (seconds >= 86400) return Loc.T($"{seconds / 86400} 天 {seconds % 86400 / 3600} 小时", $"{seconds / 86400} d {seconds % 86400 / 3600} h");
        if (seconds >= 3600) return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds % 3600 / 60:00}:{seconds % 60:00}");
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");
    }

    // A moment as the clock on the taskbar shows it: "15:30" today, "明天 15:30", otherwise with its date.
    public static string At(DateTimeOffset time, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(time, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        string clock = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == today) return clock;
        if (local.Date == today.AddDays(1)) return Loc.T("明天 ", "tomorrow ") + clock;
        if (local.Date == today.AddDays(-1)) return Loc.T("昨天 ", "yesterday ") + clock;
        return local.ToString("MM-dd ", CultureInfo.InvariantCulture) + clock;
    }

    // The name a time-kind notice without its own title gets.
    public static string Name(NoticeTimeKind kind) => kind switch
    {
        NoticeTimeKind.Alarm => Loc.T("闹钟", "Alarm"), NoticeTimeKind.Stopwatch => Loc.T("秒表", "Stopwatch"), NoticeTimeKind.Countdown => Loc.T("计时器", "Timer"),
        NoticeTimeKind.Mail => Loc.T("邮件", "Mail"), NoticeTimeKind.Event => Loc.T("日程", "Event"), _ => ""
    };

    // What BrimDeck itself can do with a notice it keeps time for. Keys start with "brimdeck:" so they never mix with a WSL
    // application's own actions.
    public const string CancelAction = "brimdeck:cancel", StopAction = "brimdeck:stop", SnoozeAction = "brimdeck:snooze";
    public static IReadOnlyList<NoticeAction> Actions(NoticeTiming? timing, DateTimeOffset now)
    {
        if (timing is not { Native: true, Stopped: false } t) return [];
        return t.Kind switch
        {
            NoticeTimeKind.Stopwatch when t.EndsAt is null => [new(StopAction, Loc.T("停止", "Stop"))],
            NoticeTimeKind.Countdown when t.Stage == 0 => [new(CancelAction, Loc.T("取消", "Cancel"))],
            NoticeTimeKind.Countdown when t.EndsAt is { } end && now - end < TimeSpan.FromHours(1) => [new(SnoozeAction, Loc.T("5 分钟后再提醒", "Remind in 5 min"))],
            NoticeTimeKind.Event when t.Stage < 2 => [new(CancelAction, Loc.T("取消", "Cancel"))],
            _ => []
        };
    }
}
