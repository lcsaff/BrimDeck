using System.Globalization;
using System.Text;

namespace BrimDeck.Core;

// The processor's own temperature and power as the sensor service reads them (BrimDeck.Sensors, through the PawnIO driver), and
// the reply it gives BrimDeck. This file is compiled into the service as well, so it uses nothing but the base library.

public enum SensorStatus { Ok, NoDriver, NoModule, Unsupported, Failed }

// One reply: Version is the service's protocol, so BrimDeck can tell an older service to update. Cores holds each core's
// temperature (Intel) or each CCD's (AMD, CoresAreCcds); a figure the processor does not give is null. Watts: the package, its
// cores, its graphics, the memory behind it and the whole platform (Intel's PSYS), as RAPL or AMD's energy counters give them.
public sealed record SensorReport(SensorStatus Status)
{
    public const int CurrentVersion = 1;
    public int Version { get; init; } = CurrentVersion;
    public string Processor { get; init; } = "";
    public double? Package { get; init; }
    public IReadOnlyList<double> Cores { get; init; } = [];
    public bool CoresAreCcds { get; init; }
    public double? PackageWatts { get; init; }
    public double? CoresWatts { get; init; }
    public double? GraphicsWatts { get; init; }
    public double? MemoryWatts { get; init; }
    public double? PlatformWatts { get; init; }

    // "key=value" lines, invariant numbers; unknown keys are skipped when read, so either side may add some.
    public string Format()
    {
        var text = new StringBuilder();
        void Line(string key, string? value) { if (value is not null) text.Append(key).Append('=').Append(value).Append('\n'); }
        static string? Number(double? value) => value is { } number && double.IsFinite(number) ? number.ToString("0.###", CultureInfo.InvariantCulture) : null;
        Line("version", Version.ToString(CultureInfo.InvariantCulture));
        Line("status", Status.ToString());
        Line("processor", Processor.Replace('\n', ' '));
        Line("package", Number(Package));
        if (Cores.Count > 0) Line(CoresAreCcds ? "ccds" : "cores", string.Join(",", Cores.Select(core => Number(core))));
        Line("packageWatts", Number(PackageWatts));
        Line("coresWatts", Number(CoresWatts));
        Line("graphicsWatts", Number(GraphicsWatts));
        Line("memoryWatts", Number(MemoryWatts));
        Line("platformWatts", Number(PlatformWatts));
        return text.ToString();
    }

    public static SensorReport? Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n'))
            if (line.IndexOf('=') is var at and > 0) values[line[..at].Trim()] = line[(at + 1)..].Trim();
        if (!values.TryGetValue("status", out var statusText) || !Enum.TryParse<SensorStatus>(statusText, out var status)
            || !values.TryGetValue("version", out var versionText) || !int.TryParse(versionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int version)) return null;
        double? Number(string key) => values.TryGetValue(key, out var value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && double.IsFinite(number) ? number : null;
        bool ccds = values.ContainsKey("ccds");
        var cores = values.TryGetValue(ccds ? "ccds" : "cores", out var list) && list.Length > 0
            ? list.Split(',').Select(item => double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, out double celsius) ? celsius : double.NaN).Where(double.IsFinite).ToList()
            : [];
        return new SensorReport(status)
        {
            Version = version, Processor = values.GetValueOrDefault("processor") ?? "", Package = Number("package"), Cores = cores, CoresAreCcds = ccds,
            PackageWatts = Number("packageWatts"), CoresWatts = Number("coresWatts"), GraphicsWatts = Number("graphicsWatts"),
            MemoryWatts = Number("memoryWatts"), PlatformWatts = Number("platformWatts")
        };
    }
}

// How the processors' registers turn into degrees and joules: Intel's from its Software Developer's Manual (volume 4), AMD's
// Zen ones as Linux's k10temp and the AMD processor programming references give them.
