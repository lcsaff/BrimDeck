using BrimDeck.DesktopContracts;
namespace BrimDeck.Agenda;
public sealed partial class AgendaPlugin:IDesktopSettingsNavigationSection
{
    public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.agenda","计划","Planner");
}
