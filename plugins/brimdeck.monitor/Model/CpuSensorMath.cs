using System.Globalization;
using System.Text;

namespace BrimDeck.Core;

public static class CpuSensorMath
{
    // Intel: IA32_TEMPERATURE_TARGET (0x1A2) holds TjMax in bits 23:16; IA32_THERM_STATUS (0x19C, per core) and
    // IA32_PACKAGE_THERM_STATUS (0x1B1) the distance below it in bits 22:16, valid when bit 31 is set.
    public static double? IntelTjMax(ulong target) => (target >> 16 & 0xFF) is var tj and >= 50 and <= 150 ? tj : null;
    public static double? IntelTemperature(ulong status, double tjMax) =>
        (status & 0x80000000) == 0 ? null : tjMax - (status >> 16 & 0x7F);

    // RAPL: MSR_RAPL_POWER_UNIT (Intel 0x606, AMD 0xC0010299) holds the energy unit as 1/2^n joules in bits 12:8.
    public static double EnergyUnit(ulong units) => 1.0 / (1UL << (int)(units >> 8 & 0x1F));

    // Joules between two readings of a 32-bit energy counter, which wraps.
    public static double Joules(uint previous, uint current, double unit) => unchecked(current - previous) * unit;

    // AMD Zen: the reported temperature (SMN 0x59800) in eighths of a degree in bits 31:21; 49 degrees lower when bit 19 (range
    // select) is set or bits 17:16 (Tj select) are both set. Tctl, which some early parts report above the die (TctlOffset).
    public const uint ZenTemperatureAddress = 0x00059800;
    public static double ZenTctl(uint register)
    {
        double celsius = (register >> 21) * 0.125;
        return (register & 0x80000) != 0 || (register & 0x30000) == 0x30000 ? celsius - 49 : celsius;
    }

    // Degrees Tctl reads above the die on the parts that report an offset (k10temp's table), by the processor's name.
    public static double TctlOffset(int family, string name)
    {
        if (family != 0x17) return 0;
        foreach (var (part, offset) in TctlOffsets) if (name.Contains(part, StringComparison.Ordinal)) return offset;
        return 0;
    }
    private static readonly (string Part, double Offset)[] TctlOffsets =
    [
        ("AMD Ryzen 5 1600X", 20), ("AMD Ryzen 7 1700X", 20), ("AMD Ryzen 7 1800X", 20), ("AMD Ryzen 7 2700X", 10),
        ("AMD Ryzen Threadripper 19", 27), ("AMD Ryzen Threadripper 29", 27)
    ];

    // Where a Zen part reports each CCD's temperature: an offset from 0x59800 and how many CCDs it may have (k10temp); null
    // for a part without them. A CCD's register is valid when bit 11 is set; its eighths of a degree are bits 10:0, less 49.
    public static (uint Offset, int Count)? ZenCcds(int family, int model) => family switch
    {
        0x17 => model switch
        {
            0x1 or 0x8 or 0x11 or 0x18 => (0x154, 4),
            0x31 or 0x47 or 0x60 or 0x68 or 0x71 => (0x154, 8),
            >= 0xA0 and <= 0xAF => (0x300, 8),
            _ => null
        },
        0x19 => model switch
        {
            0x0 or 0x1 or 0x8 or 0x21 or (>= 0x50 and <= 0x5F) => (0x154, 8),
            >= 0x40 and <= 0x4F => (0x300, 8),
            >= 0x60 and <= 0x7F => (0x308, 8),
            (>= 0x10 and <= 0x1F) or (>= 0xA0 and <= 0xAF) => (0x300, 12),
            _ => null
        },
        0x1A => model switch
        {
            <= 0x1F => (0x1F0, 16),
            >= 0x40 and <= 0x4F => (0x308, 8),
            _ => null
        },
        _ => null
    };
    public static double? ZenCcd(uint register) =>
        // An unreadable CCD answers all ones, which would pass the valid bit.
        register == uint.MaxValue || (register & 0x800) == 0 ? null : (register & 0x7FF) * 0.125 - 49;

    // Family and model from CPUID leaf 1's eax, extended parts included.
    public static (int Family, int Model) FamilyModel(uint eax)
    {
        int family = (int)(eax >> 8 & 0xF), model = (int)(eax >> 4 & 0xF);
        if (family == 0xF) family += (int)(eax >> 20 & 0xFF);
        if (family >= 0x6) model |= (int)(eax >> 16 & 0xF) << 4;
        return (family, model);
    }
}

// Watts from a 32-bit energy counter read now and then: null for the first reading.
public sealed class EnergyMeter
{
    private uint _last;
    private double _lastAt = double.NaN;

    public double? Watts(uint counter, double unit, double now)
    {
        double? watts = double.IsNaN(_lastAt) || now <= _lastAt ? null : CpuSensorMath.Joules(_last, counter, unit) / (now - _lastAt);
        _last = counter; _lastAt = now;
        // A counter reset, or two readings too close together for the counter's resolution, gives no figure.
        return watts is >= 0 and < 2000 ? watts : null;
    }
}
