using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace BrimDeck.PluginSdk;

public sealed record VerifiedPackage(PluginManifest Manifest, string Digest, byte[] Bytes);

public static class PackageArchive
{
    public static PluginManifest Preview(byte[] bytes)
    {
        if (bytes.LongLength > PluginLimits.PackageBytes) throw new PluginException("package-too-large", "Package exceeds 128 MiB.");
        using var input = new MemoryStream(bytes, false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count > PluginLimits.FileCount) throw new PluginException("package-too-large", "Too many ZIP entries.");
        var manifests = zip.Entries.Where(e => e.FullName.Equals("plugin.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (manifests.Length != 1 || manifests[0].FullName != "plugin.json") throw new PluginException("invalid-manifest", "Expected one plugin.json at package root.");
        return PluginManifest.Parse(Read(manifests[0], PluginLimits.ManifestBytes));
    }

    public static VerifiedPackage Verify(byte[] bytes)
    {
        var manifest = Preview(bytes);
        if (!manifest.Files.ContainsKey(manifest.Entry)) throw new PluginException("missing-entry", "Entry is absent from the inventory.");
        using var input = new MemoryStream(bytes, false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            PackagePath.Validate(entry.FullName);
            if (!seen.Add(entry.FullName)) throw new PluginException("duplicate-path", "Duplicate ZIP entry.");
            int type = (entry.ExternalAttributes >> 16) & 0xf000;
            if (type == 0xa000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new PluginException("invalid-path", "Links and reparse points are not allowed.");
            total = checked(total + entry.Length);
            if (total > PluginLimits.ExpandedBytes) throw new PluginException("package-too-large", "Expanded package exceeds 512 MiB.");
            if (entry.FullName == "plugin.json") continue;
            if (!manifest.Files.TryGetValue(entry.FullName, out var file) || entry.Length != file.Length)
                throw new PluginException("inventory-mismatch", "ZIP entry does not match the inventory.");
            var data = Read(entry, file.Length);
            if (Convert.ToHexStringLower(SHA256.HashData(data)) != file.Sha256)
                throw new PluginException("digest-mismatch", "Package file hash does not match the inventory.");
        }
        if (seen.Count != manifest.Files.Count + 1) throw new PluginException("inventory-mismatch", "Inventory contains missing files.");
        return new(manifest, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.ToArray());
    }

    public static void Pack(PluginManifest manifest, string payload, string output)
    {
        manifest.Validate();
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(payload));
        var destination = Path.GetFullPath(output);
        if (destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new PluginException("invalid-path", "Output must be outside the payload directory.");
        var inventory = new Dictionary<string, PackageFile>(StringComparer.Ordinal);
        var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        void Collect(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new PluginException("invalid-path", "Payload contains a linked directory.");
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new PluginException("invalid-path", "Payload contains a link.");
                if ((attributes & FileAttributes.Directory) != 0) { Collect(path); continue; }
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                PackagePath.Validate(relative);
                string name = Path.GetFileName(path).ToLowerInvariant();
                if (name == "plugin.json" || name == "config.json" || name == "secrets.dat" || name.StartsWith(".env") ||
                    name.EndsWith(".user") || name.EndsWith(".pfx") || name.EndsWith(".pem") || name.EndsWith(".key") || name.StartsWith("appsettings"))
                    throw new PluginException("private-file", "Remove local configuration or credentials from the publish directory: " + relative);
                total = checked(total + new FileInfo(path).Length);
                if (total > PluginLimits.ExpandedBytes || contents.Count >= PluginLimits.FileCount - 1)
                    throw new PluginException("package-too-large", "Payload exceeds package limits.");
                var bytes = File.ReadAllBytes(path);
                if (!contents.TryAdd(relative, bytes)) throw new PluginException("duplicate-path", "Payload has Windows path aliases.");
                inventory.Add(relative, new(bytes.LongLength, Convert.ToHexStringLower(SHA256.HashData(bytes))));
            }
        }
        Collect(root);
        if (!inventory.ContainsKey(manifest.Entry)) throw new PluginException("missing-entry", "Entry executable is missing.");
        var packaged = manifest with { Files = inventory };
        packaged.Validate();
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using (var target = zip.CreateEntry("plugin.json").Open()) JsonSerializer.Serialize(target, packaged, PluginJson.Options);
            foreach (var (path, bytes) in contents.OrderBy(p => p.Key, StringComparer.Ordinal))
            { using var target = zip.CreateEntry(path, CompressionLevel.Optimal).Open(); target.Write(bytes); }
        }
        var archive = buffer.ToArray();
        Verify(archive);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, archive);
    }

    private static byte[] Read(ZipArchiveEntry entry, long maximum)
    {
        if (entry.Length > maximum || entry.Length > int.MaxValue) throw new PluginException("package-too-large", "ZIP entry exceeds its limit.");
        using var source = entry.Open();
        var bytes = new byte[(int)entry.Length];
        source.ReadExactly(bytes);
        if (source.ReadByte() != -1) throw new PluginException("inventory-mismatch", "ZIP entry expands beyond its declared length.");
        return bytes;
    }
}
