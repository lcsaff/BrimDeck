using System.Globalization;
using System.Text;

namespace BrimDeck.Core.Agenda;

// How the collapsed row's planner part chooses among the kinds switched on (DeckSettings.AgendaStripEvents, AgendaStripTodos,
// AgendaStripNote). Auto: one kind at a time, the one most worth a glance now (AgendaStrip.Shown). All: every kind that has
// something, side by side. Saved as numbers, so new members go at the end.
public enum AgendaStripMode { Auto, All }
// The collapsed event: its time and its title, or its time alone.
public enum AgendaStripEventForm { Title, Time }
// The collapsed to-dos: how many are unfinished, or the first one's words with how many more.
public enum AgendaStripTodoForm { Count, Text }
// The first day of the planner's weeks.
public enum AgendaWeekStart { Monday, Sunday }
// Unfinished to-dos of earlier days without a due day. Ask: today's list offers "移到今天" (AgendaCarryOver). Move: they move to
// today by themselves.
public enum AgendaLeftTodos { Ask, Move }
// A day's ticked to-dos: where they were, after the unfinished ones, or not shown.
public enum AgendaDoneTodos { Stay, Last, Hidden }

public enum AgendaStripKind { Event, Todo, Note }

// Where today's event stands at the time asked for. Later: it starts in more than AgendaStrip.Soon. Soon: within it. Running:
// under way. AllDay: an all-day event, shown while no timed one is under way or still to come.
public enum AgendaStripState { Later, Soon, Running, AllDay }

// The event the collapsed row shows: one time of it (AgendaEvent.Occurrence) and its state. Progress: how far a running event
// is, 0 to 1.
public sealed record AgendaStripEvent(AgendaEvent Event, AgendaStripState State, double Progress);

// The collapsed to-dos. Open: today's unfinished ones, those past their due day among them (Overdue of them). Text: the first
// of today's own; when only overdue ones are left, the first of those, and OverdueDays is how long it is overdue (0 otherwise).
public sealed record AgendaStripTodos(int Open, int Overdue, string Text, int OverdueDays)
{
    public int More => Open - 1;
}

// What the planner has for the collapsed row now, whichever of it the settings show.
public sealed record AgendaStripContent(AgendaStripEvent? Event, AgendaStripTodos? Todos, string? Note);

// The collapsed row's planner part (CompactPart.Agenda): what it has to show, which of it shows, and its words. Nothing here
// reads the clock.
