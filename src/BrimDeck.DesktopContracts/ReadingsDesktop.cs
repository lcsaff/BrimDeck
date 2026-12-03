using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck.DesktopContracts;

public sealed record ReadingsEnvironment(Dispatcher Dispatcher, string DataDirectory,
    Func<string?, DeckSettings> Settings, Action<NoticeInput> Notify)
{
    public Action<List<DeviceChoice>>? AdoptDeviceChoices { get; init; }
}

public interface IMonitorDesktop
{
    void Bind(ReadingsEnvironment environment);
    IMonitorSampler Sampler { get; }
    int VisibleViews { get; }
    int SamplersCreated { get; }
    bool SystemHasBattery { get; }
    bool OnMains { get; }
    Reading<BatterySample> QuickBattery();
    SensorReport? ReadSensors();
    Task<IReadOnlyList<StorageDrive>> ListDrivesAsync();
    IReadOnlyList<GpuAdapter> ListAdapters();
    IReadOnlyList<SensorStop> Stops { get; }
    void Resume(SensorStop stop);
    event Action? StopsChanged;
}

public interface IMonitorSampler : IDisposable
{
    MonitorSnapshot? Latest { get; }
    bool Resting { get; }
    bool HoldProcesses { get; set; }
    GpuUsageSource GpuUsage { set; }
    TrafficPeriod TrafficPeriod { set; }
    SensorState CpuSensor { get; }
    SensorState GpuSensor { get; }
    SensorState DriveSensor { get; }
    SensorState StorageState { get; }
    int StorageCount { get; }
    SensorState PowerSensor { get; }
    SensorState BatterySensor { get; }
    SensorState FramesSensor { get; }
    event Action<MonitorSnapshot>? Updated;
    event Action<string, string>? GpuKeyUpgraded;
    void SetDemand(bool wanted, int intervalSeconds, bool processes, bool immediate = false);
    void SetReads(bool cpu, bool memory, bool network);
    void SetExtras(bool temperatures, bool storage, bool driveTemperatures, bool power = false, bool battery = false, bool frames = false, bool gpu = false);
    void UsePlan(MemoryPlan plan);
    void Warm();
    void ShowGpuChoice();
}

public interface IDevicesDesktop
{
    void Bind(ReadingsEnvironment environment);
    IDeviceBatteries Batteries { get; }
    int VisibleViews { get; }
    int CollectorsCreated { get; }
    void ClearPace();
    void SavePace();
    bool Stopped(string hardware);
    void Resume(string hardware);
}

public interface IDeviceBatteries : IDisposable
{
    IReadOnlyList<DeviceBattery> All { get; }
    IReadOnlyList<DeviceBattery> Showing { get; }
    bool Settled { get; }
    BrimDeck.Native.DeviceDemand Demand { get; }
    event Action? Changed;
    void UsePlan(MemoryPlan plan);
    void SetDemand(BrimDeck.Native.DeviceDemand demand);
    void Refresh();
}
