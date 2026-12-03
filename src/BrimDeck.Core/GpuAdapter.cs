namespace BrimDeck.Core;

// The graphics adapters of a machine with more than one, such as a laptop's integrated and discrete GPUs (issue #80). Every
// adapter is read on its own as Task Manager reads it; which one the monitor shows is the user's choice (DeckSettings.MonitorGpu),
// or by default the discrete one, so the reading does not jump between adapters as their load changes.

// Integrated adapters share the system's memory; discrete ones have their own. Unknown where the system does not say.
public enum GpuKind { Unknown, Integrated, Discrete }

// A graphics adapter as DXGI describes it. Its LUID names it in the performance counters until the next restart or driver reset;
// Key names it for good (GpuReadings.Keyed). Location is where it sits on the bus ("1:0.0", PCI bus, device and function), which
// tells two cards of one model apart and stays the same across restarts; null where the system does not give it. LegacyKey is
// the key saved before there was a location, to find a choice saved then. Software adapters (the Basic Render Driver) are listed
// so their counters are left out.
public sealed record GpuAdapter(ulong Luid, string Name, uint VendorId, uint DeviceId, uint SubSystemId, ulong DedicatedTotal, GpuKind Kind, bool Software = false)
{
    public string Key { get; init; } = "";
    public string? Location { get; init; }
    public string LegacyKey { get; init; } = "";
}
