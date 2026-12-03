namespace BrimDeck.Core;

// The application that plays the current song: the exact process when a player connection knows it, otherwise only the
// media session's AppUserModelID. Win32 players report their executable ("cloudmusic.exe"), a short name ("Chrome",
// "MSEdge") or an id of their own choosing ("BroNekoX.QueMusic" for QueMusic.exe); packaged applications report
// "PackageFamilyName!App".
public sealed record MediaAppOwner(int? ProcessId, string ProcessName, string AppId)
{
    public string? PackageFamily => AppId.IndexOf('!') is > 0 and var bang ? AppId[..bang] : null;
}

// A top-level window as the window selection sees it, listed from the top of the Z-order down.
public sealed record MediaAppWindow(nint Handle, int ProcessId, string ProcessName, string? PackageFamily, string AppId,
    bool Visible, bool Minimized, bool Tool, bool Owned, bool Cloaked, string Title);

// A process as Windows identifies it: its package family when packaged, and the AppUserModelID Windows resolves for it
// (the packaged application's id, the id the process set for itself, or one Windows derives from its path; "" when unknown).
public sealed record MediaAppProcess(int ProcessId, string ProcessName, string? PackageFamily, string AppId);
