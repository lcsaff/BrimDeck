namespace BrimDeck.Core.Notices;

// What a time-kind notice is about. None for every other notice. The glyph set keys its symbols on these names.
public enum NoticeTimeKind { None, Alarm, Stopwatch, Countdown, Mail, Event }

// The times of a time-kind notice, all absolute (UTC-based) moments; the words shown ("12 min left") are worked out from them
// when shown, never kept. Native: BrimDeck itself keeps the time and reminds (sent with brim-notify); otherwise the notice
// came from an application's own reminder and is only shown.
public sealed class NoticeTiming
{
    // A reminder BrimDeck could not give on time (asleep, not running) is still given within this; later it is only recorded.
    public static readonly TimeSpan MissedLimit = TimeSpan.FromMinutes(10);

    public NoticeTimeKind Kind { get; set; }
    // A stopwatch's or countdown's start; an event's start.
    public DateTimeOffset? StartsAt { get; set; }
    // A countdown's end (when it reminds); an event's end; when a stopwatch was stopped; when an alarm rang.
    public DateTimeOffset? EndsAt { get; set; }
    // When BrimDeck reminds of an event before its start (StartsAt without a lead).
    public DateTimeOffset? RemindAt { get; set; }
    public bool Native { get; set; }
    // Stopped or cancelled by the user or the sender.
    public bool Stopped { get; set; }
    // What BrimDeck has already reminded of: a countdown 1 once it ended; an event 1 once reminded, 2 once started.
    public int Stage { get; set; }
    public NoticeTiming Copy() => (NoticeTiming)MemberwiseClone();
}
