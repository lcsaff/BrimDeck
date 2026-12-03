using BrimDeck.DesktopContracts;
namespace BrimDeck.Agenda;
public sealed partial class AgendaPlugin:IDesktopSettingsNavigationSection, IDesktopSettingsSearch
{
    public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.agenda","计划","Planner");

    public IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId) => contributionId == "brimdeck.agenda.settings" ?
        [
            new(contributionId, "新日程的默认提醒", "A new event reminds", "agenda.remindTimed", "提醒 reminder"),
            new(contributionId, "全天日程的默认提醒", "A new all-day event reminds", "agenda.remindAllDay"),
            new(contributionId, "数据文件", "Data file", "agenda.data", "日程备份 calendar backup")
        ] : [];
}
