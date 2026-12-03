namespace BrimDeck.Core;

public abstract class CompactFigureOptions
{
    public const string Usage = "Usage", Temperature = "Temperature", Vram = "VRAM", Speed = "Speed";
    public static bool Has(CompactMonitorItems item) => item is CompactMonitorItems.Cpu or CompactMonitorItems.Gpu or CompactMonitorItems.Storage;

    public static IReadOnlyList<string> Of(CompactReading reading) => reading.Figures is { Count: > 0 } figures ? figures
        : reading.Item == CompactMonitorItems.Storage ? [Speed] : [Usage];
    public static bool Shows(CompactReading reading, string figure) => Of(reading).Contains(figure);

    // The figures a reading offers, in their order: the graphics adapter's memory sits between the share and the temperature.
    public static IReadOnlyList<string> Offered(CompactMonitorItems item) => item switch
    {
        CompactMonitorItems.Gpu => [Usage, Vram, Temperature],
        CompactMonitorItems.Storage => [Speed, Usage],
        _ => [Usage, Temperature]
    };

    public static int Values(IReadOnlyList<string> figures) => figures.Count + (figures.Contains(Speed) ? 1 : 0);

    // A choice in its order (the share, the memory, then the temperature), each once; an empty or unknown one, and a figure the reading
    // does not offer, is dropped, and no choice left is the default (null).
    public static List<string>? Normalize(CompactMonitorItems item, IEnumerable<string?>? figures)
    {
        if (!Has(item) || figures is null) return null;
        var kept = Offered(item).Where(figure => figures.Any(chosen => string.Equals(chosen?.Trim(), figure, StringComparison.OrdinalIgnoreCase))).ToList();
        return kept.Count > 0 ? kept : null;
    }
}

// Whether the collapsed frame rate shows the icon of the program it counts in place of the screen glyph (CompactReading.Figures of
// the frame rate: the icon, or an empty choice for the glyph). Without a choice, the icon. The desktop and a program without an
// icon show the glyph. Its name shows on the page only: a name of any length in the row would need a room of fixed width, and leave
// a gap after a short one.
public static class CompactFrames
{
    public const string Icon = "Icon";
    public static IReadOnlyList<string> Of(CompactReading reading) => reading.Figures ?? [Icon];
    public static bool Shows(CompactReading reading, string part) => Of(reading).Contains(part);

    // The icon or nothing; null stays the default, and an empty choice stays empty.
    public static List<string>? Normalize(IEnumerable<string?>? parts) =>
        parts is null ? null : [.. new[] { Icon }.Where(part => parts.Any(chosen => string.Equals(chosen?.Trim(), part, StringComparison.OrdinalIgnoreCase)))];
}

public abstract class CompactSourceOptions
{
    // A choice in letter order, each once; anything but a letter is dropped, and an empty choice is the default (null).
    public static List<string>? Normalize(CompactMonitorItems item, IEnumerable<string?>? sources)
    {
        if (item != CompactMonitorItems.Storage || sources is null) return null;
        var kept = sources.Select(source => source?.Trim().ToUpperInvariant())
            .Where(text => text is { Length: 2 } && text[0] is >= 'A' and <= 'Z' && text[1] == ':').OfType<string>().Distinct().OrderBy(Rank).ToList();
        return kept.Count > 0 ? kept : null;
    }
    public static int Rank(string letter) => letter[0];
}
