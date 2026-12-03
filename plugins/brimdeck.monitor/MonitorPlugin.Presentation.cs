using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.MonitorPlugin;

// Presentation values from dev6b1be DeckPages and the original page/header presenter.
public sealed partial class MonitorPlugin : IDesktopPagePresentation
{
    public DesktopPagePresentation? DescribePage(string contributionId, DeckSettings settings)
    {
        if (contributionId != "brimdeck.monitor.page") return null;
        var preferred = DeckPages.Size(settings, DeckPage.Monitor);
        var limits = DeckPages.Limits(settings, DeckPage.Monitor);
        double width = Dimension("width", preferred.Width), height = Dimension("height", preferred.Height);
        var header = PanelHeader.ForPanel(height);
        return new(width, height, limits.MinWidth, limits.MaxWidth, limits.MinHeight, limits.MaxHeight, header.Height, header.ContentSide)
        {
            HeaderRow = header.Row, HeaderSide = header.Side,
            SettingsVisibilityLabel = Loc.T("显示系统监控", "Show system monitor"),
            IconPath = "M 2,12.5 H 6.5 L 9.5,5 L 14.5,19 L 17.5,12.5 H 22"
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
