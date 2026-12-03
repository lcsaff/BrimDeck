using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin
{
    private static (FrameworkElement Host, Action Refresh) Preview(DeckSettings settings, DesktopViewRequest request, bool compact,
        IReadOnlyList<string> drives)
    {
        var look = PanelTheme.Use(request);
        var surface = request.Palette.Surface;
        var content = new ContentControl { IsHitTestVisible = false, Focusable = false, HorizontalAlignment = HorizontalAlignment.Center };
        look.Apply(content);
        AutomationProperties.SetAutomationId(content, compact ? "monitor.compact.preview" : "monitor.expanded.preview");
        AutomationProperties.SetName(content, compact ? Loc.T("收起布局预览", "Compact layout preview") : Loc.T("展开布局预览", "Expanded layout preview"));
        var host = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(surface.A, surface.R, surface.G, surface.B)),
            Padding = new Thickness(8), CornerRadius = new CornerRadius(look.Corner(8)),
            Margin = new Thickness(0, 5, 0, 8),
            Child = new Viewbox { Child = content, StretchDirection = StretchDirection.DownOnly }
        };

        void Refresh()
        {
            var sample = PreviewSample(drives.Concat(settings.ExpandedGridTiles?.Select(tile => tile.Letter).OfType<string>() ?? [])
                .Concat(settings.CompactReadings.Where(row => row.Item == CompactMonitorItems.Storage).SelectMany(CompactSources.Of)));
            if (compact)
            {
                var admission = new StripAdmission();
                admission.Update(sample, settings.CompactReadings, SensorStates.Unknown);
                var strip = BuildStrip(settings, look, request.Scale, VisualTreeHelper.GetDpi(content).DpiScaleX, settings.CompactReadings, admission);
                strip.Update(sample, false, 0);
                content.Content = strip;
                return;
            }
            var header = PanelHeader.ForPanel(settings.MonitorHeight);
            double width = Math.Max(1, settings.MonitorWidth - 2 * header.ContentSide);
            double height = Math.Max(1, settings.MonitorHeight - header.Row - (settings.MonitorHeight < 170 ? 10 : 16));
            var colors = MonitorThemeColors.For(settings, look);
            var power = new PowerOptions(PowerStyle.For(colors, look), BatteryModel.LowPercent, true, sample.Battery, false);
            var message = new TextBlock { Text = Loc.T("还没有选择要显示的监控项", "No readings chosen"), FontFamily = request.PanelFont, HorizontalAlignment = HorizontalAlignment.Center };
            MonitorView page;
            if (settings.ExpandedCustomCards)
            {
                var saved = settings.ExpandedGridTiles ?? ExpandedGrid.Seed(settings, DriveLetters(sample));
                var (tiles, columns) = ExpandedGrid.Trim(ExpandedGrid.Normalize(saved));
                page = new MonitorView(tiles, columns, MonitorLayout.For(width, height, processes: false), colors, settings.MonitorMain,
                    settings.MonitorSort, _ => { }, _ => { }, _ => { }, settings.MonitorTemperatures, power, settings.CoreDisplay,
                    settings.MonitorShowFree, settings.CoreMatrixColumns, tiles.Count == 0 ? message : null);
            }
            else
            {
                var plan = ExpandedLayout.For(ExpandedMonitor.Shown(settings.ExpandedReadings), width, height,
                    new ExpandedContent(sample.Storage.Count, 1), null, settings.MonitorMain, null);
                page = new MonitorView(plan, colors, settings.MonitorMain, settings.MonitorSort, _ => { }, _ => { }, _ => { }, _ => { },
                    settings.MonitorTemperatures, settings.MonitorTemperatures, power, plan.Kind is ExpandedKind.Empty or ExpandedKind.Unavailable ? message : null,
                    settings.CoreDisplay, settings.MonitorShowFree, settings.CoreMatrixColumns);
            }
            page.Width = width;
            page.Height = height;
            content.Content = page;
            page.Update(sample, false);
        }

        Refresh();
        return (host, Refresh);
    }

    private static MonitorSnapshot PreviewSample(IEnumerable<string> letters)
    {
        const ulong gib = 1024UL * 1024 * 1024;
        var cpu = new CpuSample(Enumerable.Range(0, 12).Select(i => new CoreSample(i, i < 8 ? 0 : 1,
            i < 8 ? CoreTier.Performance : CoreTier.Efficiency, i < 8 ? i + 1 : i - 7, (.19 + i * .17) % .85, 3250, 4800)).ToArray(), 3250)
        { Temperature = 56 };
        var gpu = new GpuSample(.38, 3 * gib) { Name = "GPU", Temperature = 51, DedicatedTotal = 8 * gib, Engines = [new("3D", .38)] };
        var network = new NetworkSample(1_320_000, 410_000) { DownTotalBytes = 4.2e9, UpTotalBytes = 9.6e8 };
        ProcessSample[] processes = [new(0, Loc.T("浏览器", "Browser"), 6.1, gib), new(0, Loc.T("编辑器", "Editor"), 2.4, gib / 2)];
        var drives = letters.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            .Select((letter, i) => new StorageDrive(i, "SSD", [new(letter, "", 512 * gib, (180UL + (ulong)i * 27 % 90) * gib)])
                { SolidState = true, Temperature = new DiskTemperature("SSD", 39 + i % 5), Activity = new(.18 + .03 * (i % 9), 8_200_000, 2_100_000) }).ToArray();
        return new(DateTimeOffset.Now, cpu.Cores.Count, cpu, new MemorySample(32 * gib, 14 * gib, 20 * gib, 48 * gib), network, gpu,
            new ProcessList(processes, processes, processes))
        {
            Gpus = [gpu], Storage = drives,
            CpuHistory = [.29, .42, .48, .62, .51, .43, .39, cpu.Usage], GpuHistory = [.2, .37, .34, .51, .42, gpu.Usage],
            DownHistory = [170_000, 600_000, 500_000, 1_120_000, 760_000, network.DownBytesPerSecond],
            UpHistory = [90_000, 250_000, 180_000, 380_000, network.UpBytesPerSecond],
            Power = new PowerSample(54, PowerOrigin.Measured, PowerSource.SystemMeter, []), PowerHistory = [51, 59, 64, 47, 54],
            Battery = new BatterySample(76, BatteryState.Discharging, 1),
            Frames = new FrameSample(60, Loc.T("示例应用", "Example app")) { History = [58, 60, 59, 60] }
        };
    }
}
