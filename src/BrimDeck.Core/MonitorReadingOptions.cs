namespace BrimDeck.Core;

// The readings the expanded system monitor page can show, one table of them (ExpandedReading) in the order the page stacks them.
// Saved as numbers, so new members go at the end. Cpu and Gpu are the gauges with their columns (the one chosen in MonitorMain is
// shown large when both are shown, a lone one is shown large), Memory, Download and Upload the readings under them (the two rates share one
// block of one line, side by side or alone; with memory they are shown side by side, one to a line or as blocks as room allows), Frames, Storage and Power the lines under those (Power is the whole machine's
// power draw with the machine's own battery beside it), Processes the list of the busiest apps. The temperatures are not an
// item: they are a detail of Cpu, Gpu and Storage (DeckSettings.MonitorTemperatures).
public enum ExpandedItem { Cpu, Gpu, Memory, Download, Frames, Storage, Power, Processes, Upload }

// One item of the table as set in the settings: whether the page shows it. Its place in the table is its place on the page (a block
// at a time: ExpandedMonitor.Blocks).
public sealed class ExpandedReading
{
    public ExpandedItem Item { get; set; }
    public bool Visible { get; set; } = true;
    public ExpandedReading Copy() => (ExpandedReading)MemberwiseClone();
}

// In the optional card layout, a drive card is identified by its volume letter.
public sealed record ExpandedCard(ExpandedItem Item, string? Letter = null, bool Wide = false)
{
    // The memory bar length is independent of the card width and defaults to the existing full-width bar.
    public bool CompactMemoryBar { get; init; }
}

public abstract class MonitorCardOptions
{
    public static bool IsCard(ExpandedItem item) => item is ExpandedItem.Memory or ExpandedItem.Download or ExpandedItem.Upload or ExpandedItem.Storage;
    public static bool IsInline(ExpandedItem item) => item is ExpandedItem.Power or ExpandedItem.Frames;
    public static List<ExpandedCard> Normalize(IEnumerable<ExpandedCard?>? cards)
    {
        var seen = new HashSet<(ExpandedItem, string?)>();
        var result = new List<ExpandedCard>();
        foreach (var card in (cards ?? []).OfType<ExpandedCard>())
        {
            if (!IsCard(card.Item) && !IsInline(card.Item)) continue;
            var letter = card.Item == ExpandedItem.Storage ? card.Letter?.Trim().ToUpperInvariant() : null;
            if (card.Item == ExpandedItem.Storage && letter is not [>= 'A' and <= 'Z', ':']) continue;
            if (seen.Add((card.Item, letter)))
                result.Add(card with { Letter = letter, Wide = !IsInline(card.Item) && card.Wide,
                    CompactMemoryBar = card.Item == ExpandedItem.Memory && card.CompactMemoryBar });
        }
        return result;
    }
}

public abstract class MonitorReadingOptions
{
    // The default order, top to bottom: the page as it was before the table.
    public static readonly IReadOnlyList<ExpandedItem> Order =
        [ExpandedItem.Cpu, ExpandedItem.Gpu, ExpandedItem.Memory, ExpandedItem.Download, ExpandedItem.Upload, ExpandedItem.Frames, ExpandedItem.Storage, ExpandedItem.Power, ExpandedItem.Processes];

    // The table for settings saved before it: the four switches the page had (the process list, the drives, power with the battery,
    // the frame rate) say which of those show; CPU, GPU, memory and network always showed. In the default order.
    public static List<ExpandedReading> Defaults(bool processes = true, bool storage = true, bool power = true, bool frames = false)
        => [.. Order.Select(item => new ExpandedReading
        {
            Item = item,
            Visible = item switch { ExpandedItem.Processes => processes, ExpandedItem.Storage => storage, ExpandedItem.Power => power, ExpandedItem.Frames => frames, _ => true }
        })];

    // The parts the page keeps together, in the default order: the gauges (CPU and GPU share one band), memory with the network (one
    // band), then the frame rate, the drives, power and the process list, one each. The settings move a block whole, so the table's
    // order is always one the page can show.
    public static readonly IReadOnlyList<IReadOnlyList<ExpandedItem>> Blocks =
    [
        [ExpandedItem.Cpu, ExpandedItem.Gpu], [ExpandedItem.Memory, ExpandedItem.Download, ExpandedItem.Upload],
        [ExpandedItem.Frames], [ExpandedItem.Storage], [ExpandedItem.Power], [ExpandedItem.Processes]
    ];
    public static IReadOnlyList<ExpandedItem> BlockOf(ExpandedItem item) => Blocks.First(block => block.Contains(item));
    // The blocks of a normalized table, in its order.
    public static List<IReadOnlyList<ExpandedItem>> BlocksIn(IEnumerable<ExpandedReading> readings) => [.. readings.Select(reading => BlockOf(reading.Item)).Distinct()];

    // Every item once, block by block: unknown and repeated items are dropped, missing ones join at the end as the default table has
    // them, and each block's items stand together where the first of them was saved. Inside a block the order is the block's own,
    // but memory and the network (the two rates together) keep their saved order, and so do the download and the upload: the page
    // shows those either way round. Unlike the collapsed row there is no reading that must stay: a table with nothing shown is kept
    // as it is (the page then says there is nothing to show).
    public static List<ExpandedReading> Normalize(IEnumerable<ExpandedReading?>? readings)
    {
        var list = (readings ?? []).OfType<ExpandedReading>().Where(reading => Enum.IsDefined(reading.Item)).DistinctBy(reading => reading.Item)
            .Select(reading => new ExpandedReading { Item = reading.Item, Visible = reading.Visible }).ToList();
        // Upload came after the table was made (the network was one item, Download's number): a table without it shows it as Download
        // is, so the network shows as it did.
        if (list.All(reading => reading.Item != ExpandedItem.Upload) && list.Find(reading => reading.Item == ExpandedItem.Download) is { } download)
            list.Add(new ExpandedReading { Item = ExpandedItem.Upload, Visible = download.Visible });
        list.AddRange(Defaults().Where(item => list.All(reading => reading.Item != item.Item)));
        var at = list.Select((reading, index) => (reading.Item, index)).ToDictionary(entry => entry.Item, entry => entry.index);
        var byItem = list.ToDictionary(reading => reading.Item);
        IEnumerable<ExpandedItem> Inside(IReadOnlyList<ExpandedItem> block)
        {
            if (block[0] != ExpandedItem.Memory) return block;
            ExpandedItem[] network = at[ExpandedItem.Download] < at[ExpandedItem.Upload] ? [ExpandedItem.Download, ExpandedItem.Upload] : [ExpandedItem.Upload, ExpandedItem.Download];
            return at[ExpandedItem.Memory] < at[network[0]] ? [ExpandedItem.Memory, .. network] : [.. network, ExpandedItem.Memory];
        }
        return [.. Blocks.OrderBy(block => block.Min(item => at[item])).SelectMany(block => Inside(block).Select(item => byItem[item]))];
    }
    public static List<ExpandedItem> Shown(IEnumerable<ExpandedReading> readings) => [.. readings.Where(reading => reading.Visible).Select(reading => reading.Item).Distinct()];

    // The four switches older versions read, as the table has them: (processes, storage, power, frames).
    public static (bool Processes, bool Storage, bool Power, bool Frames) Switches(IEnumerable<ExpandedReading> readings)
    {
        var shown = Shown(readings);
        return (shown.Contains(ExpandedItem.Processes), shown.Contains(ExpandedItem.Storage), shown.Contains(ExpandedItem.Power), shown.Contains(ExpandedItem.Frames));
    }
}
