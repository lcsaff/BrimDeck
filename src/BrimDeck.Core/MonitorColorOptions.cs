using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// The system monitor page's color schemes: ftop's three palettes by Nongfsq (https://github.com/Nongfsq/ftop, MIT License;
// see ThirdPartyNotices.txt), Theme, which takes the colors of the panel theme in use (the app resolves it, as only it knows
// the theme), and Custom, a scheme of the user's own (MonitorCustomColors). Saved as numbers, so new members go at the end.
public enum MonitorPalette { Sea, Graphite, Warm, Theme, Custom }

// The colors of a scheme, in the order the settings list them: Cpu the CPU readings and the fastest cores, Efficiency the
// slowest cores (the kinds between take the colors between), then memory, GPU, download and upload, then the drives, the whole
// machine's power and its own battery, and the collapsed row's frame rate. The collapsed readings and the expanded page take the
// same ones. Saved by name in the custom scheme; new members go at the end.
public enum MonitorRole { Cpu, Efficiency, Memory, Gpu, Download, Upload, Storage, Power, Battery, Frames }

// The Custom scheme: the preset it starts from (Base, never Custom) and the colors changed from it, "#RRGGBB" each, or null to
// follow the base. The colors not changed keep following the base, so they still suit a light or a dark panel theme.
public sealed class MonitorCustomColors
{
    public MonitorPalette Base { get; set; } = MonitorPalette.Theme;
    public string? Cpu { get; set; }
    public string? Efficiency { get; set; }
    public string? Memory { get; set; }
    public string? Gpu { get; set; }
    public string? Download { get; set; }
    public string? Upload { get; set; }
    public string? Storage { get; set; }
    public string? Power { get; set; }
    public string? Battery { get; set; }
    public string? Frames { get; set; }

    public string? Get(MonitorRole role) => role switch
    {
        MonitorRole.Efficiency => Efficiency, MonitorRole.Memory => Memory, MonitorRole.Gpu => Gpu, MonitorRole.Download => Download,
        MonitorRole.Upload => Upload, MonitorRole.Storage => Storage, MonitorRole.Power => Power, MonitorRole.Battery => Battery,
        MonitorRole.Frames => Frames, _ => Cpu
    };
    public void Set(MonitorRole role, string? color)
    {
        switch (role)
        {
            case MonitorRole.Efficiency: Efficiency = color; break;
            case MonitorRole.Memory: Memory = color; break;
            case MonitorRole.Gpu: Gpu = color; break;
            case MonitorRole.Download: Download = color; break;
            case MonitorRole.Upload: Upload = color; break;
            case MonitorRole.Storage: Storage = color; break;
            case MonitorRole.Power: Power = color; break;
            case MonitorRole.Battery: Battery = color; break;
            case MonitorRole.Frames: Frames = color; break;
            default: Cpu = color; break;
        }
    }
    // Whether any color differs from the base's.
    [JsonIgnore] public bool Changed => Enum.GetValues<MonitorRole>().Any(role => Get(role) is not null);
    // What the expanded page is built from (part of its key).
    [JsonIgnore] public string Key => string.Join(",", Enum.GetValues<MonitorRole>().Select(Get).Prepend(Base.ToString()));
    public MonitorCustomColors Copy() => (MonitorCustomColors)MemberwiseClone();
    // The base is a fixed scheme or Theme; a color that is not "#RRGGBB" follows the base.
    public void Normalize()
    {
        if (!Enum.IsDefined(Base) || Base == MonitorPalette.Custom) Base = MonitorPalette.Theme;
        foreach (var role in Enum.GetValues<MonitorRole>())
            Set(role, AppPresets.NormalizeColor(Get(role)) is { Length: > 0 } valid ? valid : null);
    }
}
