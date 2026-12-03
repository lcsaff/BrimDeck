using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Usage;

// Presentation values from dev6b1be DeckPages and the original page/header presenter.
public sealed partial class UsagePlugin : IDesktopPagePresentation
{
    public DesktopPagePresentation? DescribePage(string contributionId, DeckSettings settings)
    {
        if (contributionId != "brimdeck.usage.page") return null;
        var preferred = DeckPages.Size(settings, DeckPage.Usage);
        var limits = DeckPages.Limits(settings, DeckPage.Usage);
        double width = Dimension("width", preferred.Width), height = Dimension("height", preferred.Height);
        // UsagePanel.UnfittedHeader/ColumnsTop: the quotas clear the shared switch.
        var firstHeight = DeckPages.Size(settings, DeckPages.FirstVisible(settings)).Height;
        var shared = PanelHeader.ForPanel(firstHeight);
        var header = PanelHeader.For(shared.SwitchTop + shared.SwitchHeight + (height < 150 ? 4 : 6), height < 150 ? 9 : 10);
        return new(width, height, limits.MinWidth, limits.MaxWidth, limits.MinHeight, limits.MaxHeight, header.Height, header.ContentSide)
        {
            HeaderRow = header.Row, HeaderSide = header.Side,
            HeaderFollowsSharedSwitch = true, HeaderSwitchGap = height < 150 ? 4 : 6,
            SettingsVisibilityLabel = Loc.T("显示 AI 用量", "Show AI usage"),
            IconPath = "M 4,21 L 4,16 M 9,21 L 9,13 M 14,21 L 14,15 M 19,21 L 19,10 M 3,12 L 9,6 L 14,10 L 21,3 M 16,3 L 21,3 L 21,8"
        };

        double Dimension(string key, double fallback)
        {
            var layout = (settings.ContributionLayout["Views"] as JsonObject)?[contributionId] as JsonObject;
            var value = layout?[key];
            if (value is not System.Text.Json.Nodes.JsonValue number) return fallback;
            if (!number.TryGetValue<double>(out double dimension))
            {
                if (number.TryGetValue<int>(out int integer)) dimension = integer;
                else if (number.TryGetValue<long>(out long whole)) dimension = whole;
                else return fallback;
            }
            return double.IsFinite(dimension) && dimension > 0
                ? Math.Clamp(dimension, key == "width" ? limits.MinWidth : limits.MinHeight, key == "width" ? Math.Max(limits.MinWidth, limits.MaxWidth) : limits.MaxHeight) : fallback;
        }
    }
}
