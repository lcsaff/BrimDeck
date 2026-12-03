using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Weather;

internal sealed class WeatherPageContainer : Grid, IDesktopPageLayout
{
    private readonly IWeatherPage _page;
    internal WeatherPageContainer(IWeatherPage page, double scale)
    {
        _page = page;
        if (scale != 1) LayoutTransform = new ScaleTransform(scale, scale);
        Children.Add(page.Element);
    }
    public void ArrangePage(double width, double height, double bodyTop)
    {
        var header = PanelHeader.ForPanel(height);
        double top = height < 220 ? 4 : 8;
        _page.Element.Margin = new Thickness(header.ContentSide, top, header.ContentSide, 14);
        _page.Render(width, height, Math.Max(1, width - 2 * header.ContentSide), Math.Max(1, height - bodyTop - top - 14));
    }
}
