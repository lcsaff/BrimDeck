using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Transfer;

// Presentation values from dev6b1be DeckPages and the original page/header presenter.
public sealed partial class ShelfPlugin : IDesktopPagePresentation
{
    public DesktopPagePresentation? DescribePage(string contributionId, DeckSettings settings)
    {
        if (contributionId != "brimdeck.shelf.page") return null;
        var preferred = DeckPages.Size(settings, DeckPage.Clipboard);
        var limits = DeckPages.Limits(settings, DeckPage.Clipboard);
        double width = Dimension("width", preferred.Width), height = Dimension("height", preferred.Height);
        var header = PanelHeader.For(PanelHeader.ToolbarFor(height), ShelfLayout.For(width, height, settings.ShelfFileShare, settings.ShelfStacked(), settings.ShelfShown, settings.ShelfClipView, settings.ShelfFileView).Side);
        return new(width, height, limits.MinWidth, limits.MaxWidth, limits.MinHeight, limits.MaxHeight, header.Height, header.ContentSide)
        {
            SettingsVisibilityLabel=Loc.T("显示剪贴板与文件中转","Show clipboard and file transfer"),
            HeaderRow = header.Row, HeaderSide = header.Side,
            IconPath = settings.ShelfShown == ShelfShown.Files ? "M 3,13 L 6,5 H 18 L 21,13 V 18 A 1.5,1.5 0 0 1 19.5,19.5 H 4.5 A 1.5,1.5 0 0 1 3,18 Z M 3,13 H 8.5 L 10,15 H 14 L 15.5,13 H 21" : "M 8.5,4.5 H 6.5 A 2,2 0 0 0 4.5,6.5 V 19.5 A 2,2 0 0 0 6.5,21.5 H 17.5 A 2,2 0 0 0 19.5,19.5 V 6.5 A 2,2 0 0 0 17.5,4.5 H 15.5 M 9.5,2.5 H 14.5 A 1,1 0 0 1 15.5,3.5 V 5.5 A 1,1 0 0 1 14.5,6.5 H 9.5 A 1,1 0 0 1 8.5,5.5 V 3.5 A 1,1 0 0 1 9.5,2.5 Z M 8.5,11.5 H 15.5 M 8.5,15.5 H 13"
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
