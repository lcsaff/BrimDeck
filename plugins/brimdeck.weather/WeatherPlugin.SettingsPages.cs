using BrimDeck.DesktopContracts;
namespace BrimDeck.Weather;
public sealed partial class WeatherPlugin : IDesktopSettingsPages, IDesktopSettingsSearch
{
    public IReadOnlyList<DesktopSettingsPage> SettingsPages(string contributionId) =>
        contributionId == "brimdeck.weather.settings"
            ? [new(contributionId, "天气设置", "Weather settings", "page", ["legacy:24"]) { ContentTitle = "天气", ContentTitleEn = "Weather" }]
            : [];

    public IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId) =>
        contributionId == "brimdeck.weather.settings" ?
            [new(contributionId, "添加城市", "Add city", "weather.addCity", "位置 天气 城市 location weather cities")] : [];
}
