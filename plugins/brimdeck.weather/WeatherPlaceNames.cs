using BrimDeck.Core;

namespace BrimDeck.Weather;

internal static class WeatherPlaceNames
{
    public static (string Name, string Parent) From(string full)
    {
        var levels = BrimDeck.Core.City.SplitLevels(full);
        if (levels.Length == 0) return ("", "");
        string name = levels[0];
        foreach (var level in levels.Skip(1).Take(Math.Max(0, levels.Length - 2)))
            if (!level.StartsWith(name, StringComparison.OrdinalIgnoreCase) && level != name) return (name, level);
        return (name, "");
    }
}
