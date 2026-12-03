using System.IO;
using Microsoft.Win32;

namespace BrimDeck.Native;

public static class SensorServiceStatus
{
    public const string ServiceName = "BrimDeckSensors", ExeName = "BrimDeck.Sensors.exe";
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BrimDeck Sensors");
    public static string ServiceExe => Path.Combine(Folder, ExeName);
    public static bool ServiceInstalled
    {
        get
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ServiceName);
                return key is not null && File.Exists(ServiceExe);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
        }
    }

    // Raised by one each time the service was set up or removed from here, so the monitor looks whether it is installed again
    // (SensorClient) instead of asking all the time.
    public static void Changed() => Interlocked.Increment(ref _generation);
    private static int _generation;
    public static int Generation => Volatile.Read(ref _generation);

}
