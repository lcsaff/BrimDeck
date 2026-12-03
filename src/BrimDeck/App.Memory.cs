using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// Returns memory to Windows after a quiet interval according to the selected memory mode.
public partial class App
{
    private DispatcherTimer? _trim;
    // When something was last used, and when memory was last given back (null: a clean-up is owed, MemoryPlan.TrimDue).
    private DateTime _usedAt = DateTime.UtcNow;
    private DateTime? _trimmedAt;
    private MemoryPlan MemoryPlan => MemoryPlan.For(Settings.MemoryMode);

    // Called whenever a panel collapses, when the settings window closes and when the mode changes: a use, which the clean-up waits
    // a quiet stretch after. What BrimDeck does on its own (reading the usage every minute) is not one: counted as a use, it put
    // the balanced mode's clean-up off for good.
    internal void RequestTrim() { _usedAt = DateTime.UtcNow; ScheduleTrim(); }

    private void ScheduleTrim()
    {
        _trim?.Stop();
        if (Exiting || MemoryPlan.TrimDue(_usedAt, _trimmedAt) is not { } due) return;
        if (_trim is null)
        {
            _trim = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher);
            _trim.Tick += (_, _) => Trim();
        }
        var wait = due - DateTime.UtcNow;
        _trim.Interval = wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1);
        _trim.Start();
    }

    private void Trim()
    {
        _trim?.Stop();
        if (Exiting || MemoryPlan.TrimDue(_usedAt, _trimmedAt) is null) return;
        // Someone is using a panel or the settings: try again after the next quiet stretch.
        if (_registeredPanels.Values.Any(panel => panel.Expanded) || _manager is { WindowState: not WindowState.Minimized }
            || _settingsWindow is { WindowState: not WindowState.Minimized }) { RequestTrim(); return; }
        _trimmedAt = DateTime.UtcNow;
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        // Aggressive also returns the memory the heap no longer uses to the system.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
        // While nothing is used, again after the mode's period.
        ScheduleTrim();
    }

    // Called whenever a panel opens or closes and when the mode changes.
    internal void UpdateCollectionLatency()
    {
        bool quiet = !Exiting && MemoryPlan.QuietWhileOpen && _registeredPanels.Values.Any(panel => panel.Expanded);
        var mode = quiet ? GCLatencyMode.LowLatency : GCLatencyMode.Interactive;
        if (GCSettings.LatencyMode != mode) GCSettings.LatencyMode = mode;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimum, nint maximum);
}
