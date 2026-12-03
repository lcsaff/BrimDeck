namespace BrimDeck.Core;

public static class GpuEngines
{
    // The engines worth a column of their own, in the order Task Manager lists them; other kinds follow by name.
    private static readonly string[] Known = ["3D", "Compute", "Copy", "VideoDecode", "VideoEncode", "VideoProcessing"];
    // "Compute_0" and "Compute_1" are one kind; the suffix numbers engines of a kind.
    public static string Kind(string engineType)
    {
        int cut = engineType.LastIndexOf('_');
        return cut > 0 && int.TryParse(engineType.AsSpan(cut + 1), out _) ? engineType[..cut] : engineType;
    }
    public static IReadOnlyList<GpuEngine> Order(IEnumerable<GpuEngine> engines) => engines
        .GroupBy(engine => Kind(engine.Kind), StringComparer.OrdinalIgnoreCase).Select(group => new GpuEngine(group.Key, Math.Clamp(group.Max(e => e.Usage), 0, 1)))
        .OrderBy(engine => Array.FindIndex(Known, known => known.Equals(engine.Kind, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : Known.Length)
        .ThenBy(engine => engine.Kind, StringComparer.OrdinalIgnoreCase).ToList();
    public static string Label(string kind) => kind switch
    {
        "3D" => "3D", "Compute" => Loc.T("计算", "Compute"), "Copy" => Loc.T("复制", "Copy"), "VideoDecode" => Loc.T("视频解码", "Video decode"),
        "VideoEncode" => Loc.T("视频编码", "Video encode"), "VideoProcessing" => Loc.T("视频处理", "Video processing"), _ => kind
    };
    // Two or three letters under a narrow column.
    public static string Short(string kind) => kind switch
    { "3D" => "3D", "Compute" => "CMP", "Copy" => "CPY", "VideoDecode" => "DEC", "VideoEncode" => "ENC", "VideoProcessing" => "VP", _ => kind.Length <= 3 ? kind : kind[..3].ToUpperInvariant() };
}

// Deltas between two cumulative counters. Each returns null when no time passed or a counter went backwards, as after
// sleep or when an interface went away, so a reading is skipped rather than shown wrong.
public static class MonitorMetrics
{
    public const int HistoryLength = MonitorSnapshot.HistoryLength;
    // Busy share of a processor between two readings of its idle, kernel and user times. Windows counts idle time inside
    // kernel time.
    public static double? Usage((long Idle, long Kernel, long User) previous, (long Idle, long Kernel, long User) current)
    {
        long idle = current.Idle - previous.Idle, total = current.Kernel - previous.Kernel + current.User - previous.User;
        if (idle < 0 || total <= 0 || idle > total * 1.05) return null;
        return Math.Clamp(1 - (double)idle / total, 0, 1);
    }
    // Bytes per second between two cumulative counters.
    public static double? Rate(ulong previous, ulong current, double seconds)
        => seconds > 0 && current >= previous ? (current - previous) / seconds : null;
    // Percent of one core used between two readings of a process's processor time, in 100 ns units.
    public static double? CpuPercent(long previous, long current, double seconds)
        => seconds > 0 && current >= previous ? (current - previous) / (seconds * 10_000_000) * 100 : null;
}

// Each logical processor's busy time by its group and number, as the counter last gave it. The counter now and then leaves a
// processor out of a reading (an entry it marks invalid); that processor keeps its last figure, so the processors keep their
// number and order and no core column drops out for a second. A reading with none at all is given back empty.
public sealed class ProcessorShares
{
    private readonly Dictionary<(int Group, int Number), double> _last = [];

    public IReadOnlyDictionary<(int Group, int Number), double> Fill(IReadOnlyDictionary<(int Group, int Number), double> read)
    {
        if (read.Count == 0) return read;
        foreach (var (key, value) in read) _last[key] = value;
        return _last;
    }
}
