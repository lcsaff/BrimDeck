using BrimDeck.DesktopContracts;
namespace BrimDeck.Agent;
public sealed partial class AgentPlugin:IDesktopSettingsNavigationSection, IDesktopSettingsSearch
{
    public IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId) => contributionId == SettingsId ?
        [
            new(contributionId, "添加工具", "Add a tool", "AgentStyleAdd", "提示样式 notice styles"),
            new(contributionId, "查看连接方法", "How to connect", "agent.connectGuide", "其他工具 hooks")
        ] : [];

 public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.notices","通知","Notices");
}
