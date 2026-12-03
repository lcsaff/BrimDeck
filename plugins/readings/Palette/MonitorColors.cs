using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// The colors of one of ftop's palettes on a dark or a light panel theme. Theme and Custom have no fixed colors and give Sea's
// here. ftop's palettes have three main colors; memory and upload take the efficiency color, download the performance color.
// Warning and Critical are not part of a scheme: they are the collapsed readings' colors at those levels (ReadingLevels),
// which the app takes from the settings or the panel theme; For gives fixed ones.
public sealed record MonitorColors(string Performance, string Efficiency, string Memory, string Gpu, string Download, string Upload, string Warning, string Critical)
{
    public static MonitorColors For(MonitorPalette palette, bool dark = true)
    {
        var (performance, efficiency, gpu) = (palette, dark) switch
        {
            (MonitorPalette.Graphite, true) => ("#F3F4F6", "#9AA1AD", "#C9B98F"),
            (MonitorPalette.Graphite, false) => ("#1F2937", "#6B7280", "#8A6D2F"),
            (MonitorPalette.Warm, true) => ("#FF8468", "#FFC857", "#FF8FC4"),
            (MonitorPalette.Warm, false) => ("#DC4A2B", "#B9770A", "#B83280"),
            (_, true) => ("#5B9BFF", "#45D1BD", "#B294FF"),
            _ => ("#1F5FE0", "#0B8F7E", "#7A4FD6")
        };
        var (warning, critical) = dark ? ("#F0B54A", "#FF6B5E") : ("#B26A00", "#D23F31");
        return new(performance, efficiency, efficiency, gpu, performance, efficiency, warning, critical);
    }

    // The Theme scheme from a theme's colors (opaque "#RRGGBB"): the accent for the fastest cores, and for the slowest cores and
    // the GPU the first of the theme's other colors (cyan, pink, lime, amber in that order) that is clearly not a color already
    // taken, so a theme whose accent is its cyan still tells the kinds of core apart. Memory, download and upload as in For.
    public static MonitorColors FromTheme(string accent, IReadOnlyList<string> others, string warning, string critical)
    {
        const double Apart = 64;
        string Pick(params string[] taken) => others.FirstOrDefault(color => taken.All(other => ColorMath.Distance(color, other) >= Apart))
            ?? others.Where(color => !taken.Contains(color, StringComparer.OrdinalIgnoreCase)).DefaultIfEmpty(taken[^1]).First();
        string efficiency = Pick(accent), gpu = Pick(accent, efficiency);
        return new(accent, efficiency, efficiency, gpu, accent, efficiency, warning, critical);
    }

    // The drives', the power curve's, the machine battery's and the frame rate's own colors, which only a custom scheme gives; null
    // otherwise. Without one the drives' bars take the memory color (both are space in use), power and the battery the panel theme's
    // power style (the app resolves it, as only it knows the theme), and the frame rate the GPU color.
    public string? Drives { get; init; }
    public string? Power { get; init; }
    public string? Battery { get; init; }
    public string? FrameRate { get; init; }
    public string Storage => Drives ?? Memory;

    // Power and the battery fall back on the CPU color here; the app draws them by the theme's power style, whose curve takes the
    // CPU color too.
    public string this[MonitorRole role] => role switch
    {
        MonitorRole.Efficiency => Efficiency, MonitorRole.Memory => Memory, MonitorRole.Gpu => Gpu, MonitorRole.Download => Download,
        MonitorRole.Upload => Upload, MonitorRole.Storage => Storage, MonitorRole.Power => Power ?? Performance, MonitorRole.Battery => Battery ?? Performance,
        MonitorRole.Frames => FrameRate ?? Gpu, _ => Performance
    };
    public MonitorColors With(MonitorRole role, string color) => role switch
    {
        MonitorRole.Efficiency => this with { Efficiency = color }, MonitorRole.Memory => this with { Memory = color }, MonitorRole.Gpu => this with { Gpu = color },
        MonitorRole.Download => this with { Download = color }, MonitorRole.Upload => this with { Upload = color }, MonitorRole.Storage => this with { Drives = color },
        MonitorRole.Power => this with { Power = color }, MonitorRole.Battery => this with { Battery = color }, MonitorRole.Frames => this with { FrameRate = color },
        _ => this with { Performance = color }
    };
    // Every color as drawn (the app moves them to read on the panel theme).
    public MonitorColors Map(Func<string, string> drawn) =>
        new(drawn(Performance), drawn(Efficiency), drawn(Memory), drawn(Gpu), drawn(Download), drawn(Upload), drawn(Warning), drawn(Critical))
        {
            Drives = Drives is null ? null : drawn(Drives), Power = Power is null ? null : drawn(Power), Battery = Battery is null ? null : drawn(Battery),
            FrameRate = FrameRate is null ? null : drawn(FrameRate)
        };

    // Core groups run from the performance color to the efficiency color in even steps, so a processor with any number of
    // kinds of core has a color for each.
    public string Core(int group, int groups) => ColorMath.Mix(Performance, Efficiency, groups > 1 ? Math.Clamp(group, 0, groups - 1) / (double)(groups - 1) : 0);
    // A collapsed reading's color at a level: its own color in the normal state, the warning or critical color above it.
    public string Level(MemoryLevel level, string normal) => level switch { MemoryLevel.Critical => Critical, MemoryLevel.Elevated => Warning, _ => normal };

    public static string Name(MonitorPalette palette) => palette switch
    {
        MonitorPalette.Graphite => Loc.T("石墨", "Graphite"), MonitorPalette.Warm => Loc.T("暖色", "Warm"), MonitorPalette.Theme => Loc.T("跟随主题", "Theme"),
        MonitorPalette.Custom => Loc.T("自定义", "Custom"), _ => Loc.T("海洋", "Sea")
    };
}

public static class MonitorColorOverrides
{
    // The base's colors with the changed ones over them, each as drawn (by default as given).
    public static MonitorColors Over(this MonitorCustomColors custom, MonitorColors colors, Func<string, string>? drawn = null) =>
        Enum.GetValues<MonitorRole>().Aggregate(colors, (result, role) => custom.Get(role) is { } own ? result.With(role, drawn is null ? own : drawn(own)) : result);
}
