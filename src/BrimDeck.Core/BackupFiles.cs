using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;

namespace BrimDeck.Core;

public static class BackupFiles
{
    public const long MaximumBytes = 128L << 20;

    private static bool Linked(string folder, string file)
    {
        // A package-owned relative path must not follow a link out of its data directory.
        var current = new FileInfo(file) as FileSystemInfo;
        var root = Path.GetFullPath(folder);
        while (current is not null)
        {
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            if (current.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)) return false;
            current = current is DirectoryInfo dir ? dir.Parent : ((FileInfo)current).Directory;
        }
        return true;
    }
    public static string? PathInGroup(PluginBackupFiles spec, string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        if (parts is not [var group, var name] || !spec.Groups.Contains(group) || !SafeName(group) || !SafeName(name) ||
            !spec.Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)) return null;
        return group + "/" + name;
    }

    public static bool SafeName(string name) => name.Length is > 0 and <= 120 && name[0] != '.' && name.Trim() == name &&
        !name.EndsWith('.') && name.IndexOfAny(['/', '\\', ':']) < 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public static IReadOnlyList<string> References(PluginBackupFiles spec, DeckSettings settings)
    {
        var found = new List<string>();
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject item:
                    foreach (var (name, value) in item)
                    {
                        if (name == spec.Field && value is System.Text.Json.Nodes.JsonValue text && text.TryGetValue(out string? sound)
                            && sound.StartsWith(spec.Prefix, StringComparison.Ordinal) && PathInGroup(spec, sound[spec.Prefix.Length..]) is { } path)
                            found.Add(path);
                        else Walk(value);
                    }
                    break;
                case JsonArray list:
                    foreach (var value in list) Walk(value);
                    break;
            }
        }
        Walk(JsonSerializer.SerializeToNode(settings));
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<string> ToExport(PluginBackupFiles spec, string folder, DeckSettings settings)
    {
        var paths = new List<string>();
        long total = 0;
        foreach (var path in References(spec, settings))
        {
            try
            {
                var file = new FileInfo(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
                if (!file.Exists || Linked(folder, file.FullName) || file.Length > spec.MaxFileBytes || total + file.Length > MaximumBytes) continue;
                paths.Add(path);
                total += file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return paths;
    }

    public static Dictionary<string, byte[]> Read(PluginBackupFiles spec, string folder, DeckSettings settings)
    {
        var sounds = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ToExport(spec, folder, settings))
        {
            try
            {
                var bytes = File.ReadAllBytes(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
                if (bytes.Length <= spec.MaxFileBytes) sounds[path] = bytes;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return sounds;
    }

    public static void Write(PluginBackupFiles spec, string folder, IReadOnlyDictionary<string, byte[]> sounds)
    {
        foreach (var (path, bytes) in sounds)
        {
            if (PathInGroup(spec, path) is not { } safe) continue;
            var full = Path.Combine(folder, safe.Replace('/', Path.DirectorySeparatorChar));
            if (Linked(folder, full) || bytes.LongLength > spec.MaxFileBytes) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var temporary = full + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, full, true);
        }
    }

    public static IReadOnlyList<string> Missing(PluginBackupFiles spec, string folder, DeckSettings settings)
        => [.. References(spec, settings).Where(path => !File.Exists(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar))))
            .Select(path => path[(path.IndexOf('/') + 1)..]).Distinct(StringComparer.OrdinalIgnoreCase)];
}
