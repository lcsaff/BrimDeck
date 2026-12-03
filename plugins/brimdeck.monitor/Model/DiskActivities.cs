using System.Globalization;

namespace BrimDeck.Core;

// The drives' activity from Windows' PhysicalDisk counters, whose instances are named by the drive's number and its letters
// ("0 C: D:", "1", "_Total"). The idle time is a percentage that a drive with several queues (NVMe) can report above 100; it is
// taken as 100, so such a drive reads as idle rather than below nothing.
public static class DiskActivities
{
    public const string IdlePath = @"\PhysicalDisk(*)\% Idle Time", ReadPath = @"\PhysicalDisk(*)\Disk Read Bytes/sec", WritePath = @"\PhysicalDisk(*)\Disk Write Bytes/sec";

    // The drive's number at the start of an instance's name; null for the total and for a name without one.
    public static int? Number(string instance)
    {
        int end = 0;
        while (end < instance.Length && char.IsAsciiDigit(instance[end])) end++;
        return end > 0 && (end == instance.Length || instance[end] == ' ') && int.TryParse(instance.AsSpan(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
    }

    // Each drive with an idle time in this reading, by number; a rate missing for it is none. Empty before the counters' second
    // collection (a rate needs two).
    public static Dictionary<int, DiskActivity> FromCounters(IReadOnlyList<(string Instance, double Value)> idle,
        IReadOnlyList<(string Instance, double Value)> read, IReadOnlyList<(string Instance, double Value)> write)
    {
        static Dictionary<int, double> ByNumber(IReadOnlyList<(string Instance, double Value)> values)
        {
            var found = new Dictionary<int, double>();
            foreach (var (instance, value) in values)
                if (Number(instance) is { } number && double.IsFinite(value)) found[number] = value;
            return found;
        }
        var reads = ByNumber(read); var writes = ByNumber(write);
        var activity = new Dictionary<int, DiskActivity>();
        foreach (var (number, idlePercent) in ByNumber(idle))
            activity[number] = new DiskActivity(1 - Math.Clamp(idlePercent / 100, 0, 1),
                Math.Max(0, reads.GetValueOrDefault(number)), Math.Max(0, writes.GetValueOrDefault(number)));
        return activity;
    }

    // The drives with their activity from this reading; a drive without one (no number, or none read) has none.
    public static IReadOnlyList<StorageDrive> With(IReadOnlyList<StorageDrive> drives, IReadOnlyDictionary<int, DiskActivity>? activity)
    {
        if (drives.Count == 0) return drives;
        var with = new List<StorageDrive>(drives.Count);
        foreach (var drive in drives)
        {
            var read = activity is not null && drive.Number >= 0 && activity.TryGetValue(drive.Number, out var found) ? found : null;
            with.Add(read == drive.Activity ? drive : drive with { Activity = read });
        }
        return with;
    }

    // Several drives as one: the busiest one's share, their rates summed; none while none of them has a reading.
    public static DiskActivity? Combined(IEnumerable<StorageDrive> drives)
    {
        DiskActivity? sum = null;
        foreach (var activity in drives.Select(drive => drive.Activity).OfType<DiskActivity>())
            sum = sum is null ? activity : new DiskActivity(Math.Max(sum.Busy, activity.Busy), sum.ReadBytesPerSecond + activity.ReadBytesPerSecond, sum.WriteBytesPerSecond + activity.WriteBytesPerSecond);
        return sum;
    }
}
