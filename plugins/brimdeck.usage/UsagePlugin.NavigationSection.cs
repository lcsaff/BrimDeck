using BrimDeck.DesktopContracts;
namespace BrimDeck.Usage;
public sealed partial class UsagePlugin:IDesktopSettingsNavigationSection
{
    public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.usage","AI 用量","AI usage");
}
