namespace BrimDeck.Core;

// 天气缓存键：快照、逐时历史与来源聚合共用同一套键，避免三处各写一遍导致键漂移。
public static class WeatherKeys
{
    public static string CacheKey(City city, string sourceId) => city.StorageKey() + "|" + sourceId;
}

public static class WeatherPlaces
{
    // The saved city: the name and the levels above it from the smallest, then the country ("五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国").
    // In China its number goes with it (a town's county's: the forecasts are the county's).
    public static City ToCity(this Place place)
    {
        string name = City.Compose([place.Name, .. place.Above.Reverse(), place.Country]);
        if (!place.InChina) return new City(name, place.Latitude ?? 0, place.Longitude ?? 0) { CountryCode = place.CountryCode, TimeZoneId = place.TimeZone };
        string region = place.Above.FirstOrDefault() ?? "";
        var (code, zone) = region.StartsWith("香港", StringComparison.Ordinal) ? ("HK", "Asia/Hong_Kong")
            : region.StartsWith("澳门", StringComparison.Ordinal) ? ("MO", "Asia/Macau")
            : region.StartsWith("台湾", StringComparison.Ordinal) ? ("TW", "Asia/Taipei") : ("CN", (string?)null);
        return new City(name, place.Latitude ?? 0, place.Longitude ?? 0, place.Code.Length == 9 ? place.Code : place.CountyCode) { CountryCode = code, TimeZoneId = zone };
    }
}
