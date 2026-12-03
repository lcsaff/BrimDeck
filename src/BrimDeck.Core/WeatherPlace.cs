namespace BrimDeck.Core;

// What a place found by a search is. Abroad: a place outside China, whose kind is shown as its country.
public enum PlaceKind { City, County, Street, Town, Village, Abroad, Province }

// A place found by the city search, in the language its source gives: its full name ("东莞市", "余杭区", "五常街道", "London"), the
// levels above it (in China from the largest, "浙江省", "杭州市", "余杭区"; abroad the state or province), its country, what it
// is and where it lies. Code: China Weather's number of the place ("101210106", a town's "101210106015"); CountyCode: its county's
// (a town's first nine digits) and CountyName the county as China Weather writes it ("余杭"). A town found only by China Weather
// has no position until its county is looked up (PlaceFinder.ResolveAsync).
public sealed record Place(string Name, string[] Above, string Country, PlaceKind Kind, double? Latitude, double? Longitude,
    string Code = "", string CountyCode = "", string CountyName = "", string? CountryCode = null, string? TimeZone = null)
{
    public static bool ContainsChinese(string text) => text.Any(ch => ch is >= '㐀' and <= '鿿');
    public bool InChina => Country is "中国" or "China";

    // The levels above as one line, in the language of the names: in Chinese from the largest, "浙江省 · 杭州市 · 余杭区"; in
    // English from the smallest, with commas, "Hangzhou, Zhejiang".
    public string AboveLine => Above.Any(ContainsChinese) ? string.Join(City.Separator, Above) : string.Join(", ", Above.Reverse());


}

// What one search shows: the places that answer the words typed (the first chosen from the start), and under a line the level
// below the first (a city's districts and counties, a county's towns and streets).
public sealed record PlaceResults(List<Place> Places, List<Place> Below)
{
    public static readonly PlaceResults None = new([], []);
}

// The places found for some words, or that the search could not be made (a service refused, paused or did not answer).
public sealed record PlaceAnswer(PlaceResults Results, bool Unavailable)
{
    public static readonly PlaceAnswer Failed = new(PlaceResults.None, true);
}

public enum HeFengState { Untested, Connected, Failed, NotSent }

public sealed record HeFengCheck(HeFengState State, string Detail, TimeSpan Elapsed);
