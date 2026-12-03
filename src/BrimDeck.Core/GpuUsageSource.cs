namespace BrimDeck.Core;

// Where an adapter's usage comes from (DeckSettings.MonitorGpuUsage): its driver where it gives one, or always Windows' busiest
// engine, as Task Manager shows it, for a driver whose figure is wrong. The power and the temperature are read the same either way.
public enum GpuUsageSource { Driver, Windows }
