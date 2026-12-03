using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Weather;

// The collapsed weather part: the icon and the temperature (actual or as it feels); the place's last level and the condition when
// switched on. The place is in the secondary color. Its words stand on the collapsed row's line as the clock's and the other
// parts' do (CompactText): the middle of each script's ink on the row's middle line; the icon is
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
        CompactWords Words(string text, double size, string color, FontWeight? weight = null) =>
            new(text, size, color, host.PanelFont, weight) { Height = height };
        if (weather.CompactCity && City.FirstOf(name) is { Length: > 0 } place)
            Add(Words(place, 12 * scale, secondary), 0);
        Add(new CompactMark(new WeatherIcon(WeatherIcons.For(code, day), inks, 15 * scale), height), gap);
        double shown = weather.CompactFeelsLike ? feels ?? temperature : temperature;
        string figure = WeatherText.Degree(shown, weather.Temperature) ?? "";
        string text = weather.CompactCondition && code is { } known ? WeatherText.Condition(known, day) + " " + figure : figure;
        Add(Words(text, 12.5 * scale, ink, FontWeights.SemiBold), 4 * scale);
        return badge;
    }
}
