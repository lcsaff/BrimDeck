using Microsoft.Win32;

namespace BrimDeck.Core;

public static class WslDistributions
{
    // Installed distributions come from the registry, so nothing has to be started to list them. The distributions that
    // Docker Desktop and Rancher Desktop add are private to them and hold no user sessions.
    public static IReadOnlyList<string> Installed()
    {
        var names = new List<string>();
        try
        {
            if (!OperatingSystem.IsWindows()) return names;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            if (key is null) return names;
            foreach (var id in key.GetSubKeyNames())
            {
                using var item = key.OpenSubKey(id);
                if (item?.GetValue("DistributionName") is string name && name.Length > 0 &&
                    !name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("rancher-desktop", StringComparison.OrdinalIgnoreCase))
                    names.Add(name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return names;
    }
}
