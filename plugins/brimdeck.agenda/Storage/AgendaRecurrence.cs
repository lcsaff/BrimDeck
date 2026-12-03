namespace BrimDeck.Core.Agenda;

public static class AgendaRecurrence
{
    // Whether a time of the event starts on day.
    public static bool Occurs(this AgendaEvent item, DateOnly day)
    {
        if (item.Repeat == AgendaRepeat.None) return day == item.FirstDay;
        if (day < item.FirstDay || item.Until is { } until && day > until || item.Skipped.Contains(day)) return false;
        if (day == item.FirstDay) return true;
        return item.Repeat switch
        {
            AgendaRepeat.Daily => true,
            AgendaRepeat.Weekdays => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
            AgendaRepeat.Weekly => day.DayOfWeek == item.FirstDay.DayOfWeek,
            AgendaRepeat.Monthly => day.Day == item.FirstDay.Day,
            AgendaRepeat.Yearly => day.Month == item.FirstDay.Month && day.Day == item.FirstDay.Day,
            _ => false
        };
    }

    // The time of the event that starts on day: the series moved there whole (call it for a day it Occurs on).
    public static AgendaEvent Occurrence(this AgendaEvent item, DateOnly day)
    {
        int days = day.DayNumber - item.FirstDay.DayNumber;
        return days == 0 ? item : item with { Start = item.Start.AddDays(days), End = item.End.AddDays(days) };
    }

    // The times of the event that show on any day from first to last, in order of their start.
    public static IEnumerable<AgendaEvent> Occurrences(this AgendaEvent item, DateOnly first, DateOnly last)
    {
        if (item.Repeat == AgendaRepeat.None)
        {
            if (item.FirstDay <= last && item.LastDay >= first) yield return item;
            yield break;
        }
        var from = first.AddDays(-(item.DayCount - 1));
        if (from < item.FirstDay) from = item.FirstDay;
        if (item.Until is { } until && last > until) last = until;
        for (var day = from; day <= last; day = day.AddDays(1))
            if (item.Occurs(day)) yield return item.Occurrence(day);
    }

    // Whether the series has a time before day (to tell whether deleting the times from a day on leaves any).
    public static bool OccursBefore(this AgendaEvent item, DateOnly day)
    {
        for (var at = item.FirstDay; at < day; at = at.AddDays(1)) if (item.Occurs(at)) return true;
        return false;
    }
}
