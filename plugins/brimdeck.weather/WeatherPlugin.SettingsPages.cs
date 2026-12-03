using BrimDeck.DesktopContracts;
namespace BrimDeck.Weather;
public sealed partial class WeatherPlugin : IDesktopSettingsPages
{
    public IReadOnlyList<DesktopSettingsPage> SettingsPages(string contributionId) =>
        contributionId == "brimdeck.weather.settings"
            ? [new(contributionId, "天气设置", "Weather settings", "page", ["legacy:24"]) { ContentTitle = "天气", ContentTitleEn = "Weather" }]
            : [];
}
