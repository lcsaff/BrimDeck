using System.Diagnostics;
using BrimDeck.Core;

namespace BrimDeck.Native;

internal static partial class AppIdentity
{
    // Whether a process with an audio session plays for the application: it is one of the application's own processes
    // (MediaAppTarget.Plays), or the application started it. An application that chooses its id sets it for its main
    // process only, and the process it starts to play its sound has the id Windows derives from the executable's path.
    // Soda Music 3.7.0 (Electron) reports the id "汽水音乐", which is the id of its main process, while its sound comes from a
    // SodaMusic.exe audio process whose id is that path (measured): neither the id nor a process name finds that one.
    public static bool Plays(MediaAppOwner owner, int pid) =>
        MediaAppTarget.Plays(owner, Describe(pid)) || Parent(pid) is { } parent && MediaAppTarget.Plays(owner, Describe(parent));

    // The executable of a running process of the application: the package's for a packaged id, otherwise one named by the
    // id. "" when none runs or the id names no process (an id of the application's own choosing).
    public static string FindImage(MediaAppOwner owner)
    {
        if (owner.ProcessId is { } pid && ImagePath(pid) is { Length: > 0 } own) return own;
        if (owner.PackageFamily is { } family)
            foreach (var process in Process.GetProcesses())
                using (process)
                {
                    var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)process.Id);
                    if (handle == 0) continue;
                    string? packaged;
                    try { packaged = Read(handle, GetPackageFamilyName); }
                    finally { CloseHandle(handle); }
                    if (string.Equals(packaged, family, StringComparison.OrdinalIgnoreCase) && ImagePath(process.Id) is { Length: > 0 } path) return path;
                }
        if (owner.ProcessName.Length > 0)
            foreach (var process in Process.GetProcessesByName(owner.ProcessName))
                using (process)
                    if (ImagePath(process.Id) is { Length: > 0 } path) return path;
        return "";
    }
}
