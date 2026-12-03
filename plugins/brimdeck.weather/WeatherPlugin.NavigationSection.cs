using BrimDeck.DesktopContracts;
namespace BrimDeck.Weather;
public sealed partial class WeatherPlugin:IDesktopSettingsNavigationSection
{
    public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.agenda","计划","Planner");
}
