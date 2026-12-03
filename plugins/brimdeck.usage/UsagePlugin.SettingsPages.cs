using BrimDeck.DesktopContracts;

namespace BrimDeck.Usage;

public sealed partial class UsagePlugin : IDesktopSettingsSearch
{
    public IReadOnlyList<DesktopSettingsPage> SettingsPages(string contributionId) => contributionId switch
    {
        "brimdeck.usage.settings" => [new("brimdeck.usage.settings", "配额与统计", "Quotas and usage", "usage", ["legacy:3"])],
        "brimdeck.usage.prices" => [new("brimdeck.usage.prices", "模型价格", "Model prices", "prices", ["legacy:4"])],
        _ => []
    };

    public IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId) => contributionId switch
    {
        "brimdeck.usage.settings" => [new(contributionId, "添加应用", "Add app", "usage.add-source", "用量来源 配额 source provider quota")],
        "brimdeck.usage.prices" =>
        [
            new(contributionId, "更新价格", "Update prices", "usage.prices.refresh"),
            new(contributionId, "搜索模型", "Search models", "usage.prices.search"),
            new(contributionId, "添加模型", "Add model", "usage.prices.add")
        ],
        _ => []
    };
}
