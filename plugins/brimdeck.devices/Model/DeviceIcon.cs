namespace BrimDeck.Core;

// A device notice's icon: the device's reading as it was when the notice was sent, "device:<kind>:<percent>:<charging>:<key>" (the
// percent "-" with none; the key last, as it may hold colons). The key finds the device's own colors (DeviceInks).
public static class DeviceIcon
{
    private const string Prefix = "device:";
    public static string Ref(DeviceBattery device)
        => Prefix + device.Kind + ":" + (device.Lowest is { } percent ? percent.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-") + ":"
            + (device.Charging ? "1" : "0") + ":" + device.Key;
    public static DeviceBattery? Read(string? iconRef)
    {
        if (iconRef is null || !iconRef.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var parts = iconRef[Prefix.Length..].Split(':', 4);
        if (parts.Length < 4) return null;
        var kind = Enum.TryParse(parts[0], out DeviceKind read) ? read : DeviceKind.Other;
        int? percent = int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : null;
        return new DeviceBattery(parts[3], "", kind, DeviceSource.Hid, percent) { Charging = parts[2] == "1" };
    }
}
