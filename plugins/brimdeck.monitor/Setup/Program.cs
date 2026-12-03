using BrimDeck.Native;

namespace BrimDeck.MonitorSetup;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case [FramePermission.ElevatedSwitch, var sid]: return FramePermission.RunElevated(sid);
                case [SensorSetup.ElevatedSwitch, .. var operation]: return SensorSetup.RunElevated(operation);
                case ["grant-frame-access"]: await FramePermission.GrantAsync(); return 0;
                case ["enable-sensors"]: await SensorSetup.EnableAsync(CancellationToken.None); return 0;
                case ["disable-sensors"]: await SensorSetup.DisableAsync(CancellationToken.None); return 0;
                case ["install-driver"]: return await SensorSetup.RunWingetAsync(true) ? 0 : 6;
                case ["remove-driver"]: return await SensorSetup.RunWingetAsync(false) ? 0 : 6;
                default: return 2;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
