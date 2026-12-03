using System.Globalization;

namespace BrimDeck.Core;

// What Windows says of a physical drive: its model, its bus (STORAGE_BUS_TYPE) and whether its media is removable.
public sealed record StorageDisk(string Model, int Bus, bool Removable);

// One entry of the page's storage block: a volume with its drive's temperature, or (Others) the volumes that did not fit,
// together. Drives: the physical drives its volumes lie on.
public sealed record StorageRow(string Label, ulong Total, ulong Used, double? Celsius, MemoryLevel Level, IReadOnlyList<StorageDrive> Drives, bool Others)
{
    public DiskActivity? Activity { get; init; }
    public double UsedFraction => Total > 0 ? Math.Clamp((double)Used / Total, 0, 1) : 0;
    public ulong Free => Total - Math.Min(Used, Total);
    // The space shown and its share: in use, or free (DeckSettings.MonitorShowFree).
    public ulong Shown(bool free) => free ? Free : Used;
    public double ShownFraction(bool free) => Total > 0 ? free ? 1 - UsedFraction : UsedFraction : 0;
}

// The drives the system monitor shows: fixed volumes with a letter on internal drives, grouped by physical drive. Removable media
// (a Ventoy stick, an SD card), USB drives, virtual adapters' disks, network and optical drives are left out, and so
// are volumes too small to matter (a system reserved or recovery partition that has a letter).
public static class Storage
{
    // STORAGE_BUS_TYPE values that are not internal drives.
    public const int BusUsb = 7, BusSd = 12, BusMmc = 13, BusVirtual = 14, BusFileBackedVirtual = 15;
    // A drive behind a RAID controller (Intel Rapid Storage Technology, a vendor's RAID mode).
    public const int BusRaid = 8;
    public const ulong SmallestVolume = 1UL << 30;
    // The letter of the volume holding Windows, "C:".
    public static string? WindowsLetter { get; } = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\', '/') is { Length: > 0 } root ? root : null;

    // A file-backed virtual disk that is not removable stays: a Dev Drive (Windows 11) is a VHDX the user keeps as a drive of its
    // own, as is a VHD mounted for good. Its space is also part of the drive that holds its file.
    public static bool Internal(StorageDisk disk) => !disk.Removable && disk.Bus is not (BusUsb or BusSd or BusMmc or BusVirtual);

    // A drive behind a RAID controller is never asked for its temperature: the controller's driver answers for it, and Intel Rapid
    // Storage Technology on one laptop never answered at all, which froze the whole machine. Windows' own settings show no
    // temperature for such a drive either. Its space is listed as any other drive's.
    public static bool AsksTemperature(StorageDisk disk) => disk.Bus != BusRaid;

    // An NVMe drive, whose SMART / health information log is asked when its temperature property gives none.
    public const int BusNvme = 17;

    // The composite temperature of an NVMe drive's SMART / health information log, as the device's protocol-specific property
    // returns it: a STORAGE_PROTOCOL_DATA_DESCRIPTOR (Version and Size both 48, then the STORAGE_PROTOCOL_SPECIFIC_DATA from 8, whose
    // ProtocolDataOffset at 24 and ProtocolDataLength at 28 place the log from 8), the temperature at bytes 1 and 2 of the log, in
    // kelvin, less 273 as Windows' own temperature property gives it. Zero is a drive that reports none; null where the reply is not
    // such a log.
    public static double? HealthLogCelsius(ReadOnlySpan<byte> reply)
    {
        const int Descriptor = 48, SpecificData = 40, Log = 512;
        if (reply.Length < Descriptor || BitConverter.ToInt32(reply) != Descriptor || BitConverter.ToInt32(reply[4..]) != Descriptor) return null;
        int offset = BitConverter.ToInt32(reply[24..]), length = BitConverter.ToInt32(reply[28..]);
        if (offset < SpecificData || length < Log || 8L + offset + Log > reply.Length) return null;
        int kelvin = reply[8 + offset + 1] | reply[8 + offset + 2] << 8;
        return kelvin == 0 ? null : Temperatures.Plausible(kelvin - 273);
    }

    // The drives from the volumes and the physical drive each lies on (null when it spans drives or its drive is unknown), the
    // drives Windows describes, the temperatures by drive number and the solid-state drives' numbers. A volume on a drive that is
    // not internal is left out, as is one that is too small; a volume without a known drive is a drive of its own. Drives in the
    // order of their first letter.
    public static List<StorageDrive> Group(IEnumerable<(StorageVolume Volume, int? Disk)> volumes, IReadOnlyDictionary<int, StorageDisk> disks,
        IReadOnlyDictionary<int, DiskTemperature>? temperatures = null, IReadOnlySet<int>? solid = null)
    {
        var kept = volumes.Where(item => item.Volume.Total >= SmallestVolume
            && (item.Disk is not { } number || disks.TryGetValue(number, out var disk) && Internal(disk))).ToList();
        var drives = kept.Where(item => item.Disk is not null).GroupBy(item => item.Disk!.Value)
            .Select(group => new StorageDrive(group.Key, disks[group.Key].Model, group.Select(item => item.Volume).OrderBy(Letter).ToList())
            {
                Temperature = temperatures is not null && temperatures.TryGetValue(group.Key, out var heat) ? heat : null,
                SolidState = solid?.Contains(group.Key) == true
            })
            .Concat(kept.Where(item => item.Disk is null).Select(item => new StorageDrive(-1, "", [item.Volume])))
            .OrderBy(drive => Letter(drive.Volumes[0])).ToList();
        return drives;
        static string Letter(StorageVolume volume) => volume.Letter.ToUpperInvariant();
    }

    // The volumes on all drives.
    public static int VolumeCount(IReadOnlyList<StorageDrive> drives) => drives.Sum(drive => drive.Volumes.Count);

    public static List<StorageRow> PhysicalRows(IReadOnlyList<StorageDrive> drives, int room)
    {
        room = Math.Max(1, room);
        var rows = new List<StorageRow>();
        bool fold = drives.Count > room;
        foreach (var drive in fold ? drives.Take(room - 1) : drives)
            rows.Add(DiskRow(drive.Letters, [drive], drive.Activity, false));
        if (fold)
        {
            string others = "+" + (drives.Count - room + (room == 1 ? 0 : 1)).ToString(CultureInfo.InvariantCulture);
            var rest = drives.Skip(room - 1).ToArray();
            rows.Add(DiskRow(room == 1 ? drives[0].Letters + " " + others : others, rest, DiskActivities.Combined(rest), true));
        }
        return rows;

        static StorageRow DiskRow(string label, IReadOnlyList<StorageDrive> group, DiskActivity? activity, bool others)
        {
            ulong total = group.Aggregate(0UL, (sum, drive) => sum + drive.Total);
            ulong used = group.Aggregate(0UL, (sum, drive) => sum + drive.Used);
            var level = total > 0 ? ReadingLevels.OfShare((double)used / total) : MemoryLevel.Normal;
            return new StorageRow(label, total, used, others ? null : group[0].Temperature?.Celsius, level, group, others) { Activity = activity };
        }
    }

    // The entries for room places: each volume in letter order, with the temperature of the drive it lies on (so C: and D: on one
    // drive show the same), or, with more volumes than places, the first room − 1 and a last entry for the others ("+2"), their
    // sizes summed and their drives' hottest temperature. temperatures: whether the entries carry temperatures.
    public static List<StorageRow> Rows(IReadOnlyList<StorageDrive> drives, int room, bool temperatures = true)
    {
        room = Math.Max(1, room);
        var volumes = drives.SelectMany(drive => drive.Volumes.Select(volume => (Volume: volume, Drive: drive)))
            .OrderBy(item => item.Volume.Letter.ToUpperInvariant(), StringComparer.Ordinal).ToList();
        var rows = new List<StorageRow>();
        bool fold = volumes.Count > room;
        foreach (var (volume, drive) in fold ? volumes.Take(room - 1) : volumes) rows.Add(Row(volume.Letter, [volume], [drive], temperatures, false));
        // With a single place it names the first volume and counts the rest: "C: +1".
        string others = "+" + (volumes.Count - room + (room == 1 ? 0 : 1)).ToString(CultureInfo.InvariantCulture);
        if (fold)
        {
            var rest = volumes.Skip(room - 1).ToList();
            rows.Add(Row(room == 1 ? volumes[0].Volume.Letter + " " + others : others, [.. rest.Select(item => item.Volume)], [.. rest.Select(item => item.Drive).Distinct()], temperatures, true));
        }
        return rows;
    }

    private static StorageRow Row(string label, IReadOnlyList<StorageVolume> volumes, IReadOnlyList<StorageDrive> drives, bool temperatures, bool others)
    {
        ulong total = volumes.Aggregate(0UL, (sum, volume) => sum + volume.Total), used = volumes.Aggregate(0UL, (sum, volume) => sum + volume.Used);
        var hottest = temperatures ? drives.Select(drive => drive.Temperature).OfType<DiskTemperature>().OrderByDescending(heat => (int)Temperatures.OfDisk(heat)).ThenByDescending(heat => heat.Celsius).FirstOrDefault() : null;
        return new StorageRow(label, total, used, hottest?.Celsius, hottest is null ? MemoryLevel.Normal : Temperatures.OfDisk(hottest), drives, others);
    }

    // The drive holding the Windows folder (its letter, "C:"), for the collapsed row's reading: its used share. Null without one.
    public static StorageDrive? System(IReadOnlyList<StorageDrive> drives, string? windowsLetter) =>
        drives.FirstOrDefault(drive => windowsLetter is not null && drive.Volumes.Any(volume => volume.Letter.Equals(windowsLetter, StringComparison.OrdinalIgnoreCase)))
        ?? drives.FirstOrDefault();

    // The drive holding the volume with this letter ("D:"), and that volume; null when no listed drive has it.
    public static (StorageDrive Drive, StorageVolume Volume)? Find(IReadOnlyList<StorageDrive> drives, string letter)
    {
        // By index: asked for each chosen letter on every reading of the collapsed row.
        for (int i = 0; i < drives.Count; i++)
        {
            var volumes = drives[i].Volumes;
            for (int j = 0; j < volumes.Count; j++)
                if (volumes[j].Letter.Equals(letter, StringComparison.OrdinalIgnoreCase)) return (drives[i], volumes[j]);
        }
        return null;
    }

    // An entry's figures in one unit chosen by its size: binary gigabytes, whole from 10 GB ("212", "477", "GB"), or terabytes with
    // one decimal from 1000 GB ("0.4", "1.8", "TB").
    public static (string Used, string Total, string Unit) Sizes(ulong used, ulong total)
    {
        double scale = total / 1_073_741_824d >= 999.5 ? 1_099_511_627_776d : 1_073_741_824d;
        string unit = scale > 1_073_741_824d ? "TB" : "GB";
        string Figure(ulong bytes)
        {
            double value = bytes / scale;
            return unit == "TB" || value < 9.95 ? value.ToString("0.0", CultureInfo.InvariantCulture) : ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        }
        return (Figure(used), Figure(total), unit);
    }
}
