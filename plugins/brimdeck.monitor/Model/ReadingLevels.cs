namespace BrimDeck.Core;

public static class CoreDescription
{
    public static string Describe(this CoreSample core)
    {
        string kind = core.Tier switch
        {
            CoreTier.Performance => Loc.T("性能核", "Performance core"),
            CoreTier.Efficiency => Loc.T("能效核", "Efficiency core"),
            _ => Loc.T("逻辑处理器", "Logical processor")
        };
        string thread = core.Thread is { } t ? Loc.T($" · 线程 {t}", $" · thread {t}") : "";
        string frequency = core.FrequencyMhz.TryGet(out var mhz) ? " · " + MonitorFormat.Gigahertz(mhz) + " GHz" : "";
        return $"{kind} {core.Number}{thread} · {MonitorFormat.Percent(core.Usage)}%{frequency}";
    }
}

// The level of each reading of the collapsed strip, by one rule per kind of reading: a share (CPU, GPU, each core column,
// memory in use) against ElevatedShare and CriticalShare, memory also by its commit charge (MemorySample.Level), and a rate
// against fixed rates. A rate has no share: Windows reports an adapter's link speed, but that is the nominal speed of the
// link (a Wi-Fi rate, or 1 Gb/s on a line that delivers far less), so a share of it would hardly ever rise.
public static class ReadingLevels
{
    public const double ElevatedShare = MemorySample.ElevatedUsed, CriticalShare = MemorySample.CriticalUsed;
    // Bytes per second in decimal units, as the rates are shown (MonitorFormat.Rate): 10 MB/s and 50 MB/s.
    public const double ElevatedRate = 10_000_000, CriticalRate = 50_000_000;

    public static MemoryLevel OfShare(double share) => share >= CriticalShare ? MemoryLevel.Critical : share >= ElevatedShare ? MemoryLevel.Elevated : MemoryLevel.Normal;
    public static MemoryLevel OfRate(double bytesPerSecond) =>
        bytesPerSecond >= CriticalRate ? MemoryLevel.Critical : bytesPerSecond >= ElevatedRate ? MemoryLevel.Elevated : MemoryLevel.Normal;

    // A reading's level as the strip shows it, Normal while it is unavailable. The core columns as a whole take the busiest
    // core's; the strip colors each column by its own core (OfShare).
    public static MemoryLevel Of(CompactMonitorItems item, MonitorSnapshot? snapshot) => item switch
    {
        CompactMonitorItems.Columns => snapshot?.Cpu.OrDefault is { Cores.Count: > 0 } cores ? OfShare(Busiest(cores.Cores)) : MemoryLevel.Normal,
        CompactMonitorItems.Cpu => snapshot?.Cpu.OrDefault is { } cpu ? OfShare(cpu.Usage) : MemoryLevel.Normal,
        CompactMonitorItems.Memory => snapshot?.Memory.OrDefault?.Level ?? MemoryLevel.Normal,
        CompactMonitorItems.Gpu => snapshot?.Gpu.OrDefault is { } gpu ? OfShare(gpu.Usage) : MemoryLevel.Normal,
        CompactMonitorItems.Download => snapshot?.Network.OrDefault is { } down ? OfRate(down.DownBytesPerSecond) : MemoryLevel.Normal,
        CompactMonitorItems.Upload => snapshot?.Network.OrDefault is { } up ? OfRate(up.UpBytesPerSecond) : MemoryLevel.Normal,
        CompactMonitorItems.Storage => snapshot is not null && Core.Storage.System(snapshot.Storage, Core.Storage.WindowsLetter) is { } drive ? OfShare(drive.UsedFraction) : MemoryLevel.Normal,
        _ => MemoryLevel.Normal
    };

    // The busiest core's share, by index: asked on every redraw of the collapsed readings, which allocate nothing for it.
    private static double Busiest(IReadOnlyList<CoreSample> cores)
    {
        // As Enumerable.Max: a share that is not a number is passed over.
        double most = double.NaN;
        for (int i = 0; i < cores.Count; i++) if (double.IsNaN(most) || cores[i].Usage > most) most = cores[i].Usage;
        return most;
    }
}
