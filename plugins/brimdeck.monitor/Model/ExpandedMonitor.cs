namespace BrimDeck.Core;

public sealed class ExpandedCards : MonitorCardOptions
{
    private ExpandedCards() { }
    public const double VerticalPadding = 4, RowGap = 4;
    public static double LineHeight(double body) => Math.Ceiling(body * FontMetrics.DefaultLineFactor);
    public static double MemoryHeight(double body) => LineHeight(body) + 19;

    public static ExpandedItem PageSection(ExpandedItem item, bool inlinePower, bool inlineFrames)
        => IsCard(item) || item == ExpandedItem.Power && inlinePower || item == ExpandedItem.Frames && inlineFrames
            ? ExpandedItem.Memory : item == ExpandedItem.Gpu ? ExpandedItem.Cpu : item;

    public static List<ExpandedReading> ArrangePageSections(IEnumerable<ExpandedReading> readings, IEnumerable<ExpandedItem> order,
        bool inlinePower, bool inlineFrames)
    {
        var groups = ExpandedMonitor.Normalize(readings).GroupBy(reading => PageSection(reading.Item, inlinePower, inlineFrames)).ToList();
        var bySection = groups.ToDictionary(group => group.Key);
        var requested = order.Where(bySection.ContainsKey).Distinct().ToArray();
        var moved = requested.ToHashSet();
        var next = new Queue<ExpandedItem>(requested);
        return [.. groups.SelectMany(group => moved.Contains(group.Key) ? bySection[next.Dequeue()] : group)];
    }

    // Saved positions survive a drive disconnecting or a reading being hidden. Newly available cards join in reading order.
    public static List<ExpandedCard> Resolve(IEnumerable<ExpandedCard?>? cards, IEnumerable<ExpandedItem> items, IEnumerable<string> letters)
    {
        var defaults = items.Where(IsCard).SelectMany(item => item == ExpandedItem.Storage
            ? letters.Order(StringComparer.OrdinalIgnoreCase).Select(letter => new ExpandedCard(item, letter))
            : [new ExpandedCard(item)]);
        return Normalize((cards ?? []).Concat(defaults));
    }

    // Allow two usable columns after spacing and a scrollbar. The minimum-width panel stays in one column.
    public static bool TwoColumns(double width, double scale) => width >= 430 * scale;

    // Pair consecutive half-width cards. Fill an unpaired row without moving a reading across an explicit row break.
    public static IReadOnlyList<(int Row, int Column, int Span)> Place(IReadOnlyList<ExpandedCard> cards, bool twoColumns)
    {
        var slots = new List<(int, int, int)>(cards.Count);
        static bool Half(ExpandedCard card) => !card.Wide && !IsInline(card.Item);
        for (int i = 0, row = 0; i < cards.Count; i++, row++)
        {
            if (twoColumns && Half(cards[i]) && i + 1 < cards.Count && Half(cards[i + 1]))
            {
                slots.Add((row, 0, 1));
                slots.Add((row, 1, 1));
                i++;
            }
            else slots.Add((row, 0, 2));
        }
        return slots;
    }

    internal static (double Total, double Tallest) MeasureRows(ExpandedCardContent content, bool twoColumns, double body)
    {
        double line = LineHeight(body), spacing = 2 * VerticalPadding + RowGap;
        // Leave one DIP per row for WPF layout rounding at fractional display scales.
        double single = line + spacing + 1, memoryExtra = MemoryHeight(body) - line;
        var slots = Place(content.Cards, twoColumns);
        int rows = slots.Count == 0 ? 0 : slots[^1].Row + 1;
        int memoryRows = 0, lastMemoryRow = -1;
        for (int i = 0; i < slots.Count; i++)
        {
            int row = slots[i].Row;
            if (content.Cards[i].Item != ExpandedItem.Memory || row == lastMemoryRow) continue;
            memoryRows++;
            lastMemoryRow = row;
        }
        return ((rows + (content.AwaitingDrives ? 1 : 0)) * single + memoryRows * memoryExtra,
            single + (memoryRows > 0 ? memoryExtra : 0));
    }
}

// What the sampler must read for the page as laid out; nothing else is read for it.
[Flags]
public enum ExpandedDemand
{
    None = 0, Cpu = 1, Gpu = 2, Memory = 4, Network = 8, Frames = 16, Storage = 32, Power = 64, Processes = 128,
    // The processor's, the graphics adapter's and the drives' temperatures; only asked for with a reading that carries one.
    Temperatures = 256, DiskActivity = 512
}

public sealed class ExpandedMonitor : MonitorReadingOptions
{
    private ExpandedMonitor() { }
    // The table in the default order (blocks, memory above the network, the download before the upload), each item still shown or
    // hidden as it was: the hidden ones go back to their places as well, for when they are shown again.
    public static List<ExpandedReading> InDefaultOrder(IEnumerable<ExpandedReading?>? readings)
    {
        var list = Normalize(readings);
        return [.. Order.Select(item => list.First(reading => reading.Item == item))];
    }

    // Whether the page is in the default order. The process list's place in the table is left out: the page's size places the list.
    public static bool IsDefaultOrder(IEnumerable<ExpandedReading?>? readings)
        => Normalize(readings).Select(reading => reading.Item).Where(item => item != ExpandedItem.Processes).SequenceEqual(Order.Where(item => item != ExpandedItem.Processes));

    // Memory and the network change places (item Memory), or the download and the upload do (Download or Upload), in their block.
    public static List<ExpandedReading> Swap(IEnumerable<ExpandedReading?>? readings, ExpandedItem item)
    {
        var list = Normalize(readings);
        int start = list.FindIndex(reading => BlockOf(reading.Item)[0] == ExpandedItem.Memory);
        var part = list.GetRange(start, 3);
        var memory = part.First(reading => reading.Item == ExpandedItem.Memory);
        var network = part.Where(reading => reading.Item != ExpandedItem.Memory).ToList();
        List<ExpandedReading> next;
        if (item == ExpandedItem.Memory) next = part[0] == memory ? [.. network, memory] : [memory, .. network];
        else { network.Reverse(); next = part[0] == memory ? [memory, .. network] : [.. network, memory]; }
        list.RemoveRange(start, 3); list.InsertRange(start, next);
        return list;
    }

    // The table with the given blocks (each named by any of its items) in the given order, in the places those blocks held; the other
    // blocks keep theirs. What the settings' sketch of the page saves after a block is dragged.
    public static List<ExpandedReading> Arrange(IEnumerable<ExpandedReading?>? readings, IEnumerable<ExpandedItem> blocks)
    {
        var list = Normalize(readings);
        var moved = blocks.Select(BlockOf).Distinct().ToList();
        var next = new Queue<IReadOnlyList<ExpandedItem>>(moved);
        // Each block's items as the table has them (memory and the network, the two rates, either way round).
        return [.. BlocksIn(list).Select(block => moved.Contains(block) ? next.Dequeue() : block).SelectMany(block => list.Where(reading => BlockOf(reading.Item) == block))];
    }

    // What to read for a selection, before the page is laid out (an upper bound: ExpandedPlan.Demand is what the layout kept).
    public static ExpandedDemand Demand(IEnumerable<ExpandedItem> shown, bool temperatures)
    {
        var demand = ExpandedDemand.None;
        foreach (var item in shown.Distinct())
            demand |= item switch
            {
                ExpandedItem.Cpu => ExpandedDemand.Cpu, ExpandedItem.Gpu => ExpandedDemand.Gpu, ExpandedItem.Memory => ExpandedDemand.Memory,
                ExpandedItem.Download or ExpandedItem.Upload => ExpandedDemand.Network, ExpandedItem.Frames => ExpandedDemand.Frames,
                ExpandedItem.Storage => ExpandedDemand.Storage,
                ExpandedItem.Power => ExpandedDemand.Power, ExpandedItem.Processes => ExpandedDemand.Processes, _ => ExpandedDemand.None
            };
        return temperatures && (demand & (ExpandedDemand.Cpu | ExpandedDemand.Gpu | ExpandedDemand.Storage)) != 0 ? demand | ExpandedDemand.Temperatures : demand;
    }
}
