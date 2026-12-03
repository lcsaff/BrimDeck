using BrimDeck.DesktopContracts;

namespace BrimDeck.Usage;

public sealed partial class UsagePlugin
{
    public IReadOnlyList<DesktopSettingsPage> SettingsPages(string contributionId) => contributionId switch
    {
        "brimdeck.usage.settings" => [new("brimdeck.usage.settings", "配额与统计", "Quotas and usage", "usage", ["legacy:3"])],
        "brimdeck.usage.prices" => [new("brimdeck.usage.prices", "模型价格", "Model prices", "prices", ["legacy:4"])],
        _ => []
    };
}
