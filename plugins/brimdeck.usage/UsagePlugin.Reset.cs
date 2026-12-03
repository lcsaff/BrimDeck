using BrimDeck.Core;
namespace BrimDeck.Usage;
public sealed partial class UsagePlugin
{
    public bool CanResetSettings(string contributionId,string group)=>contributionId=="brimdeck.usage.settings"&&group is "" or "usage";
    public string? ResetWarning(string contributionId,string group)=>CanResetSettings(contributionId,group)
        ?Loc.T("应用列表也会换回默认：你添加的应用、各应用的额度来源与自定义设置都会消失。","The application list also goes back to the default: the applications you added, and each one's quota source and custom settings, are removed."):null;
    public void ResetSettings(string contributionId,string group,string? profileId,PanelPalette currentPalette)
    {
        if(!CanResetSettings(contributionId,group)||_desktop is not {} desktop)return;
        var settings=desktop.Profile(profileId).Copy();var defaults=new DeckSettings();var previous=settings.Apps;
        settings.QuotaAlerts=defaults.QuotaAlerts;settings.IncludeWsl=defaults.IncludeWsl;settings.QuotaRingStyle=defaults.QuotaRingStyle;
        settings.QuotaRingRemaining=defaults.QuotaRingRemaining;settings.QuotaRingLetters=defaults.QuotaRingLetters;settings.Apps=defaults.Apps;
        UsageThemePreferences.CarryAppChoices(settings,previous);
        desktop.ApplyProfile(profileId,settings);
        _openUsageSources.Clear();UpdateSchedule();Changed?.Invoke();
    }
}
