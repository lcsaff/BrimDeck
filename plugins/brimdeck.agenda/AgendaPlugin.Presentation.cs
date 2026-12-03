using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Agenda;

// Presentation values from dev6b1be DeckPages and the original page/header presenter.
public sealed partial class AgendaPlugin : IDesktopPagePresentation
{
    public DesktopPagePresentation? DescribePage(string contributionId, DeckSettings settings)
    {
        if (contributionId != "brimdeck.agenda.page") return null;
        var preferred = DeckPages.Size(settings, DeckPage.Agenda);
        var limits = DeckPages.Limits(settings, DeckPage.Agenda);
        double width = Dimension("width", preferred.Width), height = Dimension("height", preferred.Height);
        var header = PanelHeader.ForPanel(height);
        return new(width, height, limits.MinWidth, limits.MaxWidth, limits.MinHeight, limits.MaxHeight, header.Height, header.ContentSide)
        {
            HeaderRow = header.Row, HeaderSide = header.Side,
            SettingsVisibilityLabel = Loc.T("显示计划", "Show planner"),
            IconPath = "M8 2.5V6M16 2.5V6M5 4.5h14a2 2 0 0 1 2 2v13a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-13a2 2 0 0 1 2-2zM3 10h18M9 15.5l2 2 4-4"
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
