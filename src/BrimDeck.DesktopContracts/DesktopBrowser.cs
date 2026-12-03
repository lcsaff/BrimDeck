using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace BrimDeck.DesktopContracts;

public static class DesktopBrowser
{
    private static readonly string[] Chromium = ["chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "chromium.exe"];

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "AssocQueryStringW")]
    private static extern int AssocQueryString(int flags, int kind, string association, string? extra, StringBuilder? output, ref uint length);

    // The default browser for https when it is a Chromium browser; otherwise Edge, then Chrome, wherever installed.
    public static string? FindChromium()
    {
        const int IsProtocol = 0x1000, Executable = 2;
        uint length = 1024; var output = new StringBuilder((int)length);
        if (AssocQueryString(IsProtocol, Executable, "https", null, output, ref length) == 0 && output.ToString() is { Length: > 0 } path
            && File.Exists(path) && Chromium.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)) return path;
        return new[] { "ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA" }.Select(Environment.GetEnvironmentVariable).OfType<string>()
            .SelectMany(root => new[] { Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe"), Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe") })
            .FirstOrDefault(File.Exists);
    }
}
