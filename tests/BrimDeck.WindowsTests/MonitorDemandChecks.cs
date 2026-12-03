extern alias MonitorBundle;
using System.Reflection;
using BrimDeck.Core;
using MonitorPlugin = MonitorBundle::BrimDeck.MonitorPlugin.MonitorPlugin;

internal static class MonitorDemandChecks
{
    internal static void Run(Action<string, bool> check)
    {
        var method = typeof(MonitorPlugin).GetMethod("Demand", BindingFlags.NonPublic | BindingFlags.Static)!;
        var settings = new DeckSettings();
        ExpandedDemand Demand() => (ExpandedDemand)method.Invoke(null, [settings, true])!;
        settings.CompactReadings = [new() { Item = CompactMonitorItems.Cpu, Figures = [CompactFigures.Temperature], ShowValue = false }];
        check("compact CPU dial without figures does not request temperature sensors", !Demand().HasFlag(ExpandedDemand.Temperatures));
        settings.CompactReadings[0].ShowValue = true;
        check("a visible CPU temperature figure requests its sensors", Demand().HasFlag(ExpandedDemand.Temperatures));
        settings.CompactReadings[0].Visible = false;
        settings.CompactReadings.Add(new() { Item = CompactMonitorItems.Memory });
        check("a hidden temperature reading does not keep sensors active", !Demand().HasFlag(ExpandedDemand.Temperatures));
        settings.CompactReadings = [new() { Item = CompactMonitorItems.Storage, Gauge = DriveGauge.Space, ShowValue = false }];
        check("capacity boxes alone do not request disk activity", !Demand().HasFlag(ExpandedDemand.DiskActivity));
        settings.CompactReadings[0].ShowValue = true;
        check("read and write figures request disk activity", Demand().HasFlag(ExpandedDemand.DiskActivity));
        settings.CompactReadings[0].ShowValue = false;
        settings.CompactReadings[0].Gauge = DriveGauge.Activity;
        check("active-time boxes request disk activity even without figures", Demand().HasFlag(ExpandedDemand.DiskActivity));
    }
}
