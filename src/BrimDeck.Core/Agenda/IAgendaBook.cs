namespace BrimDeck.Core.Agenda;

// What an item added from one notice became (AgendaBook.FromNotice): the notices page shows "已加入" and undoes it with these.
public sealed record AgendaFromNotice(IReadOnlyList<AgendaEvent> Events, IReadOnlyList<AgendaTodo> Todos)
{
    public bool Any => Events.Count > 0 || Todos.Count > 0;
}

// How much AgendaBook.Import took in: the events and to-dos added, and the days whose note was added or added to.
public sealed record AgendaImport(int Events, int Todos, int Notes)
{
    public bool Any => Events > 0 || Todos > 0 || Notes > 0;
}

// The planner's data and every change to it. Items are records: a change replaces one with an updated copy, keeping its Id.
// Each change that does something raises Changed once (AgendaCenter saves and redraws on it); a change that is refused or
// changes nothing returns null or false and raises nothing. Used on one thread only.
public interface IAgendaBook
{
    IReadOnlyList<AgendaEvent> Events { get; }
    IReadOnlyList<AgendaTodo> Todos { get; }
    IReadOnlyDictionary<DateOnly, string> Notes { get; }
    int Revision { get; }
    DateTime? RemindedTo { get; set; }
    event Action? Changed;
    AgendaData Snapshot();
    void Load(AgendaData data);
    void MergeLoaded(AgendaData file);
    AgendaImport Import(AgendaData other);
    AgendaEvent? FindEvent(string id);
    AgendaTodo? FindTodo(string id);
    string? Note(DateOnly day);
    AgendaEvent? AddEvent(string title, DateTime start, DateTime? end, bool allDay, DateTime now, string? detail = null, AgendaSource? source = null, AgendaRepeat repeat = AgendaRepeat.None, int? remind = null);
    AgendaEvent? UpdateEvent(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaRepeat? repeat = null);
    AgendaEvent? UpdateEvent(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaRepeat? repeat, int? remind);
    AgendaEvent? SkipOccurrence(string id, DateOnly day);
    AgendaEvent? EndBefore(string id, DateOnly day);
    AgendaEvent? RemoveEvent(string id);
    AgendaTodo? AddTodo(string text, DateOnly? day, DateTime now, DateOnly? due = null, AgendaSource? source = null);
    AgendaTodo? SetDone(string id, bool done, DateTime now);
    AgendaTodo? SetTodoText(string id, string text);
    AgendaTodo? SetDue(string id, DateOnly? due);
    AgendaTodo? SetTodoDay(string id, DateOnly? day);
    AgendaTodo? RemoveTodo(string id);
    int MoveToToday(DateOnly today);
    bool SetNote(DateOnly day, string? text);
    AgendaEvent? TodoToEvent(string todoId, DateTime start, DateTime? end, bool allDay, string? detail = null, AgendaRepeat repeat = AgendaRepeat.None, int? remind = null);
    AgendaTodo? EventToTodo(string eventId, DateOnly? day);
    bool Restore(AgendaEvent item);
    bool Restore(AgendaTodo item);
    AgendaFromNotice FromNotice(string noticeId);
    int RemoveFromNotice(string noticeId);
    IReadOnlyList<AgendaSegment> Segments(DateOnly day);
    AgendaTodoDay TodosOf(DateOnly day, DateOnly today);
    AgendaCounts Counts(DateOnly day, DateOnly today);
    IReadOnlyList<AgendaDayMark> Marks(DateOnly first, int count);
}
