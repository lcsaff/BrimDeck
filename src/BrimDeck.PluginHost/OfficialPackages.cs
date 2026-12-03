using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using BrimDeck.PluginContracts;

namespace BrimDeck.PluginHost;

public sealed record PackageDiscovery(IReadOnlyList<PluginDefinition> Plugins, IReadOnlyDictionary<string, string> Errors);
public sealed record OfficialPackage(string Digest, PluginManifest? Plugin);

public static class OfficialPackages
{
    private const string IndexResource = "BrimDeck.OfficialPlugins.json";
    private const string ManifestFile = "manifest.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record FileEntry(string Path, string Sha256, long Length, bool External = false);
    private sealed record PackageManifest(PluginManifest Plugin, FileEntry[] Files);

    public static PackageDiscovery Discover(string installDirectory, Assembly hostAssembly)
    {
        var trusted = ReadCatalog(hostAssembly);
        var plugins = new List<PluginDefinition>();
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var root = Path.Combine(Path.GetFullPath(installDirectory), "plugins");
        foreach (var (id, official) in trusted)
        {
            try
            {
                plugins.Add(ReadDefinition(root, id, official));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
            {
                errors[id] = ex.Message;
            }
        }
        return new(plugins, errors);
    }

    public static IReadOnlyDictionary<string, OfficialPackage> ReadCatalog(Assembly host)
    {
        using var index = host.GetManifestResourceStream(IndexResource)
            ?? throw new InvalidDataException($"Missing embedded {IndexResource}.");
        using var doc = JsonDocument.Parse(index);
        return doc.RootElement.EnumerateObject().ToDictionary(property => property.Name, property =>
            property.Value.ValueKind == JsonValueKind.String ? new OfficialPackage(property.Value.GetString()!, null)
            : property.Value.Deserialize<OfficialPackage>(Json) ?? throw new InvalidDataException($"Invalid entry: {property.Name}"),
            StringComparer.Ordinal);
    }

    internal static PluginDefinition ReadDefinition(string root, string id, OfficialPackage official)
    {
        var folder = PackagePath(root, id);
        var manifest = ReadManifest(folder, id, official.Digest);
        Verify(folder, manifest, keep: false);
        return new(manifest.Plugin, () =>
        {
            // The loader receives the exact bytes that passed verification.
            var current = ReadManifest(folder, id, official.Digest);
            var payload = Verify(folder, current, keep: true);
            var context = new PackageContext(id, payload, folder, current.Files.Where(f => f.External).ToDictionary(f => f.Path));
            try { return context.Create(manifest.Plugin); }
            catch { context.Unload(); throw; }
        });
    }

    internal static Stream OpenFile(string root, string id, string relative) =>
        File.OpenRead(PackagePath(PackagePath(root, id), relative));

    internal static void Stage(string destination, string id, OfficialPackage official, Func<string, Stream> open)
    {
        Directory.CreateDirectory(destination);
        using var manifestStream = open(ManifestFile);
        using var manifestBuffer = new MemoryStream();
        CopyExact(manifestStream, manifestBuffer, 256 * 1024, requireExactLength: false);
        var manifest = ReadManifest(manifestBuffer, id, official.Digest);
        File.WriteAllBytes(Path.Combine(destination, ManifestFile), manifestBuffer.ToArray());
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ManifestFile };
        foreach (var file in manifest.Files)
        {
            if (!seen.Add(file.Path)) throw new InvalidDataException($"Duplicate path: {file.Path}");
            var target = SafePath(destination, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = open(file.Path);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            CopyExact(input, output, file.Length, requireExactLength: true);
        }
        Verify(destination, manifest, keep: false);
    }

    private static void CopyExact(Stream input, Stream output, long size, bool requireExactLength)
    {
        if (size < 0) throw new InvalidDataException("Invalid package file length.");
        Span<byte> buffer = stackalloc byte[8192];
        while (size > 0)
        {
            var read = input.Read(buffer[..(int)Math.Min(size, buffer.Length)]);
            if (read == 0)
            {
                if (requireExactLength) throw new EndOfStreamException("Incomplete package file.");
                return;
            }
            output.Write(buffer[..read]);
            size -= read;
        }
        if (input.ReadByte() != -1) throw new InvalidDataException("Package file exceeds its expected length.");
    }

    private static PackageManifest ReadManifest(string folder, string id, string digest)
    {
        using var stream = File.OpenRead(PackagePath(folder, ManifestFile));
        return ReadManifest(stream, id, digest);
    }

    private static PackageManifest ReadManifest(Stream stream, string id, string digest)
    {
        stream.Position = 0;
        CheckDigest(ManifestFile, SHA256.HashData(stream), digest);
        stream.Position = 0;
        var manifest = JsonSerializer.Deserialize<PackageManifest>(stream, Json);
        if (manifest?.Plugin?.Id != id || manifest.Files is null)
            throw new InvalidDataException("Invalid package identity or missing file table in manifest.json.");
        return manifest;
    }

    private static Dictionary<string, byte[]> Verify(string folder, PackageManifest manifest, bool keep)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var payload = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (!seen.Add(file.Path)) throw new InvalidDataException($"Duplicate path: {file.Path}");
            using var input = File.OpenRead(PackagePath(folder, file.Path));
            if (input.Length != file.Length) throw new InvalidDataException($"Length mismatch: {file.Path}");
            if (keep && !file.External)
            {
                var bytes = new byte[checked((int)file.Length)];
                input.ReadExactly(bytes);
                CheckDigest(file.Path, SHA256.HashData(bytes), file.Sha256);
                payload.Add(file.Path, bytes);
            }
            else CheckDigest(file.Path, SHA256.HashData(input), file.Sha256);
        }
        if (!seen.Contains(manifest.Plugin.EntryAssembly))
            throw new InvalidDataException($"Unlisted entry assembly: {manifest.Plugin.EntryAssembly}");
        return payload;
    }

    private static void CheckDigest(string file, byte[] actual, string expected)
    {
        if (!Convert.ToHexString(actual).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SHA-256 mismatch: {file}");
    }

    private static string SafePath(string root, string relative, Action<string>? check = null)
    {
        var path = root;
        check?.Invoke(path);
        foreach (var part in relative.Split('/'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || part.Contains('\\') || part.Contains(':') || part is "." or "..")
                throw new InvalidDataException($"Invalid package path: {relative}");
            path = Path.Combine(path, part);
            check?.Invoke(path);
        }
        return path;
    }

    private static string PackagePath(string root, string relative) => SafePath(root, relative, CheckDirectoryEntry);

    private static void CheckDirectoryEntry(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"Unsupported link in package path: {path}");
    }

    // Bind the verified bytes to the instance's activation. Plugins never need a reference to PluginHost.
    internal static Func<string, byte[]>? ResourceReaderFor(IOfficialPlugin plugin) =>
        AssemblyLoadContext.GetLoadContext(plugin.GetType().Assembly) is PackageContext package ? package.Read : null;

    internal static Func<string, FileStream?>? ExternalFileReaderFor(IOfficialPlugin plugin) =>
        AssemblyLoadContext.GetLoadContext(plugin.GetType().Assembly) is PackageContext package ? package.OpenExternal : null;

    internal static IDisposable? ActivationResourceFor(IOfficialPlugin plugin) =>
        AssemblyLoadContext.GetLoadContext(plugin.GetType().Assembly) as PackageContext;

    private sealed class PackageContext : AssemblyLoadContext, IDisposable
    {
        private readonly Dictionary<string, byte[]> files;
        private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
        {
            "BrimDeck.Protocol", "BrimDeck.Core", "BrimDeck.DesktopContracts", "BrimDeck.PluginContracts", "Microsoft.Windows.SDK.NET", "WinRT.Runtime"
        };

        private readonly string folder;
        private readonly Dictionary<string, FileEntry> external;
        public PackageContext(string id, Dictionary<string, byte[]> files, string folder, Dictionary<string, FileEntry> external)
            : base(id, isCollectible: true) => (this.files, this.folder, this.external) = (files, folder, external);

        internal FileStream? OpenExternal(string path)
        {
            if (!external.TryGetValue(path, out var entry)) return null;
            var stream = File.OpenRead(PackagePath(folder, path));
            try
            {
                CheckDigest(path, SHA256.HashData(stream), entry.Sha256);
                stream.Position = 0;
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }

        public void Dispose()
        {
            files.Clear();
            Unload();
        }

        public byte[] Read(string path) => files.TryGetValue(path, out var bytes)
            ? bytes.ToArray() : throw new FileNotFoundException("Unlisted package resource.", path);

        private Stream Open(string path) => files.TryGetValue(path, out var bytes)
            ? new MemoryStream(bytes, writable: false) : throw new FileLoadException($"Unlisted package resource: {path}");

        public IOfficialPlugin Create(PluginManifest manifest)
        {
            using var input = Open(manifest.EntryAssembly);
            var type = LoadFromStream(input).GetType(manifest.EntryType, throwOnError: true)!;
            if (!typeof(IOfficialPlugin).IsAssignableFrom(type))
                throw new InvalidDataException($"{manifest.EntryType} does not implement {nameof(IOfficialPlugin)}.");
            return (IOfficialPlugin)Activator.CreateInstance(type)!;
        }

        protected override Assembly Load(AssemblyName requested)
        {
            var name = requested.Name!;
            if (Shared.Contains(name))
                return LoadShared(requested, Path.Combine(AppContext.BaseDirectory, name + ".dll"));
            var path = string.IsNullOrEmpty(requested.CultureName) ? $"{name}.dll" : $"{requested.CultureName}/{name}.dll";
            string? match = null;
            foreach (var item in files.Keys)
            {
                if (!item.Equals(path, StringComparison.OrdinalIgnoreCase) && !item.EndsWith("/" + path, StringComparison.OrdinalIgnoreCase)) continue;
                if (match is not null) throw new FileLoadException($"Ambiguous private assembly: {path}");
                match = item;
            }
            if (match is not null)
            {
                using var input = Open(match);
                return LoadFromStream(input);
            }
            if (PlatformAssemblies.Value.TryGetValue(name, out var framework)) return LoadShared(requested, framework);
            // FileLoadException terminates resolution, preventing a probe of the process's default context.
            throw new FileLoadException($"Unlisted plugin dependency: {path}");
        }

        private static Assembly LoadShared(AssemblyName requested, string path)
        {
            // A host may have loaded an assembly of the same name from a development or user directory.
            // The resolved assembly must be the copy in the running framework or the host installation.
            var fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath)) throw new FileLoadException($"Missing shared assembly: {fullPath}");
            var assembly = Default.LoadFromAssemblyPath(fullPath);
            if (!string.Equals(assembly.Location, fullPath, StringComparison.OrdinalIgnoreCase))
                throw new FileLoadException($"Unexpected location for shared assembly: {requested.Name}");
            return assembly;
        }

        private static readonly Lazy<Dictionary<string, string>> PlatformAssemblies = new(ReadPlatformAssemblies);
        private static Dictionary<string, string> ReadPlatformAssemblies()
        {
            var assemblies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
            if (!runtime.Equals(baseDir, StringComparison.OrdinalIgnoreCase))
            {
                // Framework-dependent installation, e.g. dotnet/shared/Microsoft.NETCore.App/10.x/.
                var shared = Directory.GetParent(runtime)!.Parent!.FullName + Path.DirectorySeparatorChar;
                var paths = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "";
                foreach (var path in paths.Split(Path.PathSeparator))
                    if (path.StartsWith(shared, StringComparison.OrdinalIgnoreCase))
                        assemblies[Path.GetFileNameWithoutExtension(path)] = path;
            }
            else
            {
                // In a self-contained installation all runtime and application DLLs share a directory.
                // Only runtime packs in the host's own dependency manifest identify framework DLLs.
                var deps = Path.ChangeExtension(Assembly.GetEntryAssembly()!.Location, ".deps.json");
                using var input = File.OpenRead(deps);
                using var manifest = JsonDocument.Parse(input);
                var root = manifest.RootElement;
                var target = root.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
                foreach (var library in root.GetProperty("targets").GetProperty(target).EnumerateObject())
                {
                    if (!library.Name.StartsWith("runtimepack.Microsoft.", StringComparison.Ordinal)
                        || !library.Value.TryGetProperty("runtime", out var assets)) continue;
                    foreach (var file in assets.EnumerateObject())
                        assemblies[Path.GetFileNameWithoutExtension(file.Name)] = Path.Combine(baseDir, file.Name);
                }
            }
            return assemblies;
        }
        protected override nint LoadUnmanagedDll(string name)
        {
            // The shipped managed adapters call Windows system libraries explicitly. Keep the current working
            // directory and arbitrary PATH entries out of native probing.
            if (!OperatingSystem.IsWindows() || Path.GetFileName(name) != name || name.Contains(':'))
                throw new DllNotFoundException(name);
            var file = Path.HasExtension(name) ? name : name + ".dll";
            return NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, file), typeof(OfficialPackages).Assembly, DllImportSearchPath.System32);
        }
    }
}
