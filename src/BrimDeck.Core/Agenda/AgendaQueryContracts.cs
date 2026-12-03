namespace BrimDeck.Core.Agenda;

// The part of an event that falls on one day. Start and End are this part's own (00:00 of the next day where it runs past
// midnight). AllDay: shown in the all-day row, an all-day event or a day the event covers whole. FromEarlier: the event began on
// an earlier day; ContinuesLater: it goes on to a later one. DayIndex counts from 1 among the DayCount days it shows on.
public sealed record AgendaSegment(AgendaEvent Event, DateOnly Day, DateTime Start, DateTime End, bool AllDay, bool FromEarlier, bool ContinuesLater, int DayIndex, int DayCount)
{
    public bool MultiDay => DayCount > 1;
}

// Where a timed segment sits in the block view: Column (from 0) of the Columns its group of overlapping segments is split into.
public sealed record AgendaPlacement(AgendaSegment Segment, int Column, int Columns);

// The to-dos one day shows: Main, the day's list, and LongTerm, the "长期" group. Open counts the unfinished ones in Main.
// CarryOver is set on today only, when to-dos of earlier days were left unfinished.
public sealed record AgendaTodoDay(IReadOnlyList<AgendaTodo> Main, IReadOnlyList<AgendaTodo> LongTerm, int Open, AgendaCarryOver? CarryOver);

// Unfinished to-dos of days before today without a due day; AllYesterday: every one of them belongs to yesterday.
public sealed record AgendaCarryOver(int Count, bool AllYesterday);

// The numbers on the three switches: the day's segments, its unfinished to-dos (Main), and whether it has a note.
public sealed record AgendaCounts(int Events, int OpenTodos, bool Note);

// One day of the month view. Events: any event shows on the day; DayEvents: an event that starts and ends on this day (the
// days of a longer one are marked by the line instead). OpenTodos: an unfinished to-do belongs to the day or is due on it.
// InSpan: the day lies under a line joining the days of events that run over several days (overlapping ones share one line);
// SpanStart and SpanEnd: the line begins or ends on this day, wherever the range asked for begins or ends.
public sealed record AgendaDayMark(DateOnly Day, bool Events, bool DayEvents, bool OpenTodos, bool Note, bool InSpan, bool SpanStart, bool SpanEnd);

public enum AgendaPhase { Upcoming, Ongoing, Past }
