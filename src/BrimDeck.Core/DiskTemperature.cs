namespace BrimDeck.Core;

// A solid-state drive's temperature as the drive reports it, in degrees Celsius, with the drive's own warning and critical
// temperatures where it gives them. Name is the drive's model, Number its number (\\.\PhysicalDriveN), -1 where unknown.
public sealed record DiskTemperature(string Name, double Celsius, double? Warning = null, double? Critical = null)
{
    public int Number { get; init; } = -1;
}

// Whether a kind of sensor (the processor's zones, the graphics adapters, the drives) has given a reading since the sampler
// started: Unknown until it is first asked, then Found or None. The page keeps room for a kind that is Unknown or Found, so it
// is built again only for a kind that turns out to have none, or one that turns up later.
public enum SensorState { Unknown, Found, None }
