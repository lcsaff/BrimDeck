namespace BrimDeck.Core.Agenda;

// Wire bounds and defaults used to read existing profile data while the planner is absent.
public static class AgendaPreferences
{
    public static readonly IReadOnlyList<int> EventLengths = [15, 30, 45, 60, 90, 120];
    public static readonly IReadOnlyList<int> SnoozeChoices = [5, 10, 15, 30];
    public const int DefaultEventLength = 60, DefaultTimed = 15, DefaultAllDay = -9 * 60, DefaultSnooze = 5;
    public const int Largest = 28 * 24 * 60;
    public static int? Normalize(int? value, bool allDay) =>
        value is { } minutes && minutes <= Largest && minutes >= (allDay ? -(24 * 60 - 1) : 0) ? minutes : null;
}
