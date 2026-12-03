namespace BrimDeck.Core;

// A volume with a drive letter: its letter ("C:"), its label and its size and free space in bytes, as the file system reports
// them for the current user.
public sealed record StorageVolume(string Letter, string Label, ulong Total, ulong Free)
{
    public ulong Used => Total - Math.Min(Free, Total);
    public double UsedFraction => Total > 0 ? Math.Clamp((double)Used / Total, 0, 1) : 0;
    public double FreeFraction => Total > 0 ? 1 - UsedFraction : 0;
}

public sealed record DiskActivity(double Busy, double ReadBytesPerSecond, double WriteBytesPerSecond);

// A physical drive and its lettered volumes, in letter order. Number is the drive's number (\\.\PhysicalDriveN), or -1 for a volume
// that spans drives or whose drive is unknown; Model is the drive's model. The temperature belongs to the drive, not to a volume.
// SolidState: a solid-state drive, the only kind asked for a temperature.
public sealed record StorageDrive(int Number, string Model, IReadOnlyList<StorageVolume> Volumes)
{
    public DiskTemperature? Temperature { get; init; }
    public bool SolidState { get; init; }
    public DiskActivity? Activity { get; init; }
    public ulong Total => Volumes.Aggregate(0UL, (sum, volume) => sum + volume.Total);
    public ulong Used => Volumes.Aggregate(0UL, (sum, volume) => sum + volume.Used);
    public double UsedFraction => Total > 0 ? Math.Clamp((double)Used / Total, 0, 1) : 0;
    // "C:", or "C: D:" for a drive split into volumes.
    public string Letters => string.Join(" ", Volumes.Select(volume => volume.Letter));
}
