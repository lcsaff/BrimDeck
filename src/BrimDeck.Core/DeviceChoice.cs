namespace BrimDeck.Core;

// The devices page: the battery of the wireless keyboards, mice, headphones, controllers, pens and phones connected to the PC, from
// whatever reports it (DeviceSource). Every source gives readings in this one shape; the roster merges them, one entry per
// device, in a steady order, so the page never reorders itself as readings come and go.

// What a device is, for its icon and its place in the order. Saved by number with a device's choices (DeviceChoice.Kind), so a
// new kind goes last.
public enum DeviceKind { Mouse, Keyboard, Headphones, Earbuds, Controller, Pen, Speaker, Other, Phone }

// Where a reading comes from, roughly from the most to the least exact. A device seen by more than one source keeps the
// reading of the first in this order that has a percentage (DeviceRoster.Merge).
public enum DeviceSource { PhoneLink, Logitech, Razer, SteelSeries, HyperX, Sony, Apple, EncoDeck, Gatt, Gaming, Hid, Bluetooth }

// The parts of earbuds that report their own charge.
public enum BatteryPart { Left, Right, Case }
public readonly record struct PartBattery(BatteryPart Part, int? Percent, bool Charging);

// One device's reading. Key is the device's own: "bt:<address>" for anything Bluetooth (12 hex digits, upper case), so the
// several Bluetooth sources meet on one entry; other sources key by what identifies the device on its link. Percent is null
// while the device is connected but reports no battery ("not available"); Accuracy says whether the level is the device's
// own figure, one of a few steps, or worked out from the voltage, shown as such. Address is the Bluetooth address when the source knows it, which
// lets a vendor source's entry replace the plain Bluetooth one.
public sealed record DeviceBattery(string Key, string Name, DeviceKind Kind, DeviceSource Source, int? Percent)
{
    public bool Charging { get; init; }
    public BatteryAccuracy Accuracy { get; init; }
    // The wireless mouse is asleep / out of range while the receiver still reports the last battery: show that percent, never 0 %.
    public bool Asleep { get; init; }
    public string? Address { get; init; }
    // "VVVV:PPPP", the USB or Bluetooth vendor and product, when the source knows them: a controller seen both as a game
    // controller and as a Bluetooth device is one device.
    public string? Hardware { get; init; }
    public IReadOnlyList<PartBattery> Parts { get; init; } = [];
    // The reading of the last time the devices were read, shown faded while they are being read again (DeviceRoster.WithEarlier).
    public bool Earlier { get; init; }
    // The lowest of the parts with a reading (the earbuds, not the case), or the device's own.
    public int? Lowest => Parts.Where(part => part.Part != BatteryPart.Case && part.Percent is not null).Select(part => part.Percent).Min() ?? Percent;
    public bool Same(DeviceBattery other) => Key == other.Key && Name == other.Name && Kind == other.Kind && Source == other.Source && Percent == other.Percent
        && Charging == other.Charging && Accuracy == other.Accuracy && Asleep == other.Asleep && Earlier == other.Earlier && Parts.SequenceEqual(other.Parts);
}

// A device's own choices (DeckSettings.DeviceChoices): a name of the user's (Label, null for the device's own), and whether it
// shows in the collapsed row and on the page. Their order is the list's. Remembered once the user changes anything in the list,
// with the name and kind the device had, so one that is not connected is still listed and keeps them.
public sealed class DeviceChoice
{
    public const int MaximumLabel = 60;
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public DeviceKind Kind { get; set; } = DeviceKind.Other;
    public string? Label { get; set; }
    public bool Collapsed { get; set; } = true;
    public bool Expanded { get; set; } = true;
    // The device's own colors, "#RRGGBB" each, or null for the default: its ring while normal (the text color), while charging
    // (green), when getting low and when low (the collapsed readings' warning and critical colors).
    public string? Color { get; set; }
    public string? ChargeColor { get; set; }
    public string? WarningColor { get; set; }
    public string? CriticalColor { get; set; }
    // The device's vendor and product ("VVVV:PPPP", DeviceBattery.Hardware), and whether its battery is read: turned off, nothing
    // is sent to it any more (DeviceReadSwitches) and it is listed without a reading.
    public string? Hardware { get; set; }
    public bool Read { get; set; } = true;
    public DeviceChoice Copy() => (DeviceChoice)MemberwiseClone();
}

public static class DeviceThresholds
{
    public const int DefaultLowPercent = 15, DefaultWarningPercent = 25;
    // The low battery threshold the settings offer.
    public static readonly IReadOnlyList<int> LowChoices = [5, 10, 15, 20, 25, 30];
    // The getting-low threshold the settings offer; it stays above the low one (DeckSettings.Normalize).
    public static readonly IReadOnlyList<int> WarningChoices = [10, 15, 20, 25, 30, 35, 40, 50];
}
