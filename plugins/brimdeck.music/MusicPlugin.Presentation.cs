using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Music;

// Presentation values from dev6b1be DeckPages and the original page/header presenter.
public sealed partial class MusicPlugin : IDesktopPagePresentation
{
    public DesktopPagePresentation? DescribePage(string contributionId, DeckSettings settings)
    {
        if (contributionId != "brimdeck.music.page") return null;
        var preferred = DeckPages.Size(settings, DeckPage.Music);
        var limits = DeckPages.Limits(settings, DeckPage.Music);
        double width = Dimension("width", preferred.Width), height = Dimension("height", preferred.Height);
        var header = MusicMetrics.Header(MusicMetrics.At(MusicLayout.DensityFor(width, height)));
        return new(width, height, limits.MinWidth, limits.MaxWidth, limits.MinHeight, limits.MaxHeight, header.Height, header.ContentSide)
        {
            HeaderRow = header.Row, HeaderSide = header.Side, SuppressNavigationToolTips = true, SettingsVisibilityLabel = Loc.T("显示音乐","Show music"),
            IconRoundCaps = false, IconPath = "M 9,18 V 5.5 L 20,3.3 V 16 M 9,18 A 3,3 0 1 1 3,18 A 3,3 0 1 1 9,18 M 20,16 A 3,3 0 1 1 14,16 A 3,3 0 1 1 20,16"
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
