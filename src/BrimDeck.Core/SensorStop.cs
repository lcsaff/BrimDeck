using System.Text.Json;

namespace BrimDeck.Core;

// The readings that ask a device's driver directly, which may never answer. On one laptop, Intel Rapid Storage Technology never
// answered a drive's temperature query and the whole machine froze. Each such reading is guarded (Native.SensorGuard). Before it is
// asked, a mark is written to disk and taken away once it answers. A mark left at the next start (the machine froze and was
// restarted), or a reading that has not answered for StuckSeconds, stops that reading for that device: a SensorStop, kept until
// the user turns it on again in the settings.
// GpuDriver: an adapter's usage and power asked of its own driver (Native.GpuDrivers).
public enum GuardedReading { DriveTemperature, CpuTemperature, GpuTemperature, PowerMeter, GpuDriver }

// Device tells the device apart across restarts (a drive's model and bus, a graphics adapter's name, the board and its firmware
// version, so a firmware update tries again); Name is what the settings call it.
public sealed record GuardedDevice(GuardedReading Reading, string Device, string Name);

// Method: the way the reading was asked when it stopped (SensorStops.Method). A stop recorded for an older way no longer applies.
public sealed record SensorStop(GuardedReading Reading, string Device, string Name, int Method, DateTimeOffset At);
