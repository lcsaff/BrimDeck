using System.Globalization;

namespace BrimDeck.Core;

// The whole machine's power draw for the monitor page and the collapsed row. The probes (SystemSampler) hand over what the machine
// reports in PowerInputs; PowerResolver chooses what to show, in this order, and says where each figure comes from:
//   1. SystemMeter: a meter of the whole platform that Windows exposes through the Energy Meter Interface or the ACPI power meter
//      (the "Energy Meter" and "Power Meter" performance counters). Measured. Where one is present, it is passed over when it
//      sits below the processor plus the discrete GPU board: those meters often miss the GPU's rail.
//   2. Battery: the power the battery supplies while the machine runs on it (Windows.Devices.Power.Battery's charge rate), which is
//      all that the machine draws, display and fans included. Measured, but only on battery.
//   3. Components: the processor package (RAPL, through the Energy Meter counters), memory where it has a meter of its own, and each
//      discrete graphics adapter that reports its board power (NVIDIA through the driver's nvidia-smi, AMD and Intel through their
//      drivers; an integrated adapter's is inside the package). A sum of what can be read: the display, drives, fans,
//      other chips and the power supply's losses are not in it, so it is labelled an estimate and never shown as a measurement.
//   4. None: the reading says why there is none, and the page shows a dash with that reason.
public enum PowerSource { SystemMeter, Battery, Components }

public enum PowerOrigin { Measured, Estimated }

// One component's share of the sum: Name is what the page calls it ("CPU"), Source where the figure was read ("Energy Meter").
public sealed record PowerPart(string Key, string Name, double Watts, string Source);

public sealed record PowerSample(double Watts, PowerOrigin Origin, PowerSource Source, IReadOnlyList<PowerPart> Parts)
{
    // Components that exist but gave no reading right now, with the reason (a graphics adapter asleep).
    public IReadOnlyList<string> Missing { get; init; } = [];
    public bool Estimated => Origin == PowerOrigin.Estimated;
}

// One graphics adapter's board power as its driver reports it; Source: where it was read, NVIDIA's nvidia-smi without one.

// What the monitor page's power line can show: the whole machine, or the processor's or the graphics' own power.
public enum PowerView { Whole, Cpu, Gpu }

// A series of power readings: the last ones in watts, oldest first, and their peak and mean over the same readings (PowerStats).
public sealed record PowerTrack(IReadOnlyList<double> History, PowerSummary? Summary)
{
    public static readonly PowerTrack None = new([], null);
}
