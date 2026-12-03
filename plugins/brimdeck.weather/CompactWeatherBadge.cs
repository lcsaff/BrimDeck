using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Weather;

// The collapsed weather part: the icon and the temperature (actual or as it feels); the place's last level and the condition when
// switched on. The place is in the secondary color. Its words stand on the collapsed row's line as the clock's and the other
// parts' do (CompactLine): the middle of the digits on the row's middle line, the baseline on a whole device pixel; the icon is
// centred on the same line.
internal static class CompactWeatherBadge
{
    internal static FrameworkElement Build(IPanelControls host, string name, double temperature, double? feels, int? code, bool day, WeatherSettings weather, double scale, string ink, string secondary, WeatherInks inks, double dpi = 1)
    {
        double height = 16 * scale, gap = 5 * scale;
        var badge = new StackPanel { Orientation = Orientation.Horizontal, Height = height };
        void Add(FrameworkElement child, double before)
        {
            child.VerticalAlignment = VerticalAlignment.Center;
            if (badge.Children.Count > 0) child.Margin = new Thickness(before, 0, 0, 0);
            badge.Children.Add(child);
        }
        // One baseline for the place and the temperature, the temperature's: two sizes on one line share it.
        FrameworkElement OnLine(TextBlock text)
        {
            host.PlaceCompactLabel(text, height, scale, dpi);
            var line = new Grid { Height = height };
            line.Children.Add(text);
            return line;
        }
        if (weather.CompactCity && City.FirstOf(name) is { Length: > 0 } place)
            Add(OnLine(host.Line(place, 12 * scale, secondary)), 0);
        Add(new WeatherIcon(WeatherIcons.For(code, day), inks, 15 * scale), gap);
        double shown = weather.CompactFeelsLike ? feels ?? temperature : temperature;
        string figure = WeatherText.Degree(shown, weather.Temperature) ?? "";
        var words = host.Line(figure, 12.5 * scale, ink);
        words.FontWeight = FontWeights.SemiBold;
        if (weather.CompactCondition && code is { } known)
        {
            words.Inlines.Clear();
            words.Inlines.Add(new Run(WeatherText.Condition(known, day) + " "));
            words.Inlines.Add(new Run(figure));
        }
        Add(OnLine(words), 4 * scale);
        return badge;
    }
}
