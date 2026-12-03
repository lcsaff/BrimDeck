namespace BrimDeck.Core;

// The machine's own battery (a laptop's or tablet's), not a wireless device's: one reading for
// all the machine's batteries together. The probe (SystemSampler) hands over each battery's report and the system's power state in
// BatteryInputs; BatteryModel.Build works out the rest, so every rule here is tested with made-up reports.

// What the batteries are doing as a whole. PluggedIn: on mains and not charging, below full (a charge limit or a battery held
// at a threshold, as some laptops do to spare the cell).
public enum BatteryState { Discharging, Charging, Full, PluggedIn }

// Windows' power mode (the overlay scheme the Settings app calls Power mode).
public enum PowerMode { Unknown, BestEfficiency, Balanced, BestPerformance, BetterPerformance }

// One battery's report. Milliwatt-hours and milliwatts as Windows gives them; null where the battery does not say. RateMilliwatts
// is positive while charging and negative while discharging. Charging, Discharging: the battery's own status (both false: idle).
public sealed record BatteryCell(string Id, double? RemainingMwh, double? FullMwh, double? DesignMwh, double? RateMilliwatts, bool Charging = false, bool Discharging = false);

// What the system says besides the batteries. AcOnline null: unknown. BatterySaver: Windows' Battery saver is on. WindowsPercent and
// WindowsRemaining are the system's own figures (GetSystemPowerStatus, PowerManager), used where the reports lack capacities or a rate.
public sealed record BatteryInputs(IReadOnlyList<BatteryCell> Cells, bool? AcOnline = null, bool BatterySaver = false, PowerMode Mode = PowerMode.Unknown,
    double? WindowsPercent = null, TimeSpan? WindowsRemaining = null);

// The batteries as the page shows them. Percent is 0 to 100; Watts the size of the charge or discharge rate (0 when idle or unknown, see
// HasRate). TimeLeft is set while discharging and TimeToFull while charging, each only when it can be told.
public sealed record BatterySample(double Percent, BatteryState State, int Count)
{
    public double Watts { get; init; }
    public bool HasRate { get; init; }
    public TimeSpan? TimeLeft { get; init; }
    public TimeSpan? TimeToFull { get; init; }
    public double? RemainingWh { get; init; }
    public double? FullWh { get; init; }
    public double? DesignWh { get; init; }
    // The full-charge capacity against the design capacity, 0 to 1; null without both.
    public double? Health { get; init; }
    public bool BatterySaver { get; init; }
    public bool AcOnline { get; init; }
    public PowerMode Mode { get; init; }
    public bool Charging => State == BatteryState.Charging;
}
