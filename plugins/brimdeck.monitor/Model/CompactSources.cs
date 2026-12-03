namespace BrimDeck.Core;

// The sensors behind the collapsed row's temperatures and drives, as the sampler knows them: the processor's thermal zones, the
// graphics adapters, the drives listed, and the drives' temperatures.
public readonly record struct SensorStates(SensorState Cpu, SensorState Gpu, SensorState Storage, SensorState DiskTemperatures)
{
    // Whether the machine gives a power reading (PowerResolver), and whether it has a battery of its own (BatteryModel).
    public SensorState Power { get; init; }
    public SensorState Charge { get; init; }
    // Whether frame rates can be read (FrameRates): by event tracing, or else by capturing the screen.
    public SensorState Frames { get; init; }
    public SensorState DiskActivity { get; init; }
    public static SensorStates Unknown => default;
}

// What CPU, GPU and the drives show after their glyph in the collapsed row (CompactReading.Figures): the share in use, the
// temperature, or both, the share above the temperature in two smaller lines or, when chosen (CompactReading.FiguresInLine),
// side by side in the row's type. The graphics adapter also offers the share of its dedicated memory in use (Vram), between the
// two; three figures always sit side by side, as three lines would not fit the row. A temperature or a memory share the machine
// cannot read is left out, so a reading set to show only that shows its glyph alone.
public sealed class CompactFigures : CompactFigureOptions
{
    private CompactFigures() { }
    // The share of the graphics adapter's dedicated memory in use in this snapshot and its level; null while it has no reading (an
    // adapter without a memory of its own, a driver that reports none, one asleep).
    public static (double Share, MemoryLevel Level)? Memory(CompactMonitorItems item, MonitorSnapshot? snapshot) =>
        item == CompactMonitorItems.Gpu && snapshot?.Gpu.OrDefault is { NoReadings: false } gpu && gpu.DedicatedFraction is { } share ? (share, ReadingLevels.OfShare(share)) : null;

    // Whether the graphics adapter is known to have no memory share to show: it has no dedicated memory size (an adapter without
    // memory of its own, one Windows gives no size for). The size stays while the adapter sleeps, so a share missing for a moment
    // is not this; the temperature sensor plays no part.
    public static bool MemoryMissing(MonitorSnapshot? snapshot) => snapshot?.Gpu.OrDefault is { DedicatedTotal: null or 0 };

    // A ring's temperature in this snapshot and its level; null while it has none.
    public static (double Celsius, MemoryLevel Level)? Heat(CompactMonitorItems item, MonitorSnapshot? snapshot) => item switch
    {
        CompactMonitorItems.Cpu when snapshot?.Cpu.OrDefault?.Temperature is { } cpu => (cpu, Temperatures.OfCpu(cpu)),
        CompactMonitorItems.Gpu when snapshot?.Gpu.OrDefault?.Temperature is { } gpu => (gpu, Temperatures.OfGpu(gpu)),
        _ => null
    };
}

// The traffic over the period chosen (TrafficPeriods) the collapsed row's DownloadTotal and UploadTotal show, from Windows' record.
public static class CompactTraffic
{
    // The traffic in this snapshot; null while the network has no reading, or Windows' record has not been read for the period yet.
    public static double? Of(CompactMonitorItems item, MonitorSnapshot? snapshot) => item switch
    {
        CompactMonitorItems.DownloadTotal => snapshot?.Network.OrDefault?.DownTotalBytes,
        CompactMonitorItems.UploadTotal => snapshot?.Network.OrDefault?.UpTotalBytes,
        _ => null
    };
}

// The drive letters the collapsed row's drive reading shows (CompactReading.Sources): each lettered volume's space in use and,
// when chosen, the temperature of the solid-state drive holding it. Several letters show side by side after one glyph, each
// after its letter: "C 45% D 60%".
public sealed class CompactSources : CompactSourceOptions
{
    private CompactSources() { }
    // Without a choice, the volume holding Windows.
    public static IReadOnlyList<string> Default => [Storage.WindowsLetter?.ToUpperInvariant() ?? "C:"];
    public static IReadOnlyList<string> Of(CompactReading reading) => reading.Sources is { Count: > 0 } sources ? sources : Default;

    // The letter before a volume's figures when the reading shows more than one: "D".
    public static string Tag(string letter) => letter[..1];

    // A volume's share in use (or free, DeckSettings.MonitorShowFree) and its level, which follows the share in use either way, and
    // the temperature of the drive holding it and its level; null while there is none.
    public static (double Share, MemoryLevel Level)? Share(string letter, MonitorSnapshot? snapshot, bool free = false) =>
        snapshot is not null && Storage.Find(snapshot.Storage, letter) is { } found
            ? (free ? found.Volume.FreeFraction : found.Volume.UsedFraction, ReadingLevels.OfShare(found.Volume.UsedFraction)) : null;
    public static (double Celsius, MemoryLevel Level)? Heat(string letter, MonitorSnapshot? snapshot) =>
        snapshot is not null && Storage.Find(snapshot.Storage, letter)?.Drive.Temperature is { } disk ? (disk.Celsius, Temperatures.OfDisk(disk)) : null;

    // What a letter's box traces (DriveGauge) and its level: the volume's space, or its drive's busy share; null while there is none.
    public static (double Share, MemoryLevel Level)? Gauge(string letter, MonitorSnapshot? snapshot, DriveGauge gauge, bool free = false) =>
        gauge == DriveGauge.Activity
            ? Activity(letter, snapshot) is { } activity ? (activity.Busy, ReadingLevels.OfShare(activity.Busy)) : null
            : Share(letter, snapshot, free);

    // Whether a letter is known to have nothing to show: no drive is listed at all, or, once the drives are read, none holds it (a
    // drive taken out). Its temperature also when the drive holding it is not solid-state, or once no drive gives one.
    public static bool Missing(string letter, MonitorSnapshot? snapshot, SensorStates states)
    {
        if (states.Storage == SensorState.None) return true;
        return states.Storage == SensorState.Found && snapshot is { Storage.Count: > 0 } && Storage.Find(snapshot.Storage, letter) is null;
    }
    public static bool HeatMissing(string letter, MonitorSnapshot? snapshot, SensorStates states)
    {
        if (Missing(letter, snapshot, states) || states.DiskTemperatures == SensorState.None) return true;
        return states.Storage == SensorState.Found && snapshot is { Storage.Count: > 0 } && Storage.Find(snapshot.Storage, letter) is { Drive.SolidState: false };
    }
    // Whether a letter's box is known to have nothing to trace: the letter is missing, or, for the busy share, the counters are, or
    // its volume has no drive of its own (it spans drives).
    public static bool GaugeMissing(string letter, MonitorSnapshot? snapshot, SensorStates states, DriveGauge gauge)
    {
        if (Missing(letter, snapshot, states)) return true;
        if (gauge == DriveGauge.Space) return false;
        return states.DiskActivity == SensorState.None || snapshot is { Storage.Count: > 0 } && Storage.Find(snapshot.Storage, letter) is { Drive.Number: < 0 };
    }

    // The physical drive holding a letter's volume, by number; null while it is not known, and for a volume spanning drives.
    public static int? DriveOf(string letter, MonitorSnapshot? snapshot) =>
        snapshot is not null && Storage.Find(snapshot.Storage, letter) is { } found && found.Drive.Number >= 0 ? found.Drive.Number : null;

    // The activity of the physical drive holding a letter's volume (its rates and busy share); null while there is none.
    public static DiskActivity? Activity(string letter, MonitorSnapshot? snapshot) =>
        snapshot is not null ? Storage.Find(snapshot.Storage, letter)?.Drive.Activity : null;

    // Whether a letter is known to have no rates of its own to show: the counters are missing, its volume has no drive of its own
    // (it spans drives), or a letter before it among those chosen (letters) lies on the same drive, which shows the drive's rates
    // once, for all its letters.
    public static bool ActivityMissing(string letter, IReadOnlyList<string> letters, MonitorSnapshot? snapshot, SensorStates states)
    {
        if (Missing(letter, snapshot, states) || states.DiskActivity == SensorState.None) return true;
        if (snapshot is not { Storage.Count: > 0 } || Storage.Find(snapshot.Storage, letter) is not { } found) return false;
        if (found.Drive.Number < 0) return true;
        foreach (var earlier in letters)
        {
            if (string.Equals(earlier, letter, StringComparison.OrdinalIgnoreCase)) break;
            if (Storage.Find(snapshot.Storage, earlier)?.Drive.Number == found.Drive.Number) return true;
        }
        return false;
    }
}
