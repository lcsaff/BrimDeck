namespace BrimDeck.Core.Notices;

public static class WslDistribution
{
    // A WSL distribution's name as WSL allows it: letters, digits, ".", "_" and "-". It is used in \\wsl.localhost paths and
    // passed to wsl.exe, so nothing else may get through.
    public static bool ValidName(string name)
        => name.Length is > 0 and <= 64 && name is not ("." or "..") && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
}
