using System.Globalization;
using BrimDeck.Core;
namespace BrimDeck.Agenda;
internal sealed record NoticeMoment(DateTime Start,DateTime? End,bool AllDay,bool InTitle,int Index,int Length,string Text);
internal static class NoticeMoments
{
    internal const int MaxCount=4;
    public static string Label(NoticeMoment moment, DateTime today)
    {
        var start = moment.Start;
        if (moment.AllDay)
        {
            if (moment.End is { } last && last.Date != start.Date)
                return Loc.T($"{Day(start, today)} – {Day(last, today)}（全天）", $"{Day(start, today)} – {Day(last, today)} (all day)");
            return Loc.T($"{Day(start, today)} {Week(start)}（全天）", $"{Week(start)}, {Day(start, today)} (all day)");
        }
        string from = Clock(start);
        string day = Loc.T($"{Day(start, today)} {Week(start)}", $"{Week(start)}, {Day(start, today)}");
        if (moment.End is not { } end) return $"{day} {from}";
        if (end.Date == start.Date) return $"{day} {from}–{Clock(end)}";
        return $"{Day(start, today)} {from} – {Day(end, today)} {Clock(end)}";
    }

    // The start in a few words for a narrow place or a list row: "今天 15:00", "明天 15:00", "周四 15:00" within the coming week,
    // otherwise "11月26日 15:00"; a date only reads "周四 全天".
    public static string Brief(NoticeMoment moment, DateTime today)
    {
        var date = moment.Start.Date;
        today = today.Date;
        string day = date == today ? Loc.T("今天", "Today") : date == today.AddDays(1) ? Loc.T("明天", "Tomorrow")
            : date > today && date < today.AddDays(7) ? Week(date) : Day(date, today);
        return day + " " + (moment.AllDay ? Loc.T("全天", "all day") : Clock(moment.Start));
    }

    // Where it was read and how long it is taken to last: "从标题认出 · 时长按 1 小时", "从正文认出".
    public static string Detail(NoticeMoment moment)
    {
        string where = moment.InTitle ? Loc.T("从标题认出", "From the title") : Loc.T("从正文认出", "From the body");
        return moment.AllDay || moment.End is not null ? where : where + Loc.T(" · 时长按 1 小时", " · 1 hour assumed");
    }

    private static string Day(DateTime date, DateTime today) => date.Year == today.Year
        ? Loc.T($"{date.Month}月{date.Day}日", date.ToString("MMM d", CultureInfo.InvariantCulture))
        : Loc.T($"{date.Year}年{date.Month}月{date.Day}日", date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture));

    private static string Week(DateTime date) => Loc.T("周" + "日一二三四五六"[(int)date.DayOfWeek], date.ToString("ddd", CultureInfo.InvariantCulture));

    private static string Clock(DateTime time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

}
