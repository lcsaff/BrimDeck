using BrimDeck.DesktopContracts;
namespace BrimDeck.Agent;
public sealed partial class AgentPlugin:IDesktopSettingsNavigationSection
{
 public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.notices","通知","Notices");
}
