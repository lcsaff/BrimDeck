namespace BrimDeck.Core;

public sealed class CompactMonitor : CompactReadingOptions
{
    private CompactMonitor() { }
    // Sets which readings show and which figures they carry as the preset has them: Full shows every reading with every figure,
    // Brief the three rings without figures; the order, the colors and the drive letters stay. Custom (no preset) changes nothing.
    public static void Apply(IEnumerable<CompactReading> readings, CompactMonitorMode preset)
    {
        if (preset == CompactMonitorMode.Custom) return;
        bool full = preset == CompactMonitorMode.Full;
        foreach (var reading in readings)
        {
            if ((reading.Item & Traffic) != 0) continue;
            bool ring = HasValueChoice(reading.Item);
            reading.Visible = full || ring;
            if (ring) reading.ShowValue = full;
            if (!full) continue;
            if (reading.Item == CompactMonitorItems.Storage) reading.ShowValue = true;
            if (CompactFigures.Has(reading.Item)) reading.Figures = FullFigures(reading.Item).ToList();
            if (reading.Item == CompactMonitorItems.Frames) reading.Figures = null;
        }
    }

    // The width of each reading: a ring with its figure (the ring and the room after it) or alone, the core columns, a rate, the
    // drives, power, the machine's battery, the frame rate, the traffic over a period. figure: the room after a ring, by ring (a ring
    // showing its temperature too takes more).
    public static Func<CompactMonitorItems, double> Widths(CompactMonitorItems values, double ring, Func<CompactMonitorItems, double> figure, double bareRing, double columns, double rate, double storage = 0, double power = 0, double charge = 0, double frames = 0, double traffic = 0) => item => item switch
    {
        CompactMonitorItems.Columns => columns,
        CompactMonitorItems.Cpu or CompactMonitorItems.Memory or CompactMonitorItems.Gpu => (values & item) != 0 ? ring + figure(item) : bareRing,
        CompactMonitorItems.Download or CompactMonitorItems.Upload => rate,
        CompactMonitorItems.Storage => storage,
        CompactMonitorItems.Power => power,
        CompactMonitorItems.Charge => charge,
        CompactMonitorItems.Frames => frames,
        CompactMonitorItems.DownloadTotal or CompactMonitorItems.UploadTotal => traffic,
        _ => 0
    };
    // Rings alone, as Brief showed them, sit closer together.
    public static bool RingsOnly(CompactMonitorItems shown, CompactMonitorItems values) => shown != CompactMonitorItems.None && (shown & ~Rings) == 0 && (shown & values) == 0;

    // The shown readings left to right in the order given, each with its left edge from the start of the strip. Each takes its
    // width and the gap after it in proportion to how present it is (1 when settled), so the row closes up smoothly as one
    // leaves; Total is the width they take together.
    public static (List<(CompactMonitorItems Item, double X, double Width, double Presence)> Items, double Total) Arrange(IEnumerable<CompactMonitorItems> order,
        CompactMonitorItems shown, Func<CompactMonitorItems, double> width, double gap, Func<CompactMonitorItems, double> presence)
    {
        var items = new List<(CompactMonitorItems, double, double, double)>();
        return (items, Arrange([.. order.Distinct()], shown, width, gap, presence, items));
    }

    // The same into a list the caller keeps (cleared first), returning Total: the strip arranges its readings on every redraw,
    // and allocates nothing for it. The order must name each item once.
    public static double Arrange(IReadOnlyList<CompactMonitorItems> order, CompactMonitorItems shown, Func<CompactMonitorItems, double> width, double gap,
        Func<CompactMonitorItems, double> presence, List<(CompactMonitorItems Item, double X, double Width, double Presence)> items)
    {
        items.Clear();
        double x = 0, last = 0;
        for (int i = 0; i < order.Count; i++)
        {
            var item = order[i];
            if ((shown & item) == 0 || !Order.Contains(item)) continue;
            double p = Math.Clamp(presence(item), 0, 1), w = Math.Max(0, width(item));
            if (p <= 0) continue;
            items.Add((item, x, w, p));
            x += (w + gap) * p; last = p;
        }
        return Math.Max(0, x - gap * last);
    }

    // The core columns at the strip's scale: each column's width, the gap between them and the width they take, which the strip
    // both measures and draws, so no column falls outside the room it was given. Few cores take 2 apart by 1 each; more share 56,
    // the gap narrowing to half a unit before a column gets narrower than 1; more than fit even then keep columns of 1 and widen
    // the reading, so every core shows.
    public static (double Column, double Gap, double Width) CoreColumns(int cores, double scale)
    {
        cores = Math.Max(1, cores);
        double gap = Math.Max(.5, scale), column = Math.Max(1.5, 2 * scale), room = Math.Round(ColumnsRoom * scale);
        if (cores * column + (cores - 1) * gap <= room) return (column, gap, cores * column + (cores - 1) * gap);
        if ((room - (cores - 1) * gap) / cores is var shared and >= 1) return (shared, gap, room);
        gap = .5;
        if ((room - (cores - 1) * gap) / cores is var narrow and >= 1) return (narrow, gap, room);
        return (1, gap, cores + (cores - 1) * gap);
    }

    // The room the core columns share at scale 1 (width) and their height.
    public const double ColumnsRoom = 56, ColumnsHeight = 14;

    // Whether the columns still fit the room at their narrowest (CoreColumns): beyond that they would widen the reading.
    public static bool CoreColumnsFit(int cores, double scale) => CoreColumns(cores, scale) is var (_, _, width) && width <= Math.Round(ColumnsRoom * scale) + 1e-9;

    // Whether the strip draws the cores as a dot matrix: always or never as chosen; with Auto, once the columns no longer fit.
    public static bool UsesMatrix(CoreDisplay display, int cores, double scale) => display == CoreDisplay.Matrix || display == CoreDisplay.Auto && !CoreColumnsFit(cores, scale);

    // The width the core readout takes: the columns', or the matrix's.
    public static double CoreWidth(CoreDisplay display, int cores, double scale, double dpi, int matrixColumns = 0)
        => UsesMatrix(display, cores, scale) ? CoreMatrix.Strip(cores, scale, dpi, matrixColumns).Width : CoreColumns(cores, scale).Width;

    // The width of the items side by side with this gap between them.
    public static double Width(CompactMonitorItems items, Func<CompactMonitorItems, double> width, double gap)
    {
        double total = 0; int count = 0;
        // By index: asked on every reading of a scrolling strip, and an interface's enumerator would be allocated each time.
        for (int i = 0; i < Order.Count; i++)
        {
            var item = Order[i];
            if ((items & item) == 0) continue;
            total += Math.Max(0, width(item)); count++;
        }
        return count == 0 ? 0 : total + (count - 1) * Math.Max(0, gap);
    }

    // The items that fit in the space, dropping whole readings in LeaveOrder; None when not even one fits.
    public static CompactMonitorItems Fit(CompactMonitorItems items, Func<CompactMonitorItems, double> width, double gap, double available)
    {
        if (!double.IsFinite(available) || available <= 0) return CompactMonitorItems.None;
        var shown = items & Every;
        foreach (var item in LeaveOrder)
        {
            if (Width(shown, width, gap) <= available + 1e-9) return shown;
            shown &= ~item;
        }
        return Width(shown, width, gap) <= available + 1e-9 ? shown : CompactMonitorItems.None;
    }

}

// The colors of the collapsed readings at each level (ReadingLevels), from the color scheme. The normal state has a color per
// channel (CompactMonitor.Roles: the core columns one for the fastest and one for the slowest kind of core); the warning and
// critical states the collapsed readings' warning and critical colors.
public sealed class StripColors(MonitorColors palette)
{
    public MonitorColors Palette { get; } = palette;

    public string Normal(CompactMonitorItems item, int channel = 0) => Palette[CompactMonitor.Role(item, channel)];
    public string At(CompactMonitorItems item, MemoryLevel level, int channel = 0) => Palette.Level(level, Normal(item, channel));
    public string Memory(MemoryLevel level) => At(CompactMonitorItems.Memory, level);

    // A core column's color: in the normal state the kinds of core run from the CPU color, for the fastest kind, to the
    // efficiency color in even steps; at the warning and critical levels the scheme's color for that level.
    public string Core(int group, int groups, MemoryLevel level = MemoryLevel.Normal) => Palette.Level(level, Palette.Core(group, groups));
}
