using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

// Presentation values from dev6b1be DeckPages and the original page/header presenter.
public sealed partial class NoticesPlugin : IDesktopPagePresentation
{
    public DesktopPagePresentation? DescribePage(string contributionId, DeckSettings settings)
    {
        if (contributionId != "brimdeck.notices.page") return null;
        var preferred = DeckPages.Size(settings, DeckPage.Notices);
        var limits = DeckPages.Limits(settings, DeckPage.Notices);
        double width = Dimension("width", preferred.Width), height = Dimension("height", preferred.Height);
        var header = PanelHeader.ForPanel(height);
        return new(width, height, limits.MinWidth, limits.MaxWidth, limits.MinHeight, limits.MaxHeight, header.Height, header.ContentSide)
        {
            HeaderRow = header.Row, HeaderSide = header.Side,
            SettingsVisibilityLabel = Loc.T("显示通知", "Show notices"),
            IconViewport = 16, IconStrokeThickness = 1, IconRoundCaps = false, IconPath = "M 2,12.5 H 14 M 3.5,12.5 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.5 M 6.5,13 A 1.5,1.5 0 0 0 9.5,13"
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
