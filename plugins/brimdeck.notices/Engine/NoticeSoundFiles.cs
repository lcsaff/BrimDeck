namespace BrimDeck.Core.Notices;

public enum NoticeSoundKind { Short, Loop }

// The on-disk paths and limits used by both the notification package and legacy backups.
public static class NoticeSoundFiles
{
    public const string FilePrefix = "file:";
    // The folder of imported files, inside the data folder; it holds one folder per group (Group).
    public const string Folder = "sounds";
    public const long MaxFileBytes = 50L * 1024 * 1024;
    public static readonly IReadOnlyList<string> FileExtensions = [".wav", ".mp3", ".m4a", ".aac", ".flac", ".wma"];
    // The folder, inside Folder, that a kind of sound's imported files are kept in: "flash" for 闪动 (played once), "stay" for 常驻.
    public static string Group(NoticeSoundKind kind) => kind == NoticeSoundKind.Loop ? "stay" : "flash";
    public static string GroupFolder(string folder, NoticeSoundKind kind) => Path.Combine(folder, Group(kind));

    // The imported file a sound names, by its group's kind and its name in the group's folder; null for any other sound.
    public static (NoticeSoundKind Kind, string Name)? Imported(string sound)
    {
        if (!sound.StartsWith(FilePrefix, StringComparison.Ordinal)) return null;
        string rest = sound[FilePrefix.Length..];
        int slash = rest.IndexOf('/');
        if (slash < 0 || !SafeFileName(rest[(slash + 1)..])) return null;
        string group = rest[..slash];
        foreach (var kind in new[] { NoticeSoundKind.Short, NoticeSoundKind.Loop })
            if (group == Group(kind)) return (kind, rest[(slash + 1)..]);
        return null;
    }

    public static string ForFile(NoticeSoundKind kind, string name) => FilePrefix + Group(kind) + "/" + name;

    // A plain file name with one of the extensions: never a path, so a sound can only name a file inside its group's folder.
    public static bool SafeFileName(string name)
        => name.Length is > 0 and <= 120 && name.IndexOfAny(['/', '\\', ':']) < 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
           && name[0] != '.' && name.Trim() == name && FileExtensions.Contains(Path.GetExtension(name).ToLowerInvariant());
}
